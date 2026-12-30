// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using NAudio.CoreAudioApi;

namespace DuckTape.Audio;

public sealed class AudioDuckingEngine : IDisposable
{
    private readonly SettingsStore _settingsStore;
    // _gate защищает состояние движка и COM-вызовы на аудиопотоке. Интерфейс его никогда
    // не берёт: быстрые команды и настройки кладутся в _stateGate и применяются в тике.
    private readonly object _gate = new object();
    private readonly object _stateGate = new object();
    private AppSettings? _pendingSettings;
    private bool _restoreNowRequested;
    private bool _clearOverridesRequested;
    private bool _smoothRestoreRequested;
    // Ключ сессии: стабильный идентификатор аудиосессии Windows (fallback process:pid#n),
    // а не только имя процесса и PID, которые могут совпасть у разных сессий.
    private readonly Dictionary<string, RestoreVolumeEntry> _originalVolumes = new Dictionary<string, RestoreVolumeEntry>(StringComparer.OrdinalIgnoreCase);
    // Исходные уровни сессий, которые сейчас недоступны (плеер закрыт, устройство пропало).
    // Храним их до возврата сессии или истечения срока, чтобы не потерять громкость при сбое.
    private readonly Dictionary<string, RestoreVolumeEntry> _orphanRestores = new Dictionary<string, RestoreVolumeEntry>(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan RestorePointMaxAge = TimeSpan.FromDays(7);
    private readonly int _ownPid = Environment.ProcessId;

    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private MMDevice? _captureDevice;
    private Timer? _peakTimer;    // 50 ms, только пики
    private Timer? _sessionTimer; // 2 s, обновление списка сессий
    private Timer? _pauseTimer;   // автовозврат после «Пауза на N минут»

    private DateTime _lastTick = DateTime.UtcNow;
    private readonly VoiceGate _voiceGate = new VoiceGate();
    private readonly TalkHold _talkHold = new TalkHold();
    private readonly EchoGuard _echoGuard = new EchoGuard();
    private readonly EchoGuard _echoHintGuard = new EchoGuard();
    private bool _echoSuspected;
    private DateTime _forceDuckUntil = DateTime.MinValue;
    private volatile bool _disposed;
    private volatile bool _paused;
    private bool _isDucked;
    private bool _duckHadStrongVoice;
    private double _duckAmount;
    private double _conversationPeakActivity;
    private bool _pendingRestoreLoaded;
    private bool _smoothRestore;
    private TaskCompletionSource<bool>? _smoothRestoreDone;
    // Сбой устройства пишется в лог один раз на смену состояния, а не каждые 2 с (0x80070490 и т. п.).
    private bool _deviceFailing;
    private bool _microphoneFailing;
    private string _lastRestoreSignature = "";
    private DateTime _lastSnapshotSentAt = DateTime.MinValue;
    private EngineStatus _lastSnapshotStatus = (EngineStatus)(-1);
    private volatile bool _uiVisible;
    private int _peakPeriodMs = ActivePeriodMs;

    private const int ActivePeriodMs = 50;       // идёт приглушение или ручной duck
    /// <summary>За сколько миллисекунд предел громкости плавно переходит к новому значению.</summary>
    public const double VolumeLimitRampMs = 400;
    /// <summary>Возврат приглушения перед выходом: фиксированная плавная длительность, без долгих задержек.</summary>
    private const double ShutdownReleaseMs = 450;
    private static readonly HashSet<string> EmptyKeys = new(StringComparer.OrdinalIgnoreCase);
    private const int SourceIdlePeriodMs = 100;  // источник найден, но тишина
    private const int MissingPeriodMs = 500;     // источника нет

    /// <summary>
    /// Насколько громкость должна разойтись с последним значением, которое записал DuckTape,
    /// чтобы считать это ручным вмешательством пользователя (3 процентных пункта).
    /// Наши собственные записи квантуются с шагом 0,002, так что ложных срабатываний нет.
    /// </summary>
    public const float UserChangeTolerance = 0.03f;

    // Кэш сессий обновляется раз в 2 с
    private List<CachedSession> _sessions = new List<CachedSession>();
    private readonly Dictionary<string, CachedSession> _knownSessions = new Dictionary<string, CachedSession>(StringComparer.OrdinalIgnoreCase);
    private MMDevice? _cachedDevice;
    private DateTime _deviceResolvedAt = DateTime.MinValue;
    private DateTime _captureDeviceResolvedAt = DateTime.MinValue;
    private DateTime _sessionsRefreshedAt = DateTime.MinValue;
    private string _deviceName = "";
    private string _outputDeviceSetting = "";
    private string _microphoneDeviceSetting = "";

    public event Action<EngineSnapshot>? SnapshotChanged;

    public AudioDuckingEngine(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        var initial = settingsStore.Snapshot;
        _outputDeviceSetting = initial.OutputDeviceId ?? "";
        _microphoneDeviceSetting = initial.MicrophoneDeviceId ?? "";
        _settingsStore.Changed += OnSettingsChanged;
    }

    public bool Paused => _paused;

    public void Start()
    {
        lock (_gate)
        {
            if (_peakTimer != null) return;
            _enumerator = new MMDeviceEnumerator();
            _peakPeriodMs = ActivePeriodMs;
            _peakTimer = new Timer(_ => PeakTickSafe(), null, 0, ActivePeriodMs);
            _sessionTimer = new Timer(_ => SessionRefreshSafe(), null, 100, 2000);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_stateGate)
        {
            _pauseTimer?.Dispose();
            _pauseTimer = null;
            _paused = paused;
        }
    }

    public void TogglePaused()
    {
        lock (_stateGate) SetPausedLocked(!_paused);
    }

    private void SetPausedLocked(bool paused)
    {
        _pauseTimer?.Dispose();
        _pauseTimer = null;
        _paused = paused;
    }

    /// <summary>Пауза на заданное время: по его истечении приглушение включается само.</summary>
    public void PauseFor(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            SetPaused(false);
            return;
        }

        lock (_stateGate)
        {
            _pauseTimer?.Dispose();
            _paused = true;
            _pauseTimer = new Timer(_ => SetPaused(false), null, duration, Timeout.InfiniteTimeSpan);
        }
    }

    // Окно сообщает, видно ли оно: в трее движок не готовит снапшоты для отрисовки.
    public void SetUiVisible(bool visible) => _uiVisible = visible;

    public void ForceDuck(TimeSpan duration)
    {
        lock (_stateGate)
        {
            if (duration <= TimeSpan.Zero)
            {
                _forceDuckUntil = DateTime.MinValue;
                return;
            }
            _forceDuckUntil = DateTime.UtcNow + duration;
        }
    }

    /// <summary>Принудительное приглушение без таймера: держится, пока пользователь не вернёт громкость.</summary>
    public void ForceDuckIndefinitely()
    {
        lock (_stateGate)
        {
            _forceDuckUntil = DateTime.MaxValue;
        }
    }

    public bool ForceDucked
    {
        get
        {
            lock (_stateGate) return DateTime.UtcNow <= _forceDuckUntil;
        }
    }

    /// <summary>Снять ручные пометки: DuckTape снова начнёт управлять громкостью этих сессий.</summary>
    public void ClearUserOverrides()
    {
        lock (_stateGate) _clearOverridesRequested = true;
    }

    /// <summary>
    /// Плавно возвращает приглушение и предел громкости перед выходом. Задача завершается,
    /// когда все уровни восстановлены (или движок уже остановлен).
    /// </summary>
    public Task BeginSmoothRestore()
    {
        lock (_stateGate)
        {
            if (_disposed) return Task.CompletedTask;
            _forceDuckUntil = DateTime.MinValue;
            _smoothRestoreRequested = true;
            _smoothRestoreDone ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _smoothRestoreDone.Task;
        }
    }

    private bool AnyLimitAppliedLocked()
    {
        foreach (var s in _sessions)
            if (s.LimitApplied) return true;
        return false;
    }

    private void CompleteSmoothRestoreIfDoneLocked()
    {
        if (!_smoothRestore) return;
        if (_duckAmount > 0.001 || _originalVolumes.Count > 0 || AnyLimitAppliedLocked()) return;
        _smoothRestore = false;
        _lastRestoreSignature = "";
        UpdateRestorePointLocked();
        Log.Info("audio.smooth-exit", "громкость плавно возвращена перед выходом");
        TaskCompletionSource<bool>? done;
        lock (_stateGate)
        {
            done = _smoothRestoreDone;
            _smoothRestoreDone = null;
        }
        done?.TrySetResult(true);
    }

    public void RestoreNow()
    {
        lock (_stateGate)
        {
            _forceDuckUntil = DateTime.MinValue;
            _restoreNowRequested = true;
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        // Обработчик вызывается из интерфейса: только складываем снимок, а COM-работу
        // и пересчёт ролей выполняет аудиотик, чтобы окно не ждало драйвер.
        lock (_stateGate) _pendingSettings = settings;
    }

    private void ApplySettingsChangeLocked(AppSettings settings)
    {
        ResetSignalGateLocked();
        // Подсказка о самоприглушении считается заново после любой смены правил.
        _echoHintGuard.Reset();
        // Фильтр включён и реально работает, поэтому прошлое подозрение больше не показываем.
        if (settings.EchoGuardEnabled && settings.EchoLeakPercent > 0)
            _echoSuspected = false;
        // Роли кэшируются, поэтому при смене источника или целей пересчитываем их сразу.
        foreach (var s in _sessions) AssignRole(s, settings);
        // Пользователь поменял правила: прошлые «ручные» пометки больше ничего не значат.
        ClearUserOverridesLocked();
        _lastSnapshotSentAt = DateTime.MinValue;

        // Предел громкости не возвращаем здесь мгновенно: его изменение (в том числе
        // при смене профиля) движок плавно доводит в такте, чтобы звук не скакал.

        // Сменилось устройство вывода: сначала вернуть громкость сессиям старого устройства,
        // потом переспросить устройство на ближайшем обновлении списка сессий.
        if (!string.Equals(_outputDeviceSetting, settings.OutputDeviceId ?? "", StringComparison.OrdinalIgnoreCase))
        {
            _outputDeviceSetting = settings.OutputDeviceId ?? "";
            ReleaseVolumeLimitsLocked(keepDuckedForRestore: true);
            ApplyOriginalVolumesLocked();
            PreserveMissingOriginalsAsOrphansLocked();
            _originalVolumes.Clear();
            _lastRestoreSignature = "";
            UpdateRestorePointLocked();
            _duckAmount = 0;
            _isDucked = false;
            _deviceResolvedAt = DateTime.MinValue;
        }
        if (!string.Equals(_microphoneDeviceSetting, settings.MicrophoneDeviceId ?? "", StringComparison.OrdinalIgnoreCase))
        {
            _microphoneDeviceSetting = settings.MicrophoneDeviceId ?? "";
            _captureDevice = null;
        }
    }

    private void ApplyPendingCommandsLocked()
    {
        AppSettings? pendingSettings;
        bool restoreNow, clearOverrides, smoothRestore;
        lock (_stateGate)
        {
            pendingSettings = _pendingSettings;
            _pendingSettings = null;
            restoreNow = _restoreNowRequested;
            _restoreNowRequested = false;
            clearOverrides = _clearOverridesRequested;
            _clearOverridesRequested = false;
            smoothRestore = _smoothRestoreRequested;
            _smoothRestoreRequested = false;
        }
        if (pendingSettings != null) ApplySettingsChangeLocked(pendingSettings);
        if (restoreNow)
        {
            ApplyOriginalVolumesLocked();
            PreserveMissingOriginalsAsOrphansLocked();
            ClearUserOverridesLocked();
            _originalVolumes.Clear();
            _lastRestoreSignature = "";
            UpdateRestorePointLocked();
            _duckAmount = 0;
            _conversationPeakActivity = 0;
            _isDucked = false;
            ResetSignalGateLocked();
        }
        if (clearOverrides)
        {
            ClearUserOverridesLocked();
            _lastSnapshotSentAt = DateTime.MinValue;
        }
        if (smoothRestore)
        {
            _smoothRestore = true;
            if (_duckAmount <= 0.001 && _originalVolumes.Count == 0 && !AnyLimitAppliedLocked())
            {
                _smoothRestore = false;
                _lastRestoreSignature = "";
                UpdateRestorePointLocked();
                TaskCompletionSource<bool>? done;
                lock (_stateGate)
                {
                    done = _smoothRestoreDone;
                    _smoothRestoreDone = null;
                }
                done?.TrySetResult(true);
            }
        }
    }

    // ─── Обновление кэша сессий (раз в 2 с) ──────────────────────────────────

    private void SessionRefreshSafe()
    {
        try { SessionRefresh(); }
        catch (Exception ex) { Log.Warn("audio.sessions", ex); }
    }

    private void SessionRefresh()
    {
        if (_disposed) return;
        MMDevice? device;
        SessionCollection? sc;
        try
        {
            device = GetDevice();
            // Устройство кэшируется, поэтому список сессий нужно перечитывать явно,
            // иначе новые приложения не появятся до смены устройства.
            device.AudioSessionManager.RefreshSessions();
            sc = device.AudioSessionManager.Sessions;
        }
        catch (Exception ex)
        {
            if (!_deviceFailing)
            {
                _deviceFailing = true;
                Log.Warn("audio.device", ex);
            }
            _cachedDevice = null; // устройство сменилось или пропало, переспросим на следующем тике
            _knownSessions.Clear();
            lock (_gate)
            {
                // Устройство пропало: сохраняем исходные уровни всех затронутых сессий,
                // чтобы вернуть их, когда устройство или плеер снова появятся.
                PreserveAllSessionsAsOrphansLocked();
                PreserveMissingOriginalsAsOrphansLocked();
                _sessions.Clear();
                _device = null;
                _deviceName = "";
                _originalVolumes.Clear();
                _duckAmount = 0;
                _isDucked = false;
                UpdateRestorePointLocked();
            }
            return;
        }

        if (_deviceFailing)
        {
            _deviceFailing = false;
            Log.Info("audio.device", "устройство вывода снова доступно");
        }

        var settings = _settingsStore.Snapshot;
        var fresh = new List<CachedSession>(sc.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < sc.Count; i++)
        {
            try
            {
                var ctrl = sc[i];
                var instanceId = SafeInstanceId(ctrl);

                // Уже знакомая сессия: не дёргаем Process.GetProcessById каждые 2 с.
                if (instanceId.Length > 0 && _knownSessions.TryGetValue(instanceId, out var known))
                {
                    seen.Add(instanceId);
                    fresh.Add(known);
                    continue;
                }

                var pid = GetPid(ctrl);
                var processName = ResolveProcessName(ctrl, pid);
                var key = CreateSessionKey(instanceId, processName, pid, fresh.Select(x => x.Key));
                var cached = new CachedSession(ctrl, pid, processName, key);
                AssignRole(cached, settings);
                fresh.Add(cached);
                if (instanceId.Length > 0)
                {
                    _knownSessions[instanceId] = cached;
                    seen.Add(instanceId);
                }
            }
            catch (Exception ex) { Log.Warn("audio.session-scan", ex); }
        }

        if (_knownSessions.Count != seen.Count)
        {
            foreach (var gone in _knownSessions.Keys.Where(k => !seen.Contains(k)).ToList())
                _knownSessions.Remove(gone);
        }

        lock (_gate)
        {
            var oldByKey = new Dictionary<string, CachedSession>(StringComparer.OrdinalIgnoreCase);
            foreach (var oldSession in _sessions)
                oldByKey[oldSession.Key] = oldSession;
            var freshKeys = new HashSet<string>(fresh.Select(s => s.Key), StringComparer.OrdinalIgnoreCase);

            foreach (var session in fresh)
            {
                if (oldByKey.TryGetValue(session.Key, out var oldSession) && !ReferenceEquals(oldSession, session))
                    CopySessionState(oldSession, session);
            }
            // Сессии, исчезнувшие с устройства или закрытые плеером, переносим в точку восстановления.
            foreach (var oldSession in _sessions)
            {
                if (!freshKeys.Contains(oldSession.Key))
                    MoveSessionToOrphanLocked(oldSession);
            }

            _sessions = fresh;
            _device = device;
            _deviceName = device.FriendlyName ?? "";
            _sessionsRefreshedAt = DateTime.UtcNow;

            if (!_pendingRestoreLoaded)
            {
                _pendingRestoreLoaded = true;
                LoadPendingRestoreLocked();
            }
            ApplyOrphanRestoresLocked();
            UpdateRestorePointLocked();
        }
    }

    // ─── Быстрый тик (50 мс): только пики, приглушение, снапшот ────────────

    private void PeakTickSafe()
    {
        try { PeakTick(); }
        catch (Exception ex)
        {
            Log.Warn("audio.tick", ex);
        }
    }

    private void PeakTick()
    {
        EngineSnapshot? snapshot = null;

        lock (_gate)
        {
            if (_disposed) return;

            ApplyPendingCommandsLocked();

            var now = DateTime.UtcNow;
            var dtMs = Math.Max(1, (now - _lastTick).TotalMilliseconds);
            _lastTick = now;

            var settings = _settingsStore.Snapshot;

            if (_sessions.Count == 0 && (now - _sessionsRefreshedAt).TotalSeconds > 1)
            {
                if (_smoothRestore)
                {
                    _duckAmount = 0;
                    PreserveMissingOriginalsAsOrphansLocked();
                    _originalVolumes.Clear();
                    CompleteSmoothRestoreIfDoneLocked();
                }
                const EngineStatus missingStatus = EngineStatus.DeviceMissing;
                if (ShouldPublishSnapshotLocked(missingStatus, now))
                    snapshot = MakeSnapshotLocked(missingStatus, 0, settings, false);
            }
            else
            {
                var sourcePeak = 0f;
                var sourceFound = false;
                var targetPeak = 0f;
                var microphoneOnly = settings.TriggerMode == TriggerMode.Microphone;
                var microphoneEnabled = microphoneOnly || settings.MicrophoneWithSources;
                var echoEnabled = !microphoneOnly && settings.EchoGuardEnabled && settings.EchoLeakPercent > 0;
                // Для подсказки «включите фильтр» пик целей нужен и при выключенном фильтре.
                var trackTargetPeak = !microphoneOnly;
                var microphonePeak = 0f;
                var microphoneFound = false;
                if (microphoneEnabled)
                {
                    try
                    {
                        var microphone = GetCaptureDevice();
                        microphoneFound = true;
                        microphonePeak = microphone.AudioMeterInformation.MasterPeakValue;
                        if (_microphoneFailing)
                        {
                            _microphoneFailing = false;
                            Log.Info("audio.microphone", "микрофон снова доступен");
                        }
                    }
                    catch (Exception ex)
                    {
                        _captureDevice = null;
                        if (!_microphoneFailing)
                        {
                            _microphoneFailing = true;
                            Log.Warn("audio.microphone", ex);
                        }
                    }
                }
                var activeTargets = new List<CachedSession>();
                var activeTargetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Частый тик читает COM-пики источника и целей (пик целей нужен для фона эха).
                // Остальные пики и громкости читаются лишь для редкого UI-снапшота.
                foreach (var s in _sessions)
                {
                    if (!microphoneOnly && s.IsSource)
                    {
                        sourceFound = true;
                        var peak = SafePeak(s.Control);
                        if (peak > sourcePeak) sourcePeak = peak;
                    }

                    if (s.IsTarget)
                    {
                        activeTargetKeys.Add(s.Key);
                        activeTargets.Add(s);
                        // Фон эха считается по текущему пику музыки: он же нужен, когда
                        // цель уже приглушена (пик цели снизился вместе с громкостью),
                        // и когда фильтр выключен, для подсказки о самоприглушении.
                        if (trackTargetPeak)
                        {
                            var targetSessionPeak = SafePeak(s.Control);
                            if (targetSessionPeak > targetPeak) targetPeak = targetSessionPeak;
                        }
                    }
                }

                bool forced;
                lock (_stateGate) forced = now <= _forceDuckUntil;
                // Микрофон вместе с источниками: ворота открывает либо голос из приложений,
                // либо собственный голос. Эхо-фильтр и зеркало считаются только по приложениям,
                // чтобы микрофон никогда не принимался за эхо музыки.
                var signalFound = sourceFound || microphoneFound;
                var microphoneAbove = microphoneEnabled && microphoneFound &&
                                      microphonePeak >= settings.ThresholdPercent / 100.0;

                // Голосовые приложения (Discord, Telegram, TeamSpeak, Zoom и др.) возвращают
                // в свою сессию ослабленный системный звук. Пока цели играют, ожидаемое эхо =
                // пик цели × EchoLeakPercent; сигнал ниже этого фона не считается голосом.
                // В режиме «только микрофон» и при выключенном фильтре фон целей не применяется.
                var echo = default(EchoReading);
                if (echoEnabled && activeTargets.Count > 0)
                    echo = _echoGuard.Update(sourcePeak, targetPeak, _duckAmount, now, settings.EchoLeakPercent);
                else
                    _echoGuard.Reset();

                // В звукограмму источников попадает только голос: пик, который фильтр эха
                // целиком списал на музыку, показываем нулём, чтобы полосы не плясали от эха.
                // Микрофон не фильтруем: эхо из колонок он слышит как обычный звук.
                var displaySourcePeak = echo.SourceIsEcho ? 0f : sourcePeak;
                var displayPeak = Math.Max(displaySourcePeak, microphonePeak);

                // Фильтр выключен (или поправка 0): тот же анализ работает только как подсказка.
                // Он не меняет порог и не отпускает музыку, а интерфейс сам предложит включить фильтр.
                if (!microphoneOnly && !echoEnabled && activeTargets.Count > 0)
                {
                    var hintLeak = settings.EchoLeakPercent > 0 ? settings.EchoLeakPercent : 40;
                    var hint = _echoHintGuard.Update(sourcePeak, targetPeak, _duckAmount, now, hintLeak);
                    if (hint.EchoDetected || hint.MirrorsTarget) _echoSuspected = true;
                }
                else
                {
                    _echoHintGuard.Reset();
                }

                var mirrorGate = echo.MirrorsTarget ? echo.MirrorGatePeak : 0;
                var gateThreshold = Math.Max(settings.ThresholdPercent / 100.0, Math.Max(echo.GatePeak, mirrorGate));
                var sourceAbove = sourceFound && sourcePeak >= gateThreshold;
                var rawAbove = sourceAbove || microphoneAbove;

                // Если после начала duck источник просел вместе с целью и остался в полосе эха,
                // это петля «музыка → эхо → приглушение». Сбрасываем ворота и удержание, чтобы
                // музыка вернулась. После подтверждённой речи (пик заметно выше фона) отпускаем
                // только при открытых воротах: паузы между фразами должен держать TalkHold.
                // VoiceGate: MinSignalMs (непрерывность) + VoiceDutyPercent (доля за 0,7 с).
                // Отсекает редкие короткие всплески Discord в пустом войсе.
                var voiceNow = _voiceGate.Update(rawAbove, now, settings.MinSignalMs, settings.VoiceDutyPercent, settings.FirstPhraseDelayMs);
                if (voiceNow &&
                    (sourceAbove && sourcePeak >= gateThreshold * 1.2 ||
                     microphoneAbove && microphonePeak >= settings.ThresholdPercent / 100.0 * 1.2))
                    _duckHadStrongVoice = true; // подтверждённая речь заметно выше фона, её паузы держит TalkHold
                // Эхо и зеркало относятся только к приложениям: если говорит микрофон,
                // приглушение не должно отпускаться «эхом».
                var echoBreak = !microphoneAbove &&
                                (echo.EchoDetected && !forced && (voiceNow || !_duckHadStrongVoice) ||
                                 echo.MirrorsTarget && !voiceNow && !_duckHadStrongVoice);
                if (echoBreak)
                {
                    _voiceGate.Reset();
                    _talkHold.Reset();
                    _conversationPeakActivity = 0;
                    _duckHadStrongVoice = false;
                    voiceNow = false;
                }

                // TalkHold: растягивает удержание, пока идёт разговор,
                // чтобы короткие паузы между фразами не вызывали скачки громкости.
                var held = !echoBreak && _talkHold.Update(voiceNow, now, settings.HoldMs, settings.TalkHoldEnabled ? settings.TalkHoldMaxMs : 0);
                if (voiceNow && _talkHold.Activity > _conversationPeakActivity)
                    _conversationPeakActivity = _talkHold.Activity;
                var shouldDuck = !_smoothRestore && settings.Enabled && !_paused && activeTargets.Count > 0 &&
                                 ((signalFound && held) || forced);

                AdvanceDuckAmountLocked(shouldDuck, dtMs, settings);
                var limitRamping = ApplyVolumesLocked(activeTargets, activeTargetKeys, settings, dtMs);
                CompleteSmoothRestoreIfDoneLocked();

                var status = !settings.Enabled || _paused
                    ? EngineStatus.Off
                    : shouldDuck || _duckAmount > 0.01
                        ? EngineStatus.Ducking
                        : signalFound ? EngineStatus.Listening : EngineStatus.SourceMissing;

                // В трее большая часть CPU уходит в COM-опрос пиков. 50 мс нужны только
                // во время самой сглаживающей рампы громкости. В установившемся состоянии,
                // когда звук полностью приглушён или полностью отпущен, хватает 100 мс (а без
                // источника 500 мс), это не влияет ни на реакцию на голос, ни на плавность.
                var ramping = (shouldDuck && _duckAmount < 0.999) || (!shouldDuck && _duckAmount > 0.001) || limitRamping;
                // При открытом окне и активной цели держим 20 Гц, чтобы осциллограмма музыки
                // добавляла по одному столбику каждые 50 мс, а не прыгала пачками по 100–500 мс.
                var liveTargetWave = _uiVisible && trackTargetPeak && activeTargets.Count > 0;
                var nextPeriod = ramping || liveTargetWave
                    ? ActivePeriodMs
                    : signalFound || shouldDuck ? SourceIdlePeriodMs : MissingPeriodMs;
                SetPeakPeriodLocked(nextPeriod);

                if (ShouldPublishSnapshotLocked(status, now))
                {
                    var infos = BuildSessionInfosLocked();
                    snapshot = new EngineSnapshot
                    {
                        Status = status,
                        SourcePeak = displayPeak,
                        SourceMirrorsTarget = echo.MirrorsTarget && !microphoneAbove,
                        DuckAmount = _duckAmount,
                        Speaking = held || forced,
                        Paused = _paused,
                        DeviceName = _deviceName,
                        TargetLevelPercent = settings.DuckLevelPercent,
                        EchoSuspected = _echoSuspected,
                        Sessions = infos
                    };
                }
            }
        }

        if (snapshot != null)
            SnapshotChanged?.Invoke(snapshot);
    }

    private bool ShouldPublishSnapshotLocked(EngineStatus status, DateTime now)
    {
        // Окно открыто: снапшот каждый тик (живая лента). Окно в трее: только при смене
        // статуса и раз в секунду, чтобы не читать пики и громкости всех сессий впустую.
        var minIntervalMs = _uiVisible ? 0 : 1000;
        if (status != _lastSnapshotStatus || (now - _lastSnapshotSentAt).TotalMilliseconds >= minIntervalMs)
        {
            _lastSnapshotStatus = status;
            _lastSnapshotSentAt = now;
            return true;
        }
        return false;
    }

    private void SetPeakPeriodLocked(int periodMs)
    {
        if (_peakPeriodMs == periodMs || _peakTimer == null) return;
        _peakPeriodMs = periodMs;
        _peakTimer.Change(periodMs, periodMs);
    }

    // Роли сессий (источник/цель) считаются при обновлении списка и при смене настроек,
    // а не на каждом тике.
    private void AssignRole(CachedSession s, AppSettings settings)
    {
        s.IsSource = IsVoiceAppSource(settings, s.ProcessName);
        s.Rule = FindTargetRule(settings, s.ProcessName);
        s.IsTarget = s.Rule != null && s.Rule.Enabled && !s.IsSource && s.Pid != _ownPid && !IsNeverDuck(settings, s.ProcessName);
    }

    private List<SessionInfo> BuildSessionInfosLocked()
    {
        return _sessions.Select(s => new SessionInfo
            {
                Process = s.ProcessName,
                Pid = s.Pid,
                Peak = s.IsSource || s.IsTarget ? SafePeak(s.Control) : 0f,
                Volume = SafeVolume(s.Control),
                IsSource = s.IsSource,
                IsTarget = s.IsTarget
            })
            .OrderByDescending(i => i.IsSource)
            .ThenByDescending(i => i.IsTarget)
            .ThenByDescending(i => i.Peak)
            .ThenBy(i => i.Process, StringComparer.CurrentCultureIgnoreCase)
            .Take(80)
            .ToList();
    }

    private void ResetSignalGateLocked()
    {
        _voiceGate.Reset();
        _talkHold.Reset();
        _echoGuard.Reset();
        _duckHadStrongVoice = false;
    }

    private void AdvanceDuckAmountLocked(bool shouldDuck, double dtMs, AppSettings settings)
    {
        var before = _duckAmount;
        if (shouldDuck)
        {
            var attack = Math.Max(20, settings.AttackMs);
            _duckAmount = Math.Min(1.0, _duckAmount + dtMs / attack);
        }
        else if (_smoothRestore)
        {
            _duckAmount = Math.Max(0.0, _duckAmount - dtMs / ShutdownReleaseMs);
        }
        else
        {
            // После полноценного разговора возвращаем музыку мягче. Одиночный звук почти не
            // поднимает activity, поэтому для него остаётся обычный ReleaseMs.
            var release = EffectiveReleaseMs(settings.ReleaseMs, _conversationPeakActivity,
                settings.SoftReleaseEnabled ? settings.SoftReleaseMaxPercent / 100.0 : 1.0);
            _duckAmount = Math.Max(0.0, _duckAmount - dtMs / release);
        }

        if (!_isDucked && _duckAmount > 0.02)
        {
            _isDucked = true;
        }
        else if (_isDucked && before > 0 && _duckAmount <= 0.001)
        {
            _isDucked = false;
            _duckHadStrongVoice = false;
            _conversationPeakActivity = 0;
        }
    }

    /// <summary>Применяет громкость и возвращает true, пока идёт плавный переход предела или приглушения.</summary>
    private bool ApplyVolumesLocked(List<CachedSession> targets, HashSet<string> activeKeys, AppSettings settings, double dtMs)
    {
        if (_duckAmount <= 0.001)
        {
            if (_originalVolumes.Count > 0)
            {
                ApplyOriginalVolumesLocked();
                PreserveMissingOriginalsAsOrphansLocked();
                _originalVolumes.Clear();
                _lastRestoreSignature = "";
            }
            // Приглушение закончилось: снова можно управлять теми сессиями,
            // громкость которых пользователь менял руками во время разговора.
            ClearUserOverridesLocked();
            // При плавном выходе предел тоже отпускаем плавно для всех целей.
            var limitKeys = _smoothRestore ? EmptyKeys : activeKeys;
            var limitRamping = ApplyVolumeLimitsLocked(targets, limitKeys, settings, dtMs);
            UpdateRestorePointLocked();
            return limitRamping;
        }

        var duckLimitRamping = false;
        foreach (var s in targets)
        {
            try
            {
                if (s.UserOverride) continue;

                var current = s.Control.SimpleAudioVolume.Volume;

                // Пользователь (или сам плеер) подвинул ползунок, пока музыка приглушена.
                // Его значение важнее нашего: перестаём трогать эту сессию до конца приглушения
                // и не восстанавливаем поверх неё старый уровень.
                if (settings.RespectManualVolume && IsUserVolumeChange(s.LastAppliedVolume, current, settings.ManualChangePercent / 100f))
                {
                    s.UserOverride = true;
                    s.LastAppliedVolume = float.NaN;
                    _originalVolumes.Remove(s.Key);
                    // Ручное значение становится новой базой и для предела громкости.
                    if (s.LimitApplied)
                    {
                        s.LimitApplied = false;
                        s.LimitOriginal = float.NaN;
                    }
                    Log.Info("audio.user-volume", s.ProcessName + ": громкость изменена вручную, не трогаю до конца приглушения");
                    continue;
                }

                if (!_originalVolumes.TryGetValue(s.Key, out var originalEntry))
                {
                    originalEntry = MakeRestoreEntry(s, current);
                    _originalVolumes[s.Key] = originalEntry;
                }
                var original = originalEntry.Volume;

                // Предел меняется плавно, даже если профиль переключили прямо во время разговора.
                var limitTarget = (float)EffectiveVolumeLimit(s.Rule, settings);
                s.LimitCeiling = MoveVolumeLimit(s.LimitCeiling, limitTarget, dtMs);
                if (Math.Abs(s.LimitCeiling - limitTarget) > 0.0001f) duckLimitRamping = true;

                var targetPercent = s.Rule?.LevelPercent ?? settings.DuckLevelPercent;
                var absoluteTarget = Math.Clamp(targetPercent / 100f, 0f, 1f);
                var target = Math.Min(original, absoluteTarget);
                var newVolume = Math.Clamp((float)(original + (target - original) * _duckAmount), 0f, 1f);
                // Во время приглушения итоговая громкость тоже не поднимается выше предела.
                newVolume = ApplyVolumeLimit(newVolume, s.LimitCeiling);
                if (float.IsNaN(s.LastAppliedVolume) || Math.Abs(s.LastAppliedVolume - newVolume) >= 0.002f)
                {
                    s.Control.SimpleAudioVolume.Volume = newVolume;
                    s.LastAppliedVolume = newVolume;
                }
            }
            catch (Exception ex) { Log.Warn("audio.apply-volume", ex); }
        }

        RestoreStaleOriginalsLocked(activeKeys);

        UpdateRestorePointLocked();
        return duckLimitRamping;
    }

    /// <summary>
    /// Шаг плавного изменения предела громкости: 1.0 — без ограничения, 0.15 — 15%.
    /// NaN означает первое наблюдение сессии: тогда предел применяется сразу, без рампы.
    /// </summary>
    public static float MoveVolumeLimit(float current, float target, double dtMs, double rampMs = VolumeLimitRampMs)
    {
        target = Math.Clamp(target, 0f, 1f);
        if (float.IsNaN(current)) return target;
        var step = (float)(Math.Max(0.0, dtMs) / Math.Max(1.0, rampMs));
        if (current < target) return Math.Min(target, current + step);
        if (current > target) return Math.Max(target, current - step);
        return target;
    }

    /// <summary>Эффективный предел громкости цели: 1.0 означает отсутствие ограничения. Свой предел важнее общего.</summary>
    public static double EffectiveVolumeLimit(TargetRule? rule, AppSettings settings)
    {
        if (settings == null || !settings.VolumeLimitEnabled) return 1.0;
        var percent = rule?.LimitPercent ?? settings.VolumeLimitPercent;
        return Math.Clamp(percent, 0, 100) / 100.0;
    }

    /// <summary>Ограничивает громкость сверху и никогда не поднимает её выше текущей.</summary>
    public static float ApplyVolumeLimit(float current, double limit)
    {
        var value = Math.Clamp(current, 0f, 1f);
        var cap = (float)Math.Clamp(limit, 0.0, 1.0);
        return Math.Min(value, cap);
    }

    /// <summary>Верхняя громкость целей без приглушения с учётом предела (для подписи на «Ленте»).</summary>
    public static int EffectiveIdleVolumePercent(AppSettings settings)
    {
        if (settings == null || !settings.VolumeLimitEnabled) return 100;
        var enabled = (settings.Targets ?? new List<TargetRule>()).Where(t => t.Enabled).ToList();
        var cap = enabled.Count > 0
            ? enabled.Min(t => t.LimitPercent ?? settings.VolumeLimitPercent)
            : settings.VolumeLimitPercent;
        return Math.Clamp(cap, 0, 100);
    }

    /// <summary>Громкость музыки на «Ленте»: плавный переход от предела к цели приглушения.</summary>
    public static double DisplayMusicVolume(AppSettings settings, double duckAmount, int targetLevelPercent)
    {
        var idle = (double)EffectiveIdleVolumePercent(settings);
        var ducked = Math.Min(Math.Clamp(targetLevelPercent, 0, 100), idle);
        var amount = Math.Clamp(duckAmount, 0.0, 1.0);
        return Math.Clamp(idle - amount * (idle - ducked), ducked, idle);
    }

    // Проход предела громкости вне приглушения: плавно опускает цели выше предела и запоминает
    // их исходную громкость, чтобы плавно вернуть её при выключении предела, смене профиля или выходе.
    private bool ApplyVolumeLimitsLocked(List<CachedSession> targets, HashSet<string> activeKeys, AppSettings settings, double dtMs)
    {
        var ramping = false;
        foreach (var s in _sessions)
        {
            var activeTarget = s.IsTarget && activeKeys.Contains(s.Key);
            try
            {
                var current = s.Control.SimpleAudioVolume.Volume;

                if (!activeTarget)
                {
                    if (!s.LimitApplied)
                    {
                        s.LimitOriginal = float.NaN;
                        s.LimitCeiling = 1f;
                        continue;
                    }
                    // Приложение перестало быть целью (например, после смены профиля):
                    // возвращаем громкость не рывком, а плавным шагом.
                    if (float.IsNaN(s.LimitOriginal) ||
                        IsUserVolumeChange(s.LastAppliedVolume, current, settings.ManualChangePercent / 100f))
                    {
                        s.LimitApplied = false;
                        s.LimitOriginal = float.NaN;
                        s.LimitCeiling = 1f;
                        s.LastAppliedVolume = current;
                        continue;
                    }
                    var restoreWanted = Math.Clamp(s.LimitOriginal, 0f, 1f);
                    var nextRestore = MoveVolumeLimit(current, restoreWanted, dtMs);
                    if (Math.Abs(nextRestore - current) >= 0.001f)
                    {
                        s.Control.SimpleAudioVolume.Volume = nextRestore;
                        s.LastAppliedVolume = nextRestore;
                    }
                    if (Math.Abs(nextRestore - restoreWanted) <= 0.001f)
                    {
                        s.LimitApplied = false;
                        s.LimitOriginal = float.NaN;
                        s.LimitCeiling = 1f;
                        s.LastAppliedVolume = restoreWanted;
                    }
                    else
                    {
                        ramping = true;
                    }
                    continue;
                }

                var limitTarget = (float)EffectiveVolumeLimit(s.Rule, settings);
                s.LimitCeiling = MoveVolumeLimit(s.LimitCeiling, limitTarget, dtMs);
                if (Math.Abs(s.LimitCeiling - limitTarget) > 0.0001f) ramping = true;

                // Пользователь подвинул громкость, пока действовал предел. Его новое значение служит
                // базой: понижение ниже предела не трогаем, а подъём выше предела снова ограничиваем.
                if (s.LimitApplied &&
                    IsUserVolumeChange(s.LastAppliedVolume, current, settings.ManualChangePercent / 100f))
                {
                    s.LimitOriginal = Math.Clamp(current, 0f, 1f);
                    s.LimitApplied = false;
                    s.LastAppliedVolume = current;
                }

                if (!s.LimitApplied)
                {
                    if (current > s.LimitCeiling + 0.0001f)
                    {
                        s.LimitOriginal = current;
                        s.LimitApplied = true;
                    }
                    else
                    {
                        // Предел не опускал эту сессию, и восстанавливать нечего.
                        s.LimitOriginal = float.NaN;
                        if (float.IsNaN(s.LastAppliedVolume)) s.LastAppliedVolume = current;
                        continue;
                    }
                }

                // Предел уже опустил громкость. Держим её на min(исходная, предел): если предел
                // подняли, возвращаем часть громкости, а если он больше исходной, отпускаем совсем.
                if (float.IsNaN(s.LimitOriginal))
                {
                    s.LimitApplied = false;
                    s.LastAppliedVolume = current;
                    continue;
                }
                var wanted = Math.Min(s.LimitOriginal, s.LimitCeiling);
                var next = MoveVolumeLimit(current, wanted, dtMs);
                if (Math.Abs(next - current) >= 0.001f)
                {
                    s.Control.SimpleAudioVolume.Volume = Math.Clamp(next, 0f, 1f);
                    s.LastAppliedVolume = next;
                }
                else
                {
                    // Освежаем запись после восстановления duck (там LastAppliedVolume сбрасывается),
                    // чтобы следующее ручное изменение снова распознавалось.
                    s.LastAppliedVolume = wanted;
                }
                if (Math.Abs(next - wanted) > 0.001f) ramping = true;
                if (wanted >= s.LimitOriginal - 0.0001f && Math.Abs(next - s.LimitOriginal) <= 0.001f)
                {
                    s.LastAppliedVolume = Math.Clamp(s.LimitOriginal, 0f, 1f);
                    s.LimitApplied = false;
                    s.LimitOriginal = float.NaN;
                }
            }
            catch (Exception ex) { Log.Warn("audio.apply-limit", ex); }
        }
        return ramping;
    }

    /// <summary>
    /// Возвращает исходные уровни, опущенные пределом. При активном приглушении база
    /// переносится в точку восстановления duck, чтобы вернуть её после отпускания.
    /// </summary>
    private void ReleaseVolumeLimitsLocked(bool keepDuckedForRestore)
    {
        foreach (var s in _sessions)
        {
            if (!s.LimitApplied)
            {
                s.LimitOriginal = float.NaN;
                s.LimitCeiling = 1f;
                continue;
            }
            if (keepDuckedForRestore && _originalVolumes.ContainsKey(s.Key) && !float.IsNaN(s.LimitOriginal) && !s.UserOverride)
            {
                _originalVolumes[s.Key] = MakeRestoreEntry(s, s.LimitOriginal);
            }
            else
            {
                try
                {
                    if (!s.UserOverride && !float.IsNaN(s.LimitOriginal))
                        s.Control.SimpleAudioVolume.Volume = Math.Clamp(s.LimitOriginal, 0f, 1f);
                }
                catch (Exception ex) { Log.Warn("audio.restore-limit", ex); }
                s.LastAppliedVolume = float.NaN;
            }
            s.LimitApplied = false;
            s.LimitOriginal = float.NaN;
            s.LimitCeiling = 1f;
        }
    }

    // Точка аварийного восстановления хранит исходную громкость до приглушения и предела:
    // после перезапуска движок вернёт базу и заново применит активные правила.
    private void UpdateRestorePointLocked()
    {
        var point = new Dictionary<string, RestoreVolumeEntry>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;
        foreach (var s in _sessions)
        {
            var hasDuck = _originalVolumes.TryGetValue(s.Key, out var duckEntry);
            var hasLimit = s.LimitApplied && !float.IsNaN(s.LimitOriginal);
            if (!hasDuck && !hasLimit) continue;
            // При одновременном пределе и приглушении исходной считается громкость до предела:
            // после отпускания обоих ограничений именно она должна вернуться.
            var baseline = hasLimit ? s.LimitOriginal : duckEntry!.Volume;
            point[s.Key] = MakeRestoreEntry(s, baseline, now);
        }
        foreach (var pair in _orphanRestores)
            if (!point.ContainsKey(pair.Key)) point[pair.Key] = pair.Value;

        var ordered = point.Values.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var signature = string.Join("|", ordered.Select(e => e.Key + "=" + e.Volume.ToString("R", CultureInfo.InvariantCulture)));
        if (string.Equals(signature, _lastRestoreSignature, StringComparison.Ordinal))
        {
            // Пустая подпись после ручного сброса не должна оставлять старый файл на диске.
            if (ordered.Count > 0 || !System.IO.File.Exists(SettingsStore.RestorePath)) return;
        }
        _lastRestoreSignature = signature;
        if (ordered.Count > 0) SettingsStore.WriteRestorePoint(ordered);
        else SettingsStore.ClearRestorePoint();
    }

    internal readonly record struct SessionMatchCandidate(string Key, string ProcessName, uint Pid);

    /// <summary>
    /// Ключ сессии: идентификатор экземпляра аудиосессии Windows, а если он недоступен,
    /// process:pid с суффиксом для нескольких сессий одного процесса.
    /// </summary>
    internal static string CreateSessionKey(string? instanceId, string? processName, uint pid, IEnumerable<string>? taken)
    {
        var id = (instanceId ?? "").Trim();
        if (id.Length > 0) return "session:" + id;
        var baseKey = MakeSessionBaseKey(processName ?? "", pid);
        var key = baseKey;
        var used = taken == null ? null : new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        for (var suffix = 2; used != null && used.Contains(key); suffix++)
            key = baseKey + "#" + suffix.ToString(CultureInfo.InvariantCulture);
        return key;
    }

    /// <summary>
    /// Ищет сессию для сохранённой исходной громкости: сначала по стабильному ключу,
    /// затем по имени процесса (PID после перезапуска плеера может измениться).
    /// </summary>
    internal static int FindOrphanMatch(RestoreVolumeEntry entry, IReadOnlyList<SessionMatchCandidate> sessions, ISet<int> alreadyMatched)
    {
        if (entry == null || sessions == null || alreadyMatched == null) return -1;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (alreadyMatched.Contains(i)) continue;
            if (string.Equals(sessions[i].Key, entry.Key, StringComparison.OrdinalIgnoreCase)) return i;
        }
        if (string.IsNullOrWhiteSpace(entry.Process)) return -1;
        var wanted = Norm(entry.Process);
        // Если у процесса несколько сессий, а стабильного ключа нет, нельзя угадывать
        // наугад: иначе сохранённая громкость одной сессии вернётся другой. Такую запись
        // оставляем до момента, когда подходящая сессия станет единственной.
        var pidMatch = -1;
        var pidMatches = 0;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (alreadyMatched.Contains(i)) continue;
            if (!string.Equals(Norm(sessions[i].ProcessName), wanted, StringComparison.OrdinalIgnoreCase)) continue;
            if (sessions[i].Pid != entry.Pid) continue;
            pidMatch = i;
            pidMatches++;
        }
        if (pidMatches == 1) return pidMatch;
        if (pidMatches > 1) return -1;
        var processMatch = -1;
        var processMatches = 0;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (alreadyMatched.Contains(i)) continue;
            if (!string.Equals(Norm(sessions[i].ProcessName), wanted, StringComparison.OrdinalIgnoreCase)) continue;
            processMatch = i;
            processMatches++;
        }
        return processMatches == 1 ? processMatch : -1;
    }

    private static string MakeSessionBaseKey(string processName, uint pid)
    {
        var n = Norm((processName ?? "").Trim());
        if (n.Length == 0) n = pid == 0 ? "System" : "PID";
        return n + ":" + pid.ToString(CultureInfo.InvariantCulture);
    }

    private static RestoreVolumeEntry MakeRestoreEntry(CachedSession s, float volume, DateTimeOffset? savedAt = null) =>
        new RestoreVolumeEntry
        {
            Key = s.Key,
            Process = s.ProcessName,
            Pid = s.Pid,
            Volume = Math.Clamp(volume, 0f, 1f),
            SavedAt = savedAt ?? DateTimeOffset.UtcNow
        };

    private void AddOrphanLocked(RestoreVolumeEntry entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Key) || !float.IsFinite(entry.Volume)) return;
        _orphanRestores[entry.Key] = new RestoreVolumeEntry
        {
            Key = entry.Key,
            Process = (entry.Process ?? "").Trim(),
            Pid = entry.Pid,
            Volume = Math.Clamp(entry.Volume, 0f, 1f),
            SavedAt = entry.SavedAt == default ? DateTimeOffset.UtcNow : entry.SavedAt
        };
    }

    private void AddOrphanLocked(string key, string processName, uint pid, float volume) =>
        AddOrphanLocked(new RestoreVolumeEntry
        {
            Key = key,
            Process = processName,
            Pid = pid,
            Volume = volume,
            SavedAt = DateTimeOffset.UtcNow
        });

    private void MoveSessionToOrphanLocked(CachedSession s)
    {
        if (s.UserOverride)
        {
            _originalVolumes.Remove(s.Key);
            return;
        }
        var hasBaseline = false;
        var baseline = 0f;
        if (s.LimitApplied && !float.IsNaN(s.LimitOriginal))
        {
            baseline = s.LimitOriginal;
            hasBaseline = true;
        }
        if (_originalVolumes.TryGetValue(s.Key, out var duckEntry))
        {
            if (!hasBaseline) baseline = duckEntry.Volume;
            hasBaseline = true;
        }
        _originalVolumes.Remove(s.Key);
        if (hasBaseline) AddOrphanLocked(s.Key, s.ProcessName, s.Pid, baseline);
    }

    private void PreserveAllSessionsAsOrphansLocked()
    {
        foreach (var s in _sessions) MoveSessionToOrphanLocked(s);
    }

    private void PreserveMissingOriginalsAsOrphansLocked()
    {
        if (_originalVolumes.Count == 0) return;
        var present = new HashSet<string>(_sessions.Select(s => s.Key), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _originalVolumes.ToList())
        {
            if (present.Contains(pair.Key)) continue;
            AddOrphanLocked(new RestoreVolumeEntry
            {
                Key = pair.Value.Key,
                Process = pair.Value.Process,
                Pid = pair.Value.Pid,
                Volume = pair.Value.Volume,
                SavedAt = DateTimeOffset.UtcNow
            });
        }
    }

    private static void CopySessionState(CachedSession from, CachedSession to)
    {
        to.LastAppliedVolume = from.LastAppliedVolume;
        to.UserOverride = from.UserOverride;
        to.LimitOriginal = from.LimitOriginal;
        to.LimitApplied = from.LimitApplied;
        to.LimitCeiling = from.LimitCeiling;
    }

    private void RestoreStaleOriginalsLocked(HashSet<string> activeKeys)
    {
        if (_originalVolumes.Count == 0) return;
        var stale = _originalVolumes.Keys.Where(k => !activeKeys.Contains(k)).ToList();
        foreach (var key in stale)
        {
            if (!_originalVolumes.TryGetValue(key, out var entry)) continue;
            _originalVolumes.Remove(key);
            CachedSession? session = null;
            foreach (var s in _sessions)
                if (string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)) { session = s; break; }
            if (session != null)
            {
                if (!session.UserOverride)
                {
                    try { session.Control.SimpleAudioVolume.Volume = Math.Clamp(entry.Volume, 0f, 1f); }
                    catch (Exception ex) { Log.Warn("audio.restore-volume", ex); }
                }
                session.LastAppliedVolume = float.NaN;
            }
            else
            {
                // Сессия уже исчезла, но исходную громкость не теряем: вернём при следующем появлении.
                AddOrphanLocked(entry);
            }
        }
    }

    private void LoadPendingRestoreLocked()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in SettingsStore.ReadRestoreEntries())
        {
            if (entry.SavedAt != default && now - entry.SavedAt > RestorePointMaxAge) continue;
            if (!_orphanRestores.ContainsKey(entry.Key)) _orphanRestores[entry.Key] = entry;
        }
    }

    private void ApplyOrphanRestoresLocked()
    {
        if (_orphanRestores.Count == 0 || _sessions.Count == 0) return;
        var changed = false;
        var candidates = _sessions
            .Select(s => new SessionMatchCandidate(s.Key, s.ProcessName, s.Pid))
            .ToList();
        var matched = new HashSet<int>();
        var now = DateTimeOffset.UtcNow;
        foreach (var key in _orphanRestores.Keys.ToList())
        {
            var entry = _orphanRestores[key];
            if (entry.SavedAt != default && now - entry.SavedAt > RestorePointMaxAge)
            {
                _orphanRestores.Remove(key);
                changed = true;
                continue;
            }

            var index = FindOrphanMatch(entry, candidates, matched);
            if (index < 0) continue;
            var match = _sessions[index];
            try
            {
                var volume = Math.Clamp(entry.Volume, 0f, 1f);
                match.Control.SimpleAudioVolume.Volume = volume;
                match.LastAppliedVolume = volume;
                match.UserOverride = false;
                matched.Add(index);
                _orphanRestores.Remove(key);
                changed = true;
                Log.Info("audio.pending-restore", "возвращена громкость " + match.ProcessName + " (" + volume.ToString("0.00", CultureInfo.InvariantCulture) + ")");
            }
            catch (Exception ex)
            {
                // Сессия могла успеть закрыться: запись останется до следующего обновления списка.
                Log.Warn("audio.pending-restore", ex);
            }
        }
        if (changed) _lastRestoreSignature = "";
    }

    /// <summary>
    /// Фактическое время возврата с учётом продолжительности разговора: после полноценного разговора
    /// (activity = 1) возврат в <paramref name="maxFactor"/> раз дольше, после одиночного звука обычный.
    /// </summary>
    public static double EffectiveReleaseMs(int releaseMs, double conversationActivity, double maxFactor = 2.5)
    {
        var extra = Math.Max(0, maxFactor - 1.0);
        return Math.Max(20, releaseMs) * (1.0 + Math.Clamp(conversationActivity, 0, 1) * extra);
    }

    /// <summary>
    /// Отличается ли текущая громкость от того, что в последний раз записал DuckTape,
    /// настолько, что это точно ручное изменение. <c>NaN</c> означает «мы ещё ничего не писали».
    /// </summary>
    public static bool IsUserVolumeChange(float lastApplied, float current, float tolerance = UserChangeTolerance)
    {
        if (float.IsNaN(lastApplied) || float.IsNaN(current)) return false;
        return Math.Abs(current - lastApplied) >= tolerance;
    }

    private void ClearUserOverridesLocked()
    {
        foreach (var s in _sessions) s.UserOverride = false;
    }

    private void ApplyOriginalVolumesLocked()
    {
        foreach (var s in _sessions)
        {
            try
            {
                // Сессию, которую пользователь подкрутил сам, восстанавливать нельзя:
                // его значение затёрло бы наше «исходное».
                if (!s.UserOverride && _originalVolumes.TryGetValue(s.Key, out var entry))
                    s.Control.SimpleAudioVolume.Volume = Math.Clamp(entry.Volume, 0f, 1f);
            }
            catch (Exception ex) { Log.Warn("audio.restore-volume", ex); }
            // Громкость вернули: следующее приглушение обязано записать значение заново.
            s.LastAppliedVolume = float.NaN;
        }
    }

    private EngineSnapshot MakeSnapshotLocked(EngineStatus status, double sourcePeak, AppSettings settings, bool speaking)
    {
        return new EngineSnapshot
        {
            Status = status,
            SourcePeak = sourcePeak,
            DuckAmount = _duckAmount,
            Speaking = speaking,
            Paused = _paused,
            DeviceName = _deviceName,
            TargetLevelPercent = settings.DuckLevelPercent,
            EchoSuspected = _echoSuspected,
            Sessions = new List<SessionInfo>()
        };
    }

    // Устройство вывода кэшируется: переспрашиваем раз в 10 с или после ошибки.
    private MMDevice GetCaptureDevice()
    {
        var now = DateTime.UtcNow;
        if (_captureDevice != null && (now - _captureDeviceResolvedAt).TotalSeconds < 10)
            return _captureDevice;

        _enumerator ??= new MMDeviceEnumerator();
        _captureDevice = TryGetDeviceById(_settingsStore.Snapshot.MicrophoneDeviceId, DataFlow.Capture)
                         ?? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        _captureDeviceResolvedAt = now;
        return _captureDevice;
    }

    private MMDevice GetDevice()
    {
        var now = DateTime.UtcNow;
        if (_cachedDevice != null && (now - _deviceResolvedAt).TotalSeconds < 10)
            return _cachedDevice;

        _enumerator ??= new MMDeviceEnumerator();
        // Выбранное устройство, если оно сейчас подключено; иначе используется устройство Windows по умолчанию.
        var device = TryGetDeviceById(_settingsStore.Snapshot.OutputDeviceId, DataFlow.Render)
                     ?? _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        if (_cachedDevice != null && !string.Equals(SafeDeviceId(device), SafeDeviceId(_cachedDevice), StringComparison.OrdinalIgnoreCase))
            _knownSessions.Clear(); // сменилось устройство, старые сессии недействительны

        _cachedDevice = device;
        _deviceResolvedAt = now;
        return device;
    }

    private MMDevice? TryGetDeviceById(string? id, DataFlow flow)
    {
        if (string.IsNullOrWhiteSpace(id) || _enumerator == null) return null;
        try
        {
            var device = _enumerator.GetDevice(id);
            if (device.State == DeviceState.Active && device.DataFlow == flow) return device;
            device.Dispose();
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("audio.device-by-id", ex);
            return null;
        }
    }

    /// <summary>Активные устройства для выбора в настройках: (ID, имя). Не трогает состояние движка.</summary>
    public static IReadOnlyList<(string Id, string Name)> ListDevices(bool capture)
    {
        var result = new List<(string, string)>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var d in enumerator.EnumerateAudioEndPoints(capture ? DataFlow.Capture : DataFlow.Render, DeviceState.Active))
            {
                try { result.Add((d.ID, d.FriendlyName)); }
                catch (Exception ex) { Log.Warn("audio.list-devices", ex); }
                finally { d.Dispose(); }
            }
        }
        catch (Exception ex) { Log.Warn("audio.list-devices", ex); }
        return result;
    }

    private static string SafeDeviceId(MMDevice device)
    {
        try { return device.ID ?? ""; } catch { return ""; }
    }

    private static string SafeInstanceId(AudioSessionControl session)
    {
        try
        {
            var instance = session.GetSessionInstanceIdentifier;
            if (!string.IsNullOrWhiteSpace(instance)) return instance;
        }
        catch { }
        try { return session.GetSessionIdentifier ?? ""; } catch { return ""; }
    }

    private static uint GetPid(AudioSessionControl session)
    {
        try { var v = session.GetProcessID; return v < 0 ? 0u : unchecked((uint)v); }
        catch { return 0; }
    }

    private static string ResolveProcessName(AudioSessionControl session, uint pid)
    {
        if (pid != 0)
        {
            try
            {
                using var p = Process.GetProcessById(unchecked((int)pid));
                if (!string.IsNullOrWhiteSpace(p.ProcessName)) return p.ProcessName;
            }
            catch { }
        }
        try { if (!string.IsNullOrWhiteSpace(session.DisplayName)) return session.DisplayName; } catch { }
        return pid == 0 ? "System" : "PID " + pid.ToString(CultureInfo.InvariantCulture);
    }

    private static float SafePeak(AudioSessionControl session)
    {
        try { return session.AudioMeterInformation.MasterPeakValue; } catch { return 0f; }
    }

    private static float SafeVolume(AudioSessionControl session)
    {
        try { return session.SimpleAudioVolume.Volume; } catch { return 0f; }
    }

    public static TargetRule? FindTargetRule(AppSettings settings, string processName)
    {
        return settings.Targets.FirstOrDefault(r => r.Enabled && IsProcessMatch(processName, r.Process));
    }

    /// <summary>Приложение в списке «никогда не приглушать».</summary>
    public static bool IsNeverDuck(AppSettings settings, string processName) =>
        (settings.NeverDuck ?? new List<string>()).Any(p => IsProcessMatch(processName, p));

    public static bool IsVoiceAppSource(AppSettings settings, string processName)
    {
        return settings.TriggerMode == TriggerMode.VoiceApps &&
               settings.EffectiveSources.Any(source => IsProcessMatch(processName, source));
    }

    /// <summary>
    /// Сопоставление имени процесса с правилом из настроек. Расширение <c>.exe</c> и регистр игнорируются.
    /// Правило без <c>*</c> требует точного совпадения (например <c>chrome</c> не совпадёт с <c>chromedriver</c>).
    /// <c>*</c> в правиле заменяет любой кусок (например <c>yandex*</c> ловит <c>YandexMusic</c> и <c>YandexBrowser</c>).
    /// </summary>
    public static bool IsProcessMatch(string processName, string pattern)
    {
        if (string.IsNullOrWhiteSpace(processName) || string.IsNullOrWhiteSpace(pattern)) return false;
        var p = Norm(processName);
        var q = Norm(pattern);
        if (q.Length == 0) return false;
        if (q.IndexOf('*') < 0) return p.Equals(q, StringComparison.OrdinalIgnoreCase);
        return MatchesGlob(p, q);
    }

    private static bool MatchesGlob(string value, string pattern)
    {
        // Канонический алгоритм с двумя указателями: поддерживается любое число `*` без рекурсии.
        int vi = 0, pi = 0, star = -1, match = 0;
        while (vi < value.Length)
        {
            if (pi < pattern.Length && pattern[pi] == '*')
            {
                star = pi++;
                match = vi;
            }
            else if (pi < pattern.Length && char.ToLowerInvariant(pattern[pi]) == char.ToLowerInvariant(value[vi]))
            {
                pi++; vi++;
            }
            else if (star >= 0)
            {
                pi = star + 1;
                vi = ++match;
            }
            else
            {
                return false;
            }
        }
        while (pi < pattern.Length && pattern[pi] == '*') pi++;
        return pi == pattern.Length;
    }

    private static string Norm(string v)
    {
        v = v.Trim();
        if (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) v = v[..^4];
        return v;
    }

    public void Dispose()
    {
        lock (_stateGate)
        {
            if (_disposed) return;
            _disposed = true;
            _smoothRestoreRequested = false;
            _pauseTimer?.Dispose();
            _pauseTimer = null;
            var smoothDone = _smoothRestoreDone;
            _smoothRestoreDone = null;
            smoothDone?.TrySetResult(false);
        }
        _peakTimer?.Dispose();
        _sessionTimer?.Dispose();

        // Выход не должен зависать навсегда, если драйвер звука не отвечает: ждём
        // освобождения аудиоблокировки ограниченное время и тогда просто выходим.
        var entered = false;
        try { entered = Monitor.TryEnter(_gate, 2000); }
        catch { entered = false; }
        if (!entered) return;
        try
        {
            _smoothRestore = false;
            _peakTimer = null;
            _sessionTimer = null;
            ReleaseVolumeLimitsLocked(keepDuckedForRestore: true);
            ApplyOriginalVolumesLocked();
            PreserveMissingOriginalsAsOrphansLocked();
            _originalVolumes.Clear();
            UpdateRestorePointLocked();
            _knownSessions.Clear();
            _sessions.Clear();
            _cachedDevice = null;
            _device?.Dispose();
            _device = null;
            _enumerator?.Dispose();
            _enumerator = null;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    // ─── Кэш сессии ───────────────────────────────────────────────────────────

    private sealed class CachedSession
    {
        public AudioSessionControl Control { get; }
        public uint Pid { get; }
        public string ProcessName { get; }
        public string Key { get; }
        public bool IsSource { get; set; }
        public bool IsTarget { get; set; }
        public TargetRule? Rule { get; set; }
        public float LastAppliedVolume { get; set; } = float.NaN;

        /// <summary>Пользователь сам менял громкость во время приглушения, поэтому не трогаем до отпускания.</summary>
        public bool UserOverride { get; set; }

        /// <summary>Исходная громкость до применения предела; NaN означает, что предел сейчас ничего не опускал.</summary>
        public float LimitOriginal { get; set; } = float.NaN;

        /// <summary>Громкость опущена пределом и должна быть возвращена при его выключении.</summary>
        public bool LimitApplied { get; set; }

        /// <summary>Текущий сглаженный предел громкости (0..1); NaN — ещё не наблюдался.</summary>
        public float LimitCeiling { get; set; } = float.NaN;

        public CachedSession(AudioSessionControl control, uint pid, string processName, string key)
        {
            Control = control;
            Pid = pid;
            ProcessName = processName;
            Key = key;
        }
    }
}

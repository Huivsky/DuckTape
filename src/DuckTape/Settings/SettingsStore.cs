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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using DuckTape.Diagnostics;

namespace DuckTape.Settings;

/// <summary>Одна сохранённая исходная громкость сессии для возврата после сбоя или перезапуска плеера.</summary>
public sealed class RestoreVolumeEntry
{
    public string Key { get; set; } = "";
    public string Process { get; set; } = "";
    public uint Pid { get; set; }
    public float Volume { get; set; }
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SettingsStore
{
    private static readonly object SaveGate = new object();
    private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Переменная окружения для тестов: другая папка данных, чтобы smoke не трогал настоящие duck.log и pending-restore.json.</summary>
    public const string DataDirVariable = "DUCKTAPE_DATA_DIR";

    public static string Folder { get; } = ResolveFolder();

    private static string ResolveFolder()
    {
        var custom = Environment.GetEnvironmentVariable(DataDirVariable);
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DuckTape")
            : Path.GetFullPath(custom);
    }

    public static string SettingsPath { get; } = Path.Combine(Folder, "settings.json");
    public static string RestorePath { get; } = Path.Combine(Folder, "pending-restore.json");

    public AppSettings Current { get; private set; } = new AppSettings();

    // Неизменяемый снимок для фоновых потоков (звуковой движок, авто-профили):
    // интерфейс меняет Current и его списки, а движок читает только копию.
    private AppSettings _snapshot = new AppSettings();

    public AppSettings Snapshot
    {
        get { lock (SaveGate) return _snapshot; }
    }

    public event Action<AppSettings>? Changed;

    /// <summary>Последний Load восстановил повреждённый settings.json значениями по умолчанию.</summary>
    public bool LastLoadRecovered { get; private set; }
    /// <summary>Куда сохранена копия повреждённого settings.json, если восстановление сработало.</summary>
    public string? LastRecoveryBackup { get; private set; }

    // Только для чтения прежней схемы. Новые настройки не сериализуют эти поля.
    private sealed class LegacyLists
    {
        public bool InverseMode { get; set; }
        public List<TargetRule>? GameTargets { get; set; }
    }

    private sealed class RestoreVolumeFile
    {
        public int Version { get; set; } = 2;
        public List<RestoreVolumeEntry> Entries { get; set; } = new List<RestoreVolumeEntry>();
    }

    private bool _backupBeforeSave;
    private bool _saveBlocked;

    private static void MigrateLists(AppSettings settings, string json)
    {
        var legacy = JsonSerializer.Deserialize<LegacyLists>(json, JsonOpts)!;
        var games = legacy.GameTargets ?? new List<TargetRule>();
        games.RemoveAll(t => t == null || string.IsNullOrWhiteSpace(t.Process));
        if (settings.SettingsVersion < 2) AppSettings.UpgradeLegacyTargets(games);
        var inactive = legacy.InverseMode ? settings.Targets : games;
        if (legacy.InverseMode) settings.Targets = games;
        if (inactive.Count == 0) return;

        // Не объединять списки и не активировать сохранённый сценарий автоматически.
        var label = legacy.InverseMode ? "Обычные цели" : "Игровые цели";
        var name = label;
        settings.CustomProfiles ??= new List<ProfilePreset>();
        for (var i = 2; string.Equals(name, settings.Profile, StringComparison.OrdinalIgnoreCase) ||
             settings.CustomProfiles.Any(p => string.Equals(name, p?.Name?.Trim(), StringComparison.OrdinalIgnoreCase)); i++)
            name = label + " (" + i + ")";
        var profile = settings.CaptureProfile(name);
        profile.Targets = inactive.Select(t => t.Clone()).ToList();
        settings.CustomProfiles.Add(profile);
    }

    public void Load()
    {
        _saveBlocked = true;
        _backupBeforeSave = false;
        LastLoadRecovered = false;
        LastRecoveryBackup = null;
        var futureVersion = false;
        try
        {
            Directory.CreateDirectory(Folder);
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (loaded == null)
                    throw new InvalidDataException("Файл настроек пуст или повреждён.");
                if (loaded.SettingsVersion > AppSettings.CurrentVersion)
                {
                    futureVersion = true;
                    throw new InvalidDataException("Неизвестная версия настроек. Файл не изменён.");
                }
                // Явно очищенный список должен оставаться пустым после перезапуска.
                loaded.Targets ??= new List<TargetRule>();
                loaded.Targets.RemoveAll(t => t == null || string.IsNullOrWhiteSpace(t.Process));

                // Миграция settings.json до multi-source: переносим старое поле в список.
                if (loaded.Sources == null || loaded.Sources.Count == 0)
                    loaded.SetSources(new[] { loaded.SourceProcess });
                else
                    loaded.SetSources(loaded.Sources);

                // Миграция правил целей: точное совпадение вместо двустороннего Contains (версия < 2).
                if (loaded.SettingsVersion < 2)
                {
                    AppSettings.UpgradeLegacyTargets(loaded.Targets);
                    Log.Info("settings.migrate", "Правила целей обновлены до версии 2");
                }

                // Горячая клавиша с одним действием → список действий (версия < 3). Поле Action
                // переносится при любой версии: файл мог быть отредактирован руками.
                loaded.Hotkeys ??= new List<HotkeyBinding>();
                var hotkeysMigrated = AppSettings.MigrateHotkeys(loaded.Hotkeys);
                if (hotkeysMigrated > 0)
                    Log.Info("settings.migrate", "Горячие клавиши переведены на список действий: " + hotkeysMigrated);

                // Версия < 4: новых полей нет в файле, действуют значения по умолчанию.
                // FirstPhraseDelayMs = 0 убирает прежнюю зашитую задержку 1,2 с перед первым приглушением.
                if (loaded.SettingsVersion < 4)
                    Log.Info("settings.migrate", "Добавлены настройки версии 4; задержка первой фразы = " + loaded.FirstPhraseDelayMs + " мс");

                if (loaded.SettingsVersion < 5)
                {
                    MigrateLists(loaded, json);
                    _backupBeforeSave = true;
                }

                // Версия < 6: панель профилей стала опцией «Использовать профили». У кого настройки
                // уже переведены на схему 5 (панель была видна всегда), она остаётся включённой.
                if (loaded.SettingsVersion < 6)
                    loaded.ShowProfiles = loaded.SettingsVersion >= 5;

                // Версия < 8: обучение первого запуска, подсказки и «Что нового» появились позже.
                // У кого настройки уже есть, обучение не показываем: оно предназначено для чистой установки.
                if (loaded.SettingsVersion < 8)
                    loaded.OnboardingCompleted = true;

                // Версия < 9: автообновление. Старые файлы получают выключенные проверку и установку по умолчанию.
                if (loaded.SettingsVersion < 9)
                    Log.Info("settings.migrate", "Добавлены настройки обновлений версии 9");

                // Версия < 10: счётчик работы и приглашение оставить отзыв. Старые файлы получают нули и false.
                if (loaded.SettingsVersion < 10)
                    Log.Info("settings.migrate", "Добавлены настройки отзыва версии 10");

                // Версия < 11: приглашение оставить отзыв можно отложить на неделю; пустая строка — не отложено.
                if (loaded.SettingsVersion < 11)
                    Log.Info("settings.migrate", "Добавлена отсрочка приглашения об отзыве версии 11");

                var fixes = loaded.Normalize();
                if (fixes > 0) Log.Info("settings.validate", "Исправлено значений вне диапазона: " + fixes);

                loaded.SettingsVersion = AppSettings.CurrentVersion;

                Current = loaded;
            }
            else
            {
                // Первый запуск: стандартные горячие клавиши (пауза и «тише на 10 с»). В существующие
                // настройки они не добавляются, только кнопкой «Добавить стандартные».
                Current = new AppSettings { SettingsVersion = AppSettings.CurrentVersion, Hotkeys = AppSettings.DefaultHotkeys() };
                Log.Info("settings.defaults", "Первый запуск: стандартные горячие клавиши Ctrl+Alt+P и Ctrl+Alt+D");
            }
            _snapshot = Current.Clone();
            _saveBlocked = false;
        }
        catch (Exception ex) when (futureVersion)
        {
            Log.Warn("settings.load", ex);
            throw;
        }
        catch (Exception ex)
        {
            // Повреждённый или нечитаемый settings.json не должен блокировать запуск:
            // сохраняем исходный файл для разбора и стартуем со значениями по умолчанию.
            Log.Warn("settings.load", ex);
            RecoverCorruptSettings(ex);
        }
    }

    private void RecoverCorruptSettings(Exception cause)
    {
        LastLoadRecovered = true;
        try
        {
            if (File.Exists(SettingsPath))
            {
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var backup = SettingsPath + ".corrupt-" + stamp + ".bak";
                for (var i = 1; File.Exists(backup); i++)
                    backup = SettingsPath + ".corrupt-" + stamp + "-" + i.ToString(CultureInfo.InvariantCulture) + ".bak";
                File.Copy(SettingsPath, backup, overwrite: false);
                LastRecoveryBackup = backup;
                Log.Warn("settings.recover", "Повреждённый settings.json сохранён в " + backup + ": " + cause.Message);
            }
        }
        catch (Exception backupEx)
        {
            Log.Warn("settings.recover-backup", backupEx);
        }

        Current = new AppSettings
        {
            SettingsVersion = AppSettings.CurrentVersion,
            Hotkeys = AppSettings.DefaultHotkeys()
        };
        _snapshot = Current.Clone();
        _backupBeforeSave = false;
        _saveBlocked = false;
        Save();
    }

    public void Save()
    {
        lock (SaveGate)
        {
            if (_saveBlocked) return;
            try
            {
                Directory.CreateDirectory(Folder);
                Current.SettingsVersion = AppSettings.CurrentVersion;
                // Снимок обновляется до записи на диск: даже если диск недоступен,
                // звуковой движок увидит новые правила, а не старую копию.
                _snapshot = Current.Clone();
                var tmp = SettingsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
                if (_backupBeforeSave)
                {
                    var backup = SettingsPath + ".pre-v5.bak";
                    if (File.Exists(backup)) backup = SettingsPath + ".pre-v5-" + Guid.NewGuid().ToString("N") + ".bak";
                    File.Replace(tmp, SettingsPath, backup);
                    _backupBeforeSave = false;
                    Log.Info("settings.migrate", "Версия 5: один список целей; сохранена резервная копия");
                }
                else File.Move(tmp, SettingsPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Warn("settings.save", ex);
            }
        }
    }

    public void NotifyChanged()
    {
        Save();
        Changed?.Invoke(Snapshot);
    }

    /// <summary>Совместимый со старыми тестами и прежней версией формат: ключ process:pid → громкость.</summary>
    public static void WriteRestorePoint(Dictionary<string, float> volumes)
    {
        var entries = new List<RestoreVolumeEntry>();
        if (volumes != null)
        {
            foreach (var pair in volumes)
                if (TryParseLegacyRestoreKey(pair.Key, out var process, out var pid))
                    entries.Add(new RestoreVolumeEntry
                    {
                        Key = pair.Key,
                        Process = process,
                        Pid = pid,
                        Volume = pair.Value,
                        SavedAt = DateTimeOffset.UtcNow
                    });
        }
        WriteRestorePoint(entries);
    }

    public static void WriteRestorePoint(IEnumerable<RestoreVolumeEntry> entries)
    {
        lock (SaveGate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var list = (entries ?? Enumerable.Empty<RestoreVolumeEntry>())
                    .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Key) && float.IsFinite(e.Volume))
                    .Select(e => new RestoreVolumeEntry
                    {
                        Key = e.Key.Trim(),
                        Process = (e.Process ?? "").Trim(),
                        Pid = e.Pid,
                        Volume = Math.Clamp(e.Volume, 0f, 1f),
                        SavedAt = e.SavedAt == default ? DateTimeOffset.UtcNow : e.SavedAt
                    })
                    .ToList();
                if (list.Count == 0)
                {
                    if (File.Exists(RestorePath)) File.Delete(RestorePath);
                    return;
                }
                var file = new RestoreVolumeFile { Version = 2, Entries = list };
                var tmp = RestorePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(file, JsonOpts));
                File.Move(tmp, RestorePath, overwrite: true);
            }
            catch (Exception ex) { Log.Warn("settings.restore-write", ex); }
        }
    }

    public static List<RestoreVolumeEntry> ReadRestoreEntries()
    {
        try
        {
            if (!File.Exists(RestorePath)) return new List<RestoreVolumeEntry>();
            var json = File.ReadAllText(RestorePath);
            if (string.IsNullOrWhiteSpace(json)) return new List<RestoreVolumeEntry>();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new List<RestoreVolumeEntry>();

            if (doc.RootElement.TryGetProperty("Entries", out var entriesElement) &&
                entriesElement.ValueKind == JsonValueKind.Array)
            {
                var options = new JsonSerializerOptions(JsonOpts) { PropertyNameCaseInsensitive = true };
                var file = JsonSerializer.Deserialize<RestoreVolumeFile>(json, options);
                return NormalizeRestoreEntries(file?.Entries);
            }

            // Формат до 0.7.4: { "process:pid": volume }. Pid может измениться после перезапуска плеера,
            // поэтому сохраняем и имя процесса, и исходный ключ.
            var legacy = JsonSerializer.Deserialize<Dictionary<string, float>>(json, JsonOpts)
                         ?? new Dictionary<string, float>();
            var converted = new List<RestoreVolumeEntry>(legacy.Count);
            foreach (var pair in legacy)
            {
                if (!TryParseLegacyRestoreKey(pair.Key, out var process, out var pid)) continue;
                converted.Add(new RestoreVolumeEntry
                {
                    Key = pair.Key,
                    Process = process,
                    Pid = pid,
                    Volume = pair.Value,
                    SavedAt = DateTimeOffset.UtcNow
                });
            }
            return NormalizeRestoreEntries(converted);
        }
        catch (Exception ex)
        {
            Log.Warn("settings.restore-read", ex);
            return new List<RestoreVolumeEntry>();
        }
    }

    private static List<RestoreVolumeEntry> NormalizeRestoreEntries(IEnumerable<RestoreVolumeEntry>? source)
    {
        var result = new List<RestoreVolumeEntry>();
        foreach (var e in source ?? Enumerable.Empty<RestoreVolumeEntry>())
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Key) || !float.IsFinite(e.Volume)) continue;
            e.Volume = Math.Clamp(e.Volume, 0f, 1f);
            if (string.IsNullOrWhiteSpace(e.Process) && TryParseLegacyRestoreKey(e.Key, out var p, out var pid))
            {
                e.Process = p;
                e.Pid = pid;
            }
            if (e.SavedAt == default) e.SavedAt = DateTimeOffset.UtcNow;
            result.Add(e);
        }
        return result;
    }

    private static bool TryParseLegacyRestoreKey(string? key, out string process, out uint pid)
    {
        process = "";
        pid = 0;
        var text = (key ?? "").Trim();
        var split = text.LastIndexOf(':');
        if (split <= 0) return false;
        process = text.Substring(0, split).Trim();
        if (process.Length == 0) return false;
        uint.TryParse(text.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out pid);
        return true;
    }

    public static Dictionary<string, float> ReadRestorePoint()
    {
        var result = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ReadRestoreEntries())
            result[entry.Key] = entry.Volume;
        return result;
    }

    public static void ClearRestorePoint()
    {
        try { if (File.Exists(RestorePath)) File.Delete(RestorePath); }
        catch (Exception ex) { Log.Warn("settings.restore-clear", ex); }
    }
}

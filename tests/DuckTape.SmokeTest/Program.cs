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
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Tray;
using DuckTape.Ui;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DuckTape.SmokeTest;

// Беззвучная проверка движка на реальных аудиосессиях Windows.
// Источник: этот процесс (тишина через WASAPI, порог 0).
// Цель: дочерний powershell.exe, который крутит беззвучный WAV.
// Ничего слышимого не воспроизводится; громкость цели возвращается в конце.
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--no-audio"))
        {
            Console.Error.WriteLine("Usage: DuckTape.SmokeTest [--no-audio]");
            return 3;
        }
        var noAudio = args.Length == 1;
        // Собственная папка данных до первого обращения к SettingsStore: настоящие duck.log и
        // pending-restore.json в %APPDATA%\DuckTape тест не трогает.
        var dataDir = Path.Combine(Path.GetTempPath(), "ducktape-smoke-" + Environment.ProcessId);
        Environment.SetEnvironmentVariable(SettingsStore.DataDirVariable, dataDir);
        var realLog = new FileInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DuckTape", "duck.log"));
        var realLogBefore = realLog.Exists ? (realLog.Length, realLog.LastWriteTimeUtc) : (0L, DateTime.MinValue);

        try
        {
            var failures = 0;
            if (noAudio) Console.WriteLine("PARTIAL: 11-66 only; Core Audio 1-10 not run");
            else
            {
                failures = RunAudioTests();
                if (failures < 0) return 2;
            }
            failures += RunOfflineTests();
            realLog.Refresh();
            var realLogAfter = realLog.Exists ? (realLog.Length, realLog.LastWriteTimeUtc) : (0L, DateTime.MinValue);
            failures += Check("53. Smoke пишет лог во временную папку, настоящий duck.log не тронут",
                Log.FilePath.StartsWith(dataDir, StringComparison.OrdinalIgnoreCase) && realLogAfter == realLogBefore,
                Log.FilePath);
            Console.WriteLine((noAudio ? "OFFLINE: " : "RESULT: ") + (failures == 0 ? "OK" : "FAILED (" + failures + ")"));
            return failures == 0 ? 0 : 1;
        }
        finally { try { Directory.Delete(dataDir, true); } catch { } }
    }

    private static int RunAudioTests()
    {
        var failures = 0;
        var wav = Path.Combine(Path.GetTempPath(), "ducktape-silence.wav");
        WriteSilentWav(wav, seconds: 2);

        Process? child = null;
        WasapiOut? output = null;
        AudioDuckingEngine? engine = null;
        float? childOriginal = null;
        AudioSessionControl? childSession = null;

        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -WindowStyle Hidden -Command \"$p = New-Object System.Media.SoundPlayer '" + wav + "'; $p.PlayLooping(); Start-Sleep -Seconds 40\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            child = Process.Start(psi) ?? throw new InvalidOperationException("child not started");

            output = new WasapiOut(AudioClientShareMode.Shared, 100);
            output.Init(new SilenceProvider(new WaveFormat(48000, 16, 2)));
            output.Play();

            for (var i = 0; i < 40 && childSession == null; i++)
            {
                Thread.Sleep(250);
                childSession = FindSession(child.Id);
            }
            if (childSession == null)
            {
                Console.WriteLine("SKIP: аудиосессия дочернего процесса не появилась");
                return -1;
            }

            childOriginal = childSession.SimpleAudioVolume.Volume;
            childSession.SimpleAudioVolume.Volume = 0.80f;
            Console.WriteLine("Цель: powershell pid " + child.Id + ", исходная громкость " + Pct(childOriginal.Value) + ", на время теста 80%");

            var store = new SettingsStore();
            var self = Process.GetCurrentProcess().ProcessName;
            store.Current.SourceProcess = self;
            store.Current.ThresholdPercent = 0;
            store.Current.MinSignalMs = 0;
            store.Current.VoiceDutyPercent = 0; // этот тест проверяет duck/restore, VoiceGate проверяется синтетически ниже
            store.Current.DuckLevelPercent = 20;
            store.Current.AttackMs = 120;
            store.Current.ReleaseMs = 300;
            store.Current.HoldMs = 300;
            store.Current.Targets.Clear();
            store.Current.Targets.Add(new TargetRule { Process = "powershell", Enabled = true });
            store.NotifyChanged(); // обновляет неизменяемый снимок настроек для звукового движка

            EngineSnapshot? last = null;
            engine = new AudioDuckingEngine(store);
            engine.SnapshotChanged += s => last = s;
            engine.Start();

            Thread.Sleep(3500);
            var ducked = childSession.SimpleAudioVolume.Volume;
            failures += Check("1. Приглушение до 20%", Math.Abs(ducked - 0.20f) < 0.02f, Pct(ducked) + ", статус " + last?.Status);
            failures += Check("2. Файл восстановления создан", File.Exists(SettingsStore.RestorePath), SettingsStore.RestorePath);

            engine.SetPaused(true);
            Thread.Sleep(1200);
            var restored = childSession.SimpleAudioVolume.Volume;
            failures += Check("3. Возврат после паузы к 80%", Math.Abs(restored - 0.80f) < 0.02f, Pct(restored));
            failures += Check("4. Файл восстановления удалён", !File.Exists(SettingsStore.RestorePath), "");

            engine.SetPaused(false);
            Thread.Sleep(1200);
            var duckedAgain = childSession.SimpleAudioVolume.Volume;
            failures += Check("5. Повторное приглушение", Math.Abs(duckedAgain - 0.20f) < 0.02f, Pct(duckedAgain));
            failures += Check("6. Файл восстановления создан повторно", File.Exists(SettingsStore.RestorePath), "");

            engine.Dispose();
            engine = null;
            Thread.Sleep(300);
            var afterDispose = childSession.SimpleAudioVolume.Volume;
            failures += Check("7. Возврат при выходе к 80%", Math.Abs(afterDispose - 0.80f) < 0.02f, Pct(afterDispose));

            // Имитация сбоя: громкость осталась приглушённой, на диске лежит точка восстановления
            childSession.SimpleAudioVolume.Volume = 0.20f;
            var key = "powershell:" + child.Id;
            SettingsStore.WriteRestorePoint(new System.Collections.Generic.Dictionary<string, float> { [key] = 0.80f });
            var store2 = new SettingsStore();
            store2.Current.Enabled = false;
            store2.Current.Targets.Clear();
            store2.Current.Targets.Add(new TargetRule { Process = "powershell", Enabled = true });
            store2.NotifyChanged();
            engine = new AudioDuckingEngine(store2);
            engine.Start();
            Thread.Sleep(1500);
            var afterCrash = childSession.SimpleAudioVolume.Volume;
            failures += Check("8. Восстановление после сбоя к 80%", Math.Abs(afterCrash - 0.80f) < 0.02f, Pct(afterCrash));

            engine.Dispose();
            engine = null;
            Thread.Sleep(300);

            // Ручное изменение громкости посреди приглушения: DuckTape обязан отступиться.
            childSession.SimpleAudioVolume.Volume = 0.80f;
            var store3 = new SettingsStore();
            store3.Current.SourceProcess = self;
            store3.Current.ThresholdPercent = 0;
            store3.Current.MinSignalMs = 0;
            store3.Current.VoiceDutyPercent = 0;
            store3.Current.DuckLevelPercent = 20;
            store3.Current.AttackMs = 120;
            store3.Current.ReleaseMs = 300;
            store3.Current.HoldMs = 300;
            store3.Current.Targets.Clear();
            store3.Current.Targets.Add(new TargetRule { Process = "powershell", Enabled = true });
            store3.NotifyChanged();

            engine = new AudioDuckingEngine(store3);
            engine.Start();
            Thread.Sleep(2500);
            var beforeUser = childSession.SimpleAudioVolume.Volume;

            childSession.SimpleAudioVolume.Volume = 0.55f; // пользователь подкрутил микшер
            Thread.Sleep(1500);
            var keptByUser = childSession.SimpleAudioVolume.Volume;
            failures += Check("9. Ручная громкость не перезаписывается во время приглушения",
                Math.Abs(keptByUser - 0.55f) < 0.03f, "было " + Pct(beforeUser) + ", стало " + Pct(keptByUser));

            engine.Dispose();
            engine = null;
            Thread.Sleep(400);
            var afterUserExit = childSession.SimpleAudioVolume.Volume;
            failures += Check("10. При выходе ручное значение не затирается старым",
                Math.Abs(afterUserExit - 0.55f) < 0.03f, Pct(afterUserExit));
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex);
            failures++;
        }
        finally
        {
            try { engine?.Dispose(); } catch { }
            try
            {
                if (childSession != null && childOriginal.HasValue)
                {
                    childSession.SimpleAudioVolume.Volume = childOriginal.Value;
                    Console.WriteLine("Громкость powershell возвращена к " + Pct(childSession.SimpleAudioVolume.Volume));
                }
            }
            catch (Exception ex) { Console.WriteLine("WARN: не удалось вернуть громкость цели: " + ex.Message); }
            try { output?.Stop(); output?.Dispose(); } catch { }
            try { if (child != null && !child.HasExited) child.Kill(); } catch { }
            SettingsStore.ClearRestorePoint();
            try { File.Delete(wav); } catch { }
        }

        return failures;
    }

    private static int RunOfflineTests()
    {
        var failures = RunVoiceGateTests();
        failures += RunTalkHoldTests();
        failures += RunEchoGuardTests();
        failures += RunSliderMathTests();
        failures += RunProcessMatchTests();
        failures += RunUserVolumeTests();
        failures += RunSettingsMigrationTests();
        failures += RunReleaseCurveTests();
        failures += RunModeTests();
        failures += RunSingleListMigrationTests();
        failures += RunHotkeyAndLocTests();
        failures += RunIconTests();
        failures += RunHotkeyModelTests();
        failures += RunSettingsV4Tests();
        failures += RunVolumeLimitTests();
        failures += RunBuiltInProfileTests();
        failures += RunOnboardingTests();
        failures += RunWhatsNewTests();
        failures += RunHintTests();
        failures += RunDuckPhraseTests();
        failures += RunInstallerLaunchArgsTests();
        failures += RunUpdateTests();
        failures += RunRestoreStateTests();
        failures += RunInstallManifestTests();
        failures += RunLocalizationCoverageTests();
        failures += RunTrayMenuTests();
        return failures;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpResponseMessage>> _routes;

        public StubHandler(Dictionary<string, Func<HttpResponseMessage>> routes) => _routes = routes;

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (request.RequestUri != null && _routes.TryGetValue(request.RequestUri.AbsoluteUri, out var factory))
                return Task.FromResult(factory());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StallingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream())
            });
        }
    }

    // Синтетические сценарии VoiceGate: имитируем тики по 50 мс без звука и COM.
    // Используется реальный замер 08.12: Discord в пустом войсе даёт всплески 139–1142 мс
    // с долей активности ~28% за 14 с; речь почти непрерывный сигнал.
    private static int RunVoiceGateTests()
    {
        var failures = 0;
        const int tick = 50;
        const int minSignal = 60;
        const int duty = 40;

        // Сценарий A: одиночный щелчок 100 мс → не голос.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fired = Simulate(gate, ref t, tick, minSignal, duty, "0000000000110000000000");
            failures += Check("11. VoiceGate: щелчок 100 мс не считается голосом", fired == 0, "срабатываний " + fired);
        }

        // Сценарий B: всплеск 300 мс после 1,5 с тишины (уведомление Discord) → не голос
        // (непрерывность 300 ≥ 60 мс пройдена, но доля за 0,7 с = 300/700 ≈ 43% только к концу;
        //  первые тики всплеска отсекаются, а к 43% порог 40 едва достигнут, поэтому допускаем 0–1 срабатывание,
        //  но не устойчивое приглушение).
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fired = Simulate(gate, ref t, tick, minSignal, duty, "000000000000000000000000000000111111000000000000");
            failures += Check("12. VoiceGate: одиночный всплеск 300 мс даёт не более 1 тика", fired <= 1, "срабатываний " + fired);
        }

        // Сценарий C: редкие всплески 150 мс раз в секунду (пустой войс) → ноль срабатываний.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var pattern = "";
            for (var i = 0; i < 10; i++) pattern += "11100000000000000000"; // 150 мс сигнал + 850 мс тишина
            var fired = Simulate(gate, ref t, tick, minSignal, duty, pattern);
            failures += Check("13. VoiceGate: редкие всплески 150 мс/с не глушат музыку", fired == 0, "срабатываний " + fired);
        }

        // Сценарий D: речь длится 2 с почти непрерывного сигнала с паузами по 100 мс → срабатывает устойчиво.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var pattern = "";
            for (var i = 0; i < 5; i++) pattern += "1111110011111111001111"; // паузы 100 мс внутри речи
            var fired = Simulate(gate, ref t, tick, minSignal, duty, pattern);
            var total = pattern.Length;
            failures += Check("14. VoiceGate: речь с паузами проходит (>60% тиков)", fired > total * 0.6, "срабатываний " + fired + " из " + total);
        }

        // Сценарий E: VoiceDutyPercent = 0 → поведение как раньше, одиночный всплеск 300 мс проходит.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fired = Simulate(gate, ref t, tick, minSignal, 0, "0000000000111111000000");
            failures += Check("15. VoiceGate: при duty=0 фильтр выключен", fired >= 4, "срабатываний " + fired);
        }

        // Холодный старт: одиночный системный звук Discord до 1,1 с после тишины не проходит.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fired = Simulate(gate, ref t, tick, minSignal, duty, new string('0', 40) + new string('1', 22) + new string('0', 10));
            failures += Check("16. VoiceGate: одиночный звук Discord 1,1 с после тишины отсекается", fired == 0, "срабатываний " + fired);
        }

        // Настоящая фраза после тишины длиннее 1,2 с всё равно открывает ворота.
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fired = Simulate(gate, ref t, tick, minSignal, duty, new string('0', 20) + new string('1', 40));
            failures += Check("17. VoiceGate: фраза 2 с после тишины проходит", fired >= 15, "срабатываний " + fired);
        }

        return failures;
    }

    private static int RunTalkHoldTests()
    {
        var failures = 0;
        const int tick = 50;
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // После 3 с разговора пауза 1,5 с не должна поднимать музыку.
        {
            var hold = new TalkHold();
            var t = start;
            for (var i = 0; i < 60; i++, t = t.AddMilliseconds(tick)) hold.Update(true, t, 900);
            var released = false;
            for (var i = 0; i < 30; i++, t = t.AddMilliseconds(tick))
                if (!hold.Update(false, t, 900)) released = true;
            failures += Check("18. TalkHold: пауза 1,5 с внутри разговора не возвращает музыку", !released,
                "активность " + Math.Round(hold.Activity * 100) + "%, hold " + Math.Round(hold.EffectiveHoldMs) + " мс");
        }

        // После окончания разговора музыка обязана вернуться, а не залипнуть приглушённой.
        {
            var hold = new TalkHold();
            var t = start;
            for (var i = 0; i < 60; i++, t = t.AddMilliseconds(tick)) hold.Update(true, t, 900);
            var releasedAt = -1;
            for (var i = 1; i <= 100; i++, t = t.AddMilliseconds(tick))
            {
                if (!hold.Update(false, t, 900)) { releasedAt = i * tick; break; }
            }
            failures += Check("19. TalkHold: после настоящей тишины музыка возвращается", releasedAt is >= 1500 and <= 3500,
                "через " + releasedAt + " мс");
        }

        // Одиночный короткий сигнал не должен давать длинный разговорный хвост.
        {
            var hold = new TalkHold();
            var t = start;
            hold.Update(true, t, 900);
            t = t.AddMilliseconds(tick);
            hold.Update(true, t, 900);
            var releasedAt = -1;
            for (var i = 1; i <= 50; i++, t = t.AddMilliseconds(tick))
            {
                if (!hold.Update(false, t, 900)) { releasedAt = i * tick; break; }
            }
            failures += Check("20. TalkHold: короткий сигнал не создаёт длинный хвост", releasedAt is >= 850 and <= 1200,
                "через " + releasedAt + " мс");
        }

        return failures;
    }

    private static int RunEchoGuardTests()
    {
        var failures = 0;
        const int tick = 50;
        const int leak = 40;
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 69. Музыка играет без приглушения: эхо 0,20 при пике цели 0,60 не голос,
        // а речь 0,40 заметно выше фона и проходит.
        {
            var guard = new EchoGuard();
            var t = start;
            var reading = default(EchoReading);
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                reading = guard.Update(0.20, 0.60, 0, t, leak);
            var threshold = Math.Max(4 / 100.0, reading.GatePeak);
            failures += Check("69. EchoGuard: фон от музыки отсекает эхо и пропускает речь",
                reading.GatePeak > 0.25 && reading.GatePeak < 0.31 && 0.20 < threshold && 0.40 >= threshold,
                "порог " + Pct((float)threshold) + " при пике цели 60%");
        }

        // 70. Микрофонный режим и нулевая поправка не меняют обычный порог: целей/фона нет.
        {
            var guard = new EchoGuard();
            var noTarget = guard.Update(0.03, 0, 0, start, leak);
            var noLeak = guard.Update(0.03, 0.60, 0, start.AddMilliseconds(tick), 0);
            failures += Check("70. EchoGuard: без целей и при поправке 0 порог прежний",
                noTarget.GatePeak == 0 && noLeak.GatePeak == 0 &&
                Math.Max(4 / 100.0, noTarget.GatePeak) == 4 / 100.0,
                "фон " + Math.Round(noTarget.GatePeak * 100, 1) + "% / " + Math.Round(noLeak.GatePeak * 100, 1) + "%");
        }

        // 71. После duck цель просела 60% → 12%, источник 20% → 4%: это эхо, а не речь.
        // Приглушение не должно держаться петлёй дольше секунды.
        {
            var guard = new EchoGuard();
            var t = start;
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                guard.Update(0.20, 0.60, 0, t, leak);
            var detectedAt = -1;
            for (var i = 1; i <= 30; i++)
            {
                t = t.AddMilliseconds(tick);
                if (!guard.Update(0.04, 0.12, 1.0, t, leak).EchoDetected) continue;
                detectedAt = i * tick;
                break;
            }
            failures += Check("71. EchoGuard: просадка источника вместе с целью распознаётся как эхо",
                detectedAt is >= 900 and <= 1300, "эхо через " + detectedAt + " мс");
        }

        // 72. Настоящая речь не проседает вместе с музыкой: duck продолжает держаться.
        {
            var guard = new EchoGuard();
            var t = start;
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                guard.Update(0.40, 0.60, 0, t, leak);
            var falseEcho = false;
            for (var i = 1; i <= 30; i++)
            {
                t = t.AddMilliseconds(tick);
                if (guard.Update(0.40, 0.12, 1.0, t, leak).EchoDetected) falseEcho = true;
            }
            failures += Check("72. EchoGuard: речь на фоне приглушённой музыки не считается эхом",
                !falseEcho, "источник остался 40%");
        }

        // 73. Фильтр эха включается/выключается, ограничивается диапазоном и входит в свои профили.
        {
            var s = new AppSettings { EchoLeakPercent = 500, EchoGuardEnabled = false };
            s.Normalize();
            var clone = s.Clone();
            clone.EchoLeakPercent = 10;
            clone.EchoGuardEnabled = true;
            var preset = new AppSettings { EchoLeakPercent = 25, EchoGuardEnabled = false }.CaptureProfile("Эхо");
            var applied = new AppSettings();
            applied.ApplyPreset(preset);
            var defaults = new AppSettings();
            failures += Check("73. Settings: фильтр эха настраивается, ограничен, копируется и входит в профиль",
                defaults.EchoGuardEnabled && s.EchoLeakPercent == 100 && !s.EchoGuardEnabled &&
                clone.EchoLeakPercent == 10 && clone.EchoGuardEnabled &&
                applied.EchoLeakPercent == 25 && !applied.EchoGuardEnabled,
                "по умолчанию " + (defaults.EchoGuardEnabled ? "вкл" : "выкл") +
                ", норма " + s.EchoLeakPercent + "%/" + (s.EchoGuardEnabled ? "вкл" : "выкл") +
                ", копия " + clone.EchoLeakPercent + "%/" + (clone.EchoGuardEnabled ? "вкл" : "выкл") +
                ", профиль " + applied.EchoLeakPercent + "%/" + (applied.EchoGuardEnabled ? "вкл" : "выкл"));
        }

        // 74. Эхо до регулировки громкости: источник не проседает вместе с целью, но ещё
        // до duck был в полосе эха музыки и остаётся в ней. Это петля, а не речь.
        {
            var guard = new EchoGuard();
            var t = start;
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                guard.Update(0.20, 0.60, 0, t, leak);
            var detectedAt = -1;
            for (var i = 1; i <= 40; i++)
            {
                t = t.AddMilliseconds(tick);
                if (!guard.Update(0.20, 0.12, 1.0, t, leak).EchoDetected) continue;
                detectedAt = i * tick;
                break;
            }
            failures += Check("74. EchoGuard: эхо, не просевшее вместе с музыкой, тоже распознаётся",
                detectedAt is >= 900 and <= 1500, "эхо через " + detectedAt + " мс");
        }

        // 75. Источник повторяет музыку 1:1, это эхо, а не голос.
        {
            var guard = new EchoGuard();
            var t = start;
            var reading = default(EchoReading);
            for (var i = 0; i < 10; i++, t = t.AddMilliseconds(tick))
                reading = guard.Update(0.60, 0.60, 0, t, 100);
            failures += Check("75. EchoGuard: источник 1:1 с музыкой даёт зеркало, а не голос",
                reading.MirrorsTarget && reading.MirrorGatePeak > 0.65,
                "зеркало " + (reading.MirrorsTarget ? "да" : "нет") +
                ", порог " + Pct((float)reading.MirrorGatePeak));
        }

        // 76. Ровный голос поверх ровной музыки не является зеркалом: отношение стабильно,
        // но музыка не меняется, значит это может быть настоящая речь.
        {
            var guard = new EchoGuard();
            var t = start;
            var reading = default(EchoReading);
            for (var i = 0; i < 30; i++, t = t.AddMilliseconds(tick))
                reading = guard.Update(0.85, 0.60, 0, t, 100);
            failures += Check("76. EchoGuard: ровный голос поверх ровной музыки не считается эхом",
                !reading.MirrorsTarget, "источник 85% при музыке 60%");
        }

        // 77. Копия громче музыки, но музыка меняется, так что это тоже зеркало.
        {
            var guard = new EchoGuard();
            var t = start;
            var reading = default(EchoReading);
            for (var i = 0; i < 24; i++, t = t.AddMilliseconds(tick))
            {
                var music = 0.40 + i * 0.012;
                reading = guard.Update(music * 1.3, music, 0, t, 100);
            }
            failures += Check("77. EchoGuard: копия громче музыки распознаётся по стабильному отношению",
                reading.MirrorsTarget && reading.MirrorGatePeak > 0.9,
                "зеркало " + (reading.MirrorsTarget ? "да" : "нет") +
                ", порог " + Pct((float)reading.MirrorGatePeak));
        }

        // 77a. Звукограмма источника: эхо музыки скрыто, настоящая речь выше фона видна.
        {
            var guard = new EchoGuard();
            var t = start;
            var echoReading = default(EchoReading);
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                echoReading = guard.Update(0.20, 0.60, 0, t, leak);
            var speechReading = default(EchoReading);
            for (var i = 0; i < 4; i++, t = t.AddMilliseconds(tick))
                speechReading = guard.Update(0.40, 0.60, 0, t, leak);
            failures += Check("77a. Звукограмма источника: эхо скрыто, речь видна",
                echoReading.SourceIsEcho && !speechReading.SourceIsEcho,
                "эхо " + (echoReading.SourceIsEcho ? "скрыто" : "видно") +
                ", речь " + (speechReading.SourceIsEcho ? "скрыта" : "видна"));
        }

        // 77b. После duck эхо, не просевшее вместе с музыкой, и зеркальная копия тоже скрыты.
        {
            var guard = new EchoGuard();
            var t = start;
            var reading = default(EchoReading);
            for (var i = 0; i < 20; i++, t = t.AddMilliseconds(tick))
                guard.Update(0.20, 0.60, 0, t, leak);
            for (var i = 0; i < 10; i++, t = t.AddMilliseconds(tick))
                reading = guard.Update(0.20, 0.12, 1.0, t, leak);
            var preDuckHidden = reading.SourceIsEcho;

            var mirrorGuard = new EchoGuard();
            t = start;
            var mirrorReading = default(EchoReading);
            for (var i = 0; i < 10; i++, t = t.AddMilliseconds(tick))
                mirrorReading = mirrorGuard.Update(0.60, 0.60, 0, t, 100);
            failures += Check("77b. Звукограмма источника: эхо под duck и зеркало скрыты",
                preDuckHidden && mirrorReading.SourceIsEcho,
                "эхо под duck " + (preDuckHidden ? "скрыто" : "видно") +
                ", зеркало " + (mirrorReading.SourceIsEcho ? "скрыто" : "видно"));
        }

        return failures;
    }

    /// <summary>Ползунки: любое целое доступно, круглые значения притягиваются магнитом.</summary>
    private static int RunSliderMathTests()
    {
        return Check("78. Ползунки: любое целое, круглые притягиваются",
            SliderMath.SnapLevel(37, fine: false) == 37 &&
            SliderMath.SnapLevel(37, fine: true) == 37 &&
            SliderMath.SnapLevel(24.6, fine: false) == 25 &&
            SliderMath.SnapLevel(34.6, fine: false) == 35 &&
            SliderMath.SnapLevel(22.4, fine: false) == 22 &&
            SliderMath.SnapLevel(24.6, fine: true) == 25 &&
            SliderMath.SnapValue(1010, 100, fine: false, 0, 3000) == 1000 &&
            SliderMath.SnapValue(1040, 100, fine: false, 0, 3000) == 1040,
            "37 → 37 / 24,6 → 25 / 34,6 → 35 / 22,4 → 22 / 1010 шаг 100 → 1000 / 1040 → 1040");
    }

    private static int RunProcessMatchTests()
    {
        var failures = 0;
        failures += Check("21. ProcessMatch: точное имя без учёта .exe/регистра",
            AudioDuckingEngine.IsProcessMatch("Spotify.exe", "spotify"), "Spotify.exe ↔ spotify");
        failures += Check("22. ProcessMatch: точное правило не ловит похожий процесс",
            !AudioDuckingEngine.IsProcessMatch("vlc-helper", "vlc") &&
            !AudioDuckingEngine.IsProcessMatch("browser_broker", "browser") &&
            !AudioDuckingEngine.IsProcessMatch("chromedriver", "chrome"), "ложных совпадений нет");
        failures += Check("23. ProcessMatch: явный wildcard работает в любой позиции",
            AudioDuckingEngine.IsProcessMatch("YandexMusic", "*music") &&
            AudioDuckingEngine.IsProcessMatch("opera_gx", "opera*") &&
            AudioDuckingEngine.IsProcessMatch("some-browser-helper", "*browser*"), "3 шаблона");
        failures += Check("24. ProcessMatch: пустое правило и wildcard без совпадения безопасны",
            !AudioDuckingEngine.IsProcessMatch("chrome", "") &&
            !AudioDuckingEngine.IsProcessMatch("chrome", "edge*") &&
            !AudioDuckingEngine.IsProcessMatch("", "*"), "ложных совпадений нет");
        return failures;
    }

    private static int RunUserVolumeTests()
    {
        var failures = 0;
        failures += Check("25. UserVolume: собственная запись и дрожание не считаются ручными",
            !AudioDuckingEngine.IsUserVolumeChange(0.20f, 0.20f) &&
            !AudioDuckingEngine.IsUserVolumeChange(0.20f, 0.219f) &&
            !AudioDuckingEngine.IsUserVolumeChange(0.20f, 0.181f), "допуск 3 п.п.");
        failures += Check("26. UserVolume: сдвиг пользователя распознаётся в обе стороны",
            AudioDuckingEngine.IsUserVolumeChange(0.20f, 0.55f) &&
            AudioDuckingEngine.IsUserVolumeChange(0.80f, 0.40f), "±35 и −40 п.п.");
        failures += Check("27. UserVolume: без собственной записи (NaN) ручного изменения нет",
            !AudioDuckingEngine.IsUserVolumeChange(float.NaN, 0.55f) &&
            !AudioDuckingEngine.IsUserVolumeChange(0.20f, float.NaN), "NaN безопасен");
        return failures;
    }

    private static int RunSettingsMigrationTests()
    {
        var failures = 0;
        var targets = new List<TargetRule>
        {
            new() { Process = "opera" },
            new() { Process = "browser.exe" },
            new() { Process = "Spotify" },
            new() { Process = "custom*" }
        };
        var changed = AppSettings.UpgradeLegacyTargets(targets);
        failures += Check("28. Settings: старые широкие правила мигрируют в wildcard",
            changed == 2 && targets[0].Process == "opera*" && targets[1].Process == "*browser*", "изменено " + changed);
        failures += Check("29. Settings: точные и пользовательские шаблоны не меняются",
            targets[2].Process == "Spotify" && targets[3].Process == "custom*", "Spotify/custom* целы");
        return failures;
    }

    private static int RunReleaseCurveTests()
    {
        var failures = 0;
        failures += Check("30. Release: короткий звук использует обычный возврат",
            Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 0) - 450) < 0.01, "450 мс");
        failures += Check("31. Release: после долгого разговора возврат мягче, но ограничен",
            Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 1) - 1125) < 0.01 &&
            Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 2) - 1125) < 0.01, "1125 мс");
        return failures;
    }

    private static int RunModeTests()
    {
        var failures = 0;
        var s = new AppSettings();
        s.SetSources(new[] { "Discord" });
        s.Targets = new List<TargetRule> { new() { Process = "Spotify" } };
        s.Targets.Add(new TargetRule { Process = "cs2", LevelPercent = 60 });

        s.TriggerMode = TriggerMode.VoiceApps;
        s.MicrophoneWithSources = false;
        failures += Check("32. Mode: в обычном режиме Discord является источником",
            AudioDuckingEngine.IsVoiceAppSource(s, "Discord"), "Discord.exe");
        s.MicrophoneWithSources = true;
        failures += Check("33. Mode: микрофон вместе с источниками не отменяет Discord как источник",
            AudioDuckingEngine.IsVoiceAppSource(s, "Discord"), "Discord.exe + микрофон");
        s.TriggerMode = TriggerMode.Microphone;
        failures += Check("33a. Mode: режим «только микрофон» игнорирует приложения",
            !AudioDuckingEngine.IsVoiceAppSource(s, "Discord"), "Discord не считается голосом");
        var legacyMic = new AppSettings { TriggerMode = TriggerMode.Microphone };
        legacyMic.Normalize();
        failures += Check("33b. Mode: старые настройки «только микрофон» получают включённый микрофон",
            legacyMic.MicrophoneWithSources, "MicrophoneWithSources=true");

        failures += Check("34. Единый список музыки и игр",
            AudioDuckingEngine.FindTargetRule(s, "Spotify") != null &&
            AudioDuckingEngine.FindTargetRule(s, "cs2")?.LevelPercent == 60, "Spotify и cs2");
        var clone = s.Clone();
        clone.Targets[1].Enabled = false;
        failures += Check("35. Clone копирует цели независимо",
            clone.TriggerMode == TriggerMode.Microphone && s.Targets[1].Enabled &&
            AudioDuckingEngine.FindTargetRule(clone, "cs2") == null, "исходное правило не изменено");
        return failures;
    }

    private static int RunSingleListMigrationTests()
    {
        var failures = 0;
        var path = SettingsStore.SettingsPath;
        var folder = Environment.GetEnvironmentVariable(SettingsStore.DataDirVariable);
        if (string.IsNullOrEmpty(folder) || !string.Equals(Path.GetFullPath(folder), SettingsStore.Folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Smoke: ожидается отдельная папка настроек");
        Directory.CreateDirectory(SettingsStore.Folder);
        SettingsStore Load(string? json = null)
        {
            if (json != null) File.WriteAllText(path, json);
            var store = new SettingsStore();
            store.Load();
            return store;
        }

        const string original = """
            {"SettingsVersion":4,"Profile":"Работа","HoldMs":1234,"Sources":["Discord"],
             "InverseMode":false,"Targets":[{"Process":"Spotify","LevelPercent":15}],
             "GameTargets":[{"Process":"cs2","LevelPercent":60},{"Process":"game*","Enabled":false}],
             "CustomProfiles":[{"Name":"Игровые цели","HoldMs":456}],
             "Hotkeys":[{"Gesture":"Ctrl+Alt+I","Action":5},{"Gesture":"Ctrl+Alt+N","Actions":[5]},
                        {"Gesture":"Ctrl+Alt+K","Actions":[4,5,0]}]}
            """;
        var store = Load(original);
        var s = store.Current;
        var saved = s.FindProfile("Игровые цели (2)");
        failures += Check("59. v4 → v5: обычный список активен, игровой сохранён без конфликта имён",
            s.SettingsVersion == 11 && s.Profile == "Работа" && s.Targets is [{ Process: "Spotify", LevelPercent: 15 }] &&
            s.FindProfile("Игровые цели")?.HoldMs == 456 && saved is { HoldMs: 1234, Sources: null, AutoProcess: "" } &&
            saved.Targets is [{ Process: "cs2", LevelPercent: 60 }, { Process: "game*", Enabled: false }], "без слияния");
        failures += Check("60. Устаревший хоткей удалён, порядок других действий сохранён",
            !Enum.IsDefined((HotkeyAction)5) && s.Hotkeys is [{ Gesture: "Ctrl+Alt+K", Actions: [HotkeyAction.ToggleMicrophoneMode, HotkeyAction.TogglePause] }], "Action и Actions");
        var untouched = File.ReadAllText(path) == original;
        store.Save();
        var json = File.ReadAllText(path);
        var backup = path + ".pre-v5.bak";
        var again = Load();
        again.Save();
        failures += Check("61. Повторная загрузка и резервная копия исходного JSON",
            untouched && File.Exists(backup) && File.ReadAllText(backup) == original && !json.Contains("GameTargets") &&
            !json.Contains("InverseMode") && again.Current.CustomProfiles.Count == 2 && File.ReadAllText(path) == json,
            "без дубликатов и старых полей");
        var next = again.Current;
        next.ApplyProfile("Игровые цели (2)");
        var detached = AudioDuckingEngine.FindTargetRule(next, "cs2")?.LevelPercent == 60 &&
            AudioDuckingEngine.FindTargetRule(next, "Spotify") == null && next.EffectiveSources.SequenceEqual(new[] { "Discord" });
        if (next.Targets.Count > 0) next.Targets[0].LevelPercent = 40;
        failures += Check("62. Применение сохранённого профиля меняет цели без изменения источников",
            detached && next.FindProfile("Игровые цели (2)")?.Targets?[0].LevelPercent == 60, "независимая копия");

        store = Load(original.Replace("\"InverseMode\":false", "\"InverseMode\":true"));
        store.Save();
        s = Load().Current;
        failures += Check("63. Ранее активный игровой список остался основным",
            s.Targets is [{ Process: "cs2", LevelPercent: 60 }, { Enabled: false }] &&
            s.FindProfile("Обычные цели")?.Targets is [{ Process: "Spotify", LevelPercent: 15 }] &&
            File.ReadAllText(backup) == original, "первый бэкап не перезаписан");
        store = Load("""{"SettingsVersion":4,"InverseMode":true,"GameTargets":[],"Targets":[{"Process":"vlc"}]}""");
        store.Save();
        s = Load().Current;
        failures += Check("64. Пустой игровой список не подменяется целями по умолчанию",
            s.Targets.Count == 0 && s.CustomProfiles is [{ Targets: [{ Process: "vlc" }] }], "после перезапуска");
        store = Load("""{"SettingsVersion":4,"Targets":[],"GameTargets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("65. Два пустых списка: никаких новых целей и профилей",
            s.Targets.Count == 0 && s.CustomProfiles.Count == 0, "после повторного чтения");
        const string future = """{"SettingsVersion":999,"Targets":[]}""";
        File.WriteAllText(path, future);
        var guarded = new SettingsStore();
        bool refused = false;
        try { guarded.Load(); } catch (InvalidDataException) { refused = true; }
        guarded.Save();
        failures += Check("66. Версия из будущего не перезаписывается", refused && File.ReadAllText(path) == future, "схема 999");
        store = Load("""{"SettingsVersion":5,"Profile":"Работа","Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("67. v5 → v6: панель профилей остаётся включённой",
            s.SettingsVersion == 11 && s.ShowProfiles && s.Profile == "Работа", "опция сохранена");
        store = Load("""{"SettingsVersion":6,"ShowProfiles":false,"Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("68. v6: панель профилей выключается и не возвращается",
            !s.ShowProfiles, "после перезапуска");
        store = Load("""{"SettingsVersion":7,"OnboardingCompleted":false,"OnboardingStep":9,"SeenHints":["sources"," sources ",""],"LastRunVersion":" 0.4.0 ","Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("87. v7 → v8: обучение у старых настроек пройдено, подсказки и версия очищены",
            s.SettingsVersion == 11 && s.OnboardingCompleted && s.OnboardingStep == OnboardingTour.LastStep &&
            s.SeenHints.SequenceEqual(new[] { "sources" }) && s.LastRunVersion == "0.4.0" && s.SeenVersion == "",
            "миграция без потери подсказок");
        File.Delete(path);
        s = Load().Current;
        failures += Check("88. Чистая установка: обучение первого запуска ещё не пройдено",
            s.SettingsVersion == 11 && !s.OnboardingCompleted && s.OnboardingStep == 0 &&
            s.SeenHints.Count == 0 && s.LastRunVersion == "" && s.SeenVersion == "", "новый settings.json");
        s.ShowProfiles = true;
        s.OnboardingCompleted = true;
        s.OnboardingStep = 1;
        s.SeenHints.Add("threshold");
        s.LastRunVersion = "0.4.0";
        s.SeenVersion = "0.4.0";
        var copy = s.Clone();
        copy.SeenHints.Add("hotkeys");
        copy.OnboardingStep = 2;
        copy.LastRunVersion = "0.5.0";
        failures += Check("89. Clone копирует обучение, подсказки и версии независимо",
            copy.ShowProfiles && copy.OnboardingCompleted && copy.SeenVersion == "0.4.0" &&
            s.SeenHints.Count == 1 && s.OnboardingStep == 1 && s.LastRunVersion == "0.4.0" &&
            copy.SeenHints.Count == 2 && copy.OnboardingStep == 2, "исходные поля не изменены");
        var updatesCopy = new AppSettings
        {
            AutoUpdateCheck = false,
            AutoInstallUpdate = false,
            SkippedUpdateVersion = "0.5.0",
            LastUpdateCheckUtc = "2026-12-21T10:00:00.0000000+00:00"
        }.Clone();
        failures += Check("98. Clone копирует настройки обновлений",
            !updatesCopy.AutoUpdateCheck && !updatesCopy.AutoInstallUpdate &&
            updatesCopy.SkippedUpdateVersion == "0.5.0" &&
            updatesCopy.LastUpdateCheckUtc == "2026-12-21T10:00:00.0000000+00:00", "поля версии 9");
        store = Load("""{"SettingsVersion":8,"Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("97. v8 → v9: автообновление выключено по умолчанию, поля пустые",
            s.SettingsVersion == 11 && !s.AutoUpdateCheck && !s.AutoInstallUpdate &&
            s.SkippedUpdateVersion == "" && s.LastUpdateCheckUtc == "", "новые поля версии 9");
        store = Load("""{"SettingsVersion":8,"AutoUpdateCheck":true,"AutoInstallUpdate":true,"SkippedUpdateVersion":" 0.5.0 ","LastUpdateCheckUtc":" 2026-12-21T10:00:00.0000000+00:00 ","Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("97б. v8 → v9: включённые проверки и значения сохраняются",
            s.SettingsVersion == 11 && s.AutoUpdateCheck && s.AutoInstallUpdate &&
            s.SkippedUpdateVersion == "0.5.0" &&
            s.LastUpdateCheckUtc == "2026-12-21T10:00:00.0000000+00:00", "без сброса");
        store = Load("""{"SettingsVersion":8,"SkippedUpdateVersion":"bad","LastUpdateCheckUtc":"вчера","Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("97в. v9: мусор в версии пропуска и времени проверки очищается",
            s.SkippedUpdateVersion == "" && s.LastUpdateCheckUtc == "", "Normalize");
        store = Load("""{"SettingsVersion":9,"Targets":[]}""");
        store.Save();
        s = Load().Current;
        failures += Check("103. v9 → v10: счётчик работы и приглашение оставить отзыв пустые",
            s.SettingsVersion == 11 && s.FeedbackUsageSeconds == 0 && !s.FeedbackPromptDismissed &&
            s.FeedbackPromptSnoozedUntilUtc == "",
            "новые поля версий 10 и 11");
        s.FeedbackUsageSeconds = 321;
        s.FeedbackPromptDismissed = true;
        s.FeedbackPromptSnoozedUntilUtc = "2027-01-07T10:00:00.0000000+00:00";
        var feedbackCopy = s.Clone();
        failures += Check("104. Clone копирует счётчик работы, отказ и отсрочку приглашения",
            feedbackCopy.FeedbackUsageSeconds == 321 && feedbackCopy.FeedbackPromptDismissed &&
            feedbackCopy.FeedbackPromptSnoozedUntilUtc == "2027-01-07T10:00:00.0000000+00:00",
            "поля версий 10 и 11");
        store = Load("""{"SettingsVersion":10,"FeedbackPromptDismissed":true,"FeedbackPromptSnoozedUntilUtc":"2027-01-07T10:00:00.0000000+00:00","Targets":[]}""");
        s = Load().Current;
        failures += Check("104б. v10 → v11: отсрочка приглашения сохраняется",
            s.SettingsVersion == 11 && s.FeedbackPromptDismissed &&
            s.FeedbackPromptSnoozedUntilUtc == "2027-01-07T10:00:00.0000000+00:00",
            "миграция схемы 11");
        store = Load("""{"SettingsVersion":11,"FeedbackPromptSnoozedUntilUtc":"вчера","Targets":[]}""");
        s = Load().Current;
        failures += Check("104в. v11: мусорная дата отсрочки приглашения очищается",
            s.FeedbackPromptSnoozedUntilUtc == "", "Normalize");

        const string broken = "{\"SettingsVersion\":11,\"Targets\":[";
        File.WriteAllText(path, broken);
        var recovered = new SettingsStore();
        var recoveredOk = false;
        var recoveredDetail = "";
        try
        {
            recovered.Load();
            var backupOk = recovered.LastLoadRecovered && recovered.LastRecoveryBackup != null &&
                           File.Exists(recovered.LastRecoveryBackup) &&
                           File.ReadAllText(recovered.LastRecoveryBackup) == broken;
            var defaultsOk = recovered.Current.SettingsVersion == 11 &&
                             recovered.Current.Targets.Count == AppSettings.DefaultTargets().Count &&
                             recovered.Current.Hotkeys.Count == AppSettings.DefaultHotkeys().Count;
            var reload = new SettingsStore();
            reload.Load();
            recoveredOk = backupOk && defaultsOk && !reload.LastLoadRecovered;
            recoveredDetail = "backup=" + backupOk + ", defaults=" + defaultsOk + ", reload=" + reload.LastLoadRecovered;
        }
        catch (Exception ex)
        {
            recoveredDetail = "exception=" + ex.GetType().Name;
        }
        failures += Check("119. Повреждённый settings.json сохраняется в backup, приложение стартует со значениями по умолчанию",
            recoveredOk, recoveredDetail);

        File.WriteAllText(path, "null");
        var nullStore = new SettingsStore();
        var nullRecovered = false;
        try
        {
            nullStore.Load();
            nullRecovered = nullStore.LastLoadRecovered && nullStore.Current.SettingsVersion == 11;
        }
        catch { }
        failures += Check("120. Пустой JSON настроек тоже восстанавливается без блокировки запуска",
            nullRecovered, "null settings");

        store = Load("""{"SettingsVersion":10,"Targets":[{"Process":"Spotify","LevelPercent":20}]}""");
        var beforeSnapshot = store.Snapshot;
        store.Current.Targets[0].LevelPercent = 35;
        store.Current.Targets.Add(new TargetRule { Process = "cs2" });
        var snapshotIsolated = !ReferenceEquals(beforeSnapshot, store.Current) &&
                               beforeSnapshot.Targets.Count == 1 &&
                               beforeSnapshot.Targets[0].LevelPercent == 20;
        AppSettings? notified = null;
        Action<AppSettings> handler = s => notified = s;
        store.Changed += handler;
        store.NotifyChanged();
        store.Changed -= handler;
        var notifiedOk = notified != null && ReferenceEquals(notified, store.Snapshot) &&
                         notified.Targets.Count == 2 && notified.Targets[0].LevelPercent == 35;
        store.Current.Targets[0].LevelPercent = 50;
        var notifiedStable = notified != null && notified.Targets[0].LevelPercent == 35 &&
                             store.Snapshot.Targets[0].LevelPercent == 35;
        failures += Check("126. Снимок настроек изолирован от правок интерфейса и обновляется при сохранении",
            snapshotIsolated && notifiedOk && notifiedStable,
            "isolated=" + snapshotIsolated + ", notified=" + notifiedOk + ", stable=" + notifiedStable);
        File.Delete(path);
        return failures;
    }

    private static int RunHotkeyAndLocTests()
    {
        var failures = 0;

        var okCombo = GlobalHotkeys.TryParse("alt + ctrl + d", out var mods, out var vk, out var norm)
                      && norm == "Ctrl+Alt+D" && mods == 0x0003 && vk == 0x44;
        failures += Check("36. Hotkey: комбинация разбирается и нормализуется", okCombo, norm);

        var rejects = !GlobalHotkeys.TryParse("D", out _, out _, out _)
                      && !GlobalHotkeys.TryParse("Ctrl+A+B", out _, out _, out _)
                      && !GlobalHotkeys.TryParse("", out _, out _, out _)
                      && !GlobalHotkeys.TryParse("Ctrl+Nonsense", out _, out _, out _);
        failures += Check("37. Hotkey: без модификатора и мусор отклоняются", rejects, "4 отказа");

        var before = Loc.Language;
        try
        {
            Loc.SetLanguage(Loc.English);
            var en = Loc.T("Настройки") == "Settings" && Loc.T("несуществующая строка") == "несуществующая строка"
                     && Loc.T(null) == "";
            Loc.SetLanguage(Loc.Russian);
            var ru = Loc.T("Настройки") == "Настройки";
            failures += Check("38. Loc: перевод, запасной вариант и русский", en && ru, "en " + en + ", ru " + ru);

            var keys = new[] { "Лента", "Приложения", "Горячие клавиши", "Вернуть громкость", "Открыть лог",
                               "Пауза / продолжить", "Приглушить", "Открыть DuckTape", "Открыть / скрыть окно", "Выход",
                               "Приглушить сейчас", "Только микрофон", "Пауза", "на", "до отмены", "DuckTape вкл/выкл",
                               "Сбросить ручные изменения", "Приглушить по кнопке на",
                               "Профиль: {0}", "Слушает", "Приглушает", "Нет источника", "Нет устройства",
                               "Выключен", "Включить", "Выключить",
                               "DuckTape: слушает", "DuckTape: приглушает", "DuckTape: пауза", "DuckTape: выключен",
                               "DuckTape: нет источника", "DuckTape: нет устройства" };
            var missing = string.Join(", ", Loc.MissingTranslations(keys));
            failures += Check("39. Loc: ключевые строки переведены", missing.Length == 0,
                missing.Length == 0 ? keys.Length + " строк" : "нет: " + missing);
        }
        finally { Loc.SetLanguage(before); }
        return failures;
    }

    private static int RunIconTests()
    {
        var failures = 0;

        var names = AppIconLocator.NormalizeName(" *YandexMusic* ") == "yandexmusic"
                    && AppIconLocator.NormalizeName("Discord.EXE") == "discord"
                    && AppIconLocator.NormalizeName("opera*") == "opera"
                    && AppIconLocator.NormalizeName(null) == "";
        failures += Check("40. Icons: имя процесса и шаблон нормализуются в ключ", names, "*YandexMusic*, Discord.EXE, opera*");

        // Фейковая файловая система: две версии Discord, берётся самая новая.
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\U\Local\Discord\app-1.0.9010\Discord.exe",
            @"C:\U\Local\Discord\app-1.0.9187\Discord.exe",
        };
        var dirs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\U\Local\Discord"] = new[] { @"C:\U\Local\Discord\app-1.0.9010", @"C:\U\Local\Discord\app-1.0.9187", @"C:\U\Local\Discord\packages" },
        };
        string? Env(string n) => n == "LOCALAPPDATA" ? @"C:\U\Local\" : null;
        IEnumerable<string> List(string dir, string _) => dirs.TryGetValue(dir, out var d) ? d : Array.Empty<string>();
        var discord = AppIconLocator.ResolveTemplate(@"%LOCALAPPDATA%\Discord\app-*\Discord.exe", Env, List, files.Contains);
        var missingEnv = AppIconLocator.ResolveTemplate(@"%APPDATA%\Spotify\Spotify.exe", Env, List, files.Contains);
        var cleaned = AppIconLocator.CleanIconPath("\"C:\\App\\a.exe\",0") == @"C:\App\a.exe"
                      && AppIconLocator.CleanIconPath(@"C:\App\b.exe,-101") == @"C:\App\b.exe";
        failures += Check("41. Icons: шаблон пути разворачивается в новейшую версию",
            discord == @"C:\U\Local\Discord\app-1.0.9187\Discord.exe" && missingEnv == null && cleaned, discord ?? "null");

        var order = AppIconLocator.ChooseOrigin(true, true, true) == IconOrigin.RunningProcess
                    && AppIconLocator.ChooseOrigin(false, true, true) == IconOrigin.Installed
                    && AppIconLocator.ChooseOrigin(false, false, true) == IconOrigin.Embedded
                    && AppIconLocator.ChooseOrigin(false, false, false) == IconOrigin.Letter;
        failures += Check("42. Icons: приоритет запущенный → установленный → вшитый → буква", order, "");

        var broken = new List<string>();
        foreach (var key in AppLogos.Keys)
            if (AppLogos.TryGet(key) == null) broken.Add(key);
        var aliases = AppLogos.Has("ts3client_win64") && AppLogos.Has("*opera*") && AppLogos.Has("*yandexmusic*") && !AppLogos.Has("cs2");
        failures += Check("43. Icons: все вшитые логотипы разбираются в Geometry", broken.Count == 0 && aliases,
            broken.Count == 0 ? "все ключи" : "сломаны: " + string.Join(", ", broken));

        // Не проверка, а справка: что нашлось на этом ПК (зависит от установленных программ).
        foreach (var app in new[] { "Discord", "Telegram", "Spotify", "firefox", "chrome", "msedge", "browser", "*yandexmusic*", "opera*", "steam" })
        {
            string where;
            try { where = AppIconLocator.FindRunningExe(app) is { } r ? "запущен: " + r : AppIconLocator.FindInstalledExe(app) is { } i ? "установлен: " + i : "не найден"; }
            catch (Exception ex) { where = "ошибка: " + ex.GetType().Name; }
            Console.WriteLine("INFO icon " + app + " -> " + where);
        }
        return failures;
    }

    private static int RunHotkeyModelTests()
    {
        var failures = 0;

        // Старый settings.json: одно поле Action. После загрузки используется список Actions, а Action не пишется.
        const string legacy = "{\"SettingsVersion\":2,\"Hotkeys\":[{\"Gesture\":\"Ctrl+Alt+D\",\"Action\":1,\"Enabled\":true},{\"Gesture\":\"Ctrl+Alt+M\",\"Actions\":[0,3]}]}";
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacy)!;
        var migrated = AppSettings.MigrateHotkeys(loaded.Hotkeys);
        var json = System.Text.Json.JsonSerializer.Serialize(loaded);
        var ok = migrated == 1
                 && loaded.Hotkeys[0].Actions.Count == 1 && loaded.Hotkeys[0].Actions[0] == HotkeyAction.ForceDuck
                 && loaded.Hotkeys[0].Action == null
                 && loaded.Hotkeys[1].Actions.Count == 2
                 && !json.Contains("\"Action\":", StringComparison.Ordinal);
        failures += Check("44. Hotkey: миграция Action → Actions и запись без старого поля", ok, "перенесено " + migrated);

        var done = new List<HotkeyAction>();
        var executed = GlobalHotkeys.Execute(
            new[] { HotkeyAction.TogglePause, HotkeyAction.OpenWindow, HotkeyAction.RestoreVolume },
            a => { if (a == HotkeyAction.OpenWindow) throw new InvalidOperationException("сбой"); done.Add(a); });
        failures += Check("45. Hotkey: несколько действий выполняются по порядку, сбой одного не мешает",
            executed == 2 && done.Count == 2 && done[0] == HotkeyAction.TogglePause && done[1] == HotkeyAction.RestoreVolume,
            string.Join(", ", done));

        var a1 = new HotkeyBinding { Gesture = "Ctrl+Alt+D" };
        var a2 = new HotkeyBinding { Gesture = "alt+ctrl+d" };
        var a3 = new HotkeyBinding { Gesture = "D" };
        var a4 = new HotkeyBinding { Gesture = "Ctrl+Alt+D", Enabled = false };
        var errors = GlobalHotkeys.Validate(new[] { a1, a2, a3, a4 });
        failures += Check("46. Hotkey: дубликат и клавиша без модификатора помечаются на своей привязке",
            !errors.ContainsKey(a1) && errors.ContainsKey(a2) && errors.ContainsKey(a3) && !errors.ContainsKey(a4),
            "ошибок " + errors.Count);

        var actions = Enum.GetValues<HotkeyAction>();
        var unique = actions.Distinct().Count() == actions.Length && !Enum.IsDefined((HotkeyAction)5);
        var expected = new[]
        {
            HotkeyAction.ToggleEnabled, HotkeyAction.NextProfile, HotkeyAction.Profile,
            HotkeyAction.ProfileGames, HotkeyAction.ProfileWork, HotkeyAction.ProfileNight,
            HotkeyAction.ToggleVolumeLimit, HotkeyAction.MicrophoneOnly,
            HotkeyAction.DuckLevelDown, HotkeyAction.DuckLevelUp, HotkeyAction.HideWindow,
            HotkeyAction.Pause, HotkeyAction.Pause5Minutes, HotkeyAction.Pause15Minutes, HotkeyAction.Pause30Minutes,
            HotkeyAction.ResetManualVolume, HotkeyAction.ToggleLevelDisplay, HotkeyAction.ToggleWindow
        }.All(Enum.IsDefined);
        var defaults = new AppSettings();
        var low = new AppSettings { ManualDuckSeconds = -5 };
        low.Normalize();
        var high = new AppSettings { ManualDuckSeconds = 9999 };
        high.Normalize();
        var copied = new AppSettings { ManualDuckSeconds = 25 }.Clone();
        var manualOk = defaults.ManualDuckSeconds == 0 && low.ManualDuckSeconds == 0 && high.ManualDuckSeconds == 600 &&
                       copied.ManualDuckSeconds == 25 && copied.Normalize() == 0;
        failures += Check("84. Hotkey: новые действия и длительность ручного приглушения",
            unique && expected && manualOk, "действий " + actions.Length + ", длительность " + copied.ManualDuckSeconds + " с");

        bool pauseOk, forceOk;
        var pauseStore = new SettingsStore();
        using (var pauseEngine = new AudioDuckingEngine(pauseStore))
        {
            var initiallyRunning = !pauseEngine.Paused;
            pauseEngine.PauseFor(TimeSpan.FromHours(1));
            var timed = pauseEngine.Paused;
            pauseEngine.SetPaused(false);
            pauseEngine.PauseFor(TimeSpan.FromHours(1));
            pauseEngine.TogglePaused(); // ручная пауза снимает отложенный возврат
            pauseOk = initiallyRunning && timed && !pauseEngine.Paused;
            forceOk = !pauseEngine.ForceDucked;
            pauseEngine.ForceDuckIndefinitely();
            forceOk &= pauseEngine.ForceDucked;
            pauseEngine.RestoreNow(); // ручной возврат громкости снимает приглушение без таймера
            forceOk &= !pauseEngine.ForceDucked;
        }
        failures += Check("85. Пауза на время и приглушение без таймера: включаются и снимаются вручную", pauseOk && forceOk,
            pauseOk && forceOk ? "таймер снят, приглушение до отмены снято" : "состояние паузы или приглушения неверно");

        // Старые отдельные профили и пауза на время переводятся в общие действия с параметром;
        // значения ограничиваются, копия независима.
        var legacyHotkeys = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            "{\"SettingsVersion\":6,\"Hotkeys\":[{\"Gesture\":\"Ctrl+Alt+1\",\"Actions\":[8,16]},{\"Gesture\":\"Ctrl+Alt+2\",\"Actions\":[9,17]},{\"Gesture\":\"Ctrl+Alt+3\",\"Actions\":[10,18]},{\"Gesture\":\"Ctrl+Alt+4\",\"Actions\":[3,15]}]}")!;
        AppSettings.MigrateHotkeys(legacyHotkeys.Hotkeys);
        var migratedOk = legacyHotkeys.Hotkeys.Count == 4
                         && legacyHotkeys.Hotkeys[0].Actions.SequenceEqual(new[] { HotkeyAction.Profile, HotkeyAction.Pause })
                         && legacyHotkeys.Hotkeys[0].ProfileName == "Игры" && legacyHotkeys.Hotkeys[0].PauseMinutes == 5
                         && legacyHotkeys.Hotkeys[1].ProfileName == "Работа" && legacyHotkeys.Hotkeys[1].PauseMinutes == 15
                         && legacyHotkeys.Hotkeys[2].ProfileName == "Ночь" && legacyHotkeys.Hotkeys[2].PauseMinutes == 30
                         && legacyHotkeys.Hotkeys[3].Actions.SequenceEqual(new[] { HotkeyAction.ToggleWindow });
        var custom = new HotkeyBinding
        {
            Gesture = "Ctrl+Alt+4", Actions = new List<HotkeyAction> { HotkeyAction.ForceDuck, HotkeyAction.DuckLevelDown, HotkeyAction.Profile },
            ForceDuckSeconds = 9999, PauseMinutes = 0, DuckDownPercent = 0, DuckUpPercent = 200, ProfileName = "  Ночь  "
        };
        custom.Normalize();
        var customCopy = custom.Clone();
        customCopy.ForceDuckSeconds = 15;
        customCopy.ProfileName = "Работа";
        var customOk = custom.ForceDuckSeconds == 600 && custom.PauseMinutes == 1 && custom.DuckDownPercent == 1
                       && custom.DuckUpPercent == 100 && custom.ProfileName == "Ночь"
                       && customCopy.ForceDuckSeconds == 15 && customCopy.ProfileName == "Работа" && custom.ProfileName == "Ночь";
        failures += Check("86. Hotkey: старые профили, пауза и действия окна переводятся в параметры и общий переключатель, значения ограничиваются",
            migratedOk && customOk, "профиль " + legacyHotkeys.Hotkeys[0].ProfileName + ", пауза " + legacyHotkeys.Hotkeys[0].PauseMinutes + " мин, окно " + string.Join("/", legacyHotkeys.Hotkeys[3].Actions) + ", копия независима");
        return failures;
    }

    private static int RunSettingsV4Tests()
    {
        var failures = 0;
        const int tick = 50;

        // Первая реакция: та же фраза после тишины, задержка первой фразы 0 и прежние 1,2 с.
        int FirstFire(double coldStart)
        {
            var gate = new VoiceGate();
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var pattern = new string('0', 30) + new string('1', 40);
            for (var i = 0; i < pattern.Length; i++, t = t.AddMilliseconds(tick))
                if (gate.Update(pattern[i] == '1', t, 20, 15, coldStart)) return (i - 30) * tick;
            return -1;
        }
        var instant = FirstFire(0);
        var legacy = FirstFire(1200);
        failures += Check("47. VoiceGate: без задержки первой фразы музыка уходит сразу, а с 1,2 с через секунду",
            instant is >= 0 and <= 150 && legacy >= 1150, "0 мс → " + instant + " мс, 1200 мс → " + legacy + " мс");

        var est = VoiceGate.FirstReactionMs(20, 15, 0) == 105
                  && VoiceGate.FirstReactionMs(60, 35, 1200) == 1200
                  && VoiceGate.FirstReactionMs(60, 0, 1200) == 60;
        failures += Check("48. VoiceGate: оценка первой реакции для подписи в настройках", est,
            VoiceGate.FirstReactionMs(20, 15, 0) + " / " + VoiceGate.FirstReactionMs(60, 35, 1200) + " / " + VoiceGate.FirstReactionMs(60, 0, 1200) + " мс");

        // TalkHold выключен (добавка 0): после разговора возврат через базовое удержание, а не через ~2,7 с.
        var hold = new TalkHold();
        var th = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 60; i++, th = th.AddMilliseconds(tick)) hold.Update(true, th, 900, 0);
        var releasedAt = -1;
        for (var i = 1; i <= 100; i++, th = th.AddMilliseconds(tick))
            if (!hold.Update(false, th, 900, 0)) { releasedAt = i * tick; break; }
        var soft = Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 1, 1.0) - 450) < 0.01
                   && Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 1, 4.0) - 1800) < 0.01
                   && Math.Abs(AudioDuckingEngine.EffectiveReleaseMs(450, 0, 4.0) - 450) < 0.01;
        failures += Check("49. Возврат: TalkHold и мягкий возврат выключаются и настраиваются",
            releasedAt is >= 900 and <= 1000 && soft, "без TalkHold возврат через " + releasedAt + " мс");

        var bad = new AppSettings
        {
            ThresholdPercent = 0, AttackMs = 1, FirstPhraseDelayMs = 99999, DuckPulsePercent = 300,
            TrayClick = (TrayClickAction)42,
            NeverDuck = new List<string> { " game ", "GAME", "" },
            CustomProfiles = new List<ProfilePreset> { new() { Name = "Игры" }, new() { Name = "Моё" }, new() { Name = "моё" }, new() { Name = " " } }
        };
        var fixes = bad.Normalize();
        var clone = bad.Clone();
        clone.NeverDuck.Add("x");
        var normalized = bad.ThresholdPercent == 1 && bad.AttackMs == 10 && bad.FirstPhraseDelayMs == 3000 && bad.DuckPulsePercent == 100
                         && bad.TrayClick == TrayClickAction.ToggleWindow
                         && bad.NeverDuck.Count == 1 && bad.NeverDuck[0] == "game"
                         && bad.CustomProfiles.Count == 2 && bad.CustomProfiles[0].Name == "Игры" && bad.CustomProfiles[1].Name == "Моё"
                         && clone.FirstPhraseDelayMs == 3000 && bad.NeverDuck.Count == 1;
        failures += Check("50. Settings: значения вне диапазона и мусор исправляются, Clone независим", normalized, "исправлено " + fixes);

        var s = new AppSettings { DuckLevelPercent = 33, FirstPhraseDelayMs = 250, TalkHoldEnabled = false, SoftReleaseMaxPercent = 300 };
        var preset = s.CaptureProfile("Стрим");
        s.CustomProfiles.Add(preset);
        s.ApplyProfile("Игры");
        var builtIn = s.DuckLevelPercent == 18 && s.HoldMs == 800 && s.Profile == "Игры";
        s.ApplyProfile("стрим");
        var custom = s.DuckLevelPercent == 33 && s.FirstPhraseDelayMs == 250 && !s.TalkHoldEnabled && s.SoftReleaseMaxPercent == 300 && s.Profile == "Стрим";
        failures += Check("51. Profiles: свой профиль сохраняется и применяется, встроенные не меняются", builtIn && custom,
            "встроенный " + builtIn + ", свой " + custom);

        var v3 = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"SettingsVersion\":3,\"VoiceDutyPercent\":15}")!;
        var never = new AppSettings { NeverDuck = new List<string> { "cs2", "*game*" } };
        var ok = v3.FirstPhraseDelayMs == 0 && v3.TalkHoldEnabled && v3.RespectManualVolume && v3.OutputDeviceId == ""
                 && AudioDuckingEngine.IsNeverDuck(never, "cs2.exe") && AudioDuckingEngine.IsNeverDuck(never, "MyGameClient")
                 && !AudioDuckingEngine.IsNeverDuck(never, "Spotify");
        failures += Check("52. Settings: старый файл получает новые значения по умолчанию, исключения совпадают по шаблону", ok,
            "задержка первой фразы " + v3.FirstPhraseDelayMs + " мс");

        // Сценарии: профиль с приложениями переключает источники и цели, Clone глубокий, «изменён» видно,
        // автопереключение включает, возвращает и не спорит с ручным выбором.
        var sc = new AppSettings();
        sc.SetSources(new[] { "Discord" });
        sc.Targets = new List<TargetRule> { new() { Process = "Spotify", LevelPercent = 10 } };
        var scenario = sc.CaptureProfile("Стрим", includeApps: true);
        scenario.AutoProcess = " obs64.exe ";
        sc.CustomProfiles.Add(scenario);
        sc.Normalize();
        var scenarioCopy = scenario.Clone();
        scenarioCopy.Targets![0].LevelPercent = 50;
        scenarioCopy.Sources!.Add("Zoom");
        sc.ApplyProfile("Работа");
        sc.Targets = new List<TargetRule> { new() { Process = "Spotify" } };
        var builtInClean = !sc.IsProfileModified();
        sc.ThresholdPercent += 1;
        var builtInModified = sc.IsProfileModified();
        sc.SetSources(new[] { "Telegram" });
        sc.Targets = new List<TargetRule> { new() { Process = "chrome" } };
        sc.ApplyProfile("Стрим");
        var applied = sc.EffectiveSources.SequenceEqual(new[] { "Discord" }) && sc.Targets.Count == 1 && sc.Targets[0].Process == "Spotify"
                      && sc.Targets[0].LevelPercent == 10 && !sc.IsProfileModified() && scenario.AutoProcess == "obs64";
        sc.Targets[0].LevelPercent = 30;
        var scenarioModified = sc.IsProfileModified();
        var plain = new AppSettings().CaptureProfile("Тихо");
        var plainHasNoApps = plain.Sources == null && plain.Targets == null && !plain.HasApps;

        var rules = new List<ProfilePreset> { scenario };
        var noObs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" };
        var withObs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer", "obs64" };
        var nobody = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Стрим" };
        var d1 = global::DuckTape.Settings.ProfileAutoRules.Decide("Игры", rules, withObs, null, nobody);
        var d2 = global::DuckTape.Settings.ProfileAutoRules.Decide("Стрим", rules, withObs, "Стрим", nobody);
        var d3 = global::DuckTape.Settings.ProfileAutoRules.Decide("Стрим", rules, noObs, "Стрим", nobody);
        var d4 = global::DuckTape.Settings.ProfileAutoRules.Decide("Ночь", rules, withObs, "Стрим", nobody);
        var d5 = global::DuckTape.Settings.ProfileAutoRules.Decide("Ночь", rules, withObs, null, refused);
        var d6 = global::DuckTape.Settings.ProfileAutoRules.Decide("Игры", rules, noObs, null, nobody);
        var autoOk = d1.Action == global::DuckTape.Settings.AutoAction.SwitchTo && ReferenceEquals(d1.Rule, scenario)
                     && d2.Action == global::DuckTape.Settings.AutoAction.None
                     && d3.Action == global::DuckTape.Settings.AutoAction.Return
                     && d4.Action == global::DuckTape.Settings.AutoAction.Forget
                     && d5.Action == global::DuckTape.Settings.AutoAction.None
                     && d6.Action == global::DuckTape.Settings.AutoAction.None;
        failures += Check("56. Сценарии: профиль хранит приложения, «изменён» и автопереключение работают",
            builtInClean && builtInModified && applied && scenarioModified && plainHasNoApps && autoOk,
            "встроенный " + builtInClean + "/" + builtInModified + ", применён " + applied + ", изменён " + scenarioModified +
            ", без приложений " + plainHasNoApps + ", авто " + d1.Action + "/" + d2.Action + "/" + d3.Action + "/" + d4.Action + "/" + d5.Action + "/" + d6.Action);

        // Калибровка: тишина ~1% и голос ~14% дают порог между ними (как стандартные 4%), для тихого голоса
        // получается низкий порог; голос на уровне шума и пустой замер дают отказ без смены порога.
        var silenceSamples = Enumerable.Range(0, 50).Select(i => 0.004 + (i % 5) * 0.0015).ToList();
        var voiceSamples = Enumerable.Range(0, 50).Select(i => i % 4 == 0 ? 0.02 : 0.12 + (i % 3) * 0.02).ToList();
        var quietVoice = Enumerable.Range(0, 50).Select(i => i % 4 == 0 ? 0.005 : 0.05).ToList();
        var normal = global::DuckTape.Settings.ThresholdCalibration.Suggest(silenceSamples, voiceSamples);
        var quiet = global::DuckTape.Settings.ThresholdCalibration.Suggest(silenceSamples, quietVoice);
        var flat = global::DuckTape.Settings.ThresholdCalibration.Suggest(silenceSamples, silenceSamples);
        var empty = global::DuckTape.Settings.ThresholdCalibration.Suggest(new List<double>(), voiceSamples);
        var calibrationOk = normal.Ok && normal.ThresholdPercent >= 3 && normal.ThresholdPercent <= 6
                            && quiet.Ok && quiet.ThresholdPercent >= 1 && quiet.ThresholdPercent < normal.ThresholdPercent
                            && !flat.Ok && flat.EnoughSamples && !empty.Ok && !empty.EnoughSamples;
        failures += Check("57. Калибровка порога: тишина и голос дают порог между ними, плохой замер отклоняется", calibrationOk,
            "обычный " + normal.ThresholdPercent + "% (шум " + normal.NoisePercent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%, голос " +
            normal.VoicePercent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%), тихий " + quiet.ThresholdPercent + "%, ровный " + flat.Ok + ", пустой " + empty.Ok);

        // Стандартные горячие клавиши: две разные корректные комбинации; добавление не меняет свои клавиши,
        // не дублирует действие при повторе, а занятую комбинацию заменяет запасной с Shift.
        Func<string?, string> hkNorm = g => GlobalHotkeys.TryParse(g, out _, out _, out var n) ? n : (g ?? "");
        var hkDefaults = AppSettings.DefaultHotkeys();
        var hkValid = hkDefaults.Count == 2
                      && hkDefaults.All(d => d.Enabled && d.Actions.Count == 1 && GlobalHotkeys.TryParse(d.Gesture, out _, out _, out _))
                      && hkDefaults.Select(d => hkNorm(d.Gesture)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2
                      && hkDefaults.Select(d => d.Actions[0]).Distinct().Count() == 2;
        var hkUser = new List<HotkeyBinding> { new HotkeyBinding { Gesture = "alt+ctrl+p", Actions = new List<HotkeyAction> { HotkeyAction.OpenWindow } } };
        var hkAddedFirst = AppSettings.AddMissingDefaultHotkeys(hkUser, hkNorm);
        var hkAddedAgain = AppSettings.AddMissingDefaultHotkeys(hkUser, hkNorm);
        var hkUserKept = hkUser[0].Gesture == "alt+ctrl+p" && hkUser[0].Actions.Count == 1 && hkUser[0].Actions[0] == HotkeyAction.OpenWindow;
        var hkPause = hkUser.FirstOrDefault(h => h.Actions.Contains(HotkeyAction.TogglePause))?.Gesture;
        var hkOk = hkValid && hkAddedFirst == 2 && hkAddedAgain == 0 && hkUserKept && hkPause == "Ctrl+Alt+Shift+P"
                   && AppSettings.HasDefaultHotkeys(hkUser) && !AppSettings.HasDefaultHotkeys(new List<HotkeyBinding>());
        failures += Check("58. Стандартные горячие клавиши: корректны, не дублируются и не трогают свои клавиши", hkOk,
            "стандартных " + hkDefaults.Count + " (корректны " + hkValid + "), добавлено " + hkAddedFirst + "/" + hkAddedAgain + ", своя цела " + hkUserKept + ", пауза " + hkPause);
        return failures;
    }

    private static int RunVolumeLimitTests()
    {
        var failures = 0;

        // Предел задаёт только верхнюю границу: выключенный не ограничивает, включённый берёт общий
        // уровень, свой предел цели важнее общего, а громкость ниже предела не поднимается.
        var off = new AppSettings { VolumeLimitEnabled = false, VolumeLimitPercent = 60 };
        var shared = new AppSettings { VolumeLimitEnabled = true, VolumeLimitPercent = 80 };
        var ownLow = new TargetRule { Process = "Spotify", LimitPercent = 35 };
        var ownHigh = new TargetRule { Process = "Spotify", LimitPercent = 95 };
        var limits = Math.Abs(AudioDuckingEngine.EffectiveVolumeLimit(null, off) - 1.0) < 0.0001
                     && Math.Abs(AudioDuckingEngine.EffectiveVolumeLimit(ownLow, off) - 1.0) < 0.0001
                     && Math.Abs(AudioDuckingEngine.EffectiveVolumeLimit(null, shared) - 0.80) < 0.0001
                     && Math.Abs(AudioDuckingEngine.EffectiveVolumeLimit(ownLow, shared) - 0.35) < 0.0001
                     && Math.Abs(AudioDuckingEngine.EffectiveVolumeLimit(ownHigh, shared) - 0.95) < 0.0001;
        var cap = Math.Abs(AudioDuckingEngine.ApplyVolumeLimit(0.9f, 0.8) - 0.8f) < 0.0001f
                  && Math.Abs(AudioDuckingEngine.ApplyVolumeLimit(0.5f, 0.8) - 0.5f) < 0.0001f
                  && Math.Abs(AudioDuckingEngine.ApplyVolumeLimit(1.2f, 0.8) - 0.8f) < 0.0001f
                  && Math.Abs(AudioDuckingEngine.ApplyVolumeLimit(0.3f, 1.0) - 0.3f) < 0.0001f;
        failures += Check("79. Предел громкости: только опускает, свой предел важнее общего", limits && cap,
            "выкл " + AudioDuckingEngine.EffectiveVolumeLimit(null, off) + ", общий " +
            AudioDuckingEngine.EffectiveVolumeLimit(null, shared) + ", свой " + AudioDuckingEngine.EffectiveVolumeLimit(ownLow, shared));

        // Настройки предела: мусор ограничивается 10–100, копия независима, профиль переносит
        // предел, а старый файл без полей получает выключенный предел и 80 %.
        var raw = new AppSettings
        {
            VolumeLimitEnabled = true,
            VolumeLimitPercent = 5,
            Targets = new List<TargetRule> { new() { Process = "Spotify", LimitPercent = 999 }, new() { Process = "chrome", LimitPercent = 1 } }
        };
        raw.Normalize();
        var copy = raw.Clone();
        copy.Targets[0].LimitPercent = 50;
        var normOk = raw.VolumeLimitPercent == 10
                     && raw.Targets[0].LimitPercent == 100 && raw.Targets[1].LimitPercent == 10
                     && raw.Targets[0].LimitPercent == 100 && copy.Targets[0].LimitPercent == 50;
        raw.VolumeLimitPercent = 55;
        raw.Targets[0].LimitPercent = 40;
        var profile = raw.CaptureProfile("Тихо", includeApps: true);
        raw.CustomProfiles.Add(profile);
        raw.VolumeLimitPercent = 90;
        raw.VolumeLimitEnabled = false;
        raw.Targets[0].LimitPercent = 70;
        raw.ApplyProfile("Тихо");
        var profileOk = raw.VolumeLimitEnabled && raw.VolumeLimitPercent == 55 && raw.Targets[0].LimitPercent == 40;
        var legacy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"SettingsVersion\":6}")!;
        var defaultOk = !legacy.VolumeLimitEnabled && legacy.VolumeLimitPercent == 80;
        failures += Check("80. Настройки предела: диапазон, копия, профиль и старый файл", normOk && profileOk && defaultOk,
            "норма " + normOk + ", профиль " + profileOk + ", по умолчанию " + defaultOk + " (" + legacy.VolumeLimitPercent + "%)");

        // Главная показывает предел без приглушения и плавный переход к цели; свой предел цели
        // учитывается, а при duck ниже предела остаётся цель.
        var displaySettings = new AppSettings
        {
            VolumeLimitEnabled = true,
            VolumeLimitPercent = 60,
            DuckLevelPercent = 20,
            Targets = new List<TargetRule> { new() { Process = "Spotify", Enabled = true }, new() { Process = "chrome", Enabled = true, LimitPercent = 40 } }
        };
        var shownIdle = AudioDuckingEngine.DisplayMusicVolume(displaySettings, 0, 20);
        var shownMid = AudioDuckingEngine.DisplayMusicVolume(displaySettings, 0.5, 20);
        var shownDuck = AudioDuckingEngine.DisplayMusicVolume(displaySettings, 1, 20);
        var oneTarget = new AppSettings
        {
            VolumeLimitEnabled = true, VolumeLimitPercent = 60, DuckLevelPercent = 90,
            Targets = new List<TargetRule> { new() { Process = "Spotify", Enabled = true } }
        };
        var shownCap = AudioDuckingEngine.DisplayMusicVolume(oneTarget, 1, 90);
        var displayOk = shownIdle == 40 && Math.Abs(shownMid - 30) < 0.001 && shownDuck == 20 && shownCap == 60;
        failures += Check("81. Главная: показывает предел вместо 100% и не уходит выше него при duck", displayOk,
            "idle " + shownIdle + "%, середина " + shownMid + "%, duck " + shownDuck + "%, цель выше предела " + shownCap + "%");
        return failures;
    }

    private static int RunBuiltInProfileTests()
    {
        var failures = 0;

        // Встроенный профиль редактируется на месте, применяется целиком и возвращается после смены.
        var s = new AppSettings();
        s.ApplyProfile("Игры");
        s.DuckLevelPercent = 42;
        s.HoldMs = 1234;
        s.VolumeLimitEnabled = true;
        s.VolumeLimitPercent = 55;
        s.SaveProfilePreset(s.CaptureProfile("Игры"));
        var savedClean = s.FindProfile("Игры") != null && !s.IsProfileModified() && s.AvailableProfileNames().Contains("Игры");
        s.ApplyProfile("Ночь");
        s.ApplyProfile("игры");
        var applied = s.Profile == "Игры" && s.DuckLevelPercent == 42 && s.HoldMs == 1234
                      && s.VolumeLimitEnabled && s.VolumeLimitPercent == 55 && !s.IsProfileModified();

        // Удаление активного встроенного переключает на первый оставшийся; последний профиль удалить нельзя.
        var deleted = s.DeleteProfile("Игры")
                      && !s.AvailableProfileNames().Contains("Игры") && s.DeletedBuiltInProfiles.Contains("Игры")
                      && s.FindProfile("Игры") == null && s.Profile == "Работа";
        var deleteWork = s.DeleteProfile("Работа");
        var deleteLast = s.DeleteProfile("Ночь");
        var lastGuard = deleteWork && !deleteLast && s.AvailableProfileNames().Count == 1 && s.Profile == "Ночь";

        // Возврат встроенных убирает изменения и удаление, не трогая свои профили.
        s.CustomProfiles.Add(s.CaptureProfile("Свой"));
        s.RestoreBuiltInProfiles();
        var restored = s.AvailableProfileNames().Take(AppSettings.BuiltInProfiles.Length).SequenceEqual(AppSettings.BuiltInProfiles)
                       && s.DeletedBuiltInProfiles.Count == 0 && s.FindProfile("Игры") == null
                       && s.FindProfile("Свой") != null;
        failures += Check("82. Встроенные профили: изменение, применение, удаление и возврат", savedClean && applied && deleted && lastGuard && restored,
            "сохранён " + savedClean + ", применён " + applied + ", удалён " + deleted + ", последний " + lastGuard + ", возвращён " + restored);

        // Изменение и удаление встроенного переживают запись и чтение settings.json.
        var p = new AppSettings();
        p.ApplyProfile("Работа");
        p.HoldMs = 777;
        p.SaveProfilePreset(p.CaptureProfile("Работа"));
        p.DeleteProfile("Ночь");
        var json = System.Text.Json.JsonSerializer.Serialize(p);
        var round = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        round.Normalize();
        round.ApplyProfile("Работа");
        var persisted = round.FindProfile("Работа")?.HoldMs == 777 && round.HoldMs == 777 && !round.IsProfileModified()
                        && round.DeletedBuiltInProfiles.SequenceEqual(new[] { "Ночь" })
                        && !round.AvailableProfileNames().Contains("Ночь");
        // Активный встроенный не может остаться удалённым после ручной правки файла.
        var handEdited = new AppSettings { Profile = "Ночь", DeletedBuiltInProfiles = new List<string> { "ночь" } };
        handEdited.Normalize();
        var activeRepaired = handEdited.HasProfile("Ночь") && handEdited.DeletedBuiltInProfiles.Count == 0;
        failures += Check("83. Встроенные профили: изменение и удаление сохраняются в файле", persisted && activeRepaired,
            "после чтения " + persisted + ", активный восстановлен " + activeRepaired);

        // Свои настройки приложений (уровень, предел, переключатель) сохраняются и в встроенный, и в обычный профиль.
        var appProfiles = new AppSettings();
        appProfiles.ApplyProfile("Игры");
        appProfiles.Targets = new List<TargetRule>
        {
            new() { Process = "Spotify", Enabled = false, LevelPercent = 12, LimitPercent = 65 },
            new() { Process = "chrome", Enabled = true }
        };
        appProfiles.SaveProfilePreset(appProfiles.CaptureProfile("Игры", includeApps: true, includeSources: false));
        var builtInPreset = appProfiles.FindProfile("Игры");
        var builtInCaptured = builtInPreset is { Sources: null, Targets: [{ Process: "Spotify", Enabled: false, LevelPercent: 12, LimitPercent: 65 }, { Process: "chrome", Enabled: true }] }
                              && builtInPreset.HasTargets && !builtInPreset.HasSources && !appProfiles.IsProfileModified();

        // Нетронутый встроенный профиль сбрасывает чужие настройки приложений.
        appProfiles.ApplyProfile("Работа");
        var resetOnBuiltIn = appProfiles.Targets.All(t => t.Enabled && !t.LevelPercent.HasValue && !t.LimitPercent.HasValue);
        appProfiles.ApplyProfile("Игры");
        var reapplyBuiltIn = appProfiles.Targets is [{ Process: "Spotify", Enabled: false, LevelPercent: 12, LimitPercent: 65 }, { Process: "chrome", Enabled: true }];
        appProfiles.Targets[0].LevelPercent = 20;
        var builtInModifiedByApps = appProfiles.IsProfileModified();

        // Обычный профиль тоже всегда запоминает приложения, даже без источников.
        appProfiles.Targets = new List<TargetRule> { new() { Process = "Spotify", Enabled = true, LevelPercent = 5, LimitPercent = 90 } };
        var customWithApps = appProfiles.CaptureProfile("Тихий", includeApps: true, includeSources: false);
        appProfiles.SaveProfilePreset(customWithApps);
        appProfiles.ApplyProfile("Ночь");
        var nightReset = appProfiles.Targets.All(t => t.Enabled && !t.LevelPercent.HasValue && !t.LimitPercent.HasValue);
        appProfiles.ApplyProfile("Тихий");
        var customApplied = appProfiles.Targets is [{ Process: "Spotify", Enabled: true, LevelPercent: 5, LimitPercent: 90 }]
                            && !appProfiles.IsProfileModified();
        appProfiles.Targets[0].LimitPercent = 70;
        var customModifiedByApps = appProfiles.IsProfileModified();
        failures += Check("108. Профили: свои настройки приложений сохраняются во встроенный и обычный",
            builtInCaptured && resetOnBuiltIn && reapplyBuiltIn && builtInModifiedByApps &&
            nightReset && customApplied && customModifiedByApps,
            "встроенный " + builtInCaptured + "/" + resetOnBuiltIn + "/" + reapplyBuiltIn + "/" + builtInModifiedByApps +
            ", обычный " + nightReset + "/" + customApplied + "/" + customModifiedByApps);

        // Смена профиля меняет предел (например, 15% -> 100%), но громкость должна ехать плавно,
        // а не прыгать мгновенно; после нескольких тиков предел доходит до цели.
        var limitFirst = AudioDuckingEngine.MoveVolumeLimit(float.NaN, 0.15f, 50);
        var limitUp = AudioDuckingEngine.MoveVolumeLimit(limitFirst, 1f, 50);
        var limitDown = AudioDuckingEngine.MoveVolumeLimit(1f, 0.15f, 50);
        var limitReached = limitFirst;
        var limitTicks = 0;
        while (limitReached < 0.9999f && limitTicks < 20)
        {
            limitReached = AudioDuckingEngine.MoveVolumeLimit(limitReached, 1f, 50);
            limitTicks++;
        }
        var limitSmooth = Math.Abs(limitFirst - 0.15f) < 0.0001f
                          && limitUp > limitFirst && limitUp < 0.9f
                          && limitDown < 1f && limitDown > 0.2f
                          && Math.Abs(limitReached - 1f) < 0.0001f && limitTicks is >= 4 and <= 12;
        failures += Check("109. Смена предела громкости при профиле плавная, без мгновенного скачка",
            limitSmooth,
            $"15->100: {limitFirst:F2}->{limitUp:F2}, 100->15: {limitDown:F2}, за {limitTicks} тиков до {limitReached:F2}");

        return failures;
    }

    private static int Simulate(VoiceGate gate, ref DateTime t, int tickMs, int minSignalMs, int dutyPercent, string pattern)
    {
        var fired = 0;
        foreach (var ch in pattern)
        {
            if (gate.Update(ch == '1', t, minSignalMs, dutyPercent)) fired++;
            t = t.AddMilliseconds(tickMs);
        }
        return fired;
    }

    // Покрытие перевода по исходникам: каждая русская строка интерфейса (литерал C# или текст XAML)
    // есть в словаре EN, и в словаре нет строк, которых больше нет в коде. Не интерфейс: комментарии,
    // строки с Log.*, имена процессов и пути в поиске иконок, суффикс имени импортированного профиля.
    private static readonly HashSet<string> NotUiFiles = new(StringComparer.OrdinalIgnoreCase) { "Loc.cs", "Log.cs", "AppIconLocator.cs", "AppVisuals.cs" };
    private static readonly HashSet<string> NotUiStrings = new(StringComparer.Ordinal) { " (мой)" };
    private static readonly Regex CsLiteral = new("\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

    private static int RunOnboardingTests()
    {
        var failures = 0;

        var parsed = StartupOptions.Parse(new[] { "--tray", "--lang", "ru", "--previous-version=0.4.0" });
        var eq = StartupOptions.Parse(new[] { "/lang=EN", "--previous-version", "1.2.3" });
        var bad = StartupOptions.Parse(new[] { "--lang=de", "--from-version=not-a-version" });
        var exit = StartupOptions.Parse(new[] { "--exit" });
        var auto = StartupOptions.Parse(new[] { "--auto-update", "--tray" });
        failures += Check("90. Аргументы запуска: язык, прошлая версия, трей и выход",
            parsed.Tray && !parsed.Exit && parsed.Language == "ru" && parsed.PreviousVersion == "0.4.0" &&
            eq.Language == "en" && eq.PreviousVersion == "1.2.3" &&
            bad.Language == null && bad.PreviousVersion == null && !bad.Tray &&
            !parsed.AutoUpdate && auto.AutoUpdate && auto.Tray && exit.Exit,
            "ru/0.4.0, en/1.2.3, мусор отброшен, auto-update");

        var detected = OnboardingCatalog.Detect(
            new[] { "Discord", "Telegram", "Zoom" },
            new[] { "Slack", "Discord" },
            p => p is "Discord" or "Telegram");
        var defaults = AppSettings.DefaultTargets();
        var changed = AppSettings.DefaultTargets();
        changed.RemoveAt(0);
        var targets = OnboardingCatalog.TargetsFrom(new[] { "Spotify", "chrome" });
        var tourTargets = OnboardingTour.Categories
            .SelectMany(category => category.Steps)
            .Where(step => step.Target != null)
            .Select(step => step.Target!)
            .ToList();
        var tourPanes = OnboardingTour.Categories.Select(category => category.Pane).ToList();
        var categoryStepsOk = OnboardingTour.Categories.All(category =>
            category.Steps.Count > 0 &&
            category.Steps.All(step => step.Pane == category.Pane &&
                                       step.Action != TourAction.None &&
                                       step.Target != null && !step.Center));
        failures += Check("91. Обучение: найденные приложения впереди ручных, шаги разделов ведут по реальным элементам",
            detected.SequenceEqual(new[] { "Discord", "Telegram", "Slack" }) &&
            OnboardingCatalog.IsDefaultTargets(defaults) && !OnboardingCatalog.IsDefaultTargets(changed) &&
            targets.Count == 2 && targets[0].Process == "Spotify" && targets[1].Process == "chrome" && targets[0].Enabled &&
            OnboardingTour.Categories.Count == 3 && categoryStepsOk &&
            OnboardingTour.Count >= 6 &&
            OnboardingTour.Welcome.Center && !OnboardingTour.Welcome.ShowCheck &&
            OnboardingTour.Done.Center && !OnboardingTour.Done.ShowCheck &&
            tourTargets.Count >= 4 &&
            tourTargets.Distinct(StringComparer.Ordinal).Count() >= 4 &&
            tourPanes.SequenceEqual(new[] { OnboardingTour.PaneTape, OnboardingTour.PaneApps, OnboardingTour.PaneSettings }),
            string.Join(", ", detected) + "; разделов " + OnboardingTour.Categories.Count +
            ", шагов " + OnboardingTour.Count);

        var settings = new AppSettings
        {
            Language = "auto",
            OnboardingCompleted = false,
            OnboardingStep = 3,
            LastRunVersion = "0.4.0",
            SeenVersion = "0.4.0"
        };
        var clone = settings.Clone();
        clone.SeenHints.Add("sources");
        failures += Check("92. Настройки обучения: шаг ограничен, копия не делит список подсказок",
            settings.OnboardingStep == 3 && settings.SeenHints.Count == 0 && clone.SeenHints.Count == 1,
            "шаг " + settings.OnboardingStep + " из " + OnboardingTour.Count);
        return failures;
    }

    private static int RunTrayMenuTests()
    {
        var failures = 0;
        var before = Loc.Language;
        try
        {
            Loc.SetLanguage(Loc.Russian);
            var s = new AppSettings();
            s.ApplyProfile("Работа");
            s.ManualDuckSeconds = 30;
            var listening = TrayMenuModelFactory.Build(s, false, EngineStatus.Listening, false, null);
            var forced = TrayMenuModelFactory.Build(s, false, EngineStatus.Ducking, true, "0.7.3");
            s.DuckLevelPercent = Math.Clamp(s.DuckLevelPercent + 5, 1, 99);
            var modified = TrayMenuModelFactory.Build(s, false, EngineStatus.Listening, false, null);
            var paused = TrayMenuModelFactory.Build(s, true, EngineStatus.Listening, false, null);
            var engineOff = TrayMenuModelFactory.Build(s, false, EngineStatus.Off, false, null);
            var deviceMissing = TrayMenuModelFactory.Build(s, false, EngineStatus.DeviceMissing, false, null);
            var sourceMissing = TrayMenuModelFactory.Build(s, false, EngineStatus.SourceMissing, false, null);
            s.ManualDuckSeconds = 0;
            var indefinite = TrayMenuModelFactory.Build(s, false, EngineStatus.Listening, false, null);
            s.Enabled = false;
            var disabled = TrayMenuModelFactory.Build(s, true, EngineStatus.Listening, true, null);
            var active = modified.Profiles.FirstOrDefault(p => p.IsActive);
            failures += Check("112. Меню трея: статус, питание, ручное приглушение, профили и обновление",
                listening.StatusKind == TrayMenuStatusKind.Listening &&
                listening.StatusText == "Слушает" &&
                listening.PowerActionText == "Выключить" &&
                listening.ForceDuckActionText == "Приглушить сейчас (30 с)" &&
                listening.UpdateText == null && listening.ProfileName == "Работа" &&
                forced.StatusKind == TrayMenuStatusKind.Ducking &&
                forced.StatusText == "Приглушает" &&
                forced.ForceDuckActionText == "Вернуть громкость" &&
                forced.UpdateText == "Доступно обновление 0.7.3" &&
                paused.StatusKind == TrayMenuStatusKind.Paused && paused.StatusText == "Пауза" &&
                paused.PowerActionText == "Включить" &&
                engineOff.StatusKind == TrayMenuStatusKind.Off && engineOff.StatusText == "Выключен" &&
                disabled.StatusKind == TrayMenuStatusKind.Off && disabled.StatusText == "Выключен" &&
                disabled.PowerActionText == "Включить" &&
                deviceMissing.StatusKind == TrayMenuStatusKind.Error && deviceMissing.StatusText == "Нет устройства" &&
                sourceMissing.StatusKind == TrayMenuStatusKind.Error && sourceMissing.StatusText == "Нет источника" &&
                indefinite.ForceDuckActionText == "Приглушить сейчас" &&
                active != null && active.IsActive && active.IsModified && active.ModifiedText == "изменён" &&
                listening.Profiles.Count >= 3 && listening.Profiles.Count(p => p.IsActive) == 1,
                $"{listening.StatusText}/{listening.PowerActionText}/{listening.ForceDuckActionText}; " +
                $"{forced.ForceDuckActionText}; {paused.StatusText}/{paused.PowerActionText}; " +
                $"{disabled.StatusText}/{disabled.PowerActionText}; профилей {listening.Profiles.Count}");

            var enabled = new AppSettings();
            var disabledSettings = new AppSettings { Enabled = false };
            var tooltipRu = new[]
            {
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.Listening),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.Ducking),
                TrayMenuModelFactory.Tooltip(enabled, true, EngineStatus.Ducking),
                TrayMenuModelFactory.Tooltip(disabledSettings, false, EngineStatus.Listening),
                TrayMenuModelFactory.Tooltip(disabledSettings, true, EngineStatus.Ducking),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.SourceMissing),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.DeviceMissing)
            };
            var tooltipRuOk = tooltipRu.SequenceEqual(new[]
            {
                "DuckTape: слушает", "DuckTape: приглушает", "DuckTape: пауза", "DuckTape: выключен",
                "DuckTape: выключен", "DuckTape: нет источника", "DuckTape: нет устройства"
            }) && tooltipRu.All(t => t.Length <= TrayMenuModelFactory.TooltipMaxLength);

            Loc.SetLanguage(Loc.English);
            var enListening = TrayMenuModelFactory.Build(enabled, false, EngineStatus.Listening, false, null);
            var enPaused = TrayMenuModelFactory.Build(enabled, true, EngineStatus.Listening, true, "0.7.3");
            var tooltipEn = new[]
            {
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.Listening),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.Ducking),
                TrayMenuModelFactory.Tooltip(enabled, true, EngineStatus.Listening),
                TrayMenuModelFactory.Tooltip(disabledSettings, false, EngineStatus.Listening),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.SourceMissing),
                TrayMenuModelFactory.Tooltip(enabled, false, EngineStatus.DeviceMissing)
            };
            var tooltipEnOk = tooltipEn.SequenceEqual(new[]
            {
                "DuckTape: listening", "DuckTape: ducking", "DuckTape: paused", "DuckTape: off",
                "DuckTape: source missing", "DuckTape: no output device"
            }) && tooltipEn.All(t => t.Length <= TrayMenuModelFactory.TooltipMaxLength);
            failures += Check("113. Трей: подсказка иконки отражает состояние и переводится",
                tooltipRuOk && tooltipEnOk &&
                enListening.StatusText == "Listening" && enListening.PowerActionText == "Turn off" &&
                enListening.ForceDuckActionText == "Duck now" &&
                enPaused.StatusText == "Pause" && enPaused.PowerActionText == "Turn on" &&
                enPaused.ForceDuckActionText == "Restore volume" &&
                enPaused.UpdateText == "Update 0.7.3 is available" &&
                TrayMenuModelFactory.ManualDuckText(30) == "Duck now (30 s)",
                string.Join(" | ", tooltipRu) + " / " + string.Join(" | ", tooltipEn));
        }
        finally
        {
            Loc.SetLanguage(before);
        }
        return failures;
    }

    private static int RunWhatsNewTests()
    {
        var failures = 0;
        var skipped = ReleaseNotes.UpdatesSince("0.2.0", "0.5.0");
        var one = ReleaseNotes.UpdatesSince("0.4.0", "0.5.0");
        var clean = ReleaseNotes.UpdatesSince("", "0.5.0");
        var same = ReleaseNotes.UpdatesSince("0.5.0", "0.5.0");
        var future = ReleaseNotes.UpdatesSince("0.5.1", "0.5.0");
        failures += Check("93. «Что нового» включает пропущенные версии и молчит после чистой установки",
            skipped.Count == 3 && skipped[0].Version == "0.5.0" && skipped[1].Version == "0.4.0" &&
            skipped[2].Version == "0.3.0" &&
            one.Count == 1 && one[0].Version == "0.5.0" &&
            clean.Count == 0 && same.Count == 0 && future.Count == 0 &&
            ReleaseNotes.CompareVersions("0.5", "0.5.0") == 0 &&
            ReleaseNotes.CompareVersions("0.10.0", "0.9.9") > 0 &&
            ReleaseNotes.OldestKnownVersion("0.5.0", "0.5.0", "0.4.0") == "0.4.0" &&
            ReleaseNotes.OldestKnownVersion(null, "0.4.0", "") == "0.4.0" &&
            ReleaseNotes.OldestKnownVersion("0.4.0", "0.5.0", "0.5.0") == "0.4.0" &&
            ReleaseNotes.OldestKnownVersion(null, "", "") == null &&
            ReleaseNotes.OldestKnownVersion("bad", "", "") == null &&
            ReleaseNotes.IsUpdate("0.4.0", "0.5.0") &&
            !ReleaseNotes.IsUpdate("0.5.0", "0.5.0") &&
            !ReleaseNotes.IsUpdate("0.6.0", "0.5.0") &&
            !ReleaseNotes.IsUpdate(null, "0.5.0") &&
            !ReleaseNotes.IsUpdate("bad", "0.5.0") &&
            ReleaseNotes.UpdatesSince(ReleaseNotes.OldestKnownVersion("0.5.0", "0.5.0", "0.4.0"), "0.5.0") is [ { Version: "0.5.0" } ],
            string.Join(", ", skipped.Select(n => n.Version)));

        var pointsOk = true;
        var missing = new List<string>();
        foreach (var note in ReleaseNotes.All)
        {
            if (note.Points.Count is < 3 or > 5) pointsOk = false;
            foreach (var point in note.Points)
                if (Loc.MissingTranslations(new[] { point }).Any()) missing.Add(point);
        }
        failures += Check("94. Заметки версий: 3–5 пунктов с переводом, точка гаснет после просмотра",
            pointsOk && missing.Count == 0 &&
            ReleaseNotes.HasUnseen("", "0.5.0") && ReleaseNotes.HasUnseen("0.4.0", "0.5.0") &&
            !ReleaseNotes.HasUnseen("0.5.0", "0.5.0") && !ReleaseNotes.HasUnseen("0.6.0", "0.5.0") &&
            ReleaseNotes.UpdatesSince("0.5.0", "0.6.0") is [ { Version: "0.6.0" } ] &&
            ReleaseNotes.HasUnseen("0.5.0", "0.6.0") && !ReleaseNotes.HasUnseen("0.6.0", "0.6.0"),
            "версий: " + ReleaseNotes.All.Count + ", без перевода: " + missing.Count);
        return failures;
    }

    private static int RunHintTests()
    {
        var failures = 0;
        var s = new AppSettings();
        var allFresh = Hints.All.All(id => !Hints.IsSeen(s, id));
        var first = Hints.MarkSeen(s, Hints.Tape);
        var duplicate = Hints.MarkSeen(s, " TAPE ");
        var caseInsensitive = Hints.IsSeen(s, "Tape");
        var otherStillNew = !Hints.IsSeen(s, Hints.Apps);
        var reset = Hints.Reset(s);
        var resetAgain = Hints.Reset(s);
        var freshAfterReset = Hints.All.All(id => !Hints.IsSeen(s, id));
        failures += Check("95. Подсказки помнятся по идентификатору урока и возвращаются кнопкой",
            allFresh && first && !duplicate && caseInsensitive && otherStillNew &&
            reset && !resetAgain && freshAfterReset && s.SeenHints.Count == 0,
            "ids: " + string.Join(", ", Hints.All));
        return failures;
    }

    private static int RunDuckPhraseTests()
    {
        var failures = 0;
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        var queue = new DuckPhraseQueue();
        var update = new DuckPhrase("update", DuckPhrasePriority.Update, "Обновить?",
            new[] { new DuckPhraseButton("Позже", "update-later"), new DuckPhraseButton("Обновить", "update-now", true) });
        var feedback = new DuckPhrase("feedback", DuckPhrasePriority.Feedback, "Отзыв?",
            new[] { new DuckPhraseButton("Оставить", "feedback-open", true) });
        var echo = new DuckPhrase("echo", DuckPhrasePriority.Echo, "Эхо?",
            new[] { new DuckPhraseButton("Включить", "echo-enable", true) });
        var hint = new DuckPhrase("hint-tape", DuckPhrasePriority.Hint, "Ползунок?",
            new[] { new DuckPhraseButton("Понятно", "hint-tape-ok", true) });
        var click = new DuckPhrase("click", DuckPhrasePriority.Click, "Йоу?", Lifetime: TimeSpan.FromSeconds(4));
        var eventPhrase = new DuckPhrase("event", DuckPhrasePriority.Event, "Я снова слушаю.", Lifetime: TimeSpan.FromSeconds(5));

        queue.Set(hint, now);
        queue.Set(feedback, now);
        var feedbackWins = ReferenceEquals(queue.Current, feedback);
        queue.Set(echo, now);
        queue.Set(update, now);
        var updateWins = ReferenceEquals(queue.Current, update);
        var duplicate = queue.Set(update, now);
        var duplicateKept = !duplicate && ReferenceEquals(queue.Current, update) && queue.NextExpiryUtc == null;
        queue.Set(click, now);
        var clickOverrides = ReferenceEquals(queue.Current, click) && queue.NextExpiryUtc == now.AddSeconds(4);
        var notExpiredYet = !queue.Prune(now.AddSeconds(3.9)) && ReferenceEquals(queue.Current, click);
        var expired = queue.Prune(now.AddSeconds(4));
        var updateBack = expired && ReferenceEquals(queue.Current, update);
        queue.Set(eventPhrase, now.AddSeconds(5));
        queue.Remove("update");
        queue.Remove("echo");
        queue.Remove("feedback");
        queue.Remove("hint-tape");
        var eventAfterRemovals = ReferenceEquals(queue.Current, eventPhrase) &&
                                 queue.NextExpiryUtc == now.AddSeconds(10);
        var eventGone = queue.Prune(now.AddSeconds(10)) && queue.Current == null && queue.NextExpiryUtc == null;
        failures += Check("128. Пузырь утки: приоритет, клик поверх на время, истечение и возврат к предложению",
            feedbackWins && updateWins && duplicateKept && clickOverrides && notExpiredYet && updateBack &&
            eventAfterRemovals && eventGone,
            "feedback=" + feedbackWins + ", update=" + updateWins + ", duplicate=" + duplicateKept +
            ", click=" + clickOverrides + ", return=" + updateBack + ", expiry=" + eventGone);

        var noAutoInstall = UpdatePolicy.ShouldAutoInstallSilently(false, false) == false &&
                            UpdatePolicy.ShouldDeferDownloadedInstall(false, false) &&
                            UpdatePolicy.ShouldShowDuckOffer(true, false);
        var autoHidden = UpdatePolicy.ShouldAutoInstallSilently(true, false) &&
                         !UpdatePolicy.ShouldDeferDownloadedInstall(true, false);
        var autoVisible = !UpdatePolicy.ShouldAutoInstallSilently(true, true) &&
                          UpdatePolicy.ShouldDeferDownloadedInstall(true, true);
        failures += Check("129. Обновления: тихая установка только при скрытом окне, открытое окно ждёт подтверждения",
            noAutoInstall && autoHidden && autoVisible,
            "no-auto=" + noAutoInstall + ", hidden=" + autoHidden + ", visible=" + autoVisible);
        return failures;
    }

    private static int RunInstallerLaunchArgsTests()
    {
        var failures = 0;
        var normal = DuckTape.Setup.LaunchArgs.Build(false, "ru", null);
        var update = DuckTape.Setup.LaunchArgs.Build(true, " en ", "0.3.0");
        var autoUpdate = DuckTape.Setup.LaunchArgs.Build(true, "ru", "0.3.0", true);
        var garbage = DuckTape.Setup.LaunchArgs.Build(false, "de", "bad;rm");
        var shortVersion = DuckTape.Setup.LaunchArgs.Build(false, null, " 0.4 ");
        failures += Check("96. Установщик передаёт приложению язык и прошлую версию",
            normal == "--lang ru" &&
            update == "--tray --lang en --previous-version 0.3.0" &&
            autoUpdate == "--tray --auto-update --lang ru --previous-version 0.3.0" &&
            garbage == "" &&
            shortVersion == "--previous-version 0.4",
            normal + " | " + update + " | " + autoUpdate + " | " + garbage + " | " + shortVersion);

        var parsed = DuckTape.Setup.StartupArgs.Parse(new[]
        {
            "/silent", "/relaunch", "/auto-update", "/dir", "\"C:\\Games\\Duck Tape\"", "/lang", "en",
            "/previous-version", "v0.5.0", "/noautostart", "/nodesktop", "/from-version=bad!"
        });
        failures += Check("99. Аргументы тихой установки: /relaunch, /previous-version и папка с пробелом",
            parsed.Silent && parsed.Relaunch && parsed.AutoUpdate && parsed.InstallDir == "C:\\Games\\Duck Tape" &&
            parsed.Language == "en" && parsed.PreviousVersion == "0.5.0" &&
            parsed.NoAutoStart && parsed.NoDesktop && !parsed.NoLaunch,
            string.Join(" ", new object?[]
            {
                parsed.Silent, parsed.Relaunch, parsed.AutoUpdate, parsed.InstallDir, parsed.Language,
                parsed.PreviousVersion, parsed.NoAutoStart, parsed.NoDesktop
            }));

        var managedParsed = DuckTape.Setup.StartupArgs.Parse(new[] { "/managed", "Choco" });
        var managedEquals = DuckTape.Setup.StartupArgs.Parse(new[] { "/managed=winget" });
        var managedInvalid = DuckTape.Setup.StartupArgs.Parse(new[] { "/managed", "bad;id" });
        failures += Check("99a. Установщик принимает /managed только с известным идентификатором менеджера",
            managedParsed.ManagedBy == "chocolatey" && managedEquals.ManagedBy == "winget" &&
            managedInvalid.ManagedBy == null && parsed.ManagedBy == null,
            string.Join(" ", new object?[] { managedParsed.ManagedBy, managedEquals.ManagedBy, managedInvalid.ManagedBy }));

        var autoArgs = DuckTape.Ui.UpdateInstaller.BuildArguments("C:\\Games\\Duck Tape", "ru", "0.7.0", true, true, true);
        var manualArgs = DuckTape.Ui.UpdateInstaller.BuildArguments("C:\\Games\\Duck Tape", "ru", "0.7.0", true, true);
        failures += Check("111. Автообновление помечает установщик и перезапуск, ручное — нет",
            autoArgs.Contains("/auto-update") && !manualArgs.Contains("/auto-update") &&
            autoArgs.Contains("/silent") && autoArgs.Contains("/relaunch") &&
            autoArgs.ToList().IndexOf("/auto-update") < autoArgs.ToList().IndexOf("/dir") &&
            manualArgs.ToList().IndexOf("/dir") == 2,
            string.Join(" ", autoArgs) + " | " + string.Join(" ", manualArgs));
        return failures;
    }

    private static string SignUpdateManifest(ECDsa key, string payloadJson)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var signature = key.SignData(payloadBytes, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var envelope = new
        {
            schema = UpdateFeed.CurrentSchema,
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signature)
        };
        return System.Text.Json.JsonSerializer.Serialize(envelope);
    }

    private static string PublicKeyBase64(ECDsa key) =>
        Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    private static int RunRestoreStateTests()
    {
        var failures = 0;
        var stableA = AudioDuckingEngine.CreateSessionKey("{endpoint}|#123|Spotify", "Spotify", 100, Array.Empty<string>());
        var stableB = AudioDuckingEngine.CreateSessionKey("{endpoint}|#123|Spotify", "Spotify", 100, new[] { stableA });
        var other = AudioDuckingEngine.CreateSessionKey("{endpoint}|#456|Spotify", "Spotify", 100, new[] { stableA });
        var fallbackTaken = new List<string>();
        var fallback1 = AudioDuckingEngine.CreateSessionKey("", "Spotify.exe", 100, fallbackTaken);
        fallbackTaken.Add(fallback1);
        var fallback2 = AudioDuckingEngine.CreateSessionKey(null, "Spotify", 100, fallbackTaken);
        failures += Check("116. Ключ аудиосессии стабилен и различает сессии одного процесса",
            stableA.StartsWith("session:", StringComparison.Ordinal) && stableA == stableB &&
            other != stableA && fallback1 == "Spotify:100" && fallback2 == "Spotify:100#2",
            stableA + " / " + other + " / " + fallback1 + " / " + fallback2);

        var sessions = new[]
        {
            new AudioDuckingEngine.SessionMatchCandidate("session:A", "Spotify", 100),
            new AudioDuckingEngine.SessionMatchCandidate("session:B", "Spotify", 200),
            new AudioDuckingEngine.SessionMatchCandidate("session:C", "Discord", 300),
            new AudioDuckingEngine.SessionMatchCandidate("session:D", "Spotify", 400)
        };
        var matched = new HashSet<int>();
        var exact = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "session:B", Process = "Spotify", Pid = 200 }, sessions, matched);
        matched.Add(exact);
        var samePid = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "legacy:spotify:100", Process = "Spotify", Pid = 100 }, sessions, matched);
        matched.Add(samePid);
        var otherProcessPid = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "legacy:spotify:999", Process = "spotify.exe", Pid = 999 }, sessions, matched);
        var missing = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "legacy:chrome:500", Process = "chrome", Pid = 500 }, sessions, matched);
        failures += Check("117. Исходная громкость возвращается по ключу сессии или процессу после перезапуска",
            exact == 1 && samePid == 0 && otherProcessPid == 3 && missing == -1,
            exact + " / " + samePid + " / " + otherProcessPid + " / " + missing);

        var ambiguousSessions = new[]
        {
            new AudioDuckingEngine.SessionMatchCandidate("Spotify:100", "Spotify", 100),
            new AudioDuckingEngine.SessionMatchCandidate("Spotify:100#2", "Spotify", 100)
        };
        var anotherPidSessions = new[]
        {
            new AudioDuckingEngine.SessionMatchCandidate("Spotify:100", "Spotify", 100),
            new AudioDuckingEngine.SessionMatchCandidate("Spotify:200", "Spotify", 200)
        };
        var ambiguousSamePid = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "legacy:spotify:100", Process = "Spotify", Pid = 100 },
            ambiguousSessions, new HashSet<int>());
        var ambiguousProcess = AudioDuckingEngine.FindOrphanMatch(
            new RestoreVolumeEntry { Key = "legacy:spotify:999", Process = "Spotify", Pid = 999 },
            anotherPidSessions, new HashSet<int>());
        failures += Check("127. При нескольких сессиях одного процесса без стабильного ключа громкость не угадывается",
            ambiguousSamePid == -1 && ambiguousProcess == -1,
            ambiguousSamePid + " / " + ambiguousProcess);

        SettingsStore.ClearRestorePoint();
        SettingsStore.WriteRestorePoint(new[]
        {
            new RestoreVolumeEntry { Key = "session:B", Process = "Spotify", Pid = 200, Volume = 0.8f,
                SavedAt = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero) }
        });
        var entries = SettingsStore.ReadRestoreEntries();
        var entryJson = File.Exists(SettingsStore.RestorePath) ? File.ReadAllText(SettingsStore.RestorePath) : "";
        SettingsStore.WriteRestorePoint(new Dictionary<string, float> { ["spotify:123"] = 0.65f });
        var legacy = SettingsStore.ReadRestoreEntries();
        var legacyBack = SettingsStore.ReadRestorePoint();
        SettingsStore.ClearRestorePoint();
        failures += Check("118. Точка восстановления хранит процесс, PID и время и читает старый формат",
            entries.Count == 1 && entries[0].Key == "session:B" && entries[0].Process == "Spotify" &&
            entries[0].Pid == 200 && Math.Abs(entries[0].Volume - 0.8f) < 0.001f &&
            entryJson.Replace(" ", "").Contains("\"Version\":2", StringComparison.Ordinal) &&
            legacy.Count == 1 && legacy[0].Key == "spotify:123" && legacy[0].Process == "spotify" &&
            legacy[0].Pid == 123 && Math.Abs(legacy[0].Volume - 0.65f) < 0.001f &&
            legacyBack.TryGetValue("spotify:123", out var legacyVolume) && Math.Abs(legacyVolume - 0.65f) < 0.001f &&
            !File.Exists(SettingsStore.RestorePath),
            "entries=" + entries.Count + ", legacy=" + legacy.Count);
        return failures;
    }

    private static int RunInstallManifestTests()
    {
        var failures = 0;
        var temp = Path.Combine(Path.GetTempPath(), "ducktape-install-test-" + Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(Path.GetTempPath(), "ducktape-outside-" + Guid.NewGuid().ToString("N") + ".txt");
        Directory.CreateDirectory(Path.Combine(temp, "nested"));
        try
        {
            File.WriteAllText(Path.Combine(temp, "DuckTape.exe"), "app");
            File.WriteAllText(Path.Combine(temp, "LICENSE"), "license");
            File.WriteAllText(Path.Combine(temp, "DuckTape.installed"), "DuckTape.exe\n");
            File.WriteAllText(Path.Combine(temp, "nested", "data.dll"), "data");
            File.WriteAllText(outside, "outside");

            var lines = new[]
            {
                "DuckTape.exe", "LICENSE", "nested\\data.dll", "../outside.txt", "..\\outside.txt",
                outside, "DuckTape.installed", "# comment", "/rooted", "C:\\Windows\\win.ini", "./nested/../DuckTape.exe"
            };
            var resolved = DuckTape.Install.InstallFiles.ResolveManifestFiles(temp, lines);
            var expected = new[]
            {
                Path.Combine(temp, "DuckTape.exe"),
                Path.Combine(temp, "LICENSE"),
                Path.Combine(temp, "nested", "data.dll")
            };
            var normalized = DuckTape.Install.InstallFiles.NormalizeRelative("nested\\data.dll") == "nested/data.dll" &&
                             DuckTape.Install.InstallFiles.NormalizeRelative("../outside.txt") == null &&
                             DuckTape.Install.InstallFiles.NormalizeRelative(outside) == null &&
                             DuckTape.Install.InstallFiles.NormalizeRelative(" ") == null;
            var resolvedOk = resolved.Count == expected.Length &&
                             expected.All(e => resolved.Any(r => string.Equals(r, e, StringComparison.OrdinalIgnoreCase)));
            var ownership = DuckTape.Install.InstallFiles.ManifestListsApp(new[] { "DuckTape.exe" }) &&
                            DuckTape.Install.InstallFiles.ManifestListsApp(new[] { "  DuckTape.exe  " }) &&
                            !DuckTape.Install.InstallFiles.ManifestListsApp(new[] { "DuckTape.installed" }) &&
                            !DuckTape.Install.InstallFiles.ManifestListsApp(new[] { "..\\DuckTape.exe" }) &&
                            !DuckTape.Install.InstallFiles.ManifestListsApp(Array.Empty<string>());
            failures += Check("121. Манифест установки: удаляются только свои файлы внутри папки",
                resolvedOk && normalized && ownership,
                "resolved=" + resolved.Count + ", normalized=" + normalized + ", ownership=" + ownership);

            var uninstaller = Path.Combine(temp, "DuckTapeUninstall.exe");
            var command = DuckTape.Install.InstallFiles.BuildDelayedCleanupCommand(temp, uninstaller);
            var safeCommand = command.Contains("del /f /q", StringComparison.Ordinal) &&
                              command.Contains("rmdir \"", StringComparison.Ordinal) &&
                              !command.Contains("rd /s", StringComparison.OrdinalIgnoreCase) &&
                              !command.Contains("/s /q", StringComparison.OrdinalIgnoreCase) &&
                              !command.Contains("*", StringComparison.Ordinal);
            var refusedQuotes = false;
            try
            {
                DuckTape.Install.InstallFiles.BuildDelayedCleanupCommand(temp + "\" & whoami", uninstaller);
            }
            catch (ArgumentException)
            {
                refusedQuotes = true;
            }
            failures += Check("122. Отложенная очистка удаляет только uninstaller и пустую папку",
                safeCommand && refusedQuotes, "safe=" + safeCommand + ", quotes=" + refusedQuotes);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
            try { File.Delete(outside); } catch { }
        }
        return failures;
    }

    private static int RunUpdateTests()
    {
        var failures = 0;
        var temp = Path.Combine(Path.GetTempPath(), "ducktape-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var testKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var testPublicKey = PublicKeyBase64(testKey);
            var payload = Encoding.UTF8.GetBytes("ducktape-setup-payload");
            var payloadHash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            var manifestUrl = "https://updates.test/update.json";
            var setupUrl = "https://github.com/Huivsky/DuckTape/releases/download/v0.6.0/DuckTape-Setup.exe";
            var payloadJson = """
                {"schema":1,"version":"v0.6.0","publishedAt":"2026-12-22T10:00:00Z",
                 "channel":"Stable",
                 "notes":{"ru":["Обзор","","Итоги"],"en":["First"," Second ",""]},
                 "setup":{"url":"SETUP_URL","size":PAYLOAD_SIZE,"sha256":"PAYLOAD_HASH"}}
                """
                .Replace("SETUP_URL", setupUrl)
                .Replace("PAYLOAD_SIZE", payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("PAYLOAD_HASH", payloadHash);
            var json = SignUpdateManifest(testKey, payloadJson);
            string Sign(string payload) => SignUpdateManifest(testKey, payload);
            var notSigned = payloadJson;

            var ok = UpdateFeed.TryParse(json, testPublicKey, out var manifest, out var error) && manifest != null;
            failures += Check("100. Подписанный манифест: схема, версия, заметки RU/EN и установщик",
                ok && error == null && manifest!.Schema == UpdateFeed.CurrentSchema &&
                manifest.Version == "0.6.0" && manifest.Channel == UpdateFeed.Channel &&
                manifest.PublishedAt == new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero) &&
                manifest.Notes.Ru.SequenceEqual(new[] { "Обзор", "Итоги" }) &&
                manifest.Notes.En.SequenceEqual(new[] { "First", "Second" }) &&
                manifest.NotesFor(false).SequenceEqual(manifest.Notes.Ru) &&
                manifest.NotesFor(true).SequenceEqual(manifest.Notes.En) &&
                manifest.Setup.Url == setupUrl && manifest.Setup.Size == payload.Length &&
                manifest.Setup.Sha256 == payloadHash &&
                UpdateFeed.IsAllowedSetupUrl(manifest) &&
                UpdateFeed.ReleasePageUrl("v0.6.0") == "https://github.com/Huivsky/DuckTape/releases/tag/v0.6.0" &&
                UpdateFeed.ManifestUrl == "https://github.com/Huivsky/DuckTape/releases/latest/download/update.json",
                error ?? "ok");

            var bad = new (string Json, string Error)[]
            {
                ("", "empty"),
                ("{", "json"),
                (json.Replace("\"schema\":1", "\"schema\":2"), "schema"),
                (Sign(payloadJson.Replace("\"schema\":1", "\"schema\":2")), "schema"),
                (Sign(payloadJson.Replace("\"v0.6.0\"", "\"bad\"")), "version"),
                (Sign(payloadJson.Replace("https://", "http://")), "setup-url"),
                (Sign(payloadJson.Replace(setupUrl, "https://evil.test/DuckTape-Setup.exe")), "setup-url"),
                (Sign(payloadJson.Replace("/v0.6.0/", "/v0.6.1/")), "setup-url"),
                (Sign(payloadJson.Replace(payloadHash, "abc")), "setup-sha256"),
                (Sign(payloadJson.Replace("\"size\":" + payload.Length, "\"size\":0")), "setup-size"),
                (Sign(payloadJson.Replace("[\"Обзор\",\"\",\"Итоги\"]", "[]")), "notes"),
                (Sign(payloadJson.Replace("\"channel\":\"Stable\"", "\"channel\":\" \"")), "channel"),
                (Sign(payloadJson.Replace("\"publishedAt\":\"2026-12-22T10:00:00Z\",", "")), "published")
            };
            var rejected = bad.All(entry => !UpdateFeed.TryParse(entry.Json, testPublicKey, out _, out var err) && err == entry.Error);
            var details = string.Join(", ", bad.Select(entry =>
                entry.Error + "=" + (UpdateFeed.TryParse(entry.Json, testPublicKey, out _, out var err) ? "ok" : err)));
            failures += Check("101. Манифест отклоняет неверную схему, ссылку, размер и заметки",
                rejected, details);

            using var wrongKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var wrongKeyJson = SignUpdateManifest(wrongKey, payloadJson);
            var unsignedAccepted = !UpdateFeed.TryParse(notSigned, testPublicKey, out _, out var unsignedError) && unsignedError == "signature";
            var wrongKeyAccepted = !UpdateFeed.TryParse(wrongKeyJson, testPublicKey, out _, out var wrongKeyError) && wrongKeyError == "signature";
            var brokenAccepted = !UpdateFeed.TryParse(json.Replace("\"signature\":\"", "\"signature\":\"A"), testPublicKey, out _, out var brokenSignatureError) &&
                                 brokenSignatureError == "signature";
            var pinnedAccepted = !UpdateFeed.TryParse(json, out _, out var pinnedError) && pinnedError == "signature";
            var signatureRejected = unsignedAccepted && wrongKeyAccepted && brokenAccepted && pinnedAccepted;
            failures += Check("114. Подпись манифеста: старый формат, чужой ключ и правка отклоняются",
                signatureRejected,
                (unsignedError ?? "ok") + " / " + (wrongKeyError ?? "ok") + " / " +
                (brokenSignatureError ?? "ok") + " / " + (pinnedError ?? "ok"));

            var flatFields = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(payloadJson)!;
            var hybridFields = new Dictionary<string, object?>();
            foreach (var field in flatFields) hybridFields[field.Key] = field.Value;
            var hybridPayloadBytes = Encoding.UTF8.GetBytes(payloadJson);
            var hybridSignature = testKey.SignData(hybridPayloadBytes, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            hybridFields["payload"] = Convert.ToBase64String(hybridPayloadBytes);
            hybridFields["signature"] = Convert.ToBase64String(hybridSignature);
            var hybridJson = System.Text.Json.JsonSerializer.Serialize(hybridFields);
            var hybridSignedOk = UpdateFeed.TryParse(hybridJson, testPublicKey, out var hybridManifest, out var hybridError) &&
                                 hybridManifest?.Version == "0.6.0" &&
                                 hybridManifest.Setup.Url == setupUrl &&
                                 hybridManifest.Setup.Sha256 == payloadHash;
            var legacyJsonOptions = new System.Text.Json.JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                AllowTrailingCommas = true,
                ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip
            };
            var legacyManifest = System.Text.Json.JsonSerializer.Deserialize<UpdateManifest>(hybridJson, legacyJsonOptions);
            var legacyVersion = (legacyManifest?.Version ?? "").Trim().TrimStart('v', 'V');
            var legacyOk = legacyManifest != null &&
                           legacyManifest.Schema == UpdateFeed.CurrentSchema &&
                           legacyVersion == "0.6.0" &&
                           legacyManifest.Channel == "Stable" &&
                           legacyManifest.PublishedAt == new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero) &&
                           legacyManifest.Notes.Ru.Count == 3 &&
                           legacyManifest.Notes.En.Count == 3 &&
                           legacyManifest.Setup.Url == setupUrl &&
                           legacyManifest.Setup.Size == payload.Length &&
                           legacyManifest.Setup.Sha256 == payloadHash;
            failures += Check("123. Гибридный update.json: подпись для новых версий и поля для 0.7.2 и 0.7.3",
                hybridSignedOk && legacyOk,
                (hybridError ?? "ok") + " / legacy=" + legacyOk);

            var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
            var beta = new UpdateManifest
            {
                Schema = 1, Version = "0.6.0", Channel = "beta", PublishedAt = manifest!.PublishedAt,
                Notes = manifest.Notes, Setup = manifest.Setup
            };
            failures += Check("102. Каналы, пропуск и ручная проверка обновлений",
                ok && UpdateFeed.IsNewer(manifest, "0.5.0") && !UpdateFeed.IsNewer(manifest, "0.6.0") &&
                !UpdateFeed.IsNewer(manifest, "0.6.1") &&
                UpdateFeed.ShouldOffer(manifest, "0.5.0", "0.6.0", manual: false) == false &&
                UpdateFeed.ShouldOffer(manifest, "0.5.0", "0.6.0", manual: true) &&
                UpdateFeed.ShouldOffer(manifest, "0.5.0", "", manual: true) &&
                !UpdateFeed.ShouldOffer(manifest, "0.6.0", "", manual: true) &&
                !UpdateFeed.ShouldOffer(beta, "0.5.0", "", manual: true) &&
                UpdateFeed.IsCheckDue("", now) && UpdateFeed.IsCheckDue("bad", now) &&
                !UpdateFeed.IsCheckDue("2026-12-22T00:00:00Z", now) &&
                UpdateFeed.IsCheckDue("2026-12-21T11:00:00Z", now) &&
                UpdateFeed.ErrorRetryInterval > TimeSpan.Zero &&
                UpdateFeed.ErrorRetryInterval < UpdateFeed.CheckInterval,
                "0.5.0 -> 0.6.0, 25 ч");

            var file = Path.Combine(temp, "downloaded.bin");
            File.WriteAllBytes(file, payload);
            var verifyOk = UpdateFeed.VerifyFile(file, payload.Length, payloadHash, out var verifyError);
            var wrongSize = UpdateFeed.VerifyFile(file, payload.Length + 1, payloadHash, out var sizeError);
            var wrongSha = UpdateFeed.VerifyFile(file, payload.Length, new string('0', 64), out var shaError);
            var missing = UpdateFeed.VerifyFile(Path.Combine(temp, "missing.bin"), payload.Length, payloadHash, out var missingError);
            failures += Check("103. Проверка файла: размер, SHA-256 и отсутствие файла",
                verifyOk && verifyError == null && !wrongSize && sizeError == "size" &&
                !wrongSha && shaError == "sha256" && !missing && missingError == "missing",
                (verifyError ?? "ok") + " / " + sizeError + " / " + shaError + " / " + missingError);

            if (ok && manifest != null)
            {
                StubHandler Make(string? body = null)
                {
                    var limited = Encoding.UTF8.GetBytes(body ?? "ducktape-setup-payload");
                    var routes = new Dictionary<string, Func<HttpResponseMessage>>
                    {
                        [manifestUrl] = () => new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(json, Encoding.UTF8, "application/json")
                        },
                        [setupUrl] = () => new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(limited)
                        }
                    };
                    return new StubHandler(routes);
                }

                var exe = Path.Combine(temp, "portable", "DuckTape.exe");
                var handler = Make();
                using var service = new UpdateService("0.5.0", exe, manifestUrl, Path.Combine(temp, "updates"), handler, testPublicKey);
                var changes = 0;
                service.AvailableChanged += () => changes++;

                var skippedResult = service.CheckAsync(manual: false, "0.6.0", CancellationToken.None).GetAwaiter().GetResult();
                var skippedHidden = skippedResult.Status == UpdateCheckStatus.Skipped && service.Available == null &&
                                    skippedResult.Manifest?.Version == "0.6.0" && changes == 0;
                var availableResult = service.CheckAsync(manual: false, "", CancellationToken.None).GetAwaiter().GetResult();
                var shown = availableResult.Status == UpdateCheckStatus.Available && service.Available != null &&
                            changes == 1;
                var download = service.DownloadAsync(manifest, null, CancellationToken.None).GetAwaiter().GetResult();
                var downloadedPath = service.SetupPath(manifest);
                var downloadOk = download.Ok && download.Path == downloadedPath &&
                                 File.Exists(downloadedPath) &&
                                 File.ReadAllBytes(downloadedPath).SequenceEqual(payload);
                var requestsAfterDownload = handler.Requests;
                var cached = service.DownloadAsync(manifest, null, CancellationToken.None).GetAwaiter().GetResult();
                var cachedOk = cached.Ok && handler.Requests == requestsAfterDownload;

                using var current = new UpdateService("0.6.0", exe, manifestUrl, Path.Combine(temp, "updates"), Make(), testPublicKey);
                var upToDate = current.CheckAsync(manual: true, "", CancellationToken.None).GetAwaiter().GetResult();
                failures += Check("104. Сервис обновлений: проверка, пропуск, загрузка кэша и новая установка",
                    skippedHidden && shown && downloadOk && cachedOk &&
                    upToDate.Status == UpdateCheckStatus.UpToDate && current.Available == null,
                    skippedResult.Status + " / " + availableResult.Status + " / " + download.Error + " / " + upToDate.Status);

                var cacheFile = Path.Combine(temp, "update.json");
                var cacheSaved = File.Exists(cacheFile) && File.ReadAllText(cacheFile) == json &&
                                 service.ManifestCachePath == cacheFile;
                using var noManifest = new UpdateService("0.5.0", exe, manifestUrl,
                    Path.Combine(temp, "empty-cache", "updates"),
                    new StubHandler(new Dictionary<string, Func<HttpResponseMessage>>()), testPublicKey);
                var noManifestResult = noManifest.CheckAsync(manual: true, "", CancellationToken.None).GetAwaiter().GetResult();
                using var offline = new UpdateService("0.5.0", exe, manifestUrl, Path.Combine(temp, "updates"),
                    new StubHandler(new Dictionary<string, Func<HttpResponseMessage>>()), testPublicKey);
                var offlineResult = offline.CheckAsync(manual: true, "", CancellationToken.None).GetAwaiter().GetResult();
                failures += Check("107. update.json кэшируется и читается офлайн; без сети и кэша ошибка",
                    cacheSaved && noManifestResult.Status == UpdateCheckStatus.Error &&
                    noManifestResult.Error == "http-404" && !File.Exists(noManifest.ManifestCachePath) &&
                    offlineResult.Status == UpdateCheckStatus.Available &&
                    offlineResult.Manifest?.Version == "0.6.0" && offline.Available != null,
                    "cache=" + cacheSaved + " / " + noManifestResult.Error + " / " + offlineResult.Status);

                var restoreRoot = Path.Combine(temp, "restore", "updates");
                using var restoreSeed = new UpdateService("0.5.0", exe, manifestUrl, restoreRoot, Make(), testPublicKey);
                var seedResult = restoreSeed.CheckAsync(manual: false, "", CancellationToken.None).GetAwaiter().GetResult();
                using var restored = new UpdateService("0.5.0", exe, manifestUrl, restoreRoot,
                    new StubHandler(new Dictionary<string, Func<HttpResponseMessage>>()), testPublicKey);
                var restoredOk = restored.RestoreAvailable("") && restored.Available?.Version == "0.6.0";
                using var skippedRestore = new UpdateService("0.5.0", exe, manifestUrl, restoreRoot, Make(), testPublicKey);
                var skippedRestoreOk = !skippedRestore.RestoreAvailable("0.6.0") && skippedRestore.Available == null;
                using var currentRestore = new UpdateService("0.6.0", exe, manifestUrl, restoreRoot, Make(), testPublicKey);
                var currentRestoreOk = !currentRestore.RestoreAvailable("") && currentRestore.Available == null;
                failures += Check("110. Доступное обновление восстанавливается после перезапуска; пропущенное и старое - нет",
                    seedResult.Status == UpdateCheckStatus.Available && restoredOk && skippedRestoreOk && currentRestoreOk,
                    seedResult.Status + " / " + restoredOk + " / " + skippedRestoreOk + " / " + currentRestoreOk);

                var tamperedRoot = Path.Combine(temp, "tampered");
                using var tampered = new UpdateService("0.5.0", exe, manifestUrl, tamperedRoot, Make("ducktape-setup-payloaX"), testPublicKey);
                var tamperedResult = tampered.DownloadAsync(manifest, null, CancellationToken.None).GetAwaiter().GetResult();
                var tamperedPath = tampered.SetupPath(manifest);
                failures += Check("105. Подмена установщика: SHA-256 не совпал, файл удалён",
                    !tamperedResult.Ok && tamperedResult.Error == "sha256" &&
                    !File.Exists(tamperedPath) && !File.Exists(tamperedPath + ".part"),
                    tamperedResult.Error ?? "ok");

                var evilManifest = new UpdateManifest
                {
                    Schema = manifest.Schema, Version = manifest.Version, Channel = manifest.Channel,
                    PublishedAt = manifest.PublishedAt, Notes = manifest.Notes,
                    Setup = new UpdateSetup
                    {
                        Url = "https://evil.test/DuckTape-Setup.exe", Size = manifest.Setup.Size, Sha256 = manifest.Setup.Sha256
                    }
                };
                using var urlService = new UpdateService("0.5.0", exe, manifestUrl, Path.Combine(temp, "bad-url"), Make(), testPublicKey);
                var urlResult = urlService.DownloadAsync(evilManifest, null, CancellationToken.None).GetAwaiter().GetResult();
                failures += Check("115. Загрузка отклоняет установщик не из релиза этого репозитория",
                    !urlResult.Ok && urlResult.Error == "setup-url" && !File.Exists(urlService.SetupPath(evilManifest)),
                    urlResult.Error ?? "ok");

                var timeoutRoot = Path.Combine(temp, "timeout-parent", "updates");
                using var stalling = new UpdateService("0.5.0", exe, manifestUrl, timeoutRoot, new StallingHandler(),
                    testPublicKey, TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(3));
                var started = Environment.TickCount64;
                var manifestTimeout = stalling.CheckAsync(manual: true, "", CancellationToken.None).GetAwaiter().GetResult();
                var downloadTimeout = stalling.DownloadAsync(manifest, null, CancellationToken.None).GetAwaiter().GetResult();
                var timeoutPath = stalling.SetupPath(manifest);
                var elapsed = Environment.TickCount64 - started;
                failures += Check("124. Зависшее чтение манифеста и установщика прерывается по таймауту",
                    manifestTimeout.Status == UpdateCheckStatus.Error && manifestTimeout.Error == "timeout" &&
                    !downloadTimeout.Ok && downloadTimeout.Error == "timeout" &&
                    !File.Exists(timeoutPath) && !File.Exists(timeoutPath + ".part") && elapsed < 2500,
                    (manifestTimeout.Error ?? manifestTimeout.Status.ToString()) + " / " +
                    (downloadTimeout.Error ?? "ok") + " / " + elapsed + " мс");

                var cleanupRoot = Path.Combine(temp, "cleanup-updates");
                Directory.CreateDirectory(Path.Combine(cleanupRoot, "0.7.0"));
                Directory.CreateDirectory(Path.Combine(cleanupRoot, "0.7.1"));
                Directory.CreateDirectory(Path.Combine(cleanupRoot, "0.7.4"));
                Directory.CreateDirectory(Path.Combine(cleanupRoot, "keep-me"));
                File.WriteAllText(Path.Combine(cleanupRoot, "0.7.0", UpdateFeed.SetupFileName), "old");
                File.WriteAllText(Path.Combine(cleanupRoot, "0.7.0", UpdateFeed.SetupFileName + ".part"), "old");
                File.WriteAllText(Path.Combine(cleanupRoot, "0.7.1", UpdateFeed.SetupFileName), "old");
                File.WriteAllText(Path.Combine(cleanupRoot, "0.7.4", UpdateFeed.SetupFileName), "current");
                File.WriteAllText(Path.Combine(cleanupRoot, "0.7.4", UpdateFeed.SetupFileName + ".part"), "active");
                File.WriteAllText(Path.Combine(cleanupRoot, "keep-me", "note.txt"), "keep");
                using var cleanupService = new UpdateService("0.5.0", exe, manifestUrl, cleanupRoot);
                var removed = cleanupService.CleanupOldDownloads("0.7.4");
                var keptCurrent = File.Exists(Path.Combine(cleanupRoot, "0.7.4", UpdateFeed.SetupFileName)) &&
                                  File.Exists(Path.Combine(cleanupRoot, "0.7.4", UpdateFeed.SetupFileName + ".part"));
                var removedOld = !Directory.Exists(Path.Combine(cleanupRoot, "0.7.0")) &&
                                 !Directory.Exists(Path.Combine(cleanupRoot, "0.7.1")) &&
                                 File.Exists(Path.Combine(cleanupRoot, "keep-me", "note.txt"));
                var removedCurrent = cleanupService.CleanupOldDownloads(null);
                var allGone = removedOld && !Directory.Exists(Path.Combine(cleanupRoot, "0.7.4")) &&
                               File.Exists(Path.Combine(cleanupRoot, "keep-me", "note.txt"));
                failures += Check("125. Старые установщики удаляются, актуальная версия и посторонние папки сохраняются",
                    removed == 2 && keptCurrent && removedOld && removedCurrent == 1 && allGone,
                    "удалено=" + removed + "/" + removedCurrent + ", текущая=" + keptCurrent + ", старые=" + removedOld);
            }

            var portableDir = Path.Combine(temp, "portable");
            Directory.CreateDirectory(portableDir);
            var portableExe = Path.Combine(portableDir, "DuckTape.exe");
            File.WriteAllBytes(portableExe, Array.Empty<byte>());
            var detectedPortable = !UpdateInstaller.IsInstalledCopy(portableExe);
            File.WriteAllBytes(Path.Combine(portableDir, UpdateInstaller.UninstallerName), Array.Empty<byte>());
            var detectedInstalled = UpdateInstaller.IsInstalledCopy(portableExe);

            var managedDir = Path.Combine(temp, "managed");
            Directory.CreateDirectory(managedDir);
            var managedExe = Path.Combine(managedDir, "DuckTape.exe");
            File.WriteAllBytes(managedExe, Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(managedDir, UpdateInstaller.UninstallerName), Array.Empty<byte>());
            File.WriteAllText(Path.Combine(managedDir, UpdateInstaller.ManagedMarkerName), " Scoop \r\n");
            using var managedService = new UpdateService("0.5.0", managedExe, manifestUrl,
                Path.Combine(temp, "managed-updates"));
            var managedDetected = UpdateInstaller.GetManagedBy(managedExe) == "scoop" &&
                                  UpdateInstaller.IsManagedCopy(managedExe) &&
                                  UpdateInstaller.GetManagedBy(portableExe) == null &&
                                  UpdateInstaller.GetManagedBy(null) == null &&
                                  managedService.IsManagedCopy && !managedService.CanSelfUpdate &&
                                  UpdateInstaller.ManagedUpdateCommand("scoop") == "scoop update ducktape" &&
                                  UpdateInstaller.ManagedUpdateCommand("winget") == "winget upgrade Hoovsky.DuckTape" &&
                                  UpdateInstaller.ManagedUpdateCommand("choco") == "choco upgrade ducktape";
            failures += Check("106. Portable-копия определяется по отсутствию установщика, managed не обновляется сама",
                detectedPortable && detectedInstalled && managedDetected &&
                !UpdateInstaller.IsInstalledCopy(null) && !UpdateInstaller.IsInstalledCopy(""),
                "portable=" + detectedPortable + ", installed=" + detectedInstalled + ", managed=" + managedDetected);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
        return failures;
    }
    private static int RunLocalizationCoverageTests()
    {
        var failures = 0;
        var src = FindSourceRoot();
        if (src == null)
        {
            failures += Check("54. Все русские строки интерфейса переведены", false, "не найдена папка src\\DuckTape");
            failures += Check("55. В словаре нет неиспользуемых переводов", false, "не найдена папка src\\DuckTape");
            return failures;
        }

        var ui = new Dictionary<string, string>(StringComparer.Ordinal); // строка → где встретилась
        var quoted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            if (rel.StartsWith("bin" + Path.DirectorySeparatorChar) || rel.StartsWith("obj" + Path.DirectorySeparatorChar)) continue;
            var name = Path.GetFileName(file);
            if (name.Equals("Loc.cs", StringComparison.OrdinalIgnoreCase)) continue;

            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                var lineNo = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNo++;
                    var trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//")) continue;
                    foreach (Match m in CsLiteral.Matches(line))
                    {
                        var s = UnescapeCs(m.Groups[1].Value);
                        quoted.Add(s);
                        if (!HasCyrillic(s) || line.Contains("Log.") || NotUiFiles.Contains(name) || NotUiStrings.Contains(s)) continue;
                        ui.TryAdd(s, rel + ":" + lineNo);
                    }
                }
            }
            else if (file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                var doc = XDocument.Load(file, LoadOptions.SetLineInfo);
                foreach (var a in doc.Descendants().Attributes())
                {
                    quoted.Add(a.Value);
                    if (HasCyrillic(a.Value)) ui.TryAdd(a.Value, rel + ":" + ((System.Xml.IXmlLineInfo)a).LineNumber);
                }
                foreach (var t in doc.DescendantNodes().OfType<XText>().Where(t => t is not XCData))
                {
                    var v = t.Value.Trim();
                    quoted.Add(v);
                    if (HasCyrillic(v)) ui.TryAdd(v, rel + ":" + ((System.Xml.IXmlLineInfo)t).LineNumber);
                }
            }
        }

        var missing = Loc.MissingTranslations(ui.Keys).Select(s => ui[s] + " «" + s + "»").ToList();
        failures += Check("54. Все русские строки интерфейса переведены", missing.Count == 0,
            missing.Count == 0 ? "строк: " + ui.Count : missing.Count + " без перевода: " + string.Join("; ", missing.Take(8)));

        var unused = Loc.Keys.Where(k => !quoted.Contains(k)).ToList();
        failures += Check("55. В словаре нет неиспользуемых переводов", unused.Count == 0,
            unused.Count == 0 ? "ключей: " + Loc.Keys.Count() : unused.Count + " лишних: " + string.Join("; ", unused.Take(8)));
        return failures;
    }

    private static string? FindSourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var src = Path.Combine(dir.FullName, "src", "DuckTape");
            if (File.Exists(Path.Combine(dir.FullName, "DuckTape.slnx")) && Directory.Exists(src)) return src;
        }
        return null;
    }

    private static bool HasCyrillic(string s)
    {
        foreach (var c in s) if (c >= '\u0400' && c <= '\u04FF') return true;
        return false;
    }

    private static string UnescapeCs(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
            var c = s[++i];
            sb.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => c });
        }
        return sb.ToString();
    }

    private static int Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " -> " + detail : ""));
        return ok ? 0 : 1;
    }

    private static string Pct(float v) => Math.Round(v * 100) + "%";

    private static AudioSessionControl? FindSession(int pid)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            try
            {
                if (sessions[i].GetProcessID == (uint)pid) return sessions[i];
            }
            catch { }
        }
        return null;
    }

    private static void WriteSilentWav(string path, int seconds)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
        var buffer = new byte[44100 * 4];
        for (var i = 0; i < seconds; i++) writer.Write(buffer, 0, buffer.Length);
    }
}

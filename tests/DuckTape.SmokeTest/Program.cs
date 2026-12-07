using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DuckTape.Audio;
using DuckTape.Settings;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DuckTape.SmokeTest;

// Беззвучная проверка движка на реальных аудиосессиях Windows.
// Источник: этот процесс (тишина через WASAPI, порог 0).
// Цель: дочерний powershell.exe, который крутит беззвучный WAV.
// Ничего слышимого не воспроизводится; громкость цели возвращается в конце.
internal static class Program
{
    private static int Main()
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
                return 2;
            }

            childOriginal = childSession.SimpleAudioVolume.Volume;
            childSession.SimpleAudioVolume.Volume = 0.80f;
            Console.WriteLine("Цель: powershell pid " + child.Id + ", исходная громкость " + Pct(childOriginal.Value) + ", на время теста 80%");

            var store = new SettingsStore();
            var self = Process.GetCurrentProcess().ProcessName;
            store.Current.SourceProcess = self;
            store.Current.ThresholdPercent = 0;
            store.Current.MinSignalMs = 0;
            store.Current.DuckLevelPercent = 20;
            store.Current.AttackMs = 120;
            store.Current.ReleaseMs = 300;
            store.Current.HoldMs = 300;
            store.Current.Targets.Clear();
            store.Current.Targets.Add(new TargetRule { Process = "powershell", Enabled = true });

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
            engine = new AudioDuckingEngine(store2);
            engine.Start();
            Thread.Sleep(1500);
            var afterCrash = childSession.SimpleAudioVolume.Volume;
            failures += Check("8. Восстановление после сбоя к 80%", Math.Abs(afterCrash - 0.80f) < 0.02f, Pct(afterCrash));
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

        Console.WriteLine(failures == 0 ? "RESULT: OK" : "RESULT: FAILED (" + failures + ")");
        return failures == 0 ? 0 : 1;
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

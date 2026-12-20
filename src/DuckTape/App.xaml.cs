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
using System.Linq;
using System.Threading;
using System.Windows;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Tray;
using DuckTape.Ui;

namespace DuckTape;

public partial class App : Application
{
    private const string ExitEventName = "DuckTape.ExitRequest.v1";

    private Mutex? _singleInstance;
    private EventWaitHandle? _exitSignal;
    private RegisteredWaitHandle? _exitWait;
    private TrayIconHost? _tray;
    private GlobalHotkeys? _hotkeys;
    private ProfileAutoSwitcher? _autoSwitcher;
    private bool _onboardingOpen;

    public static SettingsStore Store { get; private set; } = new SettingsStore();
    public static AudioDuckingEngine? Engine { get; private set; }
    public static bool IsExiting { get; private set; }

    /// <summary>Ошибки последней регистрации горячих клавиш по привязкам, их показывают карточки в «Настройках».</summary>
    public static System.Collections.Generic.IReadOnlyDictionary<HotkeyBinding, string> LastHotkeyErrors { get; private set; } =
        new System.Collections.Generic.Dictionary<HotkeyBinding, string>();

    private static App? Instance => Current as App;

    /// <summary>
    /// Пока пользователь записывает новое сочетание, глобальные клавиши сняты: иначе нажатие уже
    /// занятой DuckTape комбинации ушло бы в WM_HOTKEY и не дошло до окна.
    /// </summary>
    public static void SuspendHotkeys(bool suspend)
    {
        var app = Instance;
        if (app?._hotkeys == null) return;
        if (suspend) app._hotkeys.UnregisterAll();
        else app.ApplyHotkeys();
    }

    public static void RequestExit()
    {
        IsExiting = true;
        Current?.Shutdown();
    }

    private static void LogFatal(string stage, Exception ex)
    {
        Log.Warn("fatal." + stage, ex);
        try
        {
            var dir = SettingsStore.Folder;
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                DateTime.Now.ToString("s") + " [" + stage + "] " + ex + Environment.NewLine);
        }
        catch { /* crash.log служит последним рубежом, писать ошибку логирования уже некуда */ }
    }

    private static bool SignalRunningInstanceExit()
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ExitEventName);
            return signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("app.exitRequest", ex);
            return false;
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = StartupOptions.Parse(e.Args);

        // Установщик и обслуживающие скрипты просят уже работающую копию выйти штатно:
        // движок вернёт громкость, сохранит настройки и удалит restore point.
        if (options.Exit)
        {
            Shutdown(SignalRunningInstanceExit() ? 0 : 1);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogFatal("domain", ex);
        };

        try
        {
            StartupCore(options);
        }
        catch (Exception ex)
        {
            LogFatal("startup", ex);
            MessageBox.Show(Loc.T("DuckTape не смог запуститься: ") + Loc.T(ex.Message), "DuckTape", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>Идентификатор приложения для панели задач и доков: окна DuckTape группируются под одной иконкой.</summary>
    public const string AppUserModelId = "Hoovsky.DuckTape";

    private void StartupCore(StartupOptions options)
    {
        // До создания любых окон, иначе Windows успеет привязать их к неявному ID процесса.
        try { SetCurrentProcessExplicitAppUserModelID(AppUserModelId); }
        catch (Exception ex) { Log.Warn("app.aumid", ex); }

        _singleInstance = new Mutex(true, "DuckTape.SingleInstance.v1", out var created);
        if (!created)
        {
            MessageBox.Show(Loc.T("DuckTape уже запущен. Он работает в трее."), "DuckTape", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName, out _);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitSignal, (_, timedOut) =>
            {
                if (timedOut) return;
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!IsExiting) RequestExit();
                    }));
                }
                catch (Exception ex) { Log.Warn("app.exitSignal", ex); }
            }, null, Timeout.Infinite, false);
        }
        catch (Exception ex)
        {
            Log.Warn("app.exitSignal", ex);
            _exitWait?.Unregister(null);
            _exitWait = null;
            _exitSignal?.Dispose();
            _exitSignal = null;
        }

        Store.Load();
        // Язык из установщика действует, пока пользователь не выбрал язык вручную в приложении.
        if (options.Language != null &&
            string.Equals(Store.Current.Language ?? "auto", "auto", StringComparison.OrdinalIgnoreCase))
            Store.Current.Language = options.Language;
        Store.Current.AutoStart = AutoStart.IsEnabled();
        Loc.SetLanguage(Store.Current.Language);

        Engine = new AudioDuckingEngine(Store);
        Engine.Start();

        // До создания главного окна: футер «Настроек» сразу видит, нужна ли янтарная точка.
        // Первый запуск с чистыми настройками: подставить найденные приложения в мастер.
        var preselectDetected = !Store.Current.OnboardingCompleted && string.IsNullOrEmpty(Store.Current.LastRunVersion);
        // Прошлая версия приходит от установщика; без неё остаётся прежнее значение из настроек.
        var previousVersion = options.PreviousVersion ?? Store.Current.LastRunVersion;
        var isCleanInstall = string.IsNullOrWhiteSpace(previousVersion);
        var newReleases = isCleanInstall
            ? Array.Empty<ReleaseNote>()
            : ReleaseNotes.UpdatesSince(previousVersion, AppVersion);
        // Чистая установка не показывает «Что нового» и не оставляет янтарную точку.
        if (isCleanInstall) Store.Current.SeenVersion = AppVersion;
        var firstRunUpdate = newReleases.Count > 0 && ReleaseNotes.HasUnseen(Store.Current.SeenVersion, AppVersion);
        Store.Current.LastRunVersion = AppVersion;
        Store.Save();

        var window = new MainWindow();
        MainWindow = window;
        // HWND создаётся сразу, даже при старте в трей: иконки окна и класса выставляются заранее,
        // и док, который смотрит на окна процесса, видит DuckTape с первого показа.
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();

        _tray = new TrayIconHost(window, Engine, Store);
        _hotkeys = new GlobalHotkeys((action, binding) => Dispatcher.Invoke(() => ExecuteHotkey(action, binding, window)));
        ApplyHotkeys();
        Store.Changed += OnSettingsChanged;
        _autoSwitcher = new ProfileAutoSwitcher(Store, Dispatcher, message =>
        {
            window.ReloadFromSettings();
            _tray?.ShowInfo(message);
        });

        var silentStart = Store.Current.StartMinimized || options.Tray;
        if (!silentStart)
            window.Show();

        // «Что нового» при обновлении: окно показывается один раз на версию, а при старте в трей
        // не всплывает — вместо него уведомление и янтарная точка у ссылки в настройках.
        if (firstRunUpdate)
        {
            if (silentStart)
                _tray?.ShowInfo(Loc.F("DuckTape обновлён до {0}. Что нового — в настройках.", AppVersion));
            else
                RunWhatsNew(window, newReleases, previousVersion!);
        }

        if (!Store.Current.OnboardingCompleted)
        {
            if (!silentStart)
            {
                RunOnboarding(window, preselectDetected);
            }
            else
            {
                // При старте в трей окно не всплывает: мастер появится при первом открытии окна.
                void ShowPending(object? _, DependencyPropertyChangedEventArgs args)
                {
                    if (!window.IsVisible || Store.Current.OnboardingCompleted)
                    {
                        window.IsVisibleChanged -= ShowPending;
                        return;
                    }
                    window.IsVisibleChanged -= ShowPending;
                    Dispatcher.BeginInvoke(new Action(() => RunOnboarding(window, false)));
                }
                window.IsVisibleChanged += ShowPending;
            }
        }

        DispatcherUnhandledException += (_, args) =>
        {
            LogFatal("dispatcher", args.Exception);
            args.Handled = true;
        };
    }

    public static string AppVersion =>
        typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.4.0";

    /// <summary>Окно «Что нового» после обновления; после показа версия считается просмотренной.</summary>
    private void RunWhatsNew(MainWindow window, IReadOnlyList<ReleaseNote> notes, string previousVersion)
    {
        try
        {
            var whatsNew = new WhatsNewWindow(notes, AppVersion, previousVersion) { Owner = window };
            whatsNew.ShowDialog();
            window.MarkWhatsNewSeen();
            window.Activate();
        }
        catch (Exception ex)
        {
            Log.Warn("whatsnew", ex);
            window.MarkWhatsNewSeen();
        }
    }

    /// <summary>Мастер первого запуска поверх главного окна. Закрытие крестиком сохраняет шаг и не теряет выбор.</summary>
    private void RunOnboarding(MainWindow window, bool preselectDetected)
    {
        if (_onboardingOpen || Engine == null || Store.Current.OnboardingCompleted) return;
        _onboardingOpen = true;
        try
        {
            var onboarding = new OnboardingWindow(
                Store,
                Engine,
                () => window.LastSnapshot,
                window.ReloadFromSettings,
                preselectDetected) { Owner = window };
            var completed = onboarding.ShowDialog() == true;
            if (completed && onboarding.OpenTapeRequested) window.OpenTapeTab();
            window.Activate();
        }
        catch (Exception ex)
        {
            // Мастер не должен мешать работе приложения: при сбое просто считаем его пройденным.
            Log.Warn("onboarding", ex);
            Store.Current.OnboardingCompleted = true;
            Store.Save();
        }
        finally
        {
            _onboardingOpen = false;
        }
    }

    private void OnSettingsChanged(AppSettings _) => ApplyHotkeys();

    private void ApplyHotkeys()
    {
        if (_hotkeys == null) return;
        var errors = _hotkeys.Apply(Store.Current.Hotkeys);
        LastHotkeyErrors = errors;
        foreach (var pair in errors)
            Log.Warn("hotkey.register", pair.Key.Gesture + ": " + pair.Value);
    }

    private void ExecuteHotkey(HotkeyAction action, HotkeyBinding binding, MainWindow window)
    {
        if (Engine == null) return;
        switch (action)
        {
            case HotkeyAction.TogglePause: Engine.TogglePaused(); break;
            case HotkeyAction.ForceDuck:
                var duckSeconds = Math.Clamp(binding.ForceDuckSeconds ?? Store.Current.ManualDuckSeconds, 0, 600);
                if (duckSeconds > 0) Engine.ForceDuck(TimeSpan.FromSeconds(duckSeconds));
                else Engine.ForceDuckIndefinitely();
                break;
            case HotkeyAction.RestoreVolume: Engine.RestoreNow(); break;
            case HotkeyAction.ToggleWindow: window.ToggleFromExternal(); break;
            case HotkeyAction.OpenWindow: window.ShowFromExternal(); break;
            case HotkeyAction.ToggleMicrophoneMode:
                // Клавиша включает и выключает участие микрофона; режим «только микрофон» сбрасывается.
                var microphoneOn = Store.Current.MicrophoneWithSources || Store.Current.TriggerMode == TriggerMode.Microphone;
                Store.Current.MicrophoneWithSources = !microphoneOn;
                if (microphoneOn) Store.Current.TriggerMode = TriggerMode.VoiceApps;
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.ToggleEnabled:
                Store.Current.Enabled = !Store.Current.Enabled;
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.NextProfile:
                SwitchProfile(window, NextProfileName()); break;
            case HotkeyAction.Profile:
                SwitchProfile(window, binding.ProfileName); break;
            case HotkeyAction.ProfileGames:
                SwitchProfile(window, "Игры"); break;
            case HotkeyAction.ProfileWork:
                SwitchProfile(window, "Работа"); break;
            case HotkeyAction.ProfileNight:
                SwitchProfile(window, "Ночь"); break;
            case HotkeyAction.ToggleVolumeLimit:
                Store.Current.VolumeLimitEnabled = !Store.Current.VolumeLimitEnabled;
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.MicrophoneOnly:
                // «Только микрофон» и «только источники» являются двумя противоположными режимами.
                var onlyMicrophone = Store.Current.TriggerMode == TriggerMode.Microphone;
                Store.Current.TriggerMode = onlyMicrophone ? TriggerMode.VoiceApps : TriggerMode.Microphone;
                Store.Current.MicrophoneWithSources = !onlyMicrophone;
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.DuckLevelDown:
                Store.Current.DuckLevelPercent = Math.Clamp(Store.Current.DuckLevelPercent - Math.Clamp(binding.DuckDownPercent ?? 5, 1, 100), 0, 100);
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.DuckLevelUp:
                Store.Current.DuckLevelPercent = Math.Clamp(Store.Current.DuckLevelPercent + Math.Clamp(binding.DuckUpPercent ?? 5, 1, 100), 0, 100);
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
            case HotkeyAction.HideWindow:
                window.Hide(); break;
            case HotkeyAction.Pause:
                if (binding.PauseMinutes is int pauseMinutes && pauseMinutes > 0)
                    Engine.PauseFor(TimeSpan.FromMinutes(Math.Clamp(pauseMinutes, 1, 600)));
                else
                    Engine.SetPaused(true);
                break;
            case HotkeyAction.Pause5Minutes: Engine.PauseFor(TimeSpan.FromMinutes(5)); break;
            case HotkeyAction.Pause15Minutes: Engine.PauseFor(TimeSpan.FromMinutes(15)); break;
            case HotkeyAction.Pause30Minutes: Engine.PauseFor(TimeSpan.FromMinutes(30)); break;
            case HotkeyAction.ResetManualVolume:
                Engine.ClearUserOverrides(); break;
            case HotkeyAction.ToggleLevelDisplay:
                Store.Current.DuckLevelDisplay = Store.Current.DuckLevelDisplay == DuckLevelDisplay.LevelTo
                    ? DuckLevelDisplay.QuieterBy
                    : DuckLevelDisplay.LevelTo;
                Store.NotifyChanged(); window.ReloadFromSettings(); break;
        }
    }

    /// <summary>Следующий профиль по кругу; удалённые встроенные профили не возвращаются.</summary>
    private static string? NextProfileName()
    {
        var names = Store.Current.AvailableProfileNames();
        if (names.Count < 2) return null;
        var current = -1;
        for (var i = 0; i < names.Count; i++)
        {
            if (!string.Equals(names[i], Store.Current.Profile, StringComparison.OrdinalIgnoreCase)) continue;
            current = i;
            break;
        }
        return names[(current + 1) % names.Count];
    }

    private static void SwitchProfile(MainWindow window, string? name)
    {
        if (string.IsNullOrEmpty(name) || !Store.Current.HasProfile(name)) return;
        Store.Current.ApplyProfile(name);
        Store.NotifyChanged();
        window.ReloadFromSettings();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Store.Changed -= OnSettingsChanged;
            _autoSwitcher?.Dispose();
            _hotkeys?.Dispose();
            Engine?.Dispose();
            _tray?.Dispose();
            if (Engine != null) Store.Save();
        }
        catch (Exception ex) { Log.Warn("app.exit", ex); }
        finally
        {
            _exitWait?.Unregister(null);
            _exitWait = null;
            _exitSignal?.Dispose();
            _exitSignal = null;
            _singleInstance?.Dispose();
        }
        base.OnExit(e);
    }
}

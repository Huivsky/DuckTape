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
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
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
    private UpdateService? _updates;
    private UpdateWindow? _updateWindow;
    private DispatcherTimer? _updateTimer;
    private readonly SemaphoreSlim _updateCheckLock = new(1, 1);
    private bool _autoInstallRunning;
    private bool _autoUpdateCheckActive;
    private string? _autoInstallRetryVersion;
    private string? _failedUpdateVersion;
    private bool _onboardingOpen;

    /// <summary>Доступное обновление для пузыря утки: готово ли к установке и не сорвалась ли загрузка.</summary>
    public sealed record UpdateOffer(UpdateManifest Manifest, bool Ready, bool Failed)
    {
        public string Version => Manifest.Version;
    }

    public static SettingsStore Store { get; private set; } = new SettingsStore();
    public static AudioDuckingEngine? Engine { get; private set; }
    public static bool IsExiting { get; private set; }
    public static UpdateOffer? CurrentUpdateOffer { get; private set; }
    public static event Action? UpdateOfferChanged;
    public static bool IsAutoInstalling => Instance?._autoInstallRunning == true;

    /// <summary>Открыто ли главное окно: скрытое в трей или свёрнутое окно не считается открытым.</summary>
    public static bool IsMainWindowVisible =>
        Instance?.MainWindow is { IsVisible: true } window && window.WindowState != WindowState.Minimized;

    /// <summary>Проверка обновлений и доступный манифест; в тестах может отсутствовать.</summary>
    public static UpdateService? Updates => Instance?._updates;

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
        if (IsExiting) return;
        IsExiting = true;
        if (Current is App app) app.BeginExit();
    }

    /// <summary>
    /// Штатный выход: сначала плавно возвращаем громкость целей (duck и предел),
    /// чтобы при обновлении или закрытии звук не скакал, и только затем закрываем приложение.
    /// </summary>
    private async void BeginExit()
    {
        try
        {
            _updateTimer?.Stop();
            var restore = Engine?.BeginSmoothRestore();
            if (restore != null && !restore.IsCompleted)
            {
                // На медленном ПК или при проверке антивирусом возврату громкости нужно
                // больше времени, но выход всё равно не должен ждать бесконечно.
                var timeout = Task.Delay(4000);
                await Task.WhenAny(restore, timeout);
            }
        }
        catch (Exception ex) { Log.Warn("app.exit-audio", ex); }
        try { Shutdown(); }
        catch (Exception ex) { Log.Warn("app.exit", ex); }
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

        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
                executable = Path.Combine(AppContext.BaseDirectory, "DuckTape.exe");
            _updates = new UpdateService(AppVersion, executable);
            // Найденное в прошлом запуске обновление не должно исчезать до следующей суточной проверки.
            _updates.RestoreAvailable(Store.Current.SkippedUpdateVersion);
            // Установщики прошлых версий больше не нужны: оставляем только доступное обновление.
            _updates.CleanupOldDownloads(_updates.Available?.Version);
            _updates.AvailableChanged += OnUpdatesAvailableChanged;
            SyncUpdateOffer();
        }
        catch (Exception ex) { Log.Warn("update.init", ex); }

        // До создания главного окна: при обновлении отметить, показывать ли «Что нового».
        // Первый запуск с чистыми настройками: подставить найденные приложения в обучение.
        var preselectDetected = !Store.Current.OnboardingCompleted && string.IsNullOrEmpty(Store.Current.LastRunVersion);
        // Прошлая версия приходит от установщика, но учитываем и прошлый запуск, и SeenVersion:
        // так непросмотренное «Что нового» не теряется после тихого старта в трей.
        var previousVersion = ReleaseNotes.OldestKnownVersion(
            options.PreviousVersion, Store.Current.LastRunVersion, Store.Current.SeenVersion);
        var isCleanInstall = previousVersion == null;
        var newReleases = isCleanInstall
            ? Array.Empty<ReleaseNote>()
            : ReleaseNotes.UpdatesSince(previousVersion, AppVersion);
        // Чистая установка не показывает «Что нового».
        if (isCleanInstall) Store.Current.SeenVersion = AppVersion;
        var firstRunUpdate = newReleases.Count > 0 && ReleaseNotes.HasUnseen(Store.Current.SeenVersion, AppVersion);
        // Обновление определяем по реальной смене версии, а не по непросмотренным заметкам:
        // иначе тихий автозапуск после автообновления снова открывал бы окно.
        var updateSource = options.PreviousVersion ?? Store.Current.LastRunVersion;
        var isUpdate = !isCleanInstall && ReleaseNotes.IsUpdate(updateSource, AppVersion);
        var autoUpdateStart = isUpdate && options.AutoUpdate;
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

        // После ручного обновления главное окно и «Что нового» показываются сразу, даже если
        // приложение запущено в трей. После автообновления DuckTape остаётся в трее, а заметки
        // откладываются до первого открытия окна пользователем.
        var silentStart = autoUpdateStart || ((Store.Current.StartMinimized || options.Tray) && !isUpdate);
        if (!silentStart)
        {
            var reduceMotion = Store.Current.ReduceMotion;
            WindowReveal.Prepare(window, reduceMotion);
            window.Show();
            WindowReveal.Play(window, reduceMotion);
        }

        if (!silentStart)
        {
            if (firstRunUpdate)
                RunWhatsNew(window, newReleases, previousVersion!);
            if (!Store.Current.OnboardingCompleted)
                RunOnboarding(window, preselectDetected);
        }
        else if (firstRunUpdate || !Store.Current.OnboardingCompleted)
        {
            // При тихом старте окно не всплывает: «Что нового» и обучение появятся,
            // когда пользователь сам откроет DuckTape.
            void ShowPending(object? _, DependencyPropertyChangedEventArgs args)
            {
                if (!window.IsVisible) return;
                window.IsVisibleChanged -= ShowPending;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsExiting) return;
                    if (firstRunUpdate && ReleaseNotes.HasUnseen(Store.Current.SeenVersion, AppVersion))
                        RunWhatsNew(window, newReleases, previousVersion!);
                    if (!Store.Current.OnboardingCompleted)
                        RunOnboarding(window, preselectDetected);
                }));
            }
            window.IsVisibleChanged += ShowPending;
        }

        StartUpdateTimer();

        DispatcherUnhandledException += (_, args) =>
        {
            LogFatal("dispatcher", args.Exception);
            args.Handled = true;
        };
    }

    public static string AppVersion =>
        typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.7.0";

    /// <summary>
    /// Фоновая проверка обновлений: первая попытка после короткой задержки, затем раз в час
    /// проверяется, не прошли ли сутки с последней. Ошибки сети пишутся только в лог.
    /// </summary>
    private void StartUpdateTimer()
    {
        if (_updates == null) return;
        _autoUpdateCheckActive = Store.Current.AutoUpdateCheck;
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _updateTimer.Tick += OnUpdateTimerTick;
        _updateTimer.Start();
    }

    /// <summary>Включили автопроверку в настройках — не ждём следующего часового тика.</summary>
    private void ScheduleUpdateCheckSoon()
    {
        if (_updateTimer == null) return;
        _updateTimer.Stop();
        _updateTimer.Interval = TimeSpan.FromSeconds(2);
        _updateTimer.Start();
    }

    private async void OnUpdateTimerTick(object? sender, EventArgs e)
    {
        if (_updateTimer == null) return;
        if (!Store.Current.AutoUpdateCheck)
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            return;
        }

        // Неудачная автозагрузка в этом же запуске повторяется раньше суточной проверки.
        if (Store.Current.AutoInstallUpdate && _autoInstallRetryVersion != null &&
            _updates?.Available is { } retry &&
            string.Equals(retry.Version, _autoInstallRetryVersion, StringComparison.OrdinalIgnoreCase))
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            if (UpdatePolicy.ShouldAutoInstallSilently(Store.Current.AutoInstallUpdate, IsMainWindowVisible) &&
                CanAutoInstall())
            {
                if (await TryAutoInstallAsync(retry) || IsExiting) return;
                if (_updateTimer == null) return;
                _updateTimer.Interval = UpdateFeed.ErrorRetryInterval;
            }
            return;
        }

        // Открытое окно не даёт тихо перезапустить DuckTape: доступное обновление
        // остаётся предложением в пузыре утки, а автоустановка ждёт, пока окно скроют.
        if (_updates?.Available is { } cached &&
            UpdatePolicy.ShouldAutoInstallSilently(Store.Current.AutoInstallUpdate, IsMainWindowVisible) &&
            CanAutoInstall())
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            if (!await TryAutoInstallAsync(cached) && _updateTimer != null)
                _updateTimer.Interval = UpdateFeed.ErrorRetryInterval;
            return;
        }

        if (!UpdateFeed.IsCheckDue(Store.Current.LastUpdateCheckUtc, DateTimeOffset.UtcNow))
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            return;
        }

        var result = await RunUpdateCheckAsync(manual: false);
        if (_updateTimer == null || IsExiting) return;
        // Ошибка сети не откладывает следующую попытку на сутки.
        _updateTimer.Interval = result.Status == UpdateCheckStatus.Error && result.Error != "canceled"
            ? UpdateFeed.ErrorRetryInterval
            : TimeSpan.FromHours(1);

        if (result.Status == UpdateCheckStatus.Available && result.Manifest != null &&
            UpdatePolicy.ShouldAutoInstallSilently(Store.Current.AutoInstallUpdate, IsMainWindowVisible) &&
            CanAutoInstall())
        {
            if (!await TryAutoInstallAsync(result.Manifest) && _updateTimer != null)
                _updateTimer.Interval = UpdateFeed.ErrorRetryInterval;
        }
    }

    private bool CanAutoInstall() =>
        _updates != null && _updates.CanSelfUpdate && !_autoInstallRunning && !IsExiting &&
        _updateWindow == null;

    /// <summary>Главное окно скрыли в трей или свернули: отложенная автоустановка может идти без вопросов.</summary>
    public static void NotifyWindowVisibilityChanged()
    {
        var app = Instance;
        if (app == null) return;
        try
        {
            if (app.Dispatcher.CheckAccess()) app.TriggerAutoInstallIfHidden();
            else app.Dispatcher.BeginInvoke(new Action(app.TriggerAutoInstallIfHidden));
        }
        catch (Exception ex) { Log.Warn("update.visibility", ex); }
    }

    private void TriggerAutoInstallIfHidden()
    {
        if (IsExiting ||
            !UpdatePolicy.ShouldAutoInstallSilently(Store.Current.AutoInstallUpdate, IsMainWindowVisible) ||
            !CanAutoInstall() || _updates?.Available is not { } available)
            return;
        _ = TryAutoInstallAsync(available);
    }

    /// <summary>
    /// Автоустановка после фоновой проверки: скачивает установщик, проверяет его и, если
    /// главное окно всё ещё скрыто, тихо запускает с перезапуском. Portable- и managed-копии
    /// и открытое окно обновления не затрагиваются. Если окно открыли во время загрузки,
    /// установщик догружается, но запуск откладывается до подтверждения в пузыре утки.
    /// </summary>
    private async Task<bool> TryAutoInstallAsync(UpdateManifest manifest)
    {
        if (_updates == null || !Store.Current.AutoInstallUpdate || !CanAutoInstall()) return false;
        _autoInstallRunning = true;
        try
        {
            Log.Info("update.auto", "download=" + manifest.Version);
            if (!IsMainWindowVisible)
                _tray?.ShowInfo(Loc.F("Скачиваем обновление DuckTape {0}…", manifest.Version));
            var download = await _updates.DownloadAsync(manifest, null, CancellationToken.None);
            if (!download.Ok || download.Path == null)
            {
                Log.Warn("update.auto", download.Error ?? "unknown");
                _autoInstallRetryVersion = manifest.Version;
                _failedUpdateVersion = manifest.Version;
                _updates.CleanupOldDownloads(manifest.Version);
                if (!IsMainWindowVisible)
                    _tray?.ShowInfo(Loc.F("Доступно обновление DuckTape {0}.", manifest.Version));
                return false;
            }
            if (IsExiting) return false;

            if (UpdatePolicy.ShouldDeferDownloadedInstall(Store.Current.AutoInstallUpdate, IsMainWindowVisible))
            {
                // Окно открыли во время фоновой загрузки: не перезапускаем приложение без спроса.
                _autoInstallRetryVersion = null;
                _failedUpdateVersion = null;
                Log.Info("update.auto", "deferred-for-prompt=" + manifest.Version);
                return true;
            }

            var installDir = Path.GetDirectoryName(_updates.ExecutablePath) ?? "";
            var settings = Store.Current;
            var started = UpdateInstaller.Launch(download.Path, installDir, Loc.Language,
                _updates.CurrentVersion, settings.AutoStart, UpdateInstaller.HasDesktopShortcut(), autoUpdate: true);
            if (started == null) throw new InvalidOperationException("setup did not start");
            _autoInstallRetryVersion = null;
            _failedUpdateVersion = null;
            Log.Info("update.install", "version=" + manifest.Version + " setup=" + download.Path + " auto=1");
            _tray?.ShowInfo(Loc.F("Устанавливаем обновление DuckTape {0}.", manifest.Version));
            RequestExit();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("update.auto", ex);
            _autoInstallRetryVersion = manifest.Version;
            _failedUpdateVersion = manifest.Version;
            if (!IsMainWindowVisible)
                _tray?.ShowInfo(Loc.F("Доступно обновление DuckTape {0}.", manifest.Version));
            return false;
        }
        finally
        {
            _autoInstallRunning = false;
            SyncUpdateOffer();
        }
    }

    /// <summary>Пересчитывает предложение обновления для пузыря утки и уведомляет окно.</summary>
    private void SyncUpdateOffer()
    {
        var available = _updates?.Available;
        if (_failedUpdateVersion != null &&
            (available == null || !string.Equals(available.Version, _failedUpdateVersion, StringComparison.OrdinalIgnoreCase)))
            _failedUpdateVersion = null;

        UpdateOffer? offer = null;
        if (available != null && _updates != null)
        {
            var ready = _updates.CanSelfUpdate &&
                        UpdateFeed.VerifyFile(_updates.SetupPath(available), available.Setup.Size,
                            available.Setup.Sha256, out _);
            var failed = !ready && string.Equals(_failedUpdateVersion, available.Version, StringComparison.OrdinalIgnoreCase);
            offer = new UpdateOffer(available, ready, failed);
        }

        if (Equals(CurrentUpdateOffer, offer)) return;
        CurrentUpdateOffer = offer;
        try { UpdateOfferChanged?.Invoke(); }
        catch (Exception ex) { Log.Warn("update.offer", ex); }
    }

    private void OnUpdatesAvailableChanged() => SyncUpdateOffer();

    /// <summary>Устанавливает уже скачанное и проверенное обновление по кнопке в пузыре утки.</summary>
    public static bool InstallReadyUpdate()
    {
        var app = Instance;
        if (app == null || app._updates == null || CurrentUpdateOffer is not { Ready: true } offer) return false;
        var path = app._updates.SetupPath(offer.Manifest);
        if (!UpdateFeed.VerifyFile(path, offer.Manifest.Setup.Size, offer.Manifest.Setup.Sha256, out var error))
        {
            Log.Warn("update.install", "ready file failed verify: " + (error ?? "missing"));
            app._failedUpdateVersion = offer.Version;
            app.SyncUpdateOffer();
            return false;
        }
        try
        {
            var installDir = Path.GetDirectoryName(app._updates.ExecutablePath) ?? "";
            var settings = Store.Current;
            var started = UpdateInstaller.Launch(path, installDir, Loc.Language, app._updates.CurrentVersion,
                settings.AutoStart, UpdateInstaller.HasDesktopShortcut());
            if (started == null) throw new InvalidOperationException("setup did not start");
            Log.Info("update.install", "version=" + offer.Version + " setup=" + path + " prompt=1");
            RequestExit();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("update.install", ex);
            app._failedUpdateVersion = offer.Version;
            app.SyncUpdateOffer();
            return false;
        }
    }

    /// <summary>Повторить загрузку после ошибки: при открытом окне ведём в обычное окно обновления.</summary>
    public static void RetryUpdateOffer()
    {
        var app = Instance;
        if (app == null) return;
        var manifest = CurrentUpdateOffer?.Manifest ?? app._updates?.Available;
        if (manifest == null) return;
        app._failedUpdateVersion = null;
        app._autoInstallRetryVersion = null;
        app.SyncUpdateOffer();
        if (IsMainWindowVisible) ShowUpdateWindow(manifest);
        else _ = app.TryAutoInstallAsync(manifest);
    }

    /// <summary>Ручная или фоновая проверка обновлений с общим замком и сохранением времени попытки.</summary>
    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(bool manual, CancellationToken cancellationToken = default)
    {
        var app = Instance;
        if (app == null) return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "unavailable");
        return await app.RunUpdateCheckAsync(manual, cancellationToken);
    }

    private async Task<UpdateCheckResult> RunUpdateCheckAsync(bool manual, CancellationToken cancellationToken = default)
    {
        if (_updates == null) return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "unavailable");
        await _updateCheckLock.WaitAsync(cancellationToken);
        try
        {
            var result = await _updates.CheckAsync(manual, Store.Current.SkippedUpdateVersion, cancellationToken);
            if (result.Status == UpdateCheckStatus.Error && result.Error == "canceled") return result;
            if (result.Status != UpdateCheckStatus.Error)
                _updates.CleanupOldDownloads(_updates.Available?.Version);

            // Время попытки фиксируем только после успешной проверки: ошибка сети не должна
            // блокировать следующую попытку на сутки.
            if (result.Status != UpdateCheckStatus.Error)
            {
                Store.Current.LastUpdateCheckUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                Store.Save();
            }

            SyncUpdateOffer();
            if (!manual && result.Status == UpdateCheckStatus.Available && result.Manifest != null)
            {
                Log.Info("update.check", "available=" + result.Manifest.Version);
                if (!(Store.Current.AutoInstallUpdate && CanAutoInstall()))
                    _tray?.ShowInfo(Loc.F("Доступно обновление DuckTape {0}.", result.Manifest.Version));
            }
            else if (result.Status == UpdateCheckStatus.Error)
            {
                Log.Warn("update.check", result.Error ?? "unknown");
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "canceled");
        }
        finally
        {
            _updateCheckLock.Release();
        }
    }

    /// <summary>Открывает окно доступного обновления; для portable-сборки оно ведёт на страницу релиза.</summary>
    public static void ShowUpdateWindow(UpdateManifest? manifest = null)
    {
        var app = Instance;
        if (app?._updates == null) return;
        var target = manifest ?? app._updates.Available;
        if (target == null) return;
        try
        {
            if (app.Dispatcher.CheckAccess()) app.OpenUpdateWindow(target);
            else app.Dispatcher.BeginInvoke(new Action(() => app.OpenUpdateWindow(target)));
        }
        catch (Exception ex) { Log.Warn("update.window", ex); }
    }

    private void OpenUpdateWindow(UpdateManifest manifest)
    {
        if (_updates == null) return;
        if (_updateWindow != null)
        {
            if (_updateWindow.IsVisible) _updateWindow.Activate();
            return;
        }
        try
        {
            var window = new UpdateWindow(manifest, _updates);
            if (MainWindow is { IsVisible: true } owner && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.ShowInTaskbar = true;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            _updateWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_updateWindow, window)) _updateWindow = null;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    SyncUpdateOffer();
                    TriggerAutoInstallIfHidden();
                }));
            };
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            Log.Warn("update.window", ex);
            _updateWindow = null;
        }
    }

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

    /// <summary>Обучение первого запуска поверх главного окна: затемнение, рамка и пояснения.</summary>
    private void RunOnboarding(MainWindow window, bool preselectDetected)
    {
        if (_onboardingOpen || Engine == null || Store.Current.OnboardingCompleted) return;
        _onboardingOpen = true;
        try
        {
            window.Activate();
            window.StartTour(preselectDetected);
        }
        catch (Exception ex)
        {
            // Обучение не должно мешать работе приложения: при сбое просто считаем его пройденным.
            Log.Warn("onboarding", ex);
            Store.Current.OnboardingCompleted = true;
            Store.Save();
        }
        finally
        {
            _onboardingOpen = false;
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        ApplyHotkeys();
        var autoCheck = settings.AutoUpdateCheck;
        if (autoCheck && !_autoUpdateCheckActive) ScheduleUpdateCheckSoon();
        if (!autoCheck) _autoInstallRetryVersion = null;
        _autoUpdateCheckActive = autoCheck;
        if (!settings.AutoInstallUpdate)
        {
            _autoInstallRetryVersion = null;
            _failedUpdateVersion = null;
            SyncUpdateOffer();
        }
        else
        {
            TriggerAutoInstallIfHidden();
        }
    }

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
            _updateTimer?.Stop();
            _updateTimer = null;
            _updateWindow?.Close();
            _updateWindow = null;
            _updates?.Dispose();
            _updates = null;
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

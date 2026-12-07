using System;
using System.Linq;
using System.Threading;
using System.Windows;
using DuckTape.Audio;
using DuckTape.Settings;
using DuckTape.Tray;

namespace DuckTape;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private TrayIconHost? _tray;

    public static SettingsStore Store { get; private set; } = new SettingsStore();
    public static AudioDuckingEngine? Engine { get; private set; }
    public static bool IsExiting { get; private set; }

    public static void RequestExit()
    {
        IsExiting = true;
        Current?.Shutdown();
    }

    private static void LogFatal(string stage, Exception ex)
    {
        try
        {
            var dir = SettingsStore.Folder;
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                DateTime.Now.ToString("s") + " [" + stage + "] " + ex + Environment.NewLine);
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogFatal("domain", ex);
        };

        try
        {
            StartupCore(e);
        }
        catch (Exception ex)
        {
            LogFatal("startup", ex);
            MessageBox.Show("DuckTape не смог запуститься: " + ex.Message, "DuckTape", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void StartupCore(StartupEventArgs e)
    {

        _singleInstance = new Mutex(true, "DuckTape.SingleInstance.v1", out var created);
        if (!created)
        {
            MessageBox.Show("DuckTape уже запущен. Он работает в трее.", "DuckTape", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Store.Load();
        Store.Current.AutoStart = AutoStart.IsEnabled();

        Engine = new AudioDuckingEngine(Store);
        Engine.Start();

        var window = new MainWindow();
        MainWindow = window;

        _tray = new TrayIconHost(window, Engine, Store);

        var silentStart = Store.Current.StartMinimized || e.Args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        if (!silentStart)
            window.Show();

        DispatcherUnhandledException += (_, args) =>
        {
            LogFatal("dispatcher", args.Exception);
            args.Handled = true;
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Engine?.Dispose();
            _tray?.Dispose();
            Store.Save();
        }
        catch { }
        finally
        {
            _singleInstance?.Dispose();
        }
        base.OnExit(e);
    }
}

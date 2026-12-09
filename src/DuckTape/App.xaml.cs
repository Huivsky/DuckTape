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
using System.Linq;
using System.Threading;
using System.Windows;
using DuckTape.Audio;
using DuckTape.Diagnostics;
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
        Log.Warn("fatal." + stage, ex);
        try
        {
            var dir = SettingsStore.Folder;
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                DateTime.Now.ToString("s") + " [" + stage + "] " + ex + Environment.NewLine);
        }
        catch { /* crash.log — последний рубеж, писать ошибку логирования уже некуда */ }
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
        catch (Exception ex) { Log.Warn("app.exit", ex); }
        finally
        {
            _singleInstance?.Dispose();
        }
        base.OnExit(e);
    }
}

// DuckTape: установщик для Windows.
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

using System.Threading;
using System.Windows;

namespace DuckTape.Setup;

public partial class App : Application
{
    private const string SetupMutexName = "DuckTape.Setup.SingleInstance.v1";
    private Mutex? _setupMutex;

    public static StartupArgs Arguments { get; private set; } = StartupArgs.Parse(Array.Empty<string>());

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SetupLog.Initialize();
        Arguments = StartupArgs.Parse(e.Args);
        Loc.SetLanguage(Arguments.Language);

        _setupMutex = new Mutex(true, SetupMutexName, out var created);
        if (!created)
        {
            SetupLog.Write("another setup instance is already running");
            if (!Arguments.Silent)
            {
                MessageBox.Show(
                    Loc.T("Установщик DuckTape уже открыт. Закройте другое окно установки и повторите."),
                    Loc.T("Установка уже запущена."),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown(2);
            return;
        }

        if (Arguments.Silent)
        {
            RunSilent();
            return;
        }

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        catch (Exception ex)
        {
            SetupLog.Write("window create failed: " + ex);
            MessageBox.Show(
                Loc.T("Не удалось установить DuckTape") + Environment.NewLine + ex.Message,
                "DuckTape Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void RunSilent()
    {
        _ = Task.Run(async () =>
        {
            var exitCode = 0;
            try
            {
                var target = Arguments.InstallDir ?? InstallerEngine.DefaultInstallDir;
                var wasRunning = InstallerEngine.IsAnyRunning();
                // Старая версия нужна приложению для «Что нового»; после регистрации реестр уже хранит новую.
                var installedDir = InstallerEngine.GetInstalledDir();
                var isUpdate = installedDir != null && InstallerEngine.IsSamePath(installedDir, System.IO.Path.GetFullPath(target));
                var previousVersion = Arguments.PreviousVersion ?? (isUpdate ? InstallerEngine.GetInstalledVersion() : null);
                // Автообновление запускает установщик уже после выхода приложения. /relaunch гарантирует
                // возврат DuckTape даже если к моменту старта установщика процесс успел закрыться.
                var relaunch = wasRunning || Arguments.Relaunch;
                var options = new InstallOptions
                {
                    InstallDir = target,
                    DesktopShortcut = !Arguments.NoDesktop,
                    StartMenuShortcut = true,
                    AutoStart = !Arguments.NoAutoStart,
                    // Тихая установка не открывает окно приложения; после обновления DuckTape
                    // возвращается в трей, а главное окно и «Что нового» покажет уже новая версия.
                    LaunchAfterInstall = relaunch && !Arguments.NoLaunch,
                    Register = true,
                    CreateShortcuts = true,
                    CloseRunning = true,
                    ManagedBy = Arguments.ManagedBy
                };
                SetupLog.Write($"silent start dir='{target}' desktop={options.DesktopShortcut} autostart={options.AutoStart} launch={options.LaunchAfterInstall} wasRunning={wasRunning} relaunch={Arguments.Relaunch}");
                await InstallerEngine.InstallAsync(options, null, CancellationToken.None).ConfigureAwait(false);
                if (options.LaunchAfterInstall)
                {
                    try
                    {
                        // Если до установки DuckTape уже работал в трее, возвращаем его туда же без окна.
                        // Язык по умолчанию приложение определит по Windows само; явный /lang передаём как есть,
                        // чтобы обучение первого запуска спросило язык, когда системный ему незнаком.
                        InstallerEngine.LaunchInstalled(target, relaunch, Arguments.Language, previousVersion, Arguments.AutoUpdate);
                    }
                    catch (Exception ex)
                    {
                        SetupLog.Write("silent launch failed: " + ex);
                        exitCode = 3;
                    }
                }
            }
            catch (Exception ex)
            {
                SetupLog.Write("silent failed: " + ex);
                exitCode = 1;
            }
            await Dispatcher.InvokeAsync(() => Shutdown(exitCode));
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_setupMutex != null)
            {
                try { _setupMutex.ReleaseMutex(); }
                catch (ApplicationException) { /* мьютекс не принадлежал этому экземпляру */ }
                _setupMutex.Dispose();
                _setupMutex = null;
            }
        }
        finally
        {
            base.OnExit(e);
        }
    }
}

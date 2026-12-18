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

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ShapePath = System.Windows.Shapes.Path;

namespace DuckTape.Setup;

public partial class MainWindow : Window
{
    private readonly long _requiredBytes;
    private bool _loading = true;
    private bool _installing;
    private bool _closeAfterCancel;
    private bool _closeRunningConsent;
    private bool _wasRunningBefore;
    private bool _launchTrayMode;
    private bool _launched;
    private string? _launchError;
    private string _currentTarget = InstallerEngine.DefaultInstallDir;
    private InstallOptions? _lastOptions;
    private CancellationTokenSource? _cts;

    public MainWindow()
    {
        InitializeComponent();
        _requiredBytes = InstallerEngine.GetPayloadUncompressedBytes();
        ApplyTexts();
        InitializeOptions();
        ShowOnly(OptionsPage);
    }

    private void ApplyTexts()
    {
        Title = Loc.T("Установка DuckTape");
        TitleChip.Text = Loc.T("УСТАНОВКА");
        TitleVersion.Text = "v" + InstallerEngine.Version;
        TitleCloseBtn.ToolTip = Loc.T("Закрыть");

        SideTitle.Text = "DuckTape";
        SideTagline.Text = Loc.T("Музыка тише — голос слышен");
        Feature1.Text = Loc.T("Голос и музыка — отдельно");
        Feature2.Text = Loc.T("Автозапуск и работа в трее");
        Feature3.Text = Loc.T("Настройки и профили сохраняются");
        SideVersion.Text = Loc.F("Версия {0}", InstallerEngine.Version);

        OptionsKicker.Text = Loc.T("УСТАНОВКА");
        FolderLabel.Text = Loc.T("Папка установки");
        BrowseBtn.Content = Loc.T("Обзор…");
        DesktopTitle.Text = Loc.T("Создать ярлык на рабочем столе");
        DesktopSub.Text = Loc.T("Быстрый запуск DuckTape с рабочего стола.");
        AutoStartTitle.Text = Loc.T("Запускать вместе с Windows");
        AutoStartSub.Text = Loc.T("DuckTape будет тихо стартовать в трее.");
        LaunchTitle.Text = Loc.T("Запустить DuckTape после установки");
        LaunchSub.Text = Loc.T("Открыть приложение сразу после завершения установки.");
        CancelBtn.Content = Loc.T("Отмена");
        InstallBtn.Content = Loc.T("Установить");

        ProgressKicker.Text = Loc.T("УСТАНОВКА");
        ProgressTitle.Text = Loc.T("Устанавливаем DuckTape");
        ProgressSub.Text = Loc.T("Распаковываем приложение и настраиваем ярлыки.");
        StepFilesLabel.Text = Loc.T("Файлы");
        StepShortcutsLabel.Text = Loc.T("Ярлыки");
        StepRegistryLabel.Text = Loc.T("Регистрация");
        ProgressCancelBtn.Content = Loc.T("Отмена");

        DoneFolderLabel.Text = Loc.T("Папка");
        DoneShortcutsLabel.Text = Loc.T("Ярлыки");
        DoneAutoStartLabel.Text = Loc.T("Автозапуск");
        DoneVersionLabel.Text = Loc.T("Версия");
        OpenFolderBtn.Content = Loc.T("Открыть папку");
        LaunchAgainBtn.Content = Loc.T("Запустить DuckTape");
        DoneBtn.Content = Loc.T("Готово");

        ErrorHint.Text = Loc.T("Устраните причину и попробуйте ещё раз.");
        ErrorBackBtn.Content = Loc.T("Назад");
        ErrorCloseBtn.Content = Loc.T("Закрыть");
        ErrorRetryBtn.Content = Loc.T("Повторить");

        RunningTitle.Text = Loc.T("DuckTape уже запущен");
        RunningText.Text = Loc.T("Чтобы заменить файлы, установщик закроет запущенный DuckTape. Настройки и профили сохранятся.");
        RunningOkBtn.Content = Loc.T("Понятно");
        RunningConfirmBtn.Content = Loc.T("Закрыть и установить");
    }

    private void InitializeOptions()
    {
        _loading = true;
        var args = App.Arguments;
        var installedDir = InstallerEngine.GetInstalledDir();
        var target = installedDir ?? InstallerEngine.DefaultInstallDir;
        if (!string.IsNullOrWhiteSpace(args.InstallDir))
        {
            try { target = System.IO.Path.GetFullPath(args.InstallDir.Trim().Trim('"')); }
            catch { target = args.InstallDir; }
        }
        _currentTarget = target;
        var updating = installedDir != null && InstallerEngine.IsSamePath(installedDir, target);
        if (updating)
        {
            WelcomeTitle.Text = Loc.F("Установлена версия {0}. Обновим её поверх — настройки и профили сохранятся.",
                InstallerEngine.GetInstalledVersion() ?? InstallerEngine.Version);
            DesktopCheck.IsChecked = InstallerEngine.IsShortcutFor(InstallerEngine.DesktopShortcutPath, installedDir!);
            AutoStartCheck.IsChecked = InstallerEngine.IsAutoStartEnabled();
        }
        else
        {
            WelcomeTitle.Text = Loc.T("Установим DuckTape?");
            DesktopCheck.IsChecked = true;
            AutoStartCheck.IsChecked = true;
        }
        if (args.NoDesktop) DesktopCheck.IsChecked = false;
        if (args.NoAutoStart) AutoStartCheck.IsChecked = false;
        WelcomeSubtitle.Text = Loc.T("Пара минут — и утка уже следит за балансом звука на этом компьютере.");
        LaunchCheck.IsChecked = !args.NoLaunch;
        FolderBox.Text = target;
        SizeHint.Text = Loc.F("Потребуется около {0} МБ · только для текущего пользователя, права администратора не нужны.",
            InstallerEngine.FormatMegabytes(_requiredBytes));
        _loading = false;
        ValidateFolder();
    }

    private void ValidateFolder()
    {
        var raw = FolderBox.Text;
        var error = InstallerEngine.ValidateInstallDir(raw, _requiredBytes);
        if (error == null)
        {
            try { _currentTarget = System.IO.Path.GetFullPath(raw.Trim().Trim('"')); }
            catch { /* ValidateInstallDir уже проверил путь */ }
            FolderError.Text = string.Empty;
            FolderError.Visibility = Visibility.Collapsed;
            InstallBtn.IsEnabled = true;
        }
        else
        {
            FolderError.Text = error;
            FolderError.Visibility = Visibility.Visible;
            InstallBtn.IsEnabled = false;
        }
    }

    private void ShowOnly(UIElement page)
    {
        OptionsPage.Visibility = ReferenceEquals(page, OptionsPage) ? Visibility.Visible : Visibility.Collapsed;
        ProgressPage.Visibility = ReferenceEquals(page, ProgressPage) ? Visibility.Visible : Visibility.Collapsed;
        DonePage.Visibility = ReferenceEquals(page, DonePage) ? Visibility.Visible : Visibility.Collapsed;
        ErrorPage.Visibility = ReferenceEquals(page, ErrorPage) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowRunningOverlay()
    {
        RunningOverlay.Visibility = Visibility.Visible;
        RunningOkBtn.Focus();
    }

    private void HideRunningOverlay()
    {
        RunningOverlay.Visibility = Visibility.Collapsed;
    }

    private void BeginInstall()
    {
        if (_installing) return;
        ValidateFolder();
        if (!InstallBtn.IsEnabled) return;

        var target = _currentTarget;
        if (!_closeRunningConsent && InstallerEngine.IsAnyRunning())
        {
            ShowRunningOverlay();
            return;
        }
        _ = RunInstallAsync(target);
    }

    private async Task RunInstallAsync(string target)
    {
        if (_installing) return;
        _installing = true;
        _launched = false;
        _launchError = null;
        _wasRunningBefore = InstallerEngine.IsAnyRunning();
        _launchTrayMode = _wasRunningBefore;
        _currentTarget = target;

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var options = new InstallOptions
        {
            InstallDir = target,
            DesktopShortcut = DesktopCheck.IsChecked == true,
            StartMenuShortcut = true,
            AutoStart = AutoStartCheck.IsChecked == true,
            LaunchAfterInstall = LaunchCheck.IsChecked == true,
            Register = true,
            CreateShortcuts = true,
            CloseRunning = _closeRunningConsent
        };
        _lastOptions = options;
        // Согласие действует на одну попытку; при новой ошибке и повторном запуске спросим снова.
        _closeRunningConsent = false;

        HideRunningOverlay();
        ShowOnly(ProgressPage);
        ResetSteps();
        SetupProgress.Value = 1;
        PercentText.Text = "1%";
        ProgressStatus.Text = Loc.T("Подготовка…");
        ProgressDetail.Text = target;
        ProgressCancelBtn.IsEnabled = true;

        var progress = new Progress<InstallProgress>(UpdateProgress);
        try
        {
            await InstallerEngine.InstallAsync(options, progress, _cts.Token);
            _installing = false;
            if (_closeAfterCancel)
            {
                Close();
                return;
            }
            if (options.LaunchAfterInstall) TryLaunch();
            ShowDone(target, options);
        }
        catch (OperationCanceledException)
        {
            _installing = false;
            SetupLog.Write("ui install canceled");
            if (_closeAfterCancel)
            {
                Close();
                return;
            }
            ShowOnly(OptionsPage);
            ValidateFolder();
        }
        catch (Exception ex)
        {
            _installing = false;
            SetupLog.Write("ui install error: " + ex);
            if (_closeAfterCancel)
            {
                Close();
                return;
            }
            ShowError(ex);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _closeAfterCancel = false;
        }
    }

    private void TryLaunch()
    {
        try
        {
            InstallerEngine.LaunchInstalled(_currentTarget, _launchTrayMode);
            _launched = true;
            _launchError = null;
        }
        catch (Exception ex)
        {
            _launched = false;
            _launchError = ex.Message;
            SetupLog.Write("launch error: " + ex);
        }
    }

    private void ShowDone(string target, InstallOptions options)
    {
        DoneTitle.Text = Loc.T(_launched ? "DuckTape установлен и запущен" : "DuckTape установлен");
        if (_launchError != null)
        {
            DoneSubtitle.Text = Loc.F("Приложение установлено, но не удалось запустить DuckTape: {0}", _launchError);
            DoneSubtitle.Foreground = (Brush)FindResource("Danger");
        }
        else
        {
            DoneSubtitle.Text = Loc.T(_launched
                ? "Установка завершена. DuckTape запущен — при желании загляните в трей."
                : "Всё готово. Настройки и профили можно менять в самом приложении.");
            DoneSubtitle.Foreground = (Brush)FindResource("TextSoft");
        }
        DoneFolderValue.Text = target;
        DoneFolderValue.ToolTip = target;
        DoneShortcutsValue.Text = Loc.T(options.DesktopShortcut
            ? "Меню «Пуск» и рабочий стол"
            : "Меню «Пуск»");
        DoneAutoStartValue.Text = Loc.T(options.AutoStart ? "Включён" : "Выключен");
        DoneVersionValue.Text = InstallerEngine.Version;
        LaunchAgainBtn.Visibility = _launched ? Visibility.Collapsed : Visibility.Visible;
        ShowOnly(DonePage);
        DoneBtn.Focus();
    }

    private void ShowError(Exception ex)
    {
        ErrorTitle.Text = Loc.T("Не удалось установить DuckTape");
        ErrorMessage.Text = ex is SetupException
            ? ex.Message
            : Loc.F("Непредвиденная ошибка: {0}", ex.Message);
        ErrorDetail.Text = "DuckTape Setup " + InstallerEngine.Version + Environment.NewLine + SetupLog.LogFilePath;
        ShowOnly(ErrorPage);
        ErrorRetryBtn.Focus();
    }

    private void UpdateProgress(InstallProgress progress)
    {
        if (!_installing) return;
        var percent = Math.Clamp(progress.Percent, 0, 100);
        SetupProgress.Value = percent;
        PercentText.Text = ((int)Math.Round(percent)).ToString(CultureInfo.InvariantCulture) + "%";
        if (!string.IsNullOrWhiteSpace(progress.Status)) ProgressStatus.Text = progress.Status;
        if (!string.IsNullOrWhiteSpace(progress.Detail)) ProgressDetail.Text = progress.Detail;
        UpdateSteps(progress.Step, percent >= 100);
    }

    private void ResetSteps() => UpdateSteps(-1, false);

    private void UpdateSteps(int activeStep, bool allDone)
    {
        StyleStep(0, activeStep, allDone, StepFilesCard, StepFilesBadge, StepFilesNum, StepFilesCheck, StepFilesLabel);
        StyleStep(1, activeStep, allDone, StepShortcutsCard, StepShortcutsBadge, StepShortcutsNum, StepShortcutsCheck, StepShortcutsLabel);
        StyleStep(2, activeStep, allDone, StepRegistryCard, StepRegistryBadge, StepRegistryNum, StepRegistryCheck, StepRegistryLabel);
    }

    private void StyleStep(
        int index,
        int activeStep,
        bool allDone,
        Border card,
        Border badge,
        TextBlock number,
        ShapePath check,
        TextBlock label)
    {
        var amber = (Brush)FindResource("Amber");
        var amberTint = (Brush)FindResource("AmberTint");
        var textOnAmber = (Brush)FindResource("TextOnAmber");
        var text = (Brush)FindResource("Text");
        var textSoft = (Brush)FindResource("TextSoft");
        var textDim = (Brush)FindResource("TextDim");
        var line = (Brush)FindResource("Line");
        var lineStrong = (Brush)FindResource("LineStrong");
        var panelDeep = (Brush)FindResource("PanelDeep");
        var panelSoft = (Brush)FindResource("PanelSoft");
        var good = (Brush)FindResource("Good");
        var goodSoft = (Brush)FindResource("GoodSoft");

        var isDone = allDone || index < activeStep;
        var isActive = !allDone && index == activeStep;
        if (isDone)
        {
            card.Background = panelDeep;
            card.BorderBrush = line;
            badge.Background = goodSoft;
            badge.BorderBrush = good;
            number.Visibility = Visibility.Collapsed;
            check.Visibility = Visibility.Visible;
            label.Foreground = textSoft;
            label.FontWeight = FontWeights.SemiBold;
        }
        else if (isActive)
        {
            card.Background = amberTint;
            card.BorderBrush = amber;
            badge.Background = amber;
            badge.BorderBrush = amber;
            number.Visibility = Visibility.Visible;
            number.Foreground = textOnAmber;
            check.Visibility = Visibility.Collapsed;
            label.Foreground = text;
            label.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            card.Background = panelDeep;
            card.BorderBrush = line;
            badge.Background = panelSoft;
            badge.BorderBrush = lineStrong;
            number.Visibility = Visibility.Visible;
            number.Foreground = textDim;
            check.Visibility = Visibility.Collapsed;
            label.Foreground = textDim;
            label.FontWeight = FontWeights.SemiBold;
        }
    }

    private static string? FindExistingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var full = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
            while (!string.IsNullOrEmpty(full))
            {
                if (Directory.Exists(full)) return full;
                var parent = System.IO.Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, full, StringComparison.OrdinalIgnoreCase)) break;
                full = parent;
            }
        }
        catch
        {
            // Некорректный путь — откроем диалог без начальной папки.
        }
        return null;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        try { DragMove(); }
        catch (InvalidOperationException) { /* окно уже закрывается */ }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (OptionsPage.Visibility == Visibility.Visible && InstallBtn.IsEnabled)
            InstallBtn.Focus();
    }

    private void FolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ValidateFolder();
        _lastOptions = null;
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        // Состояние флажков читается при старте установки.
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = Loc.T("Выберите папку установки"),
                Multiselect = false
            };
            var initial = FindExistingDirectory(FolderBox.Text);
            if (!string.IsNullOrEmpty(initial)) dialog.InitialDirectory = initial;
            if (dialog.ShowDialog(this) != true) return;

            var chosen = dialog.FolderName;
            if (string.IsNullOrWhiteSpace(chosen)) return;
            try
            {
                var trimmed = chosen.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
                var leaf = System.IO.Path.GetFileName(trimmed);
                if (Directory.Exists(chosen) &&
                    !string.Equals(leaf, InstallerEngine.ProductName, StringComparison.OrdinalIgnoreCase) &&
                    Directory.EnumerateFileSystemEntries(chosen).Any())
                {
                    chosen = System.IO.Path.Combine(chosen, InstallerEngine.ProductName);
                }
            }
            catch
            {
                // Оставим выбранный путь как есть; его проверит ValidateFolder.
            }
            FolderBox.Text = chosen;
            FolderBox.CaretIndex = FolderBox.Text.Length;
            FolderBox.Focus();
        }
        catch (Exception ex)
        {
            SetupLog.Write("browse folder failed: " + ex);
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void InstallBtn_Click(object sender, RoutedEventArgs e) => BeginInstall();

    private void ProgressCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_cts == null) return;
        ProgressCancelBtn.IsEnabled = false;
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void OpenFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(_currentTarget)) return;
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _currentTarget + "\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetupLog.Write("open folder failed: " + ex);
        }
    }

    private void LaunchAgainBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_lastOptions == null) return;
        TryLaunch();
        ShowDone(_currentTarget, _lastOptions);
    }

    private void DoneBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void ErrorBackBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowOnly(OptionsPage);
        ValidateFolder();
    }

    private void ErrorRetryBtn_Click(object sender, RoutedEventArgs e) => BeginInstall();

    private void RunningOkBtn_Click(object sender, RoutedEventArgs e)
    {
        _closeRunningConsent = false;
        HideRunningOverlay();
    }

    private void RunningConfirmBtn_Click(object sender, RoutedEventArgs e)
    {
        _closeRunningConsent = true;
        HideRunningOverlay();
        BeginInstall();
    }

    private void TitleCloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (RunningOverlay.Visibility == Visibility.Visible)
            {
                _closeRunningConsent = false;
                HideRunningOverlay();
                e.Handled = true;
            }
            else if (ProgressPage.Visibility == Visibility.Visible)
            {
                ProgressCancelBtn_Click(ProgressCancelBtn, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (ErrorPage.Visibility == Visibility.Visible)
            {
                ShowOnly(OptionsPage);
                ValidateFolder();
                e.Handled = true;
            }
            else
            {
                Close();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Enter &&
            OptionsPage.Visibility == Visibility.Visible &&
            InstallBtn.IsEnabled &&
            Keyboard.FocusedElement is not Button &&
            Keyboard.FocusedElement is not CheckBox)
        {
            BeginInstall();
            e.Handled = true;
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_installing) return;
        e.Cancel = true;
        _closeAfterCancel = true;
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}

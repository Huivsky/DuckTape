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
using System.Windows.Threading;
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
    private bool _isUpdate;
    private string? _installedVersion;

    private DispatcherTimer? _duckTimer;
    private double _duckTime;
    private double _duckMood;
    private double _duckNextBlinkAt = 2.4;
    private double _duckBlinkStart = -10;
    private double _duckHopStart = -10;
    private double _duckClickUntil = -10;
    private readonly Random _duckRandom = new();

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
        SideTagline.Text = Loc.T("Музыка тише, голос слышен");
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

        RunningPageKicker.Text = Loc.T("УСТАНОВКА");
        RunningPageTitle.Text = Loc.T("DuckTape уже запущен");
        RunningPageText.Text = Loc.T("Чтобы заменить файлы, установщик закроет запущенный DuckTape. Настройки и профили сохранятся.");
        RunningPageHint.Text = Loc.T("Закрытие идёт штатно: DuckTape сохранит настройки и выйдет в трей.");
        RunningBackBtn.Content = Loc.T("Назад");
        RunningConfirmBtn.Content = Loc.T("Закрыть и установить");
        RunningHintText.Text = Loc.T("DuckTape уже запущен: установщик закроет его и сохранит настройки.");
    }

    private void ApplyModeTexts()
    {
        var mode = Loc.T(_isUpdate ? "ОБНОВЛЕНИЕ" : "УСТАНОВКА");
        Title = Loc.T(_isUpdate ? "Обновление DuckTape" : "Установка DuckTape");
        TitleChip.Text = mode;
        OptionsKicker.Text = mode;
        ProgressKicker.Text = mode;
        RunningPageKicker.Text = mode;
        InstallBtn.Content = Loc.T(_isUpdate ? "Обновить" : "Установить");
        ProgressTitle.Text = Loc.T(_isUpdate ? "Обновляем DuckTape" : "Устанавливаем DuckTape");
        ProgressSub.Text = Loc.T(_isUpdate
            ? "Заменяем файлы приложения, сохраняя настройки и профили."
            : "Распаковываем приложение и настраиваем ярлыки.");
        RunningConfirmBtn.Content = Loc.T(_isUpdate ? "Закрыть и обновить" : "Закрыть и установить");
    }

    private void UpdateWelcomeText()
    {
        if (_isUpdate)
        {
            var from = _installedVersion ?? InstallerEngine.GetInstalledVersion() ?? InstallerEngine.Version;
            WelcomeTitle.Text = !string.Equals(from, InstallerEngine.Version, StringComparison.OrdinalIgnoreCase)
                ? Loc.F("Обновим DuckTape {0} → {1}? Настройки и профили сохранятся.", from, InstallerEngine.Version)
                : Loc.F("DuckTape {0} уже установлен. Переустановим поверх, настройки и профили сохранятся.", InstallerEngine.Version);
        }
        else
        {
            WelcomeTitle.Text = Loc.T("Установим DuckTape?");
        }
    }

    private void UpdateInstallMode()
    {
        var installedDir = InstallerEngine.GetInstalledDir();
        var update = installedDir != null && InstallerEngine.IsSamePath(installedDir, _currentTarget);
        if (update == _isUpdate) return;
        _isUpdate = update;
        ApplyModeTexts();
        UpdateWelcomeText();
        UpdateDuckStatus();
    }

    private void RefreshRunningHint()
    {
        var running = InstallerEngine.IsAnyRunning();
        RunningHint.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (running) RunningHintText.Text = Loc.T("DuckTape уже запущен: установщик закроет его и сохранит настройки.");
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
        _installedVersion = InstallerEngine.GetInstalledVersion();
        _isUpdate = installedDir != null && InstallerEngine.IsSamePath(installedDir, target);
        ApplyModeTexts();
        if (_isUpdate)
        {
            DesktopCheck.IsChecked = InstallerEngine.IsShortcutFor(InstallerEngine.DesktopShortcutPath, installedDir!);
            AutoStartCheck.IsChecked = InstallerEngine.IsAutoStartEnabled();
        }
        else
        {
            DesktopCheck.IsChecked = true;
            AutoStartCheck.IsChecked = true;
        }
        UpdateWelcomeText();
        if (args.NoDesktop) DesktopCheck.IsChecked = false;
        if (args.NoAutoStart) AutoStartCheck.IsChecked = false;
        WelcomeSubtitle.Text = Loc.T("Пара минут, и утка уже следит за балансом звука на этом компьютере.");
        LaunchCheck.IsChecked = !args.NoLaunch;
        FolderBox.Text = target;
        SizeHint.Text = Loc.F("Потребуется около {0} МБ · только для текущего пользователя, права администратора не нужны.",
            InstallerEngine.FormatMegabytes(_requiredBytes));
        _loading = false;
        ValidateFolder();
        RefreshRunningHint();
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
            UpdateInstallMode();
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
        RunningPage.Visibility = ReferenceEquals(page, RunningPage) ? Visibility.Visible : Visibility.Collapsed;
        ProgressPage.Visibility = ReferenceEquals(page, ProgressPage) ? Visibility.Visible : Visibility.Collapsed;
        DonePage.Visibility = ReferenceEquals(page, DonePage) ? Visibility.Visible : Visibility.Collapsed;
        ErrorPage.Visibility = ReferenceEquals(page, ErrorPage) ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(page, OptionsPage)) RefreshRunningHint();
        UpdateDuckStatus();
    }

    private void ShowRunningPage()
    {
        RunningPageTitle.Text = Loc.T("DuckTape уже запущен");
        RunningPageText.Text = Loc.T("Чтобы заменить файлы, установщик закроет запущенный DuckTape. Настройки и профили сохранятся.");
        RunningPageHint.Text = Loc.T("Закрытие идёт штатно: DuckTape сохранит настройки и выйдет в трей.");
        RunningConfirmBtn.Content = Loc.T(_isUpdate ? "Закрыть и обновить" : "Закрыть и установить");
        ShowOnly(RunningPage);
        RunningConfirmBtn.Focus();
    }

    private void BeginInstall()
    {
        if (_installing) return;
        ValidateFolder();
        if (!InstallBtn.IsEnabled) return;

        var target = _currentTarget;
        if (!_closeRunningConsent && InstallerEngine.IsAnyRunning())
        {
            ShowRunningPage();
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

        ApplyModeTexts();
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
            var previousVersion = _isUpdate ? _installedVersion : null;
            InstallerEngine.LaunchInstalled(_currentTarget, _launchTrayMode, App.Arguments.Language, previousVersion);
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
        if (_isUpdate)
            DoneTitle.Text = Loc.T(_launched ? "DuckTape обновлён и запущен" : "DuckTape обновлён");
        else
            DoneTitle.Text = Loc.T(_launched ? "DuckTape установлен и запущен" : "DuckTape установлен");
        if (_launchError != null)
        {
            DoneSubtitle.Text = Loc.F(_isUpdate
                ? "Приложение обновлено, но не удалось запустить DuckTape: {0}"
                : "Приложение установлено, но не удалось запустить DuckTape: {0}", _launchError);
            DoneSubtitle.Foreground = (Brush)FindResource("Danger");
        }
        else
        {
            DoneSubtitle.Text = Loc.T(_isUpdate
                ? (_launched
                    ? "Обновление завершено. DuckTape запущен, при желании загляните в трей."
                    : "Обновление завершено. Настройки и профили сохранены.")
                : (_launched
                    ? "Установка завершена. DuckTape запущен, при желании загляните в трей."
                    : "Всё готово. Настройки и профили можно менять в самом приложении."));
            DoneSubtitle.Foreground = (Brush)FindResource("TextSoft");
        }
        DoneFolderValue.Text = target;
        DoneFolderValue.ToolTip = target;
        DoneShortcutsValue.Text = Loc.T(options.DesktopShortcut
            ? "Меню «Пуск» и рабочий стол"
            : "Меню «Пуск»");
        DoneAutoStartValue.Text = Loc.T(options.AutoStart ? "Включён" : "Выключен");
        DoneVersionValue.Text = _isUpdate && !string.IsNullOrWhiteSpace(_installedVersion) &&
                                !string.Equals(_installedVersion, InstallerEngine.Version, StringComparison.OrdinalIgnoreCase)
            ? _installedVersion + " → " + InstallerEngine.Version
            : InstallerEngine.Version;
        LaunchAgainBtn.Visibility = _launched ? Visibility.Collapsed : Visibility.Visible;
        ShowOnly(DonePage);
        DoneBtn.Focus();
    }

    private void ShowError(Exception ex)
    {
        ErrorTitle.Text = Loc.T(_isUpdate ? "Не удалось обновить DuckTape" : "Не удалось установить DuckTape");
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
            // При некорректном пути откроем диалог без начальной папки.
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
        RefreshRunningHint();
        UpdateDuckStatus();
        StartDuckAnimation();
        if (OptionsPage.Visibility == Visibility.Visible && InstallBtn.IsEnabled)
            InstallBtn.Focus();
    }

    /// <summary>Обрезает левую колонку по нижнему скруглению, чтобы вода доходила до самого края.</summary>
    private void SidePanelRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not FrameworkElement panel) return;
        var w = panel.ActualWidth;
        var h = panel.ActualHeight;
        if (w <= 0 || h <= 0) return;
        const double radius = 15;
        var clip = new StreamGeometry();
        using (var ctx = clip.Open())
        {
            ctx.BeginFigure(new Point(0, 0), true, true);
            ctx.LineTo(new Point(w, 0), true, false);
            ctx.LineTo(new Point(w, h), true, false);
            ctx.LineTo(new Point(radius, h), true, false);
            ctx.ArcTo(new Point(0, h - radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(0, 0), true, false);
        }
        clip.Freeze();
        panel.Clip = clip;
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

    private void RunningBackBtn_Click(object sender, RoutedEventArgs e)
    {
        _closeRunningConsent = false;
        ShowOnly(OptionsPage);
        ValidateFolder();
    }

    private void RunningConfirmBtn_Click(object sender, RoutedEventArgs e)
    {
        _closeRunningConsent = true;
        BeginInstall();
    }

    private void TitleCloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (RunningPage.Visibility == Visibility.Visible)
            {
                RunningBackBtn_Click(RunningBackBtn, new RoutedEventArgs());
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
        else if (e.Key == Key.Enter &&
                 RunningPage.Visibility == Visibility.Visible &&
                 Keyboard.FocusedElement is not Button)
        {
            RunningConfirmBtn_Click(RunningConfirmBtn, new RoutedEventArgs());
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

    private void Window_Closed(object? sender, EventArgs e)
    {
        if (_duckTimer == null) return;
        _duckTimer.Stop();
        _duckTimer.Tick -= DuckTimer_Tick;
        _duckTimer = null;
    }

    private void SetupDuckScene_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_duckTimer == null) return;
        _duckHopStart = _duckTime;
        _duckBlinkStart = _duckTime;
        _duckClickUntil = _duckTime + 0.5;
        e.Handled = true;
    }

    private void UpdateDuckStatus()
    {
        if (DuckHint == null) return;
        string text;
        if (DonePage.Visibility == Visibility.Visible)
            text = Loc.T("Готово! Утка довольна.");
        else if (ErrorPage.Visibility == Visibility.Visible)
            text = Loc.T("Что-то пошло не так, попробуем ещё раз.");
        else if (RunningPage.Visibility == Visibility.Visible)
            text = Loc.T("Закрою запущенную копию и продолжу.");
        else if (ProgressPage.Visibility == Visibility.Visible)
            text = Loc.T(_isUpdate ? "Помогаю обновить…" : "Помогаю установить…");
        else
            text = Loc.T(_isUpdate ? "Готова обновить DuckTape" : "Готова помочь с установкой");
        if (!string.Equals(DuckHint.Text, text, StringComparison.Ordinal)) DuckHint.Text = text;
    }

    private void StartDuckAnimation()
    {
        if (_duckTimer != null) return;
        if (!SystemParameters.ClientAreaAnimation)
        {
            ApplyDuckStaticPose();
            return;
        }
        _duckTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _duckTimer.Tick += DuckTimer_Tick;
        _duckTimer.Start();
    }

    private void ApplyDuckStaticPose()
    {
        SetupDuckBreath.ScaleX = 1;
        SetupDuckBreath.ScaleY = 1;
        SetupDuckTilt.Angle = 0;
        SetupDuckLift.Y = 0;
        SetupDuckWing.Angle = 4;
        SetupDuckHeadTilt.Angle = 0;
        SetupDuckHeadMove.X = 0;
        SetupDuckHeadMove.Y = 0;
        SetupDuckCrest.Angle = 0;
        SetupDuckBeak.Angle = 0;
        SetupDuckBeakUpper.Angle = 0;
        SetupDuckEyeBlink.ScaleY = 1;
        SetupDuckEyeGlint.Opacity = 1;
        SetupDuckTear.Opacity = 0;
        SetupDuckTearMove.Y = 0;
        SetupDuckWaterShift.X = 0;
        SetupDuckWaterShift2.X = 0;
        SetupDuckWaterLift.Y = 0;
        SetupDuckWaterLift2.Y = 0;
        SetupDuckBubble1.Opacity = 0;
        SetupDuckBubble2.Opacity = 0;
        SetupDuckBubble3.Opacity = 0;
    }

    private void DuckTimer_Tick(object? sender, EventArgs e)
    {
        const double dt = 0.033;
        _duckTime += dt;
        var target = _installing
            ? 1.0
            : DonePage.Visibility == Visibility.Visible
                ? 2.0
                : ErrorPage.Visibility == Visibility.Visible ? -1.0 : 0.0;
        _duckMood += (target - _duckMood) * (1 - Math.Exp(-dt * 2.4));
        var t = _duckTime;
        var mood = _duckMood;
        var energy = Math.Clamp(mood, 0, 1.6);
        var happy = Math.Clamp(mood - 1, 0, 1);
        var sad = Math.Clamp(-mood, 0, 1);
        var progress = _installing ? Math.Clamp(SetupProgress.Value / 100.0, 0, 1) : 0;

        var breathPhase = Math.Sin(t * 2.2);
        SetupDuckBreath.ScaleY = 1 + 0.022 * breathPhase + 0.008 * happy;
        SetupDuckBreath.ScaleX = 1 - 0.012 * breathPhase;

        SetupDuckTilt.Angle = Math.Sin(t * 1.55) * 1.7 - happy * 2.5 + sad * 5.5;
        SetupDuckHeadTilt.Angle = Math.Sin(t * 1.9 + 0.6) * 1.4 - happy * 2.2 + sad * 3.2;
        SetupDuckHeadMove.X = Math.Sin(t * 1.3) * 0.8;
        SetupDuckHeadMove.Y = Math.Sin(t * 1.7 + 0.4) * 0.6 + sad * 1.2 - happy * 0.6;

        var wingFreq = 2.2 + energy * (5.5 + progress * 3.0) + happy * 2;
        SetupDuckWing.Angle = Math.Clamp(Math.Sin(t * wingFreq) * (2.4 + energy * 7 + happy * 6) + happy * 4 - sad * 4, -12, 18);
        SetupDuckCrest.Angle = Math.Clamp(Math.Sin(t * (2.7 + energy * 7.5) + 0.8) * (2 + energy * 5 + happy * 4) - sad * 6, -14, 18);

        if (t >= _duckNextBlinkAt)
        {
            _duckBlinkStart = t;
            _duckNextBlinkAt = t + 2.4 + _duckRandom.NextDouble() * 3.6;
        }
        var blink = 1.0;
        var blinkAge = t - _duckBlinkStart;
        if (blinkAge >= 0 && blinkAge < 0.15)
            blink = 1 - 0.92 * Math.Pow(Math.Sin(Math.PI * blinkAge / 0.15), 0.65);
        var eyeScale = Math.Clamp(blink * (1 - sad * 0.25) * (1 + happy * 0.04), 0.06, 1.08);
        SetupDuckEyeBlink.ScaleY = eyeScale;
        SetupDuckEyeGlint.Opacity = Math.Clamp((eyeScale - 0.35) / 0.45, 0, 1);

        var clickOpen = 0.0;
        if (t < _duckClickUntil)
            clickOpen = Math.Sin(Math.PI * Math.Clamp((_duckClickUntil - t) / 0.5, 0, 1)) * 9;
        var beak = Math.Clamp(happy * 8 + clickOpen + energy * (2 + Math.Sin(t * 7) * 1.5), 0, 18);
        SetupDuckBeak.Angle = beak;
        SetupDuckBeakUpper.Angle = -beak * 0.6;

        var hop = 0.0;
        var hopAge = t - _duckHopStart;
        if (hopAge >= 0 && hopAge < 0.85) hop = -Math.Sin(Math.PI * hopAge / 0.85) * 10;
        SetupDuckLift.Y = hop - happy * 2.0;

        SetupDuckWaterShift.X = (t * 12.5) % 40;
        SetupDuckWaterShift2.X = 32 - ((t * 13.33) % 32);
        SetupDuckWaterLift.Y = Math.Sin(t * 2.2) * 0.7 + Math.Sin(t * 8) * energy * 0.4;
        SetupDuckWaterLift2.Y = Math.Sin(t * 2.8 + 1) * 0.5;

        AnimateDuckBubble(SetupDuckBubble1, 0, t, energy + progress * 0.5);
        AnimateDuckBubble(SetupDuckBubble2, 1, t, energy + progress * 0.5);
        AnimateDuckBubble(SetupDuckBubble3, 2, t, energy + progress * 0.5);

        SetupDuckTear.Opacity += (sad * 0.78 - SetupDuckTear.Opacity) * (1 - Math.Exp(-dt * 5));
        SetupDuckTearMove.Y = sad > 0.05 ? 1 + 2 * (0.5 + 0.5 * Math.Sin(t * 1.4)) : 0;
    }

    private static void AnimateDuckBubble(System.Windows.Shapes.Ellipse bubble, int index, double t, double energy)
    {
        var phase = (t * (0.32 + index * 0.06) + index * 0.29) % 1.0;
        var x = 172 + index * 9 + Math.Sin(t * 2.1 + index * 1.3) * 2.2;
        var y = 120 - phase * (10 + Math.Min(1.6, energy) * 12);
        Canvas.SetLeft(bubble, x);
        Canvas.SetTop(bubble, y);
        bubble.Opacity = Math.Clamp((0.18 + energy * 0.5) * Math.Sin(Math.PI * phase), 0, 0.8);
    }
}

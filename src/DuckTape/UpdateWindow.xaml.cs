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
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DuckTape.Diagnostics;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Окно доступного обновления: заметки версии, проверка установщика, загрузка с прогрессом
/// и тихий запуск установщика. Portable-сборка только открывает страницу релиза.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateManifest _manifest;
    private readonly UpdateService _service;
    private readonly bool _reduceMotion;
    private CancellationTokenSource? _download;
    private bool _busy;
    private bool _downloaded;
    private string? _setupPath;

    public UpdateWindow(UpdateManifest manifest, UpdateService service)
    {
        _manifest = manifest;
        _service = service;
        InitializeComponent();
        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= OnLanguageChanged;
            _download?.Cancel();
            _download?.Dispose();
            _download = null;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            _download?.Cancel();
            Close();
        };

        AutoInstallCheck.IsChecked = App.Store.Current.AutoInstallUpdate;
        _setupPath = service.SetupPath(manifest);
        _downloaded = UpdateFeed.VerifyFile(_setupPath, manifest.Setup.Size, manifest.Setup.Sha256, out _);
        BuildContent();
        UpdateStatus();
        _reduceMotion = App.Store.Current.ReduceMotion;
        WindowReveal.Prepare(this, _reduceMotion);
        Loaded += (_, _) => WindowReveal.Play(this, _reduceMotion);
    }

    private bool Portable => !_service.IsInstalledCopy;
    private bool Managed => _service.IsManagedCopy;

    private void OnLanguageChanged()
    {
        if (!IsLoaded) return;
        Loc.TranslateTree(this);
        BuildContent();
        if (!_busy) UpdateStatus();
    }

    private void BuildContent()
    {
        SubtitleText.Text = Loc.F("DuckTape {0} готов обновиться до {1}.", _service.CurrentVersion, _manifest.Version);
        CurrentVersionText.Text = _service.CurrentVersion;
        NewVersionText.Text = _manifest.Version;
        // Дату и размер форматируем в языке интерфейса, а не в языке Windows: иначе в английском окне
        // месяц остаётся русским, а десятичная запятая — от системной локали.
        var culture = CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-US" : "ru-RU");
        ReleaseDateText.Text = Loc.F("Опубликовано {0}", _manifest.PublishedAt.ToLocalTime()
            .ToString("d MMMM yyyy", culture));
        SizeText.Text = Loc.F("Размер установщика: {0} МБ", (Math.Max(1, _manifest.Setup.Size) / (1024.0 * 1024.0))
            .ToString("0.0", culture));

        NotesPanel.Children.Clear();
        foreach (var point in _manifest.NotesFor(Loc.IsEnglish))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Border
            {
                Width = 5,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = (Brush)FindResource("Amber"),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 6, 10, 0)
            });
            var text = new TextBlock
            {
                Text = point,
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextSoft"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            NotesPanel.Children.Add(row);
        }

        var note = Portable || Managed;
        PortableNote.Visibility = note ? Visibility.Visible : Visibility.Collapsed;
        PortableNoteText.Text = Managed
            ? UpdateInstaller.ManagedUpdateText(_service.ManagedBy)
            : Loc.T("Portable-сборка проверяет обновления, но не заменяет себя сама. Скачайте новую версию со страницы релиза.");
        // В portable- и managed-режиме всё уже написано в янтарной плашке, поэтому строка статуса не дублирует её.
        StatusPanel.Visibility = note ? Visibility.Collapsed : Visibility.Visible;
        AutoInstallRow.Visibility = note ? Visibility.Collapsed : Visibility.Visible;
        ActionButton.Visibility = Managed ? Visibility.Collapsed : Visibility.Visible;
        UpdateActionText();
    }

    private void UpdateStatus()
    {
        if (Portable)
        {
            LogLink.SetText(StatusText, Loc.T("Portable-сборку нужно скачать вручную: автоматическая замена работающего файла не выполняется."));
            return;
        }
        if (Managed)
        {
            LogLink.SetText(StatusText, UpdateInstaller.ManagedUpdateText(_service.ManagedBy));
            return;
        }
        if (_downloaded)
        {
            LogLink.SetText(StatusText, Loc.T("Установщик загружен и проверен по размеру и SHA-256."));
            return;
        }
        LogLink.SetText(StatusText, Loc.T("Установщик будет проверен по размеру и SHA-256 перед запуском."));
    }

    private void UpdateActionText()
    {
        ActionButton.Content = Managed
            ? Loc.T("Обновить")
            : Portable
                ? Loc.T("Скачать новую версию")
                : _downloaded
                    ? Loc.T("Установить и перезапустить")
                    : Loc.T("Обновить");
        ActionButton.IsEnabled = !_busy && !Managed;
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _download?.Cancel();
            return;
        }
        if (Managed) return;
        if (Portable)
        {
            OpenReleasePage();
            return;
        }
        if (_downloaded && _setupPath != null)
        {
            ApplyAndExit();
            return;
        }

        _busy = true;
        _download = new CancellationTokenSource();
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgress.Value = 0;
        ProgressText.Text = Loc.T("Загрузка…");
        LogLink.SetText(StatusText, Loc.T("Скачиваем установщик и проверяем контрольные данные."));
        ActionButton.Content = Loc.T("Отмена");
        ActionButton.IsEnabled = true;
        SkipButton.IsEnabled = false;
        AutoInstallCheck.IsEnabled = false;

        var progress = new Progress<double>(value =>
        {
            DownloadProgress.Value = Math.Clamp(value * 100, 0, 100);
            ProgressText.Text = Loc.F("Загрузка… {0}%", (int)Math.Round(DownloadProgress.Value));
        });

        var applyAfter = false;
        try
        {
            var result = await _service.DownloadAsync(_manifest, progress, _download.Token);
            if (result.Ok && result.Path != null)
            {
                _setupPath = result.Path;
                _downloaded = true;
                DownloadProgress.Value = 100;
                ProgressText.Text = Loc.T("Загрузка завершена.");
                if (App.Store.Current.AutoInstallUpdate)
                {
                    applyAfter = true;
                }
                else
                {
                    LogLink.SetText(StatusText, Loc.T("Установщик загружен и проверен. Можно установить обновление и перезапустить DuckTape."));
                }
            }
            else if (result.Error == "canceled")
            {
                LogLink.SetText(StatusText, Loc.T("Загрузка отменена."));
            }
            else
            {
                Log.Warn("update.download", result.Error ?? "unknown");
                LogLink.SetText(StatusText, Loc.T("Не удалось скачать обновление. Подробности записаны в duck.log."));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("update.download", ex);
            LogLink.SetText(StatusText, Loc.T("Не удалось скачать обновление. Подробности записаны в duck.log."));
        }
        finally
        {
            _busy = false;
            _download?.Dispose();
            _download = null;
            SkipButton.IsEnabled = true;
            AutoInstallCheck.IsEnabled = true;
            UpdateActionText();
        }
        if (applyAfter) ApplyAndExit();
    }

    private void ApplyAndExit()
    {
        if (Managed) return;
        string? error = "missing";
        if (_setupPath == null || !UpdateFeed.VerifyFile(_setupPath, _manifest.Setup.Size, _manifest.Setup.Sha256, out error))
        {
            Log.Warn("update.verify", error ?? "missing");
            LogLink.SetText(StatusText, Loc.T("Файл обновления не прошёл проверку. Скачайте его ещё раз."));
            _downloaded = false;
            UpdateActionText();
            return;
        }

        try
        {
            var installDir = Path.GetDirectoryName(_service.ExecutablePath) ?? "";
            var settings = App.Store.Current;
            var started = UpdateInstaller.Launch(_setupPath, installDir, Loc.Language, _service.CurrentVersion,
                settings.AutoStart, UpdateInstaller.HasDesktopShortcut());
            if (started == null) throw new InvalidOperationException("setup did not start");
            Log.Info("update.install", "version=" + _manifest.Version + " setup=" + _setupPath);
            App.RequestExit();
        }
        catch (Exception ex)
        {
            Log.Warn("update.install", ex);
            LogLink.SetText(StatusText, Loc.T("Не удалось запустить установщик. Подробности записаны в duck.log."));
            MessageBox.Show(Loc.T("Не удалось запустить установщик обновления. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        App.Store.Current.SkippedUpdateVersion = _manifest.Version;
        App.Store.Save();
        _service.SkipAvailable();
        Close();
    }

    private void AutoInstall_Click(object sender, RoutedEventArgs e)
    {
        var value = AutoInstallCheck.IsChecked == true;
        if (App.Store.Current.AutoInstallUpdate == value) return;
        App.Store.Current.AutoInstallUpdate = value;
        App.Store.Save();
    }

    private void ReleasePage_Click(object sender, RoutedEventArgs e) => OpenReleasePage();

    private void OpenReleasePage()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = UpdateFeed.ReleasePageUrl(_manifest.Version),
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn("update.release-page", ex);
            MessageBox.Show(Loc.T("Не удалось открыть страницу релиза. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _download?.Cancel();
        Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}

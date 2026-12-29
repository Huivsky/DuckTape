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
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Forms;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;
using Application = System.Windows.Application;

namespace DuckTape.Tray;

public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly MainWindow _window;
    private readonly AudioDuckingEngine _engine;
    private readonly SettingsStore _store;

    private Icon? _idleIcon;
    private Icon? _duckIcon;
    private Icon? _errorIcon;
    private Icon? _offIcon;
    private EngineStatus _lastStatus = (EngineStatus)(-1);
    private TrayMenuWindow? _openMenu;
    private bool _disposed;

    public TrayIconHost(MainWindow window, AudioDuckingEngine engine, SettingsStore store)
    {
        _window = window;
        _engine = engine;
        _store = store;

        using (var baseBitmap = LoadDuckBitmap())
        {
            _idleIcon = BuildIcon(baseBitmap, TrayLook.Idle);
            _duckIcon = BuildIcon(baseBitmap, TrayLook.Ducking);
            _errorIcon = BuildIcon(baseBitmap, TrayLook.Error);
            _offIcon = BuildIcon(baseBitmap, TrayLook.Off);
        }

        _icon = new NotifyIcon
        {
            Icon = _idleIcon,
            Visible = true,
            Text = "DuckTape"
        };

        // Что делает одиночный и двойной клик, решает пользователь в «Настройки → Интерфейс».
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RunOnUi(() => RunTrayAction(_store.Current.TrayClick));
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RunOnUi(() => RunTrayAction(_store.Current.TrayDoubleClick));
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) RunOnUi(ShowMenuAtCursor);
        };

        _engine.SnapshotChanged += OnSnapshot;
        _store.Changed += OnSettingsChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        if (App.Updates != null) App.Updates.AvailableChanged += OnUpdateAvailableChanged;

        UpdateTrayPresentation();
    }

    private void OnSettingsChanged(AppSettings settings) =>
        RunOnUi(UpdateTrayPresentation);

    private void OnLanguageChanged() =>
        RunOnUi(UpdateTrayPresentation);

    private void OnUpdateAvailableChanged() =>
        RunOnUi(RefreshOpenMenu);

    private void UpdateTrayPresentation()
    {
        if (_disposed) return;
        try
        {
            UpdateTrayIcon();
            UpdateTrayTooltip();
            RefreshOpenMenu();
        }
        catch (Exception ex) { Log.Warn("tray.presentation", ex); }
    }

    private void UpdateTrayIcon()
    {
        if (_disposed) return;
        var status = !_store.Current.Enabled || _engine.Paused ? EngineStatus.Off : _lastStatus;
        _icon.Icon = status switch
        {
            EngineStatus.Ducking => _duckIcon,
            EngineStatus.SourceMissing or EngineStatus.DeviceMissing => _errorIcon,
            EngineStatus.Listening => _idleIcon,
            EngineStatus.Off => _offIcon,
            _ => _idleIcon
        };
    }

    private void UpdateTrayTooltip()
    {
        if (_disposed) return;
        var text = TrayMenuModelFactory.Tooltip(_store.Current, _engine.Paused, _lastStatus);
        if (_icon.Text != text) _icon.Text = text;
    }

    private TrayMenuModel BuildMenuModel() => TrayMenuModelFactory.Build(
        _store.Current,
        _engine.Paused,
        _lastStatus,
        _engine.ForceDucked,
        App.Updates?.Available?.Version);

    private void RefreshOpenMenu()
    {
        if (_disposed) return;
        try { _openMenu?.Refresh(); }
        catch (Exception ex) { Log.Warn("tray.menu-refresh", ex); }
    }

    private void ShowMenuAtCursor()
    {
        if (_disposed) return;
        CloseOpenMenu();
        try
        {
            var cursor = Cursor.Position;
            var menu = new TrayMenuWindow(
                getModel: BuildMenuModel,
                togglePower: TogglePowerFromTray,
                forceDuckOrRestore: ToggleForceDuckFromTray,
                selectProfile: ApplyProfileFromTray,
                openWindow: ShowWindow,
                openSettings: OpenSettingsFromTray,
                openUpdate: OpenUpdateFromTray,
                exit: App.RequestExit);
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(_openMenu, menu)) _openMenu = null;
            };
            _openMenu = menu;
            menu.ShowMenu(cursor.X, cursor.Y);
        }
        catch (Exception ex)
        {
            Log.Warn("tray.menu", ex);
            _openMenu = null;
        }
    }

    private void CloseOpenMenu()
    {
        var menu = _openMenu;
        _openMenu = null;
        if (menu == null) return;
        try { menu.Dismiss(); }
        catch (Exception ex) { Log.Warn("tray.menu-close", ex); }
    }

    private void TogglePowerFromTray()
    {
        var s = _store.Current;
        var turningOn = !s.Enabled || _engine.Paused;
        if (turningOn)
        {
            if (_engine.Paused) _engine.SetPaused(false);
            s.Enabled = true;
        }
        else
        {
            s.Enabled = false;
        }
        _store.NotifyChanged();
        _window.ReloadFromSettings();
        UpdateTrayPresentation();
    }

    private void ToggleForceDuckFromTray()
    {
        if (_engine.ForceDucked)
        {
            _engine.RestoreNow();
            return;
        }
        ForceDuckFromSettings();
    }

    private void ApplyProfileFromTray(string name)
    {
        if (!_store.Current.HasProfile(name)) return;
        _store.Current.ApplyProfile(name);
        _store.NotifyChanged();
        _window.ReloadFromSettings();
        UpdateTrayPresentation();
    }

    private void OpenSettingsFromTray()
    {
        ShowWindow();
        _window.OpenSettingsTab();
    }

    private void OpenUpdateFromTray()
    {
        if (App.Updates?.Available is { } update) App.ShowUpdateWindow(update);
    }

    /// <summary>Короткое уведомление Windows от трея (например, об автопереключении профиля).</summary>
    public void ShowInfo(string text)
    {
        if (_disposed) return;
        try { _icon.ShowBalloonTip(3000, "DuckTape", text, ToolTipIcon.Info); }
        catch (Exception ex) { Log.Warn("tray.notify", ex); }
    }

    private void ForceDuckFromSettings()
    {
        var seconds = Math.Clamp(_store.Current.ManualDuckSeconds, 0, 600);
        if (seconds > 0) _engine.ForceDuck(TimeSpan.FromSeconds(seconds));
        else _engine.ForceDuckIndefinitely();
    }

    private void OnSnapshot(EngineSnapshot snapshot)
    {
        if (_disposed) return;
        if (snapshot.Status == _lastStatus) return;
        var previous = _lastStatus;
        _lastStatus = snapshot.Status;
        NotifyIfNeeded(previous, snapshot.Status);
        RunOnUi(UpdateTrayPresentation);
    }

    /// <summary>Системное уведомление при ошибке устройства и при выключении/паузе, если включено в настройках.</summary>
    private void NotifyIfNeeded(EngineStatus previous, EngineStatus status)
    {
        try
        {
            var settings = _store.Current;
            if (settings.NotifyOnError && status is EngineStatus.DeviceMissing or EngineStatus.SourceMissing &&
                previous is not (EngineStatus.DeviceMissing or EngineStatus.SourceMissing))
            {
                _icon.ShowBalloonTip(4000, "DuckTape",
                    status == EngineStatus.DeviceMissing
                        ? Loc.T("Пропало устройство вывода. Проверьте наушники или колонки.")
                        : Loc.T("Приложение-источник не найдено. Проверьте, запущено ли оно."),
                    ToolTipIcon.Warning);
            }
            else if (settings.NotifyOnDisable && status == EngineStatus.Off && previous != EngineStatus.Off)
            {
                RunOnUi(() =>
                {
                    if (_disposed) return;
                    _icon.ShowBalloonTip(3000, "DuckTape",
                        _engine.Paused ? Loc.T("Приглушение на паузе.") : Loc.T("DuckTape выключен."),
                        ToolTipIcon.Info);
                });
            }
        }
        catch (Exception ex) { Log.Warn("tray.notify", ex); }
    }

    /// <summary>Действие клика по иконке: то же, что умеют горячие клавиши.</summary>
    private void RunTrayAction(TrayClickAction action)
    {
        switch (action)
        {
            case TrayClickAction.ToggleWindow: ToggleWindow(); break;
            case TrayClickAction.TogglePause:
                _engine.TogglePaused();
                UpdateTrayPresentation();
                break;
            case TrayClickAction.ToggleEnabled:
                _store.Current.Enabled = !_store.Current.Enabled;
                _store.NotifyChanged();
                _window.ReloadFromSettings();
                break;
            case TrayClickAction.ForceDuck: ForceDuckFromSettings(); break;
            case TrayClickAction.RestoreVolume: _engine.RestoreNow(); break;
        }
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private void ShowWindow()
    {
        var wasHidden = !_window.IsVisible;
        var reduceMotion = _store.Current.ReduceMotion;
        if (wasHidden)
        {
            CenterWindowOnCursorMonitor();
            WindowReveal.Prepare(_window, reduceMotion);
        }

        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
        if (wasHidden) WindowReveal.Play(_window, reduceMotion);
    }

    private void CenterWindowOnCursorMonitor()
    {
        try
        {
            // Окно ещё ни разу не показывалось: WindowStartupLocation=CenterScreen сам поставит его
            // по центру монитора с курсором, а DPI мы пока не знаем.
            var source = PresentationSource.FromVisual(_window);
            if (source?.CompositionTarget == null) return;

            var cursor = Cursor.Position;
            var screen = Screen.FromPoint(cursor);
            var wa = screen.WorkingArea;

            var width = _window.ActualWidth > 0 ? _window.ActualWidth : _window.Width;
            var height = _window.ActualHeight > 0 ? _window.ActualHeight : _window.Height;

            // WPF работает в device-independent pixels, WinForms даёт физические пиксели.
            var m = source.CompositionTarget.TransformFromDevice;
            var topLeft = m.Transform(new System.Windows.Point(wa.Left, wa.Top));
            var bottomRight = m.Transform(new System.Windows.Point(wa.Right, wa.Bottom));

            _window.Left = topLeft.X + Math.Max(0, (bottomRight.X - topLeft.X - width) / 2);
            _window.Top = topLeft.Y + Math.Max(0, (bottomRight.Y - topLeft.Y - height) / 2);
        }
        catch (Exception ex) { Log.Warn("tray.center-window", ex); }
    }

    private void ToggleWindow()
    {
        if (_window.IsVisible && _window.WindowState != WindowState.Minimized)
            _window.Hide();
        else
            ShowWindow();
    }

    private enum TrayLook { Idle, Ducking, Error, Off }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>Утка из DuckTape.ico в размере, который лучше всего подходит трею.</summary>
    private static Bitmap LoadDuckBitmap()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/DuckTape.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                using var icon = new Icon(stream, new System.Drawing.Size(32, 32));
                return icon.ToBitmap();
            }
        }
        catch (Exception ex) { Log.Warn("tray.load-icon", ex); }

        // Запасной вариант, если ресурс не прочитался: янтарный круг.
        var fallback = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(fallback))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(240, 168, 37));
            g.FillEllipse(brush, 4, 4, 24, 24);
        }
        return fallback;
    }

    private static Icon BuildIcon(Bitmap duck, TrayLook look)
    {
        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);

            using (var attrs = new System.Drawing.Imaging.ImageAttributes())
            {
                if (look == TrayLook.Off || look == TrayLook.Error)
                {
                    // серая, полупрозрачная утка: «спит» или «ждёт»
                    var gray = new System.Drawing.Imaging.ColorMatrix(new[]
                    {
                        new[] { 0.30f, 0.30f, 0.30f, 0f, 0f },
                        new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                        new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                        new[] { 0f, 0f, 0f, look == TrayLook.Off ? 0.70f : 0.85f, 0f },
                        new[] { 0f, 0f, 0f, 0f, 1f }
                    });
                    attrs.SetColorMatrix(gray);
                }

                g.DrawImage(duck, new Rectangle(0, 0, 32, 32), 0, 0, duck.Width, duck.Height, GraphicsUnit.Pixel, attrs);
            }

            if (look == TrayLook.Ducking || look == TrayLook.Error)
            {
                var dot = look == TrayLook.Ducking ? Color.FromArgb(90, 211, 143) : Color.FromArgb(224, 90, 84);
                using var ring = new SolidBrush(Color.FromArgb(20, 28, 36));
                using var fill = new SolidBrush(dot);
                g.FillEllipse(ring, 17, 17, 15, 15);
                g.FillEllipse(fill, 19, 19, 11, 11);
            }
        }

        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _engine.SnapshotChanged -= OnSnapshot;
            _store.Changed -= OnSettingsChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
            if (App.Updates != null) App.Updates.AvailableChanged -= OnUpdateAvailableChanged;
            CloseOpenMenu();
            _icon.Visible = false;
            _icon.Dispose();
            _idleIcon?.Dispose();
            _duckIcon?.Dispose();
            _errorIcon?.Dispose();
            _offIcon?.Dispose();
        }
        catch (Exception ex) { Log.Warn("tray.dispose", ex); }
    }
}

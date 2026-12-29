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
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DuckTape.Diagnostics;
using DuckTape.Ui;

namespace DuckTape.Tray;

/// <summary>
/// Меню трея в стиле приложения: одно небольшое прозрачное окно с тенью,
/// подменю профилей во всплывающей панели и едиными состояниями наведения.
/// </summary>
public partial class TrayMenuWindow : Window
{
    private const double ShadowMargin = 14;
    private const double PopupShadowMargin = 12;

    private readonly Func<TrayMenuModel> _getModel;
    private readonly Action _togglePower;
    private readonly Action _forceDuckOrRestore;
    private readonly Action<string> _selectProfile;
    private readonly Action _openWindow;
    private readonly Action _openSettings;
    private readonly Action _openUpdate;
    private readonly Action _exit;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _popupCloseTimer;

    private readonly bool _dismissOnDeactivate;
    private string _profileSignature = "";
    private bool _closing;

    public TrayMenuWindow(
        Func<TrayMenuModel> getModel,
        Action togglePower,
        Action forceDuckOrRestore,
        Action<string> selectProfile,
        Action openWindow,
        Action openSettings,
        Action openUpdate,
        Action exit,
        bool dismissOnDeactivate = true)
    {
        _dismissOnDeactivate = dismissOnDeactivate;
        _getModel = getModel ?? throw new ArgumentNullException(nameof(getModel));
        _togglePower = togglePower ?? throw new ArgumentNullException(nameof(togglePower));
        _forceDuckOrRestore = forceDuckOrRestore ?? throw new ArgumentNullException(nameof(forceDuckOrRestore));
        _selectProfile = selectProfile ?? throw new ArgumentNullException(nameof(selectProfile));
        _openWindow = openWindow ?? throw new ArgumentNullException(nameof(openWindow));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _openUpdate = openUpdate ?? throw new ArgumentNullException(nameof(openUpdate));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));

        InitializeComponent();
        ProfilePopup.CustomPopupPlacementCallback = PlaceProfilePopup;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _refreshTimer.Tick += (_, _) => Refresh();

        _popupCloseTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _popupCloseTimer.Tick += (_, _) => CloseProfilePopupIfPointerLeft();

        Refresh();
    }

    /// <summary>Показывает меню рядом с курсором, не выходя за рабочую область его монитора.</summary>
    public void ShowMenu(int screenX, int screenY)
    {
        if (_closing) return;
        Refresh();
        Opacity = 0;
        Show();
        UpdateLayout();
        try { PositionAt(screenX, screenY); }
        catch (Exception ex) { Log.Warn("tray.menu-position", ex); }
        Opacity = 1;
        _refreshTimer.Start();
        Activate();
        Focus();
    }

    /// <summary>Закрывает меню без выбора пункта (клик мимо, Esc, повторный клик по трею).</summary>
    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        try
        {
            _refreshTimer.Stop();
            _popupCloseTimer.Stop();
            if (ProfilePopup.IsOpen) ProfilePopup.IsOpen = false;
            Close();
        }
        catch (Exception ex) { Log.Warn("tray.menu-close", ex); }
    }

    /// <summary>Обновляет подписи и состояние, не пересоздавая открытое окно.</summary>
    public void Refresh()
    {
        if (_closing || !IsInitialized) return;
        try
        {
            var model = _getModel();
            ApplyStatus(model);
            PowerText.Text = model.PowerActionText;
            ForceText.Text = model.ForceDuckActionText;
            OpenText.Text = Loc.T("Открыть DuckTape");
            SettingsText.Text = Loc.T("Настройки");
            ExitText.Text = Loc.T("Выход");
            if (string.IsNullOrWhiteSpace(model.ProfileName))
            {
                ProfileText.Text = Loc.T("Профиль");
                StatusLine.Text = model.StatusText;
            }
            else
            {
                var profile = Loc.F("Профиль: {0}", model.ProfileName);
                ProfileText.Text = profile;
                StatusLine.Text = model.StatusText + " · " + profile;
            }
            UpdateText.Text = model.UpdateText ?? "";
            UpdateButton.Visibility = string.IsNullOrWhiteSpace(model.UpdateText)
                ? Visibility.Collapsed
                : Visibility.Visible;
            ApplyProfiles(model);
        }
        catch (Exception ex) { Log.Warn("tray.menu-refresh", ex); }
    }

    private void ApplyStatus(TrayMenuModel model)
    {
        string dotKey;
        string textKey;
        switch (model.StatusKind)
        {
            case TrayMenuStatusKind.Listening:
                dotKey = "Good";
                textKey = "Text";
                break;
            case TrayMenuStatusKind.Ducking:
                dotKey = "Amber";
                textKey = "Amber";
                break;
            case TrayMenuStatusKind.Paused:
                dotKey = "TextDim";
                textKey = "TextSoft";
                break;
            case TrayMenuStatusKind.Error:
                dotKey = "Danger";
                textKey = "Danger";
                break;
            default:
                dotKey = "TextDim";
                textKey = "TextDim";
                break;
        }
        StatusDot.Fill = (Brush)FindResource(dotKey);
        StatusLine.Foreground = (Brush)FindResource(textKey);
    }

    private void ApplyProfiles(TrayMenuModel model)
    {
        var signature = Loc.Language + "\u001f" + string.Join("\u001f", model.Profiles.Select(p =>
            string.Join("\u001e", p.Name, p.DisplayName, p.IsActive.ToString(), p.IsModified.ToString(), p.ModifiedText)));
        if (signature == _profileSignature) return;
        _profileSignature = signature;
        ProfileList.ItemsSource = model.Profiles;
    }

    private void PositionAt(int screenX, int screenY)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var wa = System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point(screenX, screenY)).WorkingArea;
        double scaleX = 0, scaleY = 0;
        try
        {
            var monitor = MonitorFromPoint(new POINT { X = screenX, Y = screenY }, 2);
            if (monitor != IntPtr.Zero &&
                GetDpiForMonitor(monitor, 0, out var dpiX, out var dpiY) == 0 &&
                dpiX > 0 && dpiY > 0)
            {
                scaleX = dpiX / 96.0;
                scaleY = dpiY / 96.0;
            }
        }
        catch (Exception ex) { Log.Warn("tray.menu-dpi", ex); }
        if (scaleX <= 0 || scaleY <= 0)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            scaleX = dpi.DpiScaleX;
            scaleY = dpi.DpiScaleY;
        }

        var panelWidth = (int)Math.Ceiling(Shell.ActualWidth * scaleX);
        var panelHeight = (int)Math.Ceiling(Shell.ActualHeight * scaleY);
        var marginX = (int)Math.Ceiling(ShadowMargin * scaleX);
        var marginY = (int)Math.Ceiling(ShadowMargin * scaleY);
        var gap = Math.Max(4, (int)Math.Round(8 * scaleX));

        // Меню раскрывается вверх-влево от курсора: так оно оказывается над треем.
        var left = screenX - panelWidth;
        var top = screenY - panelHeight;
        if (top + panelHeight > wa.Bottom - gap) top = wa.Bottom - gap - panelHeight;
        if (top < wa.Top + gap) top = wa.Top + gap;
        if (left < wa.Left + gap) left = wa.Left + gap;
        if (left + panelWidth > wa.Right - gap) left = wa.Right - gap - panelWidth;

        SetWindowPos(hwnd, new IntPtr(-1), left - marginX, top - marginY, 0, 0,
            SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Подменю профилей раскрывается сбоку от меню: слева, если там есть место,
    /// иначе справа. По вертикали оно не выходит за рабочую область монитора.
    /// </summary>
    private CustomPopupPlacement[] PlaceProfilePopup(Size popupSize, Size targetSize, System.Windows.Point offset)
    {
        var x = -(popupSize.Width + 14);
        var y = -16.0;
        try
        {
            var targetTopLeft = ProfileButton.PointToScreen(new System.Windows.Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(ProfileButton);
            var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
            var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
            var screen = System.Windows.Forms.Screen.FromPoint(
                new System.Drawing.Point((int)targetTopLeft.X, (int)targetTopLeft.Y)).WorkingArea;

            var visibleInsetX = PopupShadowMargin * scaleX;
            var visibleInsetY = PopupShadowMargin * scaleY;
            var borderWidthPx = popupSize.Width * scaleX;
            var borderHeightPx = popupSize.Height * scaleY;
            var gap = 6 * scaleX;
            // Кнопка профиля на 6 DIP правее левого и левее правого края панели (рамка и отступ).
            var panelLeftPx = targetTopLeft.X - 6 * scaleX;
            var panelRightPx = targetTopLeft.X + targetSize.Width * scaleX + 6 * scaleX;

            var leftX = panelLeftPx - gap - visibleInsetX - borderWidthPx;
            var rightX = panelRightPx + gap - visibleInsetX;
            var chosenX = leftX + visibleInsetX >= screen.Left + 4 * scaleX ? leftX : rightX;
            chosenX = Math.Min(chosenX, screen.Right - 4 * scaleX - borderWidthPx - visibleInsetX);
            chosenX = Math.Max(chosenX, screen.Left + 4 * scaleX - visibleInsetX);
            x = (chosenX - targetTopLeft.X) / scaleX;

            var minVisibleTopPx = screen.Top + 4 * scaleY;
            var maxVisibleTopPx = Math.Max(minVisibleTopPx,
                screen.Bottom - 4 * scaleY - borderHeightPx);
            var visibleTopPx = Math.Clamp(targetTopLeft.Y - 4 * scaleY, minVisibleTopPx, maxVisibleTopPx);
            y = (visibleTopPx - targetTopLeft.Y - visibleInsetY) / scaleY;
        }
        catch (Exception ex) { Log.Warn("tray.menu-popup-position", ex); }

        return new[] { new CustomPopupPlacement(new System.Windows.Point(x, y), PopupPrimaryAxis.Horizontal) };
    }

    private void RunAndClose(Action action)
    {
        if (_closing) return;
        _closing = true;
        try
        {
            _refreshTimer.Stop();
            _popupCloseTimer.Stop();
            if (ProfilePopup.IsOpen) ProfilePopup.IsOpen = false;
            Close();
        }
        catch (Exception ex) { Log.Warn("tray.menu-close", ex); }

        try { action(); }
        catch (Exception ex) { Log.Warn("tray.menu-action", ex); }
    }

    private void OpenProfilePopup(bool focusFirst)
    {
        if (_closing) return;
        _popupCloseTimer.Stop();
        ProfilePopup.IsOpen = true;
        ProfileButton.IsChecked = true;
        if (!focusFirst) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_closing || !ProfilePopup.IsOpen) return;
            var items = ProfileButtons();
            if (items.Count > 0) items[0].Focus();
        }));
    }

    private void CloseProfilePopup()
    {
        _popupCloseTimer.Stop();
        if (ProfilePopup.IsOpen) ProfilePopup.IsOpen = false;
        ProfileButton.IsChecked = false;
    }

    private void CloseProfilePopupIfPointerLeft()
    {
        _popupCloseTimer.Stop();
        if (!ProfileButton.IsMouseOver && !ProfilePopupBorder.IsMouseOver) CloseProfilePopup();
    }

    private List<Control> MainButtons()
    {
        var items = new List<Control> { PowerButton, ForceButton, ProfileButton, OpenButton, SettingsButton, ExitButton };
        if (UpdateButton.Visibility == Visibility.Visible) items.Insert(5, UpdateButton);
        return items;
    }

    private List<Control> ProfileButtons() => FindVisualChildren<Button>(ProfileList).Cast<Control>().ToList();

    private static List<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) found.Add(match);
            found.AddRange(FindVisualChildren<T>(child));
        }
        return found;
    }

    private static void MoveFocus(IList<Control> items, int direction)
    {
        if (items.Count == 0) return;
        var current = Keyboard.FocusedElement as Control;
        var index = -1;
        for (var i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], current)) { index = i; break; }
        if (index < 0) index = direction > 0 ? -1 : 0;
        index = (index + direction + items.Count) % items.Count;
        items[index].Focus();
    }

    private void Power_Click(object sender, RoutedEventArgs e) => RunAndClose(_togglePower);
    private void Force_Click(object sender, RoutedEventArgs e) => RunAndClose(_forceDuckOrRestore);
    private void Open_Click(object sender, RoutedEventArgs e) => RunAndClose(_openWindow);
    private void Settings_Click(object sender, RoutedEventArgs e) => RunAndClose(_openSettings);
    private void Update_Click(object sender, RoutedEventArgs e) => RunAndClose(_openUpdate);
    private void Exit_Click(object sender, RoutedEventArgs e) => RunAndClose(_exit);

    private void ProfileItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TrayProfileItem item) return;
        RunAndClose(() => _selectProfile(item.Name));
    }

    private void ProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ProfilePopup.IsOpen) OpenProfilePopup(false);
        // ToggleButton успевает переключить IsChecked до Click; возвращаем состояние открытой панели.
        ProfileButton.IsChecked = ProfilePopup.IsOpen;
    }

    private void ProfileButton_MouseEnter(object sender, MouseEventArgs e)
    {
        _popupCloseTimer.Stop();
        if (!_closing && !ProfilePopup.IsOpen) OpenProfilePopup(false);
    }

    private void ProfileButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (ProfilePopup.IsOpen) _popupCloseTimer.Start();
    }

    private void ProfilePopup_MouseEnter(object sender, MouseEventArgs e) => _popupCloseTimer.Stop();

    private void ProfilePopup_MouseLeave(object sender, MouseEventArgs e)
    {
        if (ProfilePopup.IsOpen && !ProfileButton.IsMouseOver) _popupCloseTimer.Start();
    }

    private void ProfilePopup_Closed(object? sender, EventArgs e)
    {
        ProfileButton.IsChecked = false;
        _popupCloseTimer.Stop();
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_dismissOnDeactivate && !_closing) Dismiss();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (ProfilePopup.IsOpen)
            {
                CloseProfilePopup();
                ProfileButton.Focus();
            }
            else
            {
                Dismiss();
            }
            e.Handled = true;
        }
        else if ((e.Key is Key.Down or Key.Up) && !ProfilePopup.IsOpen)
        {
            MoveFocus(MainButtons(), e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
        }
        else if (e.Key == Key.Right && ReferenceEquals(Keyboard.FocusedElement, ProfileButton))
        {
            OpenProfilePopup(true);
            e.Handled = true;
        }
    }

    private void ProfilePopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.Left)
        {
            CloseProfilePopup();
            ProfileButton.Focus();
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Up)
        {
            MoveFocus(ProfileButtons(), e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}

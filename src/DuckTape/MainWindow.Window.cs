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
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Фиксированный размер окна: при запуске считается минимальный размер, при котором
/// главная страница целиком помещается без прокрутки, и жёстко фиксируется.
/// Размер нельзя менять мышью, разворачивать на весь экран или сворачивать в полноэкранный режим.
/// </summary>
public partial class MainWindow
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmSysCommand = 0x0112;
    private const int ScMaximize = 0xF030;
    private const int ScMaximize2 = 0xF032;

    private HwndSource? _windowSource;
    private WindowState _lastWindowState = WindowState.Normal;
    private bool _fixedSizeReady;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    // Нижний предел ширины: на коротких английских подписях «Лента» уже, чем на русских,
    // а размер окна фиксируется один раз и не должен зависеть от языка запуска.
    private const double MinWindowWidth = 1000;

    /// <summary>
    /// Измерить главную страницу без ограничений и зафиксировать окно ровно по её естественному размеру.
    /// Вызывается при запуске и когда меняется высота «Ленты» (панель профилей, подсказка):
    /// размер окна всегда совпадает с содержимым, без пустой полосы внизу.
    /// </summary>
    private void ApplyFixedWindowSize()
    {
        if (Content is not FrameworkElement root) return;
        if (PaneTape == null || PaneApps == null || PaneSettings == null || QuickPanel == null) return;

        // Меряем именно главную страницу: остальные вкладки и выезжающая панель не должны
        // раздувать естественную высоту окна, даже если сейчас открыты. Панель профилей
        // учитывается только когда она действительно показана.
        var tapeVisibility = PaneTape.Visibility;
        var appsVisibility = PaneApps.Visibility;
        var settingsVisibility = PaneSettings.Visibility;
        var quickVisibility = QuickPanel.Visibility;
        var tourVisibility = TourLayer?.Visibility ?? Visibility.Collapsed;
        try
        {
            PaneTape.Visibility = Visibility.Visible;
            PaneApps.Visibility = Visibility.Collapsed;
            PaneSettings.Visibility = Visibility.Collapsed;
            QuickPanel.Visibility = Visibility.Collapsed;
            if (TourLayer != null) TourLayer.Visibility = Visibility.Collapsed;

            InvalidateMeasureTree(root);
            root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var desired = root.DesiredSize;
            if (double.IsNaN(desired.Width) || double.IsNaN(desired.Height) ||
                double.IsInfinity(desired.Width) || double.IsInfinity(desired.Height) ||
                desired.Width <= 0 || desired.Height <= 0)
                return;

            // Если экран меньше естественного размера, упираемся в рабочую область, иначе окно
            // вылезет за пределы монитора и часть интерфейса станет недоступна.
            var work = SystemParameters.WorkArea;
            var areaWidth = work.Width > 0 ? work.Width : SystemParameters.PrimaryScreenWidth;
            var areaHeight = work.Height > 0 ? work.Height : SystemParameters.PrimaryScreenHeight;
            var naturalWidth = Math.Max(Math.Ceiling(desired.Width), MinWindowWidth);
            var width = Math.Max(1, Math.Min(naturalWidth, Math.Floor(areaWidth)));
            var height = Math.Max(1, Math.Min(Math.Ceiling(desired.Height), Math.Floor(areaHeight)));

            var oldWidth = Width;
            var oldHeight = Height;
            var oldLeft = Left;
            var oldTop = Top;
            var keepCenter = IsVisible && !double.IsNaN(oldWidth) && !double.IsNaN(oldHeight) &&
                             !double.IsNaN(oldLeft) && !double.IsNaN(oldTop);

            // Сначала снимаем старые ограничения, чтобы новый размер не конфликтовал со старым максимумом.
            MaxWidth = double.PositiveInfinity;
            MaxHeight = double.PositiveInfinity;
            MinWidth = width;
            MinHeight = height;
            MaxWidth = width;
            MaxHeight = height;
            Width = width;
            Height = height;
            if (keepCenter)
            {
                Left = oldLeft + (oldWidth - width) / 2;
                Top = oldTop + (oldHeight - height) / 2;
            }
            ResizeMode = ResizeMode.NoResize;
            _fixedSizeReady = true;
        }
        finally
        {
            PaneTape.Visibility = tapeVisibility;
            PaneApps.Visibility = appsVisibility;
            PaneSettings.Visibility = settingsVisibility;
            QuickPanel.Visibility = quickVisibility;
            if (TourLayer != null) TourLayer.Visibility = tourVisibility;
            // Возвращаем обычные ограничения: следующий проход раскладки должен
            // перемерить дерево под фактический размер окна, а не под бесконечность.
            InvalidateMeasureTree(root);
        }
    }

    /// <summary>
    /// Сбросить кэш измерений всего поддерева. Без этого дочерние элементы, уже разложенные
    /// под старую ширину, при повторном замере возвращают старый DesiredSize и порог «плывёт».
    /// </summary>
    private static void InvalidateMeasureTree(DependencyObject node)
    {
        if (node is UIElement element) element.InvalidateMeasure();
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            InvalidateMeasureTree(VisualTreeHelper.GetChild(node, i));
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (source == null) return;
        _windowSource = source;
        _windowSource.AddHook(WindowWndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_windowSource != null)
        {
            _windowSource.RemoveHook(WindowWndProc);
            _windowSource = null;
        }
        base.OnClosed(e);
    }

    private IntPtr WindowWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSysCommand)
        {
            // Разворачивание с клавиатуры, из меню окна или Win+Up не должно работать.
            var command = wParam.ToInt64() & 0xFFF0;
            if (command == ScMaximize || command == ScMaximize2)
            {
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WmGetMinMaxInfo && lParam != IntPtr.Zero && Width > 0 && Height > 0)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            var dpi = GetDpiForWindow(hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var pixelWidth = Math.Max(1, (int)Math.Round(Width * scale));
            var pixelHeight = Math.Max(1, (int)Math.Round(Height * scale));
            var size = new NativePoint { X = pixelWidth, Y = pixelHeight };
            info.MinTrackSize = size;
            info.MaxTrackSize = size;
            info.MaxSize = size;
            Marshal.StructureToPtr(info, lParam, false);
            handled = true;
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        // Даже если система попыталась развернуть окно в обход меню и клавиш, возвращаем обычный вид.
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            return;
        }
        var restored = WindowState == WindowState.Normal && _lastWindowState == WindowState.Minimized;
        _lastWindowState = WindowState;
        if (WindowState == WindowState.Minimized) ResetFeedbackVisibility();
        App.NotifyWindowVisibilityChanged();
        UpdateEngineUiState();
        if (restored)
        {
            WindowReveal.Refresh(this);
            OnMascotWindowRestored();
        }
    }
}

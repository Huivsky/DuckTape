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
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DuckTape.Diagnostics;

namespace DuckTape.Ui;

/// <summary>
/// Явно отдаёт иконку окна всем, кто её спрашивает. Сторонние доки (RocketDock, Winstep, Seelen,
/// YASB и т.п.) часто берут её не из WPF-свойства <c>Window.Icon</c>, а через <c>WM_GETICON</c>
/// или иконку класса окна (<c>GCLP_HICON</c>/<c>GCLP_HICONSM</c>). Здесь обе ставятся из
/// <c>Assets/DuckTape.ico</c> в размерах под DPI монитора, хэндлы живут до закрытия окна.
/// </summary>
public sealed class WindowIcons : IDisposable
{
    private const int WmSetIcon = 0x0080;
    private const int IconSmall = 0;
    private const int IconBig = 1;
    private const int GclpHIcon = -14;
    private const int GclpHIconSm = -34;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExAppWindow = 0x00040000;
    private const int SmCxIcon = 11;
    private const int SmCxSmIcon = 49;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")] private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconFromResourceEx(byte[] data, uint size, bool icon, uint version, int cx, int cy, uint flags);

    private readonly Window _window;
    private readonly byte[] _ico;
    private IntPtr _big;
    private IntPtr _small;
    private bool _disposed;

    private WindowIcons(Window window, byte[] ico)
    {
        _window = window;
        _ico = ico;
    }

    /// <summary>Подключить к окну: иконки ставятся при создании HWND и обновляются при смене DPI.</summary>
    public static WindowIcons? Attach(Window window)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/DuckTape.ico"));
            if (info == null) return null;
            using var stream = info.Stream;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var icons = new WindowIcons(window, ms.ToArray());
            if (new WindowInteropHelper(window).Handle != IntPtr.Zero) icons.Apply();
            else window.SourceInitialized += (_, _) => icons.Apply();
            window.DpiChanged += (_, _) => icons.Apply();
            window.Closed += (_, _) => icons.Dispose();
            return icons;
        }
        catch (Exception ex)
        {
            Log.Warn("ui.window-icon", ex);
            return null;
        }
    }

    private void Apply()
    {
        if (_disposed) return;
        try
        {
            var hwnd = new WindowInteropHelper(_window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;
            var bigSize = Math.Max(32, GetSystemMetricsForDpi(SmCxIcon, dpi));
            var smallSize = Math.Max(16, GetSystemMetricsForDpi(SmCxSmIcon, dpi));

            // Доки рисуют крупнее панели задач: ICON_BIG вдвое больше системного (64 px при 100%, 96 px при 150%).
            var big = CreateFromIco(_ico, Math.Clamp(bigSize * 2, 64, 256));
            var small = CreateFromIco(_ico, smallSize);
            if (big == IntPtr.Zero || small == IntPtr.Zero)
            {
                if (big != IntPtr.Zero) DestroyIcon(big);
                if (small != IntPtr.Zero) DestroyIcon(small);
                return;
            }

            // ICON_SMALL2 бывает только у WM_GETICON: WM_SETICON с ним перезаписал бы ICON_BIG маленькой иконкой.
            SendMessage(hwnd, WmSetIcon, new IntPtr(IconBig), big);
            SendMessage(hwnd, WmSetIcon, new IntPtr(IconSmall), small);
            SetClassLongPtr(hwnd, GclpHIcon, big);
            SetClassLongPtr(hwnd, GclpHIconSm, small);

            // Окно должно считаться обычным приложением: без tool-window и с явным app-window.
            var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            var fixedEx = (ex & ~WsExToolWindow) | WsExAppWindow;
            if (fixedEx != ex) SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(fixedEx));

            // Старые хэндлы освобождаем только после того, как окно получило новые.
            if (_big != IntPtr.Zero) DestroyIcon(_big);
            if (_small != IntPtr.Zero) DestroyIcon(_small);
            _big = big;
            _small = small;
        }
        catch (Exception ex)
        {
            Log.Warn("ui.window-icon", ex);
        }
    }

    /// <summary>HICON нужного размера из ICO: берётся наименьшая запись не меньше size, иначе самая крупная.</summary>
    private static IntPtr CreateFromIco(byte[] ico, int size)
    {
        if (ico.Length < 6) return IntPtr.Zero;
        int count = BitConverter.ToUInt16(ico, 4);
        int best = -1, bestSize = 0, largest = -1, largestSize = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + i * 16;
            if (entry + 16 > ico.Length) break;
            var w = ico[entry] == 0 ? 256 : ico[entry];
            if (w > largestSize) { largest = i; largestSize = w; }
            if (w >= size && (best < 0 || w < bestSize)) { best = i; bestSize = w; }
        }
        var pick = best >= 0 ? best : largest;
        if (pick < 0) return IntPtr.Zero;

        var at = 6 + pick * 16;
        var length = BitConverter.ToInt32(ico, at + 8);
        var offset = BitConverter.ToInt32(ico, at + 12);
        if (offset < 0 || length <= 0 || offset + length > ico.Length) return IntPtr.Zero;
        var data = new byte[length];
        Buffer.BlockCopy(ico, offset, data, 0, length);
        return CreateIconFromResourceEx(data, (uint)length, true, 0x00030000, size, size, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_big != IntPtr.Zero) DestroyIcon(_big);
        if (_small != IntPtr.Zero) DestroyIcon(_small);
        _big = _small = IntPtr.Zero;
    }
}

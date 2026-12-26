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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DuckTape.Audio;

namespace DuckTape.Ui;

/// <summary>
/// Иконки и цвета приложений: настоящая иконка .exe (запущенного или установленного),
/// иначе вшитый логотип, иначе цветная плитка с буквой.
/// </summary>
public static class AppVisuals
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    // Exe не нашёлся: запоминаем на MissTtl, чтобы не искать на каждой перерисовке, но заметить запуск приложения.
    private static readonly Dictionary<string, DateTime> MissUntil = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, (string Color, string Letter, string Title)> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["discord"] = ("#5865F2", "D", "Discord"),
            ["spotify"] = ("#1ED760", "S", "Spotify"),
            ["yandexmusic"] = ("#000000", "Я", "Яндекс Музыка"),
            ["яндекс музыка"] = ("#000000", "Я", "Яндекс Музыка"),
            ["chrome"] = ("#4285F4", "C", "Google Chrome"),
            ["msedge"] = ("#2C8EF8", "E", "Microsoft Edge"),
            ["firefox"] = ("#E66000", "F", "Firefox"),
            ["opera"] = ("#FF1B2D", "O", "Opera"),
            ["browser"] = ("#FFCC00", "Я", "Яндекс Браузер"),
            ["vlc"] = ("#FF8A19", "V", "VLC"),
            ["aimp"] = ("#2B3B55", "A", "AIMP"),
            ["foobar2000"] = ("#3A424D", "f", "foobar2000"),
            ["telegram"] = ("#269ED9", "T", "Telegram"),
            ["zoom"] = ("#2D8CFF", "Z", "Zoom"),
            ["ms-teams"] = ("#5B5FC7", "T", "Microsoft Teams"),
            ["teams"] = ("#5B5FC7", "T", "Microsoft Teams"),
            ["skype"] = ("#00AFF0", "S", "Skype"),
            ["ts3client_win64"] = ("#2580C3", "TS", "TeamSpeak"),
            ["teamspeak"] = ("#2580C3", "TS", "TeamSpeak"),
            ["steam"] = ("#3A424D", "S", "Steam"),
        };

    public static string DisplayName(string process)
    {
        if (string.IsNullOrWhiteSpace(process)) return "?";
        if (Known.TryGetValue(process, out var k)) return k.Title;

        // Шаблон вроде *yandexmusic* или opera* должен показываться человеческим именем, если оно известно.
        if (process.IndexOf('*') >= 0)
        {
            var core = process.Trim('*', ' ');
            if (core.Length > 0 && Known.TryGetValue(core, out var byCore)) return byCore.Title;
        }
        return process;
    }

    public static Brush BrushFor(string process)
    {
        if (Known.TryGetValue(process ?? "", out var k))
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(k.Color)!);

        // стабильный цвет из имени
        var hash = 0;
        foreach (var c in process ?? "") hash = (hash * 31 + char.ToLowerInvariant(c)) & 0x7FFFFFFF;
        var hue = hash % 360;
        return new SolidColorBrush(FromHsl(hue, 0.42, 0.46));
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    private static string LetterFor(string process)
    {
        if (Known.TryGetValue(process ?? "", out var k)) return k.Letter;
        var name = (process ?? "").Trim().Trim('*', ' ');
        if (name.Length > 0 && Known.TryGetValue(name, out var byCore)) return byCore.Letter;
        return name.Length == 0 ? "?" : name.Substring(0, 1).ToUpperInvariant();
    }

    // ─── Фоновый поиск иконок ─────────────────────────────────────────────
    // Порядок: exe запущенного процесса → установленный exe → вшитый логотип → плитка с буквой.
    // Поиск идёт на отдельном STA-потоке (ярлыки и shell-иконки работают через COM), UI сразу получает
    // запасной вариант и обновляется, когда настоящая иконка найдена.

    private static readonly Dictionary<string, List<WeakReference<Border>>> Waiting = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<string> Queue = new();
    private static Thread? _worker;

    /// <summary>Сколько ждать перед повторным поиском, если exe не нашёлся ни среди запущенных, ни среди установленных.</summary>
    private static readonly TimeSpan MissTtl = TimeSpan.FromSeconds(60);

    /// <summary>Уже найденная настоящая иконка exe или <c>null</c>. Не ищет и не блокирует.</summary>
    public static ImageSource? TryGetCachedIcon(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        lock (IconCache) return IconCache.TryGetValue(processName, out var cached) ? cached : null;
    }

    private static void RequestIcon(string processName, Border host)
    {
        lock (IconCache)
        {
            if (!Waiting.TryGetValue(processName, out var list)) Waiting[processName] = list = new List<WeakReference<Border>>();
            list.RemoveAll(w => !w.TryGetTarget(out _));
            list.Add(new WeakReference<Border>(host));

            if (InFlight.Contains(processName)) return;
            if (MissUntil.TryGetValue(processName, out var until) && DateTime.UtcNow < until) return;
            InFlight.Add(processName);
            if (_worker == null)
            {
                _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "DuckTape.Icons", Priority = ThreadPriority.BelowNormal };
                _worker.SetApartmentState(ApartmentState.STA);
                _worker.Start();
            }
        }
        Queue.Add(processName);
    }

    private static void WorkerLoop()
    {
        foreach (var name in Queue.GetConsumingEnumerable())
        {
            ImageSource? icon = null;
            try
            {
                var path = AppIconLocator.FindRunningExe(name) ?? AppIconLocator.FindInstalledExe(name);
                if (path != null) icon = LoadIconFromFile(path);
            }
            catch (Exception ex) { Diagnostics.Log.Warn("ui.icon-lookup", ex); }

            var hosts = new List<Border>();
            lock (IconCache)
            {
                InFlight.Remove(name);
                if (icon != null)
                {
                    IconCache[name] = icon;
                    MissUntil.Remove(name);
                    if (Waiting.TryGetValue(name, out var list))
                    {
                        foreach (var w in list) if (w.TryGetTarget(out var b)) hosts.Add(b);
                        Waiting.Remove(name);
                    }
                }
                else
                {
                    MissUntil[name] = DateTime.UtcNow + MissTtl;
                }
            }

            if (icon == null) continue;
            foreach (var host in hosts)
                host.Dispatcher.BeginInvoke(new Action(() => ShowImage(host, icon)));
        }
    }

    /// <summary>Крупная иконка файла: сначала jumbo из shell (до 256 px), иначе обычные 32 px.</summary>
    private static ImageSource? LoadIconFromFile(string path)
    {
        var jumbo = TryShellIcon(path);
        if (jumbo != null) return TrimTransparent(jumbo);

        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ico == null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    // ─── Shell: крупная иконка из системного списка ──────────────────────────

    private const uint ShgfiSysIconIndex = 0x4000;
    private const int ShilJumbo = 0x4;   // 256 px
    private const int ShilExtraLarge = 0x2; // 48 px
    private static readonly Guid IidImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint attrs, ref ShFileInfo psfi, uint cbSizeFileInfo, uint uFlags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
        [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        [PreserveSig] int Draw(IntPtr pimldp);
        [PreserveSig] int Remove(int i);
        [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
    }

    private static ImageSource? TryShellIcon(string path)
    {
        foreach (var size in new[] { ShilJumbo, ShilExtraLarge })
        {
            var icon = TryShellIcon(path, size);
            if (icon != null) return icon;
        }
        return null;
    }

    private static ImageSource? TryShellIcon(string path, int shil)
    {
        var hIcon = IntPtr.Zero;
        try
        {
            var info = new ShFileInfo();
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiSysIconIndex) == IntPtr.Zero)
                return null;

            var iid = IidImageList;
            if (SHGetImageList(shil, ref iid, out var list) != 0 || list == null) return null;
            if (list.GetIcon(info.iIcon, 0, ref hIcon) != 0 || hIcon == IntPtr.Zero) return null;

            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            // Jumbo-слот часто отдаёт мелкую иконку, дорисованную в прозрачный холст 256×256:
            // такую лучше не брать, иначе в интерфейсе она окажется крошечной.
            if (shil == ShilJumbo && !HasContentBeyond(src, 0.45)) return null;
            return src;
        }
        catch { return null; }
        finally { if (hIcon != IntPtr.Zero) DestroyIcon(hIcon); }
    }

    /// <summary>
    /// Обрезает пустые прозрачные поля вокруг рисунка иконки до квадрата по центру, не трогая сами пиксели:
    /// иконка занимает весь слот и выглядит ровно так, как её нарисовал автор приложения.
    /// </summary>
    private static ImageSource TrimTransparent(ImageSource image)
    {
        if (image is not BitmapSource src) return image;
        try
        {
            var w = src.PixelWidth;
            var h = src.PixelHeight;
            if (w < 32 || h < 32) return src;

            var converted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            var stride = w * 4;
            var pixels = new byte[stride * h];
            converted.CopyPixels(pixels, stride, 0);

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (pixels[y * stride + x * 4 + 3] <= 8) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            if (maxX < 0) return src;

            var side = Math.Max(maxX - minX + 1, maxY - minY + 1);
            side = Math.Min(Math.Min(w, h), side + Math.Max(2, side / 32));
            if (side >= Math.Min(w, h) * 0.94) return src;

            var x0 = Math.Clamp((int)Math.Round((minX + maxX + 1) / 2.0 - side / 2.0), 0, w - side);
            var y0 = Math.Clamp((int)Math.Round((minY + maxY + 1) / 2.0 - side / 2.0), 0, h - side);
            var crop = new CroppedBitmap(src, new Int32Rect(x0, y0, side, side));
            crop.Freeze();
            return crop;
        }
        catch { return src; }
    }

    /// <summary>Есть ли непрозрачные пиксели за пределами центральной доли кадра.</summary>
    private static bool HasContentBeyond(BitmapSource src, double innerFraction)
    {
        try
        {
            var w = src.PixelWidth;
            var h = src.PixelHeight;
            if (w < 64 || h < 64) return true;

            var converted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            var stride = w * 4;
            var pixels = new byte[stride * h];
            converted.CopyPixels(pixels, stride, 0);

            var edge = (int)(w * (1 - innerFraction) / 2);
            for (var y = 0; y < h; y++)
            {
                var inVerticalBand = y >= edge && y < h - edge;
                for (var x = 0; x < w; x++)
                {
                    if (inVerticalBand && x >= edge && x < w - edge) continue;
                    if (pixels[y * stride + x * 4 + 3] > 16) return true;
                }
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// Квадратная иконка приложения. Если настоящая иконка ещё не найдена, сразу показывается вшитый
    /// логотип или плитка с буквой, а поиск exe уходит в фон и подменяет содержимое, когда закончит.
    /// </summary>
    public static FrameworkElement CreateIcon(string process, double size = 36, double radius = 10)
    {
        var host = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            Tag = size,
            SnapsToDevicePixels = true
        };

        var icon = TryGetCachedIcon(process);
        if (icon != null)
        {
            ShowImage(host, icon);
            return host;
        }

        ShowFallback(host, process, size);
        if (!string.IsNullOrWhiteSpace(process)) RequestIcon(process, host);
        return host;
    }

    private static void ShowImage(Border host, ImageSource icon)
    {
        var size = host.Tag is double d ? d : host.Width;
        var image = new Image { Source = icon, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        // Настоящая иконка показывается как есть: без подложки и полей. Свой фон и форму
        // (круг, скруглённый квадрат, прозрачный силуэт) она уже несёт сама.
        host.Background = Brushes.Transparent;
        host.Padding = new Thickness(Math.Max(0, size * 0.03));
        host.Child = image;
    }

    private static void ShowFallback(Border host, string process, double size)
    {
        var logo = AppLogos.TryGet(process);
        if (logo != null)
        {
            host.Background = logo.Tile;
            host.Padding = new Thickness(size * 0.2);
            host.Child = new System.Windows.Shapes.Path { Data = logo.Geometry, Fill = logo.Glyph, Stretch = Stretch.Uniform };
            return;
        }

        var label = LetterFor(process);
        var brush = BrushFor(process);
        var dark = brush is SolidColorBrush sb && (sb.Color.R * 0.299 + sb.Color.G * 0.587 + sb.Color.B * 0.114) > 160;
        host.Background = brush;
        host.Padding = new Thickness(0);
        host.Child = new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.Bold,
            FontSize = size * (label.Length > 1 ? 0.3 : 0.38),
            Foreground = dark ? Brushes.Black : Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
}

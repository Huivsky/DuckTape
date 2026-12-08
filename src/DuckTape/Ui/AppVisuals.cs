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
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DuckTape.Ui;

/// <summary>
/// Иконки и цвета приложений: сначала пытаемся взять настоящую иконку .exe,
/// иначе рисуем цветную плитку с буквой.
/// </summary>
public static class AppVisuals
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    // Когда процесс не запущен, иконки нет. Запоминаем это ненадолго, чтобы после запуска приложения иконка появилась.
    private static readonly Dictionary<string, DateTime> MissUntil = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan MissTtl = TimeSpan.FromSeconds(15);

    private static readonly Dictionary<string, (string Color, string Letter, string Title)> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["discord"] = ("#5865F2", "D", "Discord"),
            ["spotify"] = ("#1ED760", "S", "Spotify"),
            ["yandexmusic"] = ("#FFFFFF", "Я", "Яндекс Музыка"),
            ["яндекс музыка"] = ("#FFFFFF", "Я", "Яндекс Музыка"),
            ["chrome"] = ("#4285F4", "C", "Google Chrome"),
            ["msedge"] = ("#2C8EF8", "E", "Microsoft Edge"),
            ["firefox"] = ("#E66000", "F", "Firefox"),
            ["opera"] = ("#FF1B2D", "O", "Opera"),
            ["browser"] = ("#FFCC00", "Я", "Яндекс Браузер"),
            ["vlc"] = ("#FF8A19", "▶", "VLC"),
            ["aimp"] = ("#2B3B55", "A", "AIMP"),
            ["foobar2000"] = ("#3A424D", "f", "foobar2000"),
            ["telegram"] = ("#269ED9", "T", "Telegram"),
            ["zoom"] = ("#2D8CFF", "Z", "Zoom"),
            ["ms-teams"] = ("#5B5FC7", "T", "Microsoft Teams"),
            ["teams"] = ("#5B5FC7", "T", "Microsoft Teams"),
            ["skype"] = ("#00AFF0", "S", "Skype"),
            ["ts3client_win64"] = ("#2580C3", "TS", "TeamSpeak"),
            ["steam"] = ("#3A424D", "S", "Steam"),
        };

    public static string DisplayName(string process)
    {
        if (string.IsNullOrWhiteSpace(process)) return "—";
        if (Known.TryGetValue(process, out var k)) return k.Title;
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
        var name = (process ?? "").Trim();
        return name.Length == 0 ? "?" : name.Substring(0, 1).ToUpperInvariant();
    }

    /// <summary>Настоящая иконка .exe запущенного процесса, если её удалось достать.</summary>
    public static ImageSource? TryGetProcessIcon(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        lock (IconCache)
        {
            if (IconCache.TryGetValue(processName, out var cached)) return cached;
            if (MissUntil.TryGetValue(processName, out var until) && DateTime.UtcNow < until) return null;
        }

        ImageSource? result = null;
        try
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path)) continue;
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (ico == null) continue;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    result = src;
                    break;
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }

        lock (IconCache)
        {
            if (result != null)
            {
                IconCache[processName] = result;
                MissUntil.Remove(processName);
            }
            else
            {
                MissUntil[processName] = DateTime.UtcNow + MissTtl;
            }
        }
        return result;
    }

    /// <summary>Квадратная иконка приложения: настоящая или цветная плитка с буквой.</summary>
    public static FrameworkElement CreateIcon(string process, double size = 36, double radius = 10)
    {
        var icon = TryGetProcessIcon(process);
        if (icon != null)
        {
            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(radius),
                Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x24, 0x2E)),
                Padding = new Thickness(size * 0.12),
                Child = new Image { Source = icon, Stretch = Stretch.Uniform }
            };
        }

        var brush = BrushFor(process);
        var dark = brush is SolidColorBrush sb && (sb.Color.R * 0.299 + sb.Color.G * 0.587 + sb.Color.B * 0.114) > 160;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            Background = brush,
            Child = new TextBlock
            {
                Text = LetterFor(process),
                FontWeight = FontWeights.Bold,
                FontSize = size * 0.38,
                Foreground = dark ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }
}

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
using System.Windows.Media;

namespace DuckTape.Ui;

/// <summary>
/// Вшитые векторные логотипы популярных приложений (Simple Icons, CC0 1.0) служат запасным вариантом,
/// если приложения нет на этом компьютере. Сами логотипы являются товарными знаками правообладателей и
/// используются только чтобы пользователь узнал приложение. Данные находятся в <c>AppLogos.g.cs</c>.
/// </summary>
public static partial class AppLogos
{
    public sealed class Logo
    {
        public Brush Tile { get; }
        public Brush Glyph { get; }
        public Geometry Geometry { get; }

        public Logo(Brush tile, Brush glyph, Geometry geometry)
        {
            Tile = tile;
            Glyph = glyph;
            Geometry = geometry;
        }
    }

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ts3client_win64"] = "teamspeak",
        ["firefoxbrowser"] = "firefox",
        ["googlechrome"] = "chrome",
        ["opera_gx"] = "opera",
        ["foobar"] = "foobar2000",
    };

    private static readonly Dictionary<string, Logo?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ключи всех вшитых логотипов.</summary>
    public static IEnumerable<string> Keys => Data.Keys;

    public static bool Has(string? process) => Data.ContainsKey(KeyOf(process));

    private static string KeyOf(string? process)
    {
        var key = AppIconLocator.NormalizeName(process);
        return Aliases.TryGetValue(key, out var alias) ? alias : key;
    }

    /// <summary>Готовый логотип или <c>null</c>. Кисти и геометрия заморожены, поэтому их можно отдавать в любой поток.</summary>
    public static Logo? TryGet(string? process)
    {
        var key = KeyOf(process);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        Logo? logo = null;
        if (Data.TryGetValue(key, out var d))
        {
            try
            {
                var geometry = Geometry.Parse(d.Path);
                geometry.Freeze();
                var tile = new SolidColorBrush((Color)ColorConverter.ConvertFromString(d.Tile)!);
                tile.Freeze();
                var glyph = new SolidColorBrush((Color)ColorConverter.ConvertFromString(d.Glyph)!);
                glyph.Freeze();
                logo = new Logo(tile, glyph, geometry);
            }
            catch { logo = null; }
        }

        lock (Cache) Cache[key] = logo;
        return logo;
    }
}

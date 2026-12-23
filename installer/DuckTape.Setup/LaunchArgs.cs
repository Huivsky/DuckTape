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

using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace DuckTape.Setup;

/// <summary>
/// Аргументы запуска установленного DuckTape: режим трея, выбранный язык установщика
/// и версия, которая была установлена до обновления. Чистая функция проверяется тестом.
/// </summary>
public static class LaunchArgs
{
    private static readonly Regex VersionPattern = new(@"^\d+(\.\d+){0,3}$", RegexOptions.Compiled);

    public static string Build(bool trayMode, string? language, string? previousVersion, bool autoUpdate = false)
    {
        var parts = new List<string>();
        if (trayMode) parts.Add("--tray");
        if (autoUpdate) parts.Add("--auto-update");

        var lang = (language ?? "").Trim().ToLowerInvariant();
        if (lang is "ru" or "en")
        {
            parts.Add("--lang");
            parts.Add(lang);
        }

        var previous = (previousVersion ?? "").Trim();
        if (VersionPattern.IsMatch(previous))
        {
            parts.Add("--previous-version");
            parts.Add(previous);
        }

        return string.Join(" ", parts);
    }
}

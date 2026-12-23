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
using System.Text.RegularExpressions;

namespace DuckTape.Settings;

/// <summary>
/// Аргументы командной строки приложения. Установщик передаёт выбранный язык и версию,
/// которая была установлена до обновления. Разбор не зависит от WPF и проверяется тестом.
/// </summary>
public sealed record StartupOptions(bool Exit, bool Tray, string? Language, string? PreviousVersion, bool AutoUpdate = false)
{
    private static readonly Regex VersionPattern = new(@"^\d+(\.\d+){0,3}$", RegexOptions.Compiled);

    public static StartupOptions Parse(string[]? args)
    {
        var exit = false;
        var tray = false;
        var autoUpdate = false;
        string? language = null;
        string? previous = null;
        if (args == null) return new StartupOptions(false, false, null, null);

        for (var i = 0; i < args.Length; i++)
        {
            var raw = (args[i] ?? "").Trim();
            if (raw.Length == 0) continue;
            var lower = raw.ToLowerInvariant();
            if (lower == "--exit")
            {
                exit = true;
            }
            else if (lower == "--tray")
            {
                tray = true;
            }
            else if (lower is "--auto-update" or "/auto-update" or "--autoupdate" or "/autoupdate")
            {
                autoUpdate = true;
            }
            else if (lower == "--lang" || lower == "/lang")
            {
                if (i + 1 < args.Length && language == null) language = NormalizeLanguage(args[++i]);
            }
            else if (lower.StartsWith("--lang=", StringComparison.Ordinal))
            {
                if (language == null) language = NormalizeLanguage(raw[7..]);
            }
            else if (lower.StartsWith("/lang=", StringComparison.Ordinal))
            {
                if (language == null) language = NormalizeLanguage(raw[6..]);
            }
            else if (lower == "--previous-version" || lower == "--from-version")
            {
                if (i + 1 < args.Length && previous == null) previous = NormalizeVersion(args[++i]);
            }
            else if (lower.StartsWith("--previous-version=", StringComparison.Ordinal))
            {
                if (previous == null) previous = NormalizeVersion(raw[19..]);
            }
            else if (lower.StartsWith("--from-version=", StringComparison.Ordinal))
            {
                if (previous == null) previous = NormalizeVersion(raw[15..]);
            }
        }
        return new StartupOptions(exit, tray, language, previous, autoUpdate);
    }

    /// <summary>Приложение понимает только русский и английский; остальное игнорируется.</summary>
    private static string? NormalizeLanguage(string? value)
    {
        var lang = (value ?? "").Trim().ToLowerInvariant();
        return lang is "ru" or "en" ? lang : null;
    }

    /// <summary>Версия из установщика должна быть короткой строкой вида 0.5.0.</summary>
    private static string? NormalizeVersion(string? value)
    {
        var version = (value ?? "").Trim();
        return VersionPattern.IsMatch(version) ? version : null;
    }
}

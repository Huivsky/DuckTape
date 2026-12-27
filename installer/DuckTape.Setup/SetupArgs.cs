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

using System;
using System.Text.RegularExpressions;

namespace DuckTape.Setup;

/// <summary>
/// Аргументы установщика. <c>/relaunch</c> заставляет тихую установку перезапустить
/// приложение даже если оно успело выйти до старта установщика; <c>/previous-version</c>
/// сохраняет версию для встроенного «Что нового». Разбор не зависит от WPF и проверяется тестом.
/// </summary>
public sealed record StartupArgs(
    bool Silent,
    string? InstallDir,
    bool NoDesktop,
    bool NoAutoStart,
    bool NoLaunch,
    bool Relaunch,
    string? Language,
    string? PreviousVersion,
    bool AutoUpdate = false,
    string? ManagedBy = null)
{
    private static readonly Regex VersionPattern = new(@"^\d+(\.\d+){0,3}$", RegexOptions.Compiled);

    public static StartupArgs Parse(string[] args)
    {
        var silent = false;
        string? dir = null;
        var noDesktop = false;
        var noAutoStart = false;
        var noLaunch = false;
        var relaunch = false;
        var autoUpdate = false;
        string? managedBy = null;
        string? lang = null;
        string? previousVersion = null;
        for (var i = 0; i < args.Length; i++)
        {
            var raw = args[i];
            var arg = raw.Trim();
            var lower = arg.ToLowerInvariant();
            if (lower is "/s" or "--silent" or "/silent" or "--quiet" or "/quiet" or "/q")
            {
                silent = true;
            }
            else if (lower is "/nodesktop" or "--no-desktop" or "--nodesktop")
            {
                noDesktop = true;
            }
            else if (lower is "/noautostart" or "--no-autostart" or "--noautostart")
            {
                noAutoStart = true;
            }
            else if (lower is "/nolaunch" or "--no-launch" or "--nolaunch")
            {
                noLaunch = true;
            }
            else if (lower is "/relaunch" or "--relaunch")
            {
                relaunch = true;
            }
            else if (lower is "/auto-update" or "--auto-update" or "/autoupdate" or "--autoupdate")
            {
                autoUpdate = true;
            }
            else if (lower is "/managed" or "--managed")
            {
                if (i + 1 < args.Length) managedBy = CleanManager(args[++i]);
            }
            else if (lower.StartsWith("/managed=", StringComparison.Ordinal))
            {
                managedBy = CleanManager(arg[9..]);
            }
            else if (lower.StartsWith("--managed=", StringComparison.Ordinal))
            {
                managedBy = CleanManager(arg[10..]);
            }
            else if (lower is "/lang" or "--lang")
            {
                if (i + 1 < args.Length) lang = args[++i];
            }
            else if (lower.StartsWith("/lang=", StringComparison.Ordinal))
            {
                lang = arg[6..];
            }
            else if (lower.StartsWith("--lang=", StringComparison.Ordinal))
            {
                lang = arg[7..];
            }
            else if (lower.StartsWith("/dir=", StringComparison.Ordinal))
            {
                dir = Unquote(arg[5..]);
            }
            else if (lower.StartsWith("--dir=", StringComparison.Ordinal))
            {
                dir = Unquote(arg[6..]);
            }
            else if (lower is "/dir" or "--dir")
            {
                if (i + 1 < args.Length) dir = Unquote(args[++i]);
            }
            else if (lower is "/previous-version" or "--previous-version" or "/from-version" or "--from-version")
            {
                if (i + 1 < args.Length) previousVersion = CleanVersion(args[++i]);
            }
            else if (lower.StartsWith("/previous-version=", StringComparison.Ordinal))
            {
                previousVersion = CleanVersion(arg[18..]);
            }
            else if (lower.StartsWith("--previous-version=", StringComparison.Ordinal))
            {
                previousVersion = CleanVersion(arg[19..]);
            }
        }
        return new StartupArgs(silent, string.IsNullOrWhiteSpace(dir) ? null : dir, noDesktop,
            noAutoStart, noLaunch, relaunch, lang, previousVersion, autoUpdate, managedBy);
    }

    private static string? CleanManager(string value)
    {
        var id = Unquote(value).Trim().ToLowerInvariant();
        if (id == "choco") id = "chocolatey";
        if (id.Length is 0 or > 32) return null;
        foreach (var c in id)
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
                return null;
        return id;
    }

    private static string? CleanVersion(string value)
    {
        var version = Unquote(value).Trim().TrimStart('v', 'V');
        return VersionPattern.IsMatch(version) ? version : null;
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') return value[1..^1];
        return value;
    }
}

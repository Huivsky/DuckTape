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
using DuckTape.Settings;

namespace DuckTape.Ui;

/// <summary>
/// Списки приложений для обучения первого запуска и подстановка найденных на компьютере.
/// Чистые функции с внешней проверкой наличия, поэтому покрываются smoke-тестом.
/// </summary>
public static class OnboardingCatalog
{
    public static readonly string[] VoiceApps =
    {
        "Discord", "Telegram", "ms-teams", "Zoom", "Skype", "ts3client_win64"
    };

    public static readonly string[] MusicApps =
    {
        "Spotify", "YandexMusic", "chrome", "msedge", "firefox", "browser", "vlc", "AIMP", "foobar2000"
    };

    /// <summary>Найденные приложения из списка, затем уже выбранные вручную, без повторов.</summary>
    public static IReadOnlyList<string> Detect(IEnumerable<string> catalog, IEnumerable<string>? selected, Func<string, bool> isPresent)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in catalog)
        {
            if (string.IsNullOrWhiteSpace(process) || seen.Contains(process) || !isPresent(process)) continue;
            seen.Add(process);
            result.Add(process);
        }
        foreach (var process in selected ?? Array.Empty<string>())
        {
            var name = (process ?? "").Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            result.Add(name);
        }
        return result;
    }

    /// <summary>Совпадает ли список целей с нетронутым списком по умолчанию.</summary>
    public static bool IsDefaultTargets(IReadOnlyList<TargetRule>? targets)
    {
        var defaults = AppSettings.DefaultTargets();
        if (targets == null || targets.Count != defaults.Count) return false;
        var names = new HashSet<string>(targets.Where(t => t != null).Select(t => (t.Process ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
        return defaults.All(d => names.Contains(d.Process));
    }

    public static List<TargetRule> TargetsFrom(IEnumerable<string> processes) =>
        processes.Select(p => new TargetRule { Process = p }).ToList();
}

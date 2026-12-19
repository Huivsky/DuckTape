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
using DuckTape.Audio;

namespace DuckTape.Settings;

/// <summary>Что сделать автопереключателю сценариев на очередном опросе процессов.</summary>
public enum AutoAction { None, SwitchTo, Return, Forget }

/// <summary>
/// Чистые правила автопереключения сценариев без таймеров и WPF, их проверяет smoke-тест.
/// Таймер и смена настроек живут в ProfileAutoSwitcher.
/// </summary>
public static class ProfileAutoRules
{
    /// <summary>Запущен ли процесс по шаблону (те же правила, что у целей: без * требуется точное имя).</summary>
    public static bool IsRunning(string? pattern, IEnumerable<string> running) =>
        !string.IsNullOrWhiteSpace(pattern) && running.Any(name => AudioDuckingEngine.IsProcessMatch(name, pattern));

    /// <summary>Решение автопереключения: включить сценарий, вернуть прежний, забыть (ручной выбор) или ничего.</summary>
    public static (AutoAction Action, ProfilePreset? Rule) Decide(string? currentProfile, IReadOnlyList<ProfilePreset> rules,
        IReadOnlyCollection<string> running, string? autoProfile, IReadOnlyCollection<string> suppressed)
    {
        if (autoProfile != null)
        {
            // Пользователь сам выбрал другой профиль, и его выбор главнее.
            if (!string.Equals(currentProfile, autoProfile, StringComparison.OrdinalIgnoreCase))
                return (AutoAction.Forget, null);
            var active = rules.FirstOrDefault(r => string.Equals(r.Name, autoProfile, StringComparison.OrdinalIgnoreCase));
            return active != null && IsRunning(active.AutoProcess, running)
                ? (AutoAction.None, active)
                : (AutoAction.Return, active);
        }

        var match = rules.FirstOrDefault(r =>
            !suppressed.Contains(r.Name, StringComparer.OrdinalIgnoreCase) && IsRunning(r.AutoProcess, running));
        if (match == null || string.Equals(currentProfile, match.Name, StringComparison.OrdinalIgnoreCase))
            return (AutoAction.None, null);
        return (AutoAction.SwitchTo, match);
    }
}

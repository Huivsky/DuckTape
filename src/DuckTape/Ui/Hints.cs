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
/// Контекстные подсказки первого знакомства. Каждая помнится по своему идентификатору урока,
/// а не по версии приложения: закрытая один раз подсказка не возвращается после обновления.
/// Кнопка «Показать подсказки снова» очищает список и показывает их заново.
/// </summary>
public static class Hints
{
    public const string Tape = "tape";
    public const string Apps = "apps";
    public const string Settings = "settings";

    public static readonly IReadOnlyList<string> All = new[] { Tape, Apps, Settings };

    public static bool IsSeen(AppSettings settings, string id)
    {
        if (settings == null || string.IsNullOrWhiteSpace(id)) return false;
        return (settings.SeenHints ?? new List<string>())
            .Any(x => string.Equals((x ?? "").Trim(), id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Отмечает урок просмотренным. Повторное закрытие той же подсказки ничего не меняет.</summary>
    public static bool MarkSeen(AppSettings settings, string id)
    {
        if (settings == null || string.IsNullOrWhiteSpace(id)) return false;
        var key = id.Trim();
        settings.SeenHints ??= new List<string>();
        if (IsSeen(settings, key)) return false;
        settings.SeenHints.Add(key);
        return true;
    }

    /// <summary>Возвращает все подсказки: очищает список увиденных. Пустой список не считается изменением.</summary>
    public static bool Reset(AppSettings settings)
    {
        if (settings == null) return false;
        settings.SeenHints ??= new List<string>();
        if (settings.SeenHints.Count == 0) return false;
        settings.SeenHints.Clear();
        return true;
    }
}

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
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;

namespace DuckTape.Ui;

/// <summary>Отзыв о тестировании: ссылка на Google Форму и условия показа плашки.</summary>
public static class Feedback
{
    /// <summary>Google Форма «DuckTape: отзыв тестировщика». Пустая строка отключает ссылки и плашку.</summary>
    public const string FormUrl = "https://docs.google.com/forms/d/e/1FAIpQLScDw4sP0ufDLYdqi-VLXOiS8ds2zU-w1ld52MbgaGNtlb-vpw/viewform";

    /// <summary>Сколько DuckTape должен проработать суммарно (включая трей), прежде чем предлагать отзыв.</summary>
    public static readonly TimeSpan UsageBeforePrompt = TimeSpan.FromMinutes(10);

    /// <summary>Сколько окно должно быть открыто, прежде чем показать плашку. Защищает от появления сразу при открытии из трея.</summary>
    public static readonly TimeSpan VisibleBeforePrompt = TimeSpan.FromSeconds(15);

    public static bool IsAvailable => !string.IsNullOrWhiteSpace(FormUrl) && FormUrl.IndexOf("PLACEHOLDER", StringComparison.Ordinal) < 0;
}

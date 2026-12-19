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

namespace DuckTape.Settings;

/// <summary>Итог калибровки: удалось ли, предложенный порог и что измерено (в процентах пика).</summary>
public readonly record struct CalibrationResult(bool Ok, bool EnoughSamples, int ThresholdPercent, double NoisePercent, double VoicePercent);

/// <summary>
/// Автоподбор порога по двум замерам источника: несколько секунд тишины и несколько секунд голоса.
/// Шум определяется как 95-й перцентиль тишины, голос как 75-й перцентиль замера с голосом (паузы между словами не тянут
/// его вниз). Порог ставится на 40 % пути от шума к голосу в шкале графика (корень), но не ниже шума
/// с запасом; диапазон как у ползунка, 1–50 %.
/// </summary>
public static class ThresholdCalibration
{
    /// <summary>Минимум замеров на каждый шаг (снимки движка идут чаще, пока окно открыто).</summary>
    public const int MinSamples = 10;

    public static CalibrationResult Suggest(IReadOnlyCollection<double> silence01, IReadOnlyCollection<double> voice01)
    {
        if (silence01.Count < MinSamples || voice01.Count < MinSamples) return default;

        var noise = Percentile(silence01, 0.95) * 100;
        var voice = Percentile(voice01, 0.75) * 100;
        // Голос должен заметно выделяться над шумом, иначе порог не подобрать.
        if (voice < 1.5 || voice < noise * 1.5 + 0.5)
            return new CalibrationResult(false, true, 0, noise, voice);

        var sn = Math.Sqrt(noise / 100);
        var sv = Math.Sqrt(voice / 100);
        var s = sn + (sv - sn) * 0.4;
        var threshold = Math.Max(s * s * 100, noise * 1.2 + 0.5);
        return new CalibrationResult(true, true, Math.Clamp((int)Math.Round(threshold), 1, 50), noise, voice);
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.Where(v => !double.IsNaN(v)).Select(v => Math.Clamp(v, 0, 1)).OrderBy(v => v).ToArray();
        if (sorted.Length == 0) return 0;
        var index = (int)Math.Ceiling(p * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }
}

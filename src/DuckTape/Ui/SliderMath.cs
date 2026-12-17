// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace DuckTape.Ui;

/// <summary>
/// Шаг ползунков. Любое целое значение доступно обычным перетаскиванием,
/// а «круглые» (кратные шагу) притягивают бегунок: рядом с ними зона захвата шире.
/// Shift отключает притяжение, но и без него точное значение выставить можно.
/// </summary>
public static class SliderMath
{
    public const double CoarseStep = 5;

    /// <summary>Доля шага для притяжения; не больше 0,4 шага, чтобы соседние целые оставались доступны.</summary>
    public const double MagnetFraction = 0.18;

    public static int SnapLevel(double value, bool fine) => SnapValue(value, CoarseStep, fine, 0, 100);

    /// <summary>
    /// Округляет значение до целого. Без <paramref name="fine"/> значения в магнитной
    /// зоне кратного шагу притягиваются к нему; соседние целые остаются доступны.
    /// </summary>
    public static int SnapValue(double value, double step, bool fine, int min, int max)
    {
        var v = Math.Clamp(value, min, max);
        if (fine || step <= 0) return (int)Math.Clamp(Math.Round(v), min, max);

        var nearest = Math.Round(v / step) * step;
        var radius = Math.Min(Math.Max(0.8, step * MagnetFraction), step * 0.4);
        if (Math.Abs(v - nearest) <= radius) return (int)Math.Clamp(Math.Round(nearest), min, max);

        return (int)Math.Clamp(Math.Round(v), min, max);
    }
}

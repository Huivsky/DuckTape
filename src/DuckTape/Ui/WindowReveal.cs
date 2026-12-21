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
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DuckTape.Ui;

/// <summary>
/// Плавное появление окна без резкого всплытия: прозрачность окна и лёгкое увеличение
/// содержимого от 0.985 до 1. При «Уменьшить движение» окно показывается сразу.
/// </summary>
public static class WindowReveal
{
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan ZoomTime = TimeSpan.FromMilliseconds(320);
    private const double StartScale = 0.985;

    /// <summary>До Show(): окно начинает появляться с прозрачности 0.</summary>
    public static void Prepare(Window window, bool reduceMotion)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = reduceMotion ? 1 : 0;
    }

    /// <summary>После Show() или на Loaded: плавно проявляет окно и его содержимое.</summary>
    public static void Play(Window window, bool reduceMotion)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        if (reduceMotion)
        {
            window.Opacity = 1;
            ResetSurface(window.Content as FrameworkElement);
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        window.Opacity = 1;
        window.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, FadeTime) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });

        if (window.Content is not FrameworkElement surface) return;
        surface.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = surface.RenderTransform as ScaleTransform;
        if (scale == null || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            surface.RenderTransform = scale;
        }
        // База на случай остановки анимации; сама анимация начинается с StartScale.
        scale.ScaleX = StartScale;
        scale.ScaleY = StartScale;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(StartScale, 1, ZoomTime) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(StartScale, 1, ZoomTime) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
    }

    private static void ResetSurface(FrameworkElement? surface)
    {
        if (surface?.RenderTransform is not ScaleTransform scale) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }
}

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
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Animation;

namespace DuckTape.Ui;

/// <summary>
/// Плавное появление и исчезновение подсказок: высота, поля и прозрачность
/// анимируются вместе, поэтому лента не «прыгает» при показе и скрытии.
/// Повторный вызов с тем же состоянием ничего не перезапускает.
/// </summary>
public static class HintReveal
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(180);
    private static readonly ConditionalWeakTable<FrameworkElement, State> States = new();

    public static void SetVisible(FrameworkElement element, bool visible)
    {
        var state = States.GetOrCreateValue(element);
        if (!state.Initialized)
        {
            state.Initialized = true;
            state.Wanted = element.Visibility == Visibility.Visible;
        }
        if (state.Wanted == visible) return;

        state.Wanted = visible;
        state.Version++;
        var version = state.Version;
        state.Margin ??= element.Margin;

        // До показа окна анимации не нужны: плашки должны сразу стоять в своём состоянии.
        if (!element.IsLoaded)
        {
            ApplyImmediately(element, state.Margin.Value, visible);
            return;
        }

        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.BeginAnimation(FrameworkElement.HeightProperty, null);
        element.BeginAnimation(FrameworkElement.MarginProperty, null);

        var margin = state.Margin.Value;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (visible)
        {
            element.Visibility = Visibility.Visible;
            element.Margin = margin;
            element.Height = double.NaN;
            element.Opacity = 0;
            var targetHeight = MeasureHeight(element, margin);
            element.Height = targetHeight;

            var height = new DoubleAnimation(0, targetHeight, Duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            };
            height.Completed += (_, _) => Finish(element, state, version, true, margin);
            element.BeginAnimation(FrameworkElement.HeightProperty, height);
            element.BeginAnimation(FrameworkElement.MarginProperty,
                new ThicknessAnimation(new Thickness(0), margin, Duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.Stop
                });
            element.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, Duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            return;
        }

        var fromHeight = element.ActualHeight;
        var fromOpacity = element.Opacity;
        element.Height = 0;
        element.Margin = margin;
        element.Opacity = 0;

        var hide = new DoubleAnimation(fromHeight, 0, Duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        hide.Completed += (_, _) => Finish(element, state, version, false, margin);
        element.BeginAnimation(FrameworkElement.HeightProperty, hide);
        element.BeginAnimation(FrameworkElement.MarginProperty,
            new ThicknessAnimation(margin, new Thickness(0), Duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(fromOpacity, 0, Duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private static void ApplyImmediately(FrameworkElement element, Thickness margin, bool visible)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.BeginAnimation(FrameworkElement.HeightProperty, null);
        element.BeginAnimation(FrameworkElement.MarginProperty, null);
        element.Height = double.NaN;
        element.Margin = margin;
        element.Opacity = visible ? 1 : 0;
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static double MeasureHeight(FrameworkElement element, Thickness margin)
    {
        var width = element.ActualWidth;
        if (width <= 0 && element.Parent is FrameworkElement parent) width = parent.ActualWidth;
        if (width <= 0) width = 600; // подсказка ещё ни разу не мерилась, поэтому берём разумную ширину
        element.Measure(new Size(width, double.PositiveInfinity));
        return Math.Max(0, element.DesiredSize.Height - margin.Top - margin.Bottom);
    }

    private static void Finish(FrameworkElement element, State state, int version, bool visible, Thickness margin)
    {
        if (state.Version != version) return;
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.BeginAnimation(FrameworkElement.HeightProperty, null);
        element.BeginAnimation(FrameworkElement.MarginProperty, null);
        element.Height = double.NaN;
        element.Margin = margin;
        element.Opacity = visible ? 1 : 0;
        if (!visible) element.Visibility = Visibility.Collapsed;
    }

    private sealed class State
    {
        public bool Initialized;
        public bool Wanted;
        public int Version;
        public Thickness? Margin;
    }
}

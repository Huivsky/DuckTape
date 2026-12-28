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
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckTape.Diagnostics;

namespace DuckTape.Ui;

/// <summary>
/// Плавное появление окна без резкого всплытия: прозрачность содержимого и лёгкое увеличение
/// от 0.985 до 1. При «Уменьшить движение» окно показывается сразу.
/// Прозрачность анимируется у корневого содержимого, а не у Window: слоистое окно
/// (AllowsTransparency) после Hide/Show иногда не перерисовывает всю поверхность, если
/// анимация висела на самом окне. После показа дополнительно запрашивается полная перерисовка.
/// </summary>
public static class WindowReveal
{
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan ZoomTime = TimeSpan.FromMilliseconds(320);
    private const double StartScale = 0.985;
    private static readonly ConditionalWeakTable<Window, RefreshState> RefreshStates = new();

    private sealed class RefreshState
    {
        public bool ImmediatePending;
        public DispatcherTimer? Settle;
    }

    /// <summary>До Show(): окно начинает появляться с прозрачности 0.</summary>
    public static void Prepare(Window window, bool reduceMotion)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;

        var surface = window.Content as FrameworkElement;
        if (surface == null) return;
        surface.BeginAnimation(UIElement.OpacityProperty, null);
        surface.Opacity = reduceMotion ? 1 : 0;
        ResetSurface(surface);
    }

    /// <summary>После Show() или на Loaded: плавно проявляет окно и его содержимое.</summary>
    public static void Play(Window window, bool reduceMotion)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;

        var surface = window.Content as FrameworkElement;
        if (reduceMotion || surface == null)
        {
            if (surface != null)
            {
                surface.BeginAnimation(UIElement.OpacityProperty, null);
                surface.Opacity = 1;
                ResetSurface(surface);
            }
            Refresh(window);
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        surface.BeginAnimation(UIElement.OpacityProperty, null);
        surface.Opacity = 1;
        surface.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, FadeTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });

        surface.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = surface.RenderTransform as ScaleTransform;
        if (scale == null || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            surface.RenderTransform = scale;
        }
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        // База на случай остановки анимации; сама анимация идёт от StartScale к 1.
        scale.ScaleX = 1;
        scale.ScaleY = 1;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(StartScale, 1, ZoomTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(StartScale, 1, ZoomTime) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });

        Refresh(window);
    }

    /// <summary>
    /// Запросить полную перерисовку окна сейчас и после завершения анимации появления.
    /// Нужна для слоистых окон WPF: после скрытия в трей и показа из трея часть
    /// поверхности может остаться прозрачной до следующего изменения размера или перезапуска.
    /// </summary>
    public static void Refresh(Window window)
    {
        if (window.Dispatcher.HasShutdownStarted) return;
        var state = RefreshStates.GetOrCreateValue(window);
        if (!state.ImmediatePending)
        {
            state.ImmediatePending = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                state.ImmediatePending = false;
                ForceFullRedraw(window);
            }));
        }

        if (state.Settle == null)
        {
            var settle = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            {
                Interval = ZoomTime + TimeSpan.FromMilliseconds(80)
            };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                ForceFullRedraw(window);
            };
            state.Settle = settle;
        }
        state.Settle.Stop();
        state.Settle.Start();
    }

    private static void ForceFullRedraw(Window window)
    {
        try
        {
            if (!window.IsVisible || window.Dispatcher.HasShutdownStarted) return;
            InvalidateTree(window);
        }
        catch (Exception ex)
        {
            Log.Warn("ui.window-refresh", ex);
        }
    }

    /// <summary>
    /// Помечает перерисовку всего визуального дерева, а не только корня: слоистое окно
    /// должно получить полный кадр, иначе после показа может остаться старый фрагмент.
    /// </summary>
    private static void InvalidateTree(DependencyObject node)
    {
        if (node is UIElement element) element.InvalidateVisual();
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            InvalidateTree(VisualTreeHelper.GetChild(node, i));
    }

    private static void ResetSurface(FrameworkElement surface)
    {
        if (surface.RenderTransform is not ScaleTransform scale) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }
}

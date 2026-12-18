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

namespace DuckTape.Ui;

/// <summary>
/// Пара горизонтальных пунктирных направляющих на всю доступную ширину.
/// Рисуются сразу в реальных координатах контрола (без Viewbox), поэтому штрихи
/// не растягиваются и не сливаются в сплошную линию при любой ширине окна.
/// </summary>
public sealed class DashedRule : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(DashedRule),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(DashedRule),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InsetProperty = DependencyProperty.Register(
        nameof(Inset), typeof(double), typeof(DashedRule),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DashLengthProperty = DependencyProperty.Register(
        nameof(DashLength), typeof(double), typeof(DashedRule),
        new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GapLengthProperty = DependencyProperty.Register(
        nameof(GapLength), typeof(double), typeof(DashedRule),
        new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public DashedRule()
    {
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>Отступ направляющих от верхнего и нижнего края контрола.</summary>
    public double Inset
    {
        get => (double)GetValue(InsetProperty);
        set => SetValue(InsetProperty, value);
    }

    public double DashLength
    {
        get => (double)GetValue(DashLengthProperty);
        set => SetValue(DashLengthProperty, value);
    }

    public double GapLength
    {
        get => (double)GetValue(GapLengthProperty);
        set => SetValue(GapLengthProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0 || Stroke == null) return;

        var thickness = Math.Max(1, StrokeThickness);
        var inset = Math.Clamp(Inset, 0, h / 2);
        // При толщине 1 центр линии на половине пикселя даёт ровный непрозрачный штрих.
        var top = Math.Round(inset) + 0.5;
        var bottom = Math.Round(h - inset) - 0.5;
        if (bottom < top) return;

        var dash = Math.Max(1, DashLength);
        var gap = Math.Max(1, GapLength);
        var pen = new Pen(Stroke, thickness)
        {
            DashStyle = new DashStyle(new[] { dash, gap }, 0),
            DashCap = PenLineCap.Flat,
            StartLineCap = PenLineCap.Flat,
            EndLineCap = PenLineCap.Flat
        };
        pen.Freeze();

        var guidelines = new GuidelineSet();
        guidelines.GuidelinesY.Add(top);
        guidelines.GuidelinesY.Add(bottom);
        dc.PushGuidelineSet(guidelines);
        dc.DrawLine(pen, new Point(0, top), new Point(w, top));
        dc.DrawLine(pen, new Point(0, bottom), new Point(w, bottom));
        dc.Pop();
    }
}

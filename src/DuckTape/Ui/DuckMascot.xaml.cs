// DuckTape: ducks music when people talk in voice chat.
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
using System.Windows.Controls;
using System.Windows.Threading;

namespace DuckTape.Ui;

/// <summary>
/// Небольшая живая утка для карточек и окон: дышит, покачивает головой и крылом,
/// моргает. При включённом ReduceMotion остаётся статичной, как и маскот на «Ленте».
/// </summary>
public partial class DuckMascot : UserControl
{
    private DispatcherTimer? _timer;
    private double _time;
    private bool _running;

    public DuckMascot()
    {
        InitializeComponent();
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    private void Start()
    {
        if (!IsLoaded) return;
        if (App.Store.Current.ReduceMotion)
        {
            Stop();
            ApplyStaticPose();
            return;
        }
        if (_running) return;
        _running = true;
        _time = 0;
        _timer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick -= Timer_Tick;
        _timer.Tick += Timer_Tick;
        _timer.Start();
    }

    private void Stop()
    {
        _running = false;
        if (_timer == null) return;
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
    }

    private void ApplyStaticPose()
    {
        BodyLift.Y = 0;
        BodyTilt.Angle = 0;
        WingRotate.Angle = 0;
        HeadTilt.Angle = 0;
        HeadMove.X = 0;
        CrestRotate.Angle = 0;
        Gaze.X = 0;
        Gaze.Y = 0;
        EyeBlink.ScaleY = 1;
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _time += 0.033;
        var t = _time;

        // Спокойное дыхание и лёгкое покачивание; голова и крыло живут своим ритмом.
        BodyLift.Y = Math.Sin(t * 2.1) * 1.2;
        BodyTilt.Angle = Math.Sin(t * 1.05) * 1.3;
        WingRotate.Angle = Math.Sin(t * 3.4) * 4.5;
        HeadTilt.Angle = Math.Sin(t * 1.55 + 0.4) * 2.2;
        HeadMove.X = Math.Sin(t * 0.8) * 0.8;
        CrestRotate.Angle = Math.Sin(t * 2.6 + 1.1) * 4.0;
        Gaze.X = Math.Sin(t * 0.7) * 1.2;
        Gaze.Y = Math.Cos(t * 0.9) * 0.6;

        // Короткое моргание раз в 3,6 секунды.
        var phase = t % 3.6;
        var closed = phase < 0.14 ? Math.Abs(phase - 0.07) / 0.07 : 1.0;
        EyeBlink.ScaleY = Math.Max(0.12, closed);
    }
}

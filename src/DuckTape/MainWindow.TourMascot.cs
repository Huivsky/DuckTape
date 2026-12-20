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
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DuckTape;

/// <summary>
/// Утка-рассказчица в карточке обучения: на приветствии и в финале — большая сцена на воде,
/// в шагах — маленький аквариум в шапке. Утка смотрит в сторону рамки, «говорит» клювом
/// при смене реплики, машет крылом после выполненного действия и опускает хохолок на «Пропустить».
/// </summary>
public partial class MainWindow
{
    private enum TourMascotReaction
    {
        None,
        Greet,
        Happy,
        Sad,
        Shake,
        Nod
    }

    private DispatcherTimer? _tourMascotTimer;
    private readonly Random _tourMascotRandom = new();
    private DateTime _tourMascotLastTickUtc = DateTime.UtcNow;
    private bool _tourMascotReduceMotion;
    private double _tourMascotTime;
    private double _tourMascotNextBlinkAt = 2.0;
    private double _tourMascotBlinkStart = -10;
    private double _tourMascotSpeakStart = -10;
    private double _tourMascotSpeakDuration = 0.6;
    private TourMascotReaction _tourMascotReaction = TourMascotReaction.None;
    private double _tourMascotReactionStart = double.NegativeInfinity;
    private double _tourMascotReactionDuration = 0.75;
    private TourMascotReaction _tourMascotPendingReaction = TourMascotReaction.None;
    private double _tourMascotLookTargetX;
    private double _tourMascotLookTargetY;
    private double _tourMascotLookX;
    private double _tourMascotLookY;

    /// <summary>Готовит утку к новому показу обучения: сбрасывает реакцию и таймеры.</summary>
    private void ResetTourMascotAnimation()
    {
        _tourMascotTime = 0;
        _tourMascotNextBlinkAt = 2.0 + _tourMascotRandom.NextDouble() * 1.2;
        _tourMascotBlinkStart = -10;
        _tourMascotSpeakStart = -10;
        _tourMascotReaction = TourMascotReaction.None;
        _tourMascotReactionStart = double.NegativeInfinity;
        _tourMascotLookTargetX = 0;
        _tourMascotLookTargetY = 0;
        _tourMascotLookX = 0;
        _tourMascotLookY = 0;
    }

    /// <summary>Приветствие и финал показывают большую сцену с уткой, шаги — компактную утку в шапке.</summary>
    private void SetTourMascotMode()
    {
        if (TourMascotFrame == null || TourMascotColumn == null || TourTextColumn == null) return;
        var large = _tourPhase is TourPhase.Welcome or TourPhase.Done;

        TourMascotFrame.Width = large ? double.NaN : 76;
        TourMascotFrame.Height = large ? 132 : 58;
        TourMascotFrame.HorizontalAlignment = large ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        TourMascotFrame.VerticalAlignment = VerticalAlignment.Top;
        TourMascotFrame.Margin = large ? new Thickness(0, 0, 0, 10) : new Thickness(0, 0, 12, 0);
        Grid.SetRow(TourMascotFrame, 0);
        Grid.SetColumn(TourMascotFrame, 0);
        Grid.SetColumnSpan(TourMascotFrame, large ? 2 : 1);
        Grid.SetRowSpan(TourMascotFrame, large ? 1 : 2);

        TourMascotColumn.Width = large ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        TourTextColumn.Width = large ? GridLength.Auto : new GridLength(1, GridUnitType.Star);

        Grid.SetRow(TourCounter, large ? 1 : 0);
        Grid.SetColumn(TourCounter, large ? 0 : 1);
        Grid.SetColumnSpan(TourCounter, large ? 2 : 1);
        Grid.SetRow(TourTitle, large ? 2 : 1);
        Grid.SetColumn(TourTitle, large ? 0 : 1);
        Grid.SetColumnSpan(TourTitle, large ? 2 : 1);
        TourTitle.Margin = large ? new Thickness(0, 4, 0, 0) : new Thickness(0, 6, 0, 0);
        TourClose.Margin = large ? new Thickness(0, 8, 8, 0) : new Thickness(0);

        if (TourMascotLayoutScale != null)
            TourMascotLayoutScale.ScaleX = TourMascotLayoutScale.ScaleY = large ? 1.2 : 0.64;
        if (TourMascotDuck != null)
            TourMascotDuck.Margin = large ? new Thickness(0, 20, 0, 0) : new Thickness(0, 4, 0, 0);
        if (TourMascotWater != null)
            TourMascotWater.Height = large ? 42 : 18;
        UpdateTourMascotClip();
    }

    private void TourMascotFrame_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTourMascotClip();

    private void UpdateTourMascotClip()
    {
        if (TourMascotClip == null) return;
        var w = TourMascotClip.ActualWidth;
        var h = TourMascotClip.ActualHeight;
        TourMascotClip.Clip = w > 0 && h > 0
            ? new RectangleGeometry(new Rect(0, 0, w, h), 9, 9)
            : null;
    }

    /// <summary>Запускает анимацию утки; при уменьшении движения оставляет статичную позу.</summary>
    private void StartTourMascot()
    {
        if (TourMascotDuck == null) return;
        _tourMascotReduceMotion = _settingsStore.Current.ReduceMotion;
        if (_tourMascotReduceMotion)
        {
            _tourMascotTimer?.Stop();
            UpdateTourMascotPose(0, snap: true);
            return;
        }
        if (_tourMascotTimer == null)
        {
            _tourMascotTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _tourMascotTimer.Tick += TourMascotTimer_Tick;
        }
        _tourMascotLastTickUtc = DateTime.UtcNow;
        if (!_tourMascotTimer.IsEnabled) _tourMascotTimer.Start();
        UpdateTourMascotPose(0, snap: true);
    }

    private void StopTourMascot()
    {
        _tourMascotTimer?.Stop();
    }

    /// <summary>Настройка «Уменьшить движение» поменялась прямо во время обучения.</summary>
    private void OnTourMascotSettingsChanged()
    {
        if (!_tourOpen || TourLayer.Visibility != Visibility.Visible) return;
        var reduce = _settingsStore.Current.ReduceMotion;
        if (reduce == _tourMascotReduceMotion) return;
        _tourMascotReduceMotion = reduce;
        if (reduce)
        {
            _tourMascotTimer?.Stop();
            UpdateTourMascotPose(0, snap: true);
            return;
        }
        StartTourMascot();
    }

    private void TourMascotTimer_Tick(object? sender, EventArgs e)
    {
        if (!_tourOpen || !TourBlocking || TourLayer.Visibility != Visibility.Visible || _tourMascotReduceMotion) return;
        var now = DateTime.UtcNow;
        var dt = (now - _tourMascotLastTickUtc).TotalSeconds;
        _tourMascotLastTickUtc = now;
        if (dt <= 0) return;
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        if (dt > 0.12) dt = 0.12;
        _tourMascotTime += dt;
        if (_tourMascotTime >= _tourMascotNextBlinkAt)
        {
            _tourMascotBlinkStart = _tourMascotTime;
            _tourMascotNextBlinkAt = _tourMascotTime + 2.4 + _tourMascotRandom.NextDouble() * 2.8;
        }
        UpdateTourMascotPose(dt, snap: false);
    }

    /// <summary>Короткая реакция утки на событие шага.</summary>
    private void TourMascotReact(TourMascotReaction reaction)
    {
        if (reaction == TourMascotReaction.None || TourMascotDuck == null) return;
        if (_tourMascotReduceMotion || _settingsStore.Current.ReduceMotion) return;
        _tourMascotReaction = reaction;
        _tourMascotReactionStart = _tourMascotTime;
        _tourMascotReactionDuration = reaction switch
        {
            TourMascotReaction.Greet => 0.9,
            TourMascotReaction.Happy => 0.8,
            TourMascotReaction.Sad => 0.7,
            TourMascotReaction.Shake => 0.45,
            TourMascotReaction.Nod => 0.4,
            _ => 0.4
        };
    }

    /// <summary>Утка открывает клюв, будто произносит новую реплику.</summary>
    private void TourMascotSpeak(double duration = 0.6)
    {
        if (TourMascotDuck == null) return;
        if (_tourMascotReduceMotion || _settingsStore.Current.ReduceMotion) return;
        _tourMascotSpeakStart = _tourMascotTime;
        _tourMascotSpeakDuration = duration;
    }

    /// <summary>Направляет взгляд утки к рамке: аргументы — куда смотрит карточка относительно выреза.</summary>
    private void SetTourMascotLook(Rect hole, Point spot, Size card)
    {
        if (hole.IsEmpty)
        {
            _tourMascotLookTargetX = 0;
            _tourMascotLookTargetY = 0;
        }
        else
        {
            var cardCx = spot.X + card.Width / 2;
            var cardCy = spot.Y + card.Height / 2;
            _tourMascotLookTargetX = Math.Clamp((hole.Left + hole.Width / 2 - cardCx) / 320, -1, 1);
            _tourMascotLookTargetY = Math.Clamp((hole.Top + hole.Height / 2 - cardCy) / 280, -1, 1);
        }
        UpdateTourMascotPose(0, snap: true);
    }

    private static double TourMascotEnvelope(double age, double duration) =>
        age >= 0 && age < duration && duration > 0 ? Math.Sin(Math.PI * age / duration) : 0;

    /// <summary>Считает и применяет позу утки: покой, взгляд, речь, реакция и волны.</summary>
    private void UpdateTourMascotPose(double dt, bool snap)
    {
        if (TourMascotDuck == null || TourMascotHeadTilt == null || TourMascotGaze == null) return;
        var reduce = _tourMascotReduceMotion;
        var lookEase = snap ? 1 : 1 - Math.Exp(-dt * 8);
        _tourMascotLookX += (_tourMascotLookTargetX - _tourMascotLookX) * lookEase;
        _tourMascotLookY += (_tourMascotLookTargetY - _tourMascotLookY) * lookEase;
        var lookX = Math.Clamp(_tourMascotLookX, -1, 1);
        var lookY = Math.Clamp(_tourMascotLookY, -1, 1);

        var t = reduce ? 0 : _tourMascotTime;
        var sway = reduce ? 0 : Math.Sin(t * 1.5) * 1.5 + Math.Sin(t * 0.7) * 0.4;
        var breath = reduce ? 0 : Math.Sin(t * 2.2);

        double hop = 0, wingExtra = 0, crestExtra = 0, headExtra = 0, beakExtra = 0, tiltExtra = 0, blushExtra = 0;
        var blinkMood = 1.0;
        var reactionEnv = 0.0;
        if (!reduce && _tourMascotReaction != TourMascotReaction.None)
        {
            var age = t - _tourMascotReactionStart;
            if (age >= 0 && age < _tourMascotReactionDuration)
            {
                var u = age / _tourMascotReactionDuration;
                reactionEnv = Math.Sin(Math.PI * u);
                switch (_tourMascotReaction)
                {
                    case TourMascotReaction.Greet:
                    case TourMascotReaction.Happy:
                        hop = -10 * reactionEnv;
                        wingExtra = (_tourMascotReaction == TourMascotReaction.Happy ? 34 : 24) * reactionEnv
                                    + 8 * reactionEnv * Math.Sin(u * Math.PI * 3);
                        crestExtra = 14 * reactionEnv;
                        headExtra = -5 * reactionEnv;
                        beakExtra = 6 * reactionEnv;
                        blushExtra = 0.16 * reactionEnv;
                        break;
                    case TourMascotReaction.Sad:
                        crestExtra = -16 * reactionEnv;
                        headExtra = 9 * reactionEnv;
                        wingExtra = -7 * reactionEnv;
                        hop = 1.5 * reactionEnv;
                        blinkMood = 1 - 0.22 * reactionEnv;
                        break;
                    case TourMascotReaction.Shake:
                        headExtra = Math.Sin(u * Math.PI * 4) * 9 * (1 - u * 0.5);
                        tiltExtra = Math.Sin(u * Math.PI * 4) * 2.5 * (1 - u * 0.5);
                        break;
                    case TourMascotReaction.Nod:
                        headExtra = 10 * reactionEnv;
                        hop = 1.0 * reactionEnv;
                        break;
                }
            }
        }

        var speakOpen = 0.0;
        if (!reduce)
        {
            var age = t - _tourMascotSpeakStart;
            if (age >= 0 && age < _tourMascotSpeakDuration)
            {
                var env = TourMascotEnvelope(age, _tourMascotSpeakDuration);
                speakOpen = env * (4.5 + 3.5 * Math.Abs(Math.Sin(age * 21)));
            }
        }

        var blink = 1.0;
        if (!reduce)
        {
            var age = t - _tourMascotBlinkStart;
            if (age > 0 && age < 0.15)
                blink = 1 - 0.9 * Math.Pow(Math.Sin(Math.PI * age / 0.15), 0.65);
        }
        var eyeScale = Math.Clamp(blinkMood * blink, 0.06, 1.1);
        TourMascotEyeBlink.ScaleX = 1;
        TourMascotEyeBlink.ScaleY = eyeScale;
        TourMascotEyeGlint.Opacity = Math.Clamp((eyeScale - 0.35) / 0.45, 0, 1);

        var headTilt = sway * 0.9 + lookX * 5.2 + headExtra + (reduce ? 0 : Math.Sin(t * 2.6) * 1.2);
        TourMascotHeadTilt.Angle = Math.Clamp(headTilt, -11, 11);
        TourMascotHeadMove.X = lookX * 1.4;
        TourMascotHeadMove.Y = lookY * 0.9 + headExtra * 0.12;
        TourMascotGaze.X = Math.Clamp(lookX * 2.4, -2.8, 2.8);
        TourMascotGaze.Y = Math.Clamp(lookY * 1.7, -2.0, 2.2);

        var beakOpen = Math.Clamp(2 + speakOpen + beakExtra, 0, 24);
        TourMascotBeakOpen.Angle = beakOpen;
        TourMascotBeakUpperOpen.Angle = -Math.Clamp(beakOpen * 0.6, 0, 16);

        TourMascotSquash.ScaleX = 1 - 0.012 * breath + 0.01 * reactionEnv;
        TourMascotSquash.ScaleY = 1 + 0.022 * breath - 0.012 * reactionEnv;
        TourMascotTilt.Angle = Math.Clamp(sway + tiltExtra, -7, 7);
        TourMascotLift.X = 0;
        TourMascotLift.Y = (reduce ? 0 : -0.8 - 0.8 * Math.Sin(t * 1.8)) + hop;
        TourMascotWingRotate.Angle = Math.Clamp((reduce ? 0 : Math.Sin(t * 2.4) * 3) + wingExtra, -12, 36);
        TourMascotCrestRotate.Angle = Math.Clamp((reduce ? 0 : Math.Sin(t * 2.8 + 0.8) * 2.2) + crestExtra, -18, 18);
        TourMascotBlush.Opacity = Math.Clamp(0.34 + blushExtra + (reduce ? 0 : 0.03 * Math.Sin(t * 4)), 0, 0.75);
        TourWaterShift.X = reduce ? 0 : -((t * 12.5) % 40);
        TourWaterShift2.X = reduce ? 0 : -((t * (32.0 / 2.4)) % 32);
    }
}

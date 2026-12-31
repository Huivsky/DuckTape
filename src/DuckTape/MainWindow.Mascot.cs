// DuckTape: ducks music when people talk in voice chat.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DuckTape.Audio;
using DuckTape.Ui;
using Path = System.Windows.Shapes.Path;

namespace DuckTape;

/// <summary>
/// Live mascot: voice and duck move wing, crest, body and water; dive/return are staged;
/// moods and micro-idle add life; cursor, hover, click and tab changes get a reaction.
/// ReduceMotion keeps a static pose.
/// </summary>
public partial class MainWindow
{
    private enum MascotMood { Listening, Searching, Sad, Sleeping, Content }

    private enum MascotDiveStage { Idle, Anticipate, Dive, Submerged, Emerge, Overshoot }

    private enum MascotMicro { None, LookAround, Blink, CrestShake, Preen, Yawn }

    private sealed class Spring
    {
        public double Value;
        public double Velocity;

        public void Kick(double impulse) => Velocity += impulse;

        public void Update(double dt, double stiffness, double damping)
        {
            var steps = Math.Max(1, (int)Math.Ceiling(dt / 0.008));
            var h = dt / steps;
            for (var i = 0; i < steps; i++)
            {
                Velocity += (-stiffness * Value - damping * Velocity) * h;
                Value += Velocity * h;
            }
        }

        public void Reset()
        {
            Value = 0;
            Velocity = 0;
        }
    }

    private sealed class MascotBubble
    {
        public Ellipse Shape = null!;
        public double BaseX;
        public double StartY;
        public double Rise;
        public double WobbleAmp;
        public double WobbleFreq;
        public double Phase;
        public double Life;
        public double Age;
        public double Size;
        public double StartOpacity;
    }

    private sealed class MascotRipple
    {
        public Ellipse Shape = null!;
        public double CenterX;
        public double CenterY;
        public double StartAt;
        public double Life;
        public double MaxRadius;
        public double Opacity;
    }

    private sealed class MascotDroplet
    {
        public Ellipse Shape = null!;
        public double X;
        public double Y;
        public double Vx;
        public double Vy;
        public double Life;
        public double Age;
        public double Size;
        public double Opacity;
    }

    private DispatcherTimer? _mascotTimer;
    private bool _mascotInitialized;
    private bool _mascotReduceMotion;
    private DateTime _mascotLastTickUtc = DateTime.UtcNow;
    private double _mascotTime;
    private readonly Random _mascotRandom = new();

    private bool _mascotDucked;
    private bool _mascotBorderDucked;
    private bool _mascotSpeaking;
    private double _mascotPeak;
    private double _mascotPeakTarget;
    private double _mascotDuckAmount;
    private double _mascotDuckAmountTarget;
    private double _mascotEnergy;
    private double _mascotContentUntil = double.NegativeInfinity;

    private MascotMood _mascotRequestedMood = MascotMood.Sleeping;
    private MascotMood _mascotMood = MascotMood.Sleeping;
    private MascotMicro _mascotMicro = MascotMicro.None;
    private double _mascotMicroAge;
    private double _mascotMicroDuration;
    private double _mascotNextMicroAt = 3.0;
    private double _mascotNextBlinkAt = 2.0;
    private double _mascotBlinkStart = -10;
    private double _mascotBlinkSecondStart = -10;
    private double _mascotWakeStart = -10;
    private double _mascotWakeUntil = -10;
    private double _mascotLastWakeAt = -10;
    private double _mascotTabKick;
    private double _mascotTabDirection = 1;
    private int _mascotLastTab = -1;

    private MascotDiveStage _mascotDiveStage = MascotDiveStage.Idle;
    private double _mascotStageAge;
    private double _mascotDiveFromY;
    private double _mascotDiveY;
    private double _mascotStageScaleX = 1;
    private double _mascotStageScaleY = 1;
    private double _mascotStageTilt;
    private bool _mascotDiveSplashed;
    private double _mascotSplashStart = double.NegativeInfinity;
    private double _mascotSplashStrength = 1;

    // Сглаженные черты лица: настроение меняется плавно, без рывков.
    private double _mascotEyeOpen = 1;
    private double _mascotHeadPoseCurrent;
    private double _mascotBeakBaseCurrent;
    private double _mascotLeanBaseCurrent;

    private double _mascotBubbleAccumulator;
    private double _mascotSubmergedRippleAt = double.NegativeInfinity;
    private double _mascotClickBeakUntil = double.NegativeInfinity;

    private Spring _mascotWingSpring = new();
    private Spring _mascotCrestSpring = new();
    private Spring _mascotHeadSpring = new();
    private Spring _mascotPulseSpring = new();
    private Spring _mascotLeanSpring = new();
    private Spring _mascotLiftSpring = new();

    private Point _mascotCursor;
    private bool _mascotHovered;
    private double _mascotHoverBlend;
    private double _mascotGazeX;
    private double _mascotGazeY;
    private double _mascotFollowX;
    private double _mascotFollowY;

    private readonly List<MascotBubble> _mascotBubbles = new();
    private readonly List<MascotRipple> _mascotRipples = new();
    private readonly List<MascotDroplet> _mascotDroplets = new();
    private const double WaterMargin = 80;
    // Сцена тянется на padding карточки (по 14 px), поэтому утка сдвинута на 16 px от её левого края.
    private const double MascotCanvasInsetX = 16;      // левый отступ Canvas внутри сцены, px
    private const double MascotCanvasTopY = 30;        // верх Canvas: над уткой остаётся место для подпрыгивания
    private const double MascotDuckCanvasCenterX = 52; // центр силуэта утки в координатах Canvas
    private const double MascotEyeCanvasX = 77.5;      // центр глаза в координатах Canvas
    private const double MascotEyeCanvasY = MascotCanvasTopY + 15.5;
    private const double MascotRippleFlatten = 0.34;   // перспективное сжатие кругов на воде по вертикали
    private const double MascotWaterSurfaceY = 81;     // линия воды в координатах сцены; глубина уходит до низа карточки

    private void StartMascotIdle()
    {
        if (MascotCanvas == null || MascotScene == null) return;
        if (_mascotInitialized)
        {
            OnMascotSettingsChanged();
            return;
        }

        _mascotInitialized = true;
        _mascotTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _mascotTimer.Tick += MascotTimer_Tick;
        _mascotLastTickUtc = DateTime.UtcNow;
        _mascotTime = 0;
        _mascotMood = EvaluateMascotMood();
        _mascotNextMicroAt = 3.2 + _mascotRandom.NextDouble() * 2.5;
        _mascotNextBlinkAt = 1.6 + _mascotRandom.NextDouble() * 1.4;
        _mascotReduceMotion = _settingsStore.Current.ReduceMotion;
        UpdateWaterGeometry();

        if (_mascotReduceMotion)
        {
            ApplyMascotStaticPose();
            return;
        }

        ResetMascotMotionState();
        _mascotTimer.Start();
    }

    private void StopMascot()
    {
        _mascotInitialized = false;
        if (_mascotTimer != null)
        {
            _mascotTimer.Stop();
            _mascotTimer.Tick -= MascotTimer_Tick;
            _mascotTimer = null;
        }
        ClearMascotOverlay();
    }

    private void OnMascotSettingsChanged()
    {
        if (!_mascotInitialized || MascotCanvas == null) return;
        var reduce = _settingsStore.Current.ReduceMotion;
        if (reduce == _mascotReduceMotion) return;
        _mascotReduceMotion = reduce;
        if (reduce)
        {
            _mascotTimer?.Stop();
            ClearMascotOverlay();
            ResetMascotMotionState();
            ApplyMascotStaticPose();
            return;
        }

        _mascotLastTickUtc = DateTime.UtcNow;
        _mascotMood = EvaluateMascotMood();
        ResetMascotMotionState();
        _mascotTimer?.Start();
    }

    private void ResetMascotMotionState()
    {
        _mascotWingSpring.Reset();
        _mascotCrestSpring.Reset();
        _mascotHeadSpring.Reset();
        _mascotPulseSpring.Reset();
        _mascotLeanSpring.Reset();
        _mascotLiftSpring.Reset();
        _mascotMicro = MascotMicro.None;
        _mascotMicroAge = 0;
        _mascotBlinkStart = -10;
        _mascotBlinkSecondStart = -10;
        _mascotWakeStart = -10;
        _mascotWakeUntil = -10;
        _mascotLastWakeAt = -10;
        _mascotTabKick = 0;
        _mascotSplashStart = double.NegativeInfinity;
        _mascotBubbleAccumulator = 0;
        _mascotClickBeakUntil = double.NegativeInfinity;
        _mascotDuckAmount = _mascotDuckAmountTarget;
        _mascotPeak = _mascotPeakTarget;
        _mascotEnergy = 0;
        _mascotGazeX = 0;
        _mascotGazeY = 0;
        _mascotFollowX = 0;
        _mascotFollowY = 0;
        _mascotHoverBlend = _mascotHovered ? 1 : 0;
        _mascotDiveStage = _mascotDucked ? MascotDiveStage.Submerged : MascotDiveStage.Idle;
        _mascotStageAge = 0;
        _mascotDiveSplashed = false;
        _mascotDiveY = _mascotDucked ? MascotSubmergedDepth() : 0;
        _mascotStageScaleX = 1;
        _mascotStageScaleY = 1;
        _mascotStageTilt = 0;
        ResetMascotExpression();
        ClearMascotOverlay();
        if (DiveSplash != null) DiveSplash.Opacity = 0;
        if (MascotTear != null) MascotTear.Opacity = 0;
        if (MascotTearMove != null) MascotTearMove.Y = 0;
    }

    private static double MascotEyeBaseFor(MascotMood mood) => mood switch
    {
        MascotMood.Sleeping => 0.08,
        MascotMood.Sad => 0.84,
        MascotMood.Searching => 1.05,
        MascotMood.Content => 0.58,
        _ => 1
    };

    private static double MascotHeadPoseFor(MascotMood mood) => mood switch
    {
        MascotMood.Searching => -3,
        MascotMood.Sad => 7.5,
        MascotMood.Sleeping => 6,
        MascotMood.Content => -4,
        _ => 0
    };

    private static double MascotBeakBaseFor(MascotMood mood) => mood switch
    {
        MascotMood.Searching => 3,
        MascotMood.Content => 5,
        MascotMood.Sad => 1.5,
        _ => 0
    };

    private static double MascotLeanBaseFor(MascotMood mood) => mood switch
    {
        MascotMood.Sad => 2.4,
        MascotMood.Sleeping => 0.7,
        MascotMood.Content => -0.8,
        _ => 0
    };

    private void ResetMascotExpression()
    {
        var mood = EvaluateMascotMood();
        _mascotEyeOpen = MascotEyeBaseFor(mood);
        _mascotHeadPoseCurrent = MascotHeadPoseFor(mood);
        _mascotBeakBaseCurrent = MascotBeakBaseFor(mood);
        _mascotLeanBaseCurrent = MascotLeanBaseFor(mood);
    }

    private void MainWindow_IsVisibleChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) ResetFeedbackVisibility();
        UpdateEngineUiState();
        App.NotifyWindowVisibilityChanged();
        if (IsVisible) WindowReveal.Refresh(this);
        if (!_mascotInitialized || _mascotTimer == null) return;
        if (IsVisible)
        {
            _mascotLastTickUtc = DateTime.UtcNow;
            if (!_mascotReduceMotion) _mascotTimer.Start();
            OnMascotWindowRestored();
        }
        else
        {
            _mascotTimer.Stop();
        }
    }

    private void MascotCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_mascotInitialized) return;
        _mascotCursor = e.GetPosition(MascotScene);
        if (!_mascotHovered)
        {
            _mascotHovered = true;
            if (!_mascotReduceMotion)
            {
                _mascotLiftSpring.Kick(14);
                _mascotCrestSpring.Kick(48);
                _mascotWingSpring.Kick(36);
                _mascotPulseSpring.Kick(0.35);
            }
        }
    }

    private void MascotCard_MouseLeave(object sender, MouseEventArgs e)
    {
        _mascotHovered = false;
    }

    private void MascotCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_mascotInitialized) return;
        var source = e.OriginalSource as DependencyObject;
        var p = e.GetPosition(MascotScene);
        if (IsMascotPart(source, MascotCanvas))
        {
            OnMascotDuckClick(p);
            e.Handled = true;
        }
        else if (IsMascotPart(source, WaterPath1) || IsMascotPart(source, WaterPath2))
        {
            OnMascotWaterClick(p);
            e.Handled = true;
        }
        // Клик по пустому месту карточки ничего не делает: брызги остаются только на воде.
    }

    private static bool IsMascotPart(DependencyObject? source, DependencyObject? part)
    {
        if (source == null || part == null) return false;
        for (var node = source; node != null; node = VisualOrLogicalParent(node))
        {
            if (ReferenceEquals(node, part)) return true;
            if (node is Window) break;
        }
        return false;
    }

    private void MascotScene_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (MascotScene != null && MascotScene.ActualWidth > 0 && MascotScene.ActualHeight > 0)
            MascotScene.Clip = new RectangleGeometry(new Rect(0, 0, MascotScene.ActualWidth, MascotScene.ActualHeight), 12, 12);
        UpdateWaterGeometry();
    }

    private void OnMascotWindowRestored()
    {
        if (!_mascotInitialized || _mascotReduceMotion) return;
        // IsVisibleChanged и StateChanged могут прийти парой, поэтому не удваиваем отклик.
        if (_mascotTime - _mascotLastWakeAt < 0.35) return;
        _mascotLastWakeAt = _mascotTime;
        _mascotLastTickUtc = DateTime.UtcNow;
        _mascotWakeStart = _mascotTime;
        _mascotWakeUntil = _mascotTime + 0.65;
        _mascotPulseSpring.Kick(0.8);
        _mascotLiftSpring.Kick(30);
        _mascotCrestSpring.Kick(150);
        _mascotWingSpring.Kick(90);
        _mascotLeanSpring.Kick(18);
        TriggerBlink(false);
        SpawnBubblesAroundDuck(3);
    }

    private void OnMascotSnapshot(EngineSnapshot snapshot, bool ducked)
    {
        _mascotPeakTarget = Math.Clamp(snapshot.SourcePeak, 0, 1);
        _mascotDuckAmountTarget = Math.Clamp(snapshot.DuckAmount, 0, 1);
        _mascotSpeaking = snapshot.Speaking;
        _mascotDucked = ducked;

        if (snapshot.Paused || snapshot.Status == EngineStatus.Off)
            _mascotRequestedMood = MascotMood.Sleeping;
        else if (snapshot.Status == EngineStatus.DeviceMissing)
            _mascotRequestedMood = MascotMood.Sad;
        else if (snapshot.Status == EngineStatus.SourceMissing)
            _mascotRequestedMood = MascotMood.Searching;
        else
            _mascotRequestedMood = MascotMood.Listening;

        if (ducked != _mascotBorderDucked)
        {
            _mascotBorderDucked = ducked;
            MascotCard.BorderBrush = (Brush)FindResource(ducked ? "Amber" : "Line");
        }

        if (_mascotReduceMotion)
        {
            _mascotMood = EvaluateMascotMood();
            ApplyMascotStaticPose();
        }
    }

    private void OnMascotTabChanged(int tabIndex)
    {
        if (!_mascotInitialized || _mascotLastTab < 0)
        {
            _mascotLastTab = tabIndex;
            return;
        }
        if (tabIndex == _mascotLastTab) return;
        var direction = tabIndex >= _mascotLastTab ? 1 : -1;
        _mascotLastTab = tabIndex;
        if (_mascotReduceMotion) return;
        _mascotTabDirection = direction;
        _mascotTabKick = 1;
        _mascotHeadSpring.Kick(direction * 40);
        _mascotCrestSpring.Kick(70);
        _mascotWingSpring.Kick(50);
        TriggerBlink(false);
        SpawnBubblesAroundDuck(2);
    }

    private MascotMood EvaluateMascotMood()
    {
        if (_mascotRequestedMood == MascotMood.Listening && _mascotTime < _mascotContentUntil)
            return MascotMood.Content;
        return _mascotRequestedMood;
    }

    private void TriggerBlink(bool doubleBlink)
    {
        if (_mascotReduceMotion) return;
        _mascotBlinkStart = _mascotTime;
        _mascotBlinkSecondStart = doubleBlink ? _mascotTime + 0.23 : -10;
    }

    private void OnMascotMoodChanged(MascotMood from, MascotMood to)
    {
        if (!_mascotInitialized || _mascotReduceMotion) return;
        switch (to)
        {
            case MascotMood.Content:
                _mascotPulseSpring.Kick(0.7);
                _mascotLiftSpring.Kick(24);
                _mascotWingSpring.Kick(95);
                _mascotCrestSpring.Kick(130);
                TriggerBlink(false);
                SpawnBubblesAroundDuck(4);
                break;
            case MascotMood.Searching:
                _mascotHeadSpring.Kick(35);
                _mascotCrestSpring.Kick(70);
                TriggerBlink(false);
                break;
            case MascotMood.Sad:
                _mascotHeadSpring.Kick(-28);
                _mascotCrestSpring.Kick(-55);
                _mascotLeanSpring.Kick(-18);
                break;
            case MascotMood.Sleeping:
                _mascotHeadSpring.Kick(-18);
                _mascotCrestSpring.Kick(-35);
                _mascotLiftSpring.Kick(-10);
                break;
            default:
                if (from == MascotMood.Sleeping)
                {
                    _mascotHeadSpring.Kick(26);
                    _mascotCrestSpring.Kick(50);
                    TriggerBlink(false);
                }
                else
                {
                    _mascotHeadSpring.Kick(20);
                    _mascotCrestSpring.Kick(40);
                }
                break;
        }
    }

    private void MascotTimer_Tick(object? sender, EventArgs e)
    {
        if (!_mascotInitialized || _mascotReduceMotion) return;
        var now = DateTime.UtcNow;
        var dt = (now - _mascotLastTickUtc).TotalSeconds;
        _mascotLastTickUtc = now;
        if (dt <= 0) return;
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        if (dt > 0.12) dt = 0.12;
        _mascotTime += dt;
        UpdateMascot(dt);
    }

    private double MascotSubmergedDepth() =>
        30 + 9 * Math.Clamp(Math.Max(_mascotDuckAmountTarget, _mascotDuckAmount), 0, 1);

    private void UpdateMascot(double dt)
    {
        var attack = 1 - Math.Exp(-dt * 14);
        var release = 1 - Math.Exp(-dt * 5);
        _mascotPeak += (_mascotPeakTarget - _mascotPeak) * (_mascotPeakTarget > _mascotPeak ? attack : release);
        _mascotDuckAmount += (_mascotDuckAmountTarget - _mascotDuckAmount) * (1 - Math.Exp(-dt * 5));
        var voiceEnergy = _mascotSpeaking ? Math.Max(0.22, _mascotPeak) : _mascotPeak * 0.4;
        _mascotEnergy += (voiceEnergy - _mascotEnergy) * (1 - Math.Exp(-dt * (voiceEnergy > _mascotEnergy ? 10 : 4)));

        var mood = EvaluateMascotMood();
        if (mood != _mascotMood)
        {
            var old = _mascotMood;
            _mascotMood = mood;
            OnMascotMoodChanged(old, mood);
        }

        _mascotTabKick = Math.Max(0, _mascotTabKick - dt * 2.4);
        UpdateMascotDive(dt);
        UpdateMascotMicroIdle(dt);
        UpdateMascotSprings(dt);
        UpdateMascotExpression(dt);
        UpdateMascotOverlay(dt);
        UpdateMascotSplash();
    }

    private void BeginMascotDive()
    {
        _mascotDiveStage = MascotDiveStage.Anticipate;
        _mascotStageAge = 0;
        _mascotDiveFromY = _mascotDiveY;
        _mascotDiveSplashed = false;
        _mascotContentUntil = double.NegativeInfinity;
        _mascotCrestSpring.Kick(70);
        _mascotWingSpring.Kick(35);
        TriggerBlink(false);
    }

    private void BeginMascotEmerge()
    {
        _mascotDiveStage = MascotDiveStage.Emerge;
        _mascotStageAge = 0;
        _mascotDiveFromY = _mascotDiveY;
        PlayDiveSplash(1.15);
        SpawnSplashEffects(1.15);
        _mascotCrestSpring.Kick(105);
        _mascotWingSpring.Kick(80);
        _mascotLiftSpring.Kick(20);
        TriggerBlink(false);
    }

    private void UpdateMascotDive(double dt)
    {
        if (_mascotDucked && _mascotDiveStage is MascotDiveStage.Idle or MascotDiveStage.Overshoot or MascotDiveStage.Emerge)
            BeginMascotDive();
        else if (!_mascotDucked && _mascotDiveStage is MascotDiveStage.Anticipate or MascotDiveStage.Dive or MascotDiveStage.Submerged)
            BeginMascotEmerge();

        var sx = 1.0;
        var sy = 1.0;
        var tilt = 0.0;

        switch (_mascotDiveStage)
        {
            case MascotDiveStage.Anticipate:
            {
                const double duration = 0.14;
                _mascotStageAge += dt;
                var u = Math.Clamp(_mascotStageAge / duration, 0, 1);
                var env = Math.Sin(Math.PI * u);
                _mascotDiveY = _mascotDiveFromY - 3.2 * env;
                sx = 1 - 0.035 * env;
                sy = 1 + 0.065 * env;
                if (u >= 1)
                {
                    _mascotDiveStage = MascotDiveStage.Dive;
                    _mascotStageAge = 0;
                    _mascotDiveFromY = _mascotDiveY;
                }
                break;
            }
            case MascotDiveStage.Dive:
            {
                const double duration = 0.34;
                _mascotStageAge += dt;
                var u = Math.Clamp(_mascotStageAge / duration, 0, 1);
                var target = MascotSubmergedDepth();
                _mascotDiveY = _mascotDiveFromY + (target - _mascotDiveFromY) * (u * u);
                var stretch = Math.Sin(u * Math.PI * 0.5);
                sx = 1 - 0.055 * stretch;
                sy = 1 + 0.09 * stretch;
                tilt = 6 * u;
                if (u >= 0.45 && !_mascotDiveSplashed)
                {
                    // Всплеск в момент входа тела в воду, а не после полного погружения.
                    _mascotDiveSplashed = true;
                    PlayDiveSplash(1);
                    SpawnSplashEffects(1);
                }
                if (u >= 1)
                {
                    _mascotDiveStage = MascotDiveStage.Submerged;
                    _mascotStageAge = 0;
                    _mascotDiveY = target;
                    SpawnBubbleBurst(4);
                    _mascotSubmergedRippleAt = _mascotTime + 0.85;
                    _mascotCrestSpring.Kick(95);
                    _mascotWingSpring.Kick(65);
                }
                break;
            }
            case MascotDiveStage.Submerged:
            {
                var target = MascotSubmergedDepth();
                _mascotDiveY += (target - _mascotDiveY) * (1 - Math.Exp(-dt * 4));
                var submergedAge = _mascotStageAge;
                _mascotStageAge += dt;
                // Плавно гасим растяжение, с которым утка вошла в воду.
                var settle = Math.Exp(-submergedAge * 5.5);
                sx = 1 - 0.055 * settle;
                sy = 1 + 0.09 * settle;
                // Наклон продолжает крен нырка (6°) и мягко успокаивается.
                tilt = 2.5 + 0.9 * Math.Sin(_mascotTime * 1.6) + 3.5 * settle;
                if (_mascotTime >= _mascotSubmergedRippleAt)
                {
                    AddRipple(MascotDuckCenterX(), MascotWaterLineY(), 20, 0.9, 0, 0.28, 1.1);
                    _mascotSubmergedRippleAt = _mascotTime + 1.15 + _mascotRandom.NextDouble() * 0.45;
                }
                break;
            }
            case MascotDiveStage.Emerge:
            {
                const double duration = 0.46;
                _mascotStageAge += dt;
                var u = Math.Clamp(_mascotStageAge / duration, 0, 1);
                var eased = 1 - Math.Pow(1 - u, 3);
                _mascotDiveY = _mascotDiveFromY + (-6.5 - _mascotDiveFromY) * eased;
                var env = Math.Sin(u * Math.PI);
                sx = 1 - 0.04 * env;
                sy = 1 + 0.06 * env;
                // Выход продолжает наклон из-под воды, слегка качнувшись назад.
                tilt = 5.5 * (1 - u) * (1 - u) - 1.5 * Math.Sin(Math.PI * u);
                if (u >= 1)
                {
                    _mascotDiveStage = MascotDiveStage.Overshoot;
                    _mascotStageAge = 0;
                    _mascotDiveY = -6.5;
                    _mascotContentUntil = _mascotTime + 2.9;
                    _mascotCrestSpring.Kick(120);
                    _mascotWingSpring.Kick(95);
                    SpawnShakeDroplets();
                }
                break;
            }
            case MascotDiveStage.Overshoot:
            {
                const double duration = 0.55;
                _mascotStageAge += dt;
                var u = Math.Clamp(_mascotStageAge / duration, 0, 1);
                _mascotDiveY = -6.5 * Math.Exp(-5.2 * u) * Math.Cos(8.5 * u);
                var env = Math.Sin(u * Math.PI) * Math.Exp(-2 * u);
                sx = 1 + 0.04 * env;
                sy = 1 - 0.05 * env;
                if (u >= 1)
                {
                    _mascotDiveStage = MascotDiveStage.Idle;
                    _mascotStageAge = 0;
                    _mascotDiveY = 0;
                }
                break;
            }
            default:
                _mascotDiveY += (0 - _mascotDiveY) * (1 - Math.Exp(-dt * 8));
                break;
        }

        var bob = _mascotDiveStage switch
        {
            MascotDiveStage.Submerged => Math.Sin(_mascotTime * 2.3) * 1.1 + Math.Sin(_mascotTime * 1.4) * 0.45,
            MascotDiveStage.Anticipate or MascotDiveStage.Dive or MascotDiveStage.Emerge or MascotDiveStage.Overshoot => 0,
            _ => _mascotMood == MascotMood.Sleeping
                ? Math.Sin(_mascotTime * 1.1) * 0.6
                : 1.15 + Math.Sin(_mascotTime * 1.75) * 1.15
        };

        _mascotStageScaleX = sx;
        _mascotStageScaleY = sy;
        _mascotStageTilt = tilt;
        MascotDuck.X = 0;
        MascotDuck.Y = _mascotDiveY + bob;

        var bubbleRate = 0.0;
        if (_mascotDiveStage == MascotDiveStage.Submerged)
            bubbleRate = 0.7 + _mascotDuckAmount * 2.6 + _mascotPeak * 6.5 + (_mascotSpeaking ? 3.2 : 0);
        else if (_mascotEnergy > 0.12)
            bubbleRate = _mascotPeak * 2.4 + (_mascotSpeaking ? 0.9 : 0);
        if (bubbleRate > 0)
        {
            _mascotBubbleAccumulator += dt * bubbleRate;
            while (_mascotBubbleAccumulator >= 1)
            {
                _mascotBubbleAccumulator -= 1;
                SpawnUnderwaterBubble();
            }
        }
        else
        {
            _mascotBubbleAccumulator = 0;
        }
    }

    private void UpdateMascotMicroIdle(double dt)
    {
        if (_mascotTime >= _mascotNextBlinkAt)
        {
            if (_mascotMood != MascotMood.Sleeping) TriggerBlink(false);
            _mascotNextBlinkAt = _mascotTime + 2.6 + _mascotRandom.NextDouble() * 3.2;
        }

        if (_mascotMicro != MascotMicro.None)
        {
            _mascotMicroAge += dt;
            if (_mascotMicroAge >= _mascotMicroDuration)
            {
                _mascotMicro = MascotMicro.None;
                _mascotMicroAge = 0;
                _mascotNextMicroAt = _mascotTime + 3.2 + _mascotRandom.NextDouble() * 4.8;
            }
            return;
        }

        if (_mascotTime < _mascotNextMicroAt) return;
        if (_mascotMood == MascotMood.Sleeping)
        {
            _mascotNextMicroAt = _mascotTime + 4.5 + _mascotRandom.NextDouble() * 4.0;
            return;
        }

        var pick = _mascotRandom.Next(0, 5);
        if (pick == 1)
        {
            TriggerBlink(true);
            _mascotNextMicroAt = _mascotTime + 3.0 + _mascotRandom.NextDouble() * 4.2;
            return;
        }

        _mascotMicro = pick switch
        {
            0 => MascotMicro.LookAround,
            2 => MascotMicro.CrestShake,
            3 => MascotMicro.Preen,
            _ => MascotMicro.Yawn
        };
        _mascotMicroAge = 0;
        _mascotMicroDuration = _mascotMicro switch
        {
            MascotMicro.LookAround => 1.5,
            MascotMicro.CrestShake => 0.75,
            MascotMicro.Preen => 1.25,
            _ => 1.35
        };
    }

    private void UpdateMascotSprings(double dt)
    {
        _mascotWingSpring.Update(dt, 150, 16);
        _mascotCrestSpring.Update(dt, 200, 17);
        _mascotHeadSpring.Update(dt, 140, 13);
        _mascotPulseSpring.Update(dt, 260, 17);
        _mascotLeanSpring.Update(dt, 100, 11);
        _mascotLiftSpring.Update(dt, 160, 14);
    }

    private double MascotBlinkFactor(double t)
    {
        var factor = 1.0;
        factor = Math.Min(factor, MascotBlinkEnvelope(t - _mascotBlinkStart));
        if (_mascotBlinkSecondStart > 0)
            factor = Math.Min(factor, MascotBlinkEnvelope(t - _mascotBlinkSecondStart));
        return factor;
    }

    private static double MascotBlinkEnvelope(double elapsed)
    {
        const double duration = 0.15;
        if (elapsed <= 0 || elapsed >= duration) return 1;
        var p = elapsed / duration;
        return 1 - 0.9 * Math.Pow(Math.Sin(Math.PI * p), 0.65);
    }

    private void UpdateMascotExpression(double dt)
    {
        var mood = _mascotMood;
        double eyeBase = 1, headPose = 0, beakBase = 0;
        double blushTarget = 0.34, leanBase = 0, tearTarget = 0;
        double gazeTargetX = 0, gazeTargetY = 0;
        double headTiltExtra = 0, microWing = 0, wingIdleTarget = 0;

        var w = MascotSceneWidth;
        var eyeSceneX = MascotCanvasInsetX + MascotEyeCanvasX;
        var track = _mascotHovered
            ? (mood == MascotMood.Sleeping ? 0.12 : mood == MascotMood.Sad ? 0.35 : 1.0)
            : 0.0;
        var nx = Math.Clamp((_mascotCursor.X - eyeSceneX) / Math.Max(55, w - eyeSceneX), -1, 1.5);
        var ny = Math.Clamp((_mascotCursor.Y - MascotEyeCanvasY) / 46, -1, 1.5);
        var cursorGazeX = nx * 2.4 * track;
        var cursorGazeY = ny * 1.7 * track;
        var cursorTilt = ny * 5.2 * track;
        var cursorMoveX = nx * 2.1 * track;
        var cursorMoveY = ny * 1.1 * track;

        switch (mood)
        {
            case MascotMood.Searching:
                eyeBase = 1.05;
                headPose = -3;
                beakBase = 3;
                blushTarget = 0.30;
                var scan = Math.Sin(_mascotTime * 1.65);
                var scanY = Math.Sin(_mascotTime * 1.1 + 0.7);
                headTiltExtra = scan * 4 * (_mascotHovered ? 0.35 : 1);
                gazeTargetX = _mascotHovered ? cursorGazeX * 0.75 + scan * 0.75 : scan * 2.5;
                gazeTargetY = _mascotHovered ? cursorGazeY * 0.75 + scanY * 0.2 : scanY * 0.8;
                headTiltExtra += cursorTilt * 0.65;
                break;
            case MascotMood.Sad:
                eyeBase = 0.84;
                headPose = 7.5;
                beakBase = 1.5;
                blushTarget = 0.20;
                leanBase = 2.4;
                tearTarget = 0.72 + 0.15 * Math.Sin(_mascotTime * 2.1);
                gazeTargetX = cursorGazeX * 0.5;
                gazeTargetY = 1.35 + cursorGazeY * 0.3;
                headTiltExtra = cursorTilt * 0.35;
                break;
            case MascotMood.Sleeping:
                eyeBase = 0.08;
                headPose = 6;
                beakBase = 0;
                blushTarget = 0.22;
                leanBase = 0.7;
                headTiltExtra = cursorTilt * 0.15;
                break;
            case MascotMood.Content:
                eyeBase = 0.58;
                headPose = -4;
                beakBase = 5;
                blushTarget = 0.62;
                leanBase = -0.8;
                wingIdleTarget = 4;
                headTiltExtra = Math.Sin(_mascotTime * 2.6) * 2.5 + cursorTilt * 0.5;
                gazeTargetX = cursorGazeX * 0.45;
                gazeTargetY = cursorGazeY * 0.35 - 0.1;
                break;
            default:
                headTiltExtra = cursorTilt;
                gazeTargetX = cursorGazeX;
                gazeTargetY = cursorGazeY;
                break;
        }

        if (_tourMascotAwake)
        {
            // Обучение ведёт настоящая утка: взгляд идёт к янтарной рамке, а не за курсором.
            var lookEase = 1 - Math.Exp(-dt * 7);
            _tourLookX += (_tourLookTargetX - _tourLookX) * lookEase;
            _tourLookY += (_tourLookTargetY - _tourLookY) * lookEase;
            gazeTargetX = _tourLookX * 2.6;
            gazeTargetY = _tourLookY * 1.8;
            headTiltExtra += _tourLookX * 1.8;
        }

        double microGazeX = 0, microGazeY = 0, microHeadTilt = 0, microHeadMoveX = 0, microHeadMoveY = 0;
        double microCrest = 0, microBeak = 0, microYawn = 0, microEyeSquint = 1, microHeadPose = 0;
        double microStretch = 0;
        if (_mascotMicro != MascotMicro.None && _mascotMicroDuration > 0)
        {
            var u = Math.Clamp(_mascotMicroAge / _mascotMicroDuration, 0, 1);
            var env = Math.Sin(Math.PI * u);
            switch (_mascotMicro)
            {
                case MascotMicro.LookAround:
                    var sweep = Math.Sin(u * Math.PI * 2) * env;
                    microGazeX = sweep * 2.2;
                    microHeadTilt = sweep * 3.5;
                    microHeadMoveX = sweep * 1.2;
                    break;
                case MascotMicro.CrestShake:
                    microCrest = Math.Sin(u * Math.PI * 5) * 15 * (1 - 0.5 * u);
                    microHeadTilt = Math.Sin(u * Math.PI * 4) * 1.1 * env;
                    break;
                case MascotMicro.Preen:
                    microHeadTilt = env * 7;
                    microHeadMoveY = env * 2.2;
                    microHeadMoveX = -env * 1.6;
                    microWing = env * 10;
                    microBeak = env * (3 + 3 * Math.Sin(u * Math.PI * 6));
                    microEyeSquint = 1 - 0.24 * env;
                    microHeadPose = env * 1.5;
                    break;
                case MascotMicro.Yawn:
                    var yawn = Math.Pow(env, 0.8);
                    microYawn = yawn * 17;
                    microEyeSquint = 1 - 0.68 * yawn;
                    microHeadPose = -6 * yawn;
                    microStretch = 0.035 * yawn;
                    microWing = -5 * yawn;
                    break;
            }
        }

        var hoverTarget = _mascotHovered ? 1.0 : 0.0;
        _mascotHoverBlend += (hoverTarget - _mascotHoverBlend) * (1 - Math.Exp(-dt * 8));

        // Черты настроения меняются плавно, а не скачком при смене состояния.
        var ease = 1 - Math.Exp(-dt * 5);
        _mascotEyeOpen += (eyeBase - _mascotEyeOpen) * ease;
        _mascotHeadPoseCurrent += (headPose - _mascotHeadPoseCurrent) * ease;
        _mascotBeakBaseCurrent += (beakBase - _mascotBeakBaseCurrent) * ease;
        _mascotLeanBaseCurrent += (leanBase - _mascotLeanBaseCurrent) * ease;

        _mascotGazeX += (gazeTargetX + microGazeX - _mascotGazeX) * (1 - Math.Exp(-dt * (mood == MascotMood.Sleeping ? 3 : 12)));
        _mascotGazeY += (gazeTargetY + microGazeY - _mascotGazeY) * (1 - Math.Exp(-dt * (mood == MascotMood.Sleeping ? 3 : 12)));
        MascotGaze.X = Math.Clamp(_mascotGazeX, -3.2, 3.2);
        MascotGaze.Y = Math.Clamp(_mascotGazeY, -2.2, 2.4);

        _mascotFollowX += (cursorMoveX + microHeadMoveX - _mascotFollowX) * (1 - Math.Exp(-dt * 9));
        _mascotFollowY += (cursorMoveY + microHeadMoveY - _mascotFollowY) * (1 - Math.Exp(-dt * 9));
        MascotHeadMove.X = Math.Clamp(_mascotFollowX, -3.5, 3.5);
        MascotHeadMove.Y = Math.Clamp(_mascotFollowY, -2.8, 3.4);

        var wake = 0.0;
        if (_mascotWakeStart >= 0 && _mascotTime < _mascotWakeUntil)
            wake = Math.Clamp(1 - (_mascotTime - _mascotWakeStart) / Math.Max(0.01, _mascotWakeUntil - _mascotWakeStart), 0, 1);
        var eyeMood = _mascotEyeOpen;
        if (wake > 0)
        {
            if (mood == MascotMood.Sleeping) eyeMood += (0.95 - eyeMood) * wake * 0.9;
            else eyeMood += 0.12 * wake;
        }

        var blink = MascotBlinkFactor(_mascotTime);
        var eyeScale = Math.Clamp(eyeMood * microEyeSquint * blink, 0.06, 1.15);
        MascotEyeBlink.ScaleX = 1;
        MascotEyeBlink.ScaleY = eyeScale;
        // Блик гаснет по мере сужения глаза, чтобы не превращаться в белую полоску.
        MascotEyeGlint.Opacity = Math.Clamp((eyeScale - 0.35) / 0.45, 0, 1);

        var voiceBeak = _mascotSpeaking ? 3.5 + _mascotPeak * 14 : _mascotPeak * 5;
        var beakFlutter = _mascotSpeaking ? Math.Sin(_mascotTime * 16) * _mascotPeak * 3 : 0;
        var clickBeak = 0.0;
        var clickAge = _mascotTime - (_mascotClickBeakUntil - 0.32);
        if (clickAge >= 0 && clickAge < 0.32) clickBeak = Math.Sin(Math.PI * clickAge / 0.32) * 8;
        var beakOpen = Math.Clamp(_mascotBeakBaseCurrent + voiceBeak + beakFlutter + microBeak + clickBeak, 0, 26);
        if (_tourMascotAwake && _mascotTime >= _tourSpeakStart && _mascotTime < _tourSpeakUntil)
        {
            // Реплика обучения: клюв открывается и подрагивает, пока утка «говорит».
            var speakU = Math.Clamp((_mascotTime - _tourSpeakStart) / Math.Max(0.2, _tourSpeakDuration), 0, 1);
            var speakFlap = 6 + 5 * Math.Sin(_mascotTime * 17);
            beakOpen = Math.Clamp(beakOpen + Math.Sin(Math.PI * speakU) * speakFlap, 0, 26);
        }
        var yawnOpen = Math.Clamp(microYawn, 0, 20);
        MascotBeakOpen.Angle = beakOpen;
        MascotBeakYawn.Angle = yawnOpen;
        MascotBeakUpperOpen.Angle = -Math.Clamp((beakOpen + yawnOpen) * 0.6, 0, 17);

        var blush = blushTarget + _mascotHoverBlend * 0.16 + (mood == MascotMood.Content ? 0.05 * Math.Sin(_mascotTime * 4) : 0);
        MascotBlush.Opacity += (Math.Clamp(blush, 0, 0.8) - MascotBlush.Opacity) * (1 - Math.Exp(-dt * 6));

        MascotTear.Opacity += (tearTarget - MascotTear.Opacity) * (1 - Math.Exp(-dt * 5));
        if (mood == MascotMood.Sad)
            MascotTearMove.Y = 1.2 + 2.4 * (0.5 + 0.5 * Math.Sin(_mascotTime * 1.35));

        MascotHeadPose.Angle = _mascotHeadPoseCurrent + microHeadPose - _mascotHoverBlend * 1.2;
        var headTilt = headTiltExtra + microHeadTilt + _mascotHeadSpring.Value * 0.5 + _mascotTabKick * _mascotTabDirection * 3.2;
        MascotHeadTilt.Angle = Math.Clamp(headTilt, -11, 11);

        var breathPhase = Math.Sin(_mascotTime * (mood == MascotMood.Sleeping ? 1.5 : mood == MascotMood.Content ? 2.7 : 2.2));
        var breathAmp = mood == MascotMood.Sleeping ? 0.036 : 0.026;
        MascotBreath.ScaleY = 1 + breathAmp * breathPhase;
        MascotBreath.ScaleX = 1 - breathAmp * 0.55 * breathPhase;

        MascotSquash.ScaleX = Math.Clamp(_mascotStageScaleX - microStretch * 0.6 + 0.015 * breathPhase, 0.82, 1.18);
        MascotSquash.ScaleY = Math.Clamp(_mascotStageScaleY + microStretch, 0.80, 1.22);

        MascotHoverScale.ScaleX = 1 + 0.045 * _mascotHoverBlend;
        MascotHoverScale.ScaleY = 1 + 0.035 * _mascotHoverBlend;
        var pulse = Math.Clamp(_mascotPulseSpring.Value, -0.08, 0.12);
        MascotPulse.ScaleX = 1 + pulse * 1.15;
        MascotPulse.ScaleY = 1 + pulse * 0.85;

        MascotLift.X = 0;
        MascotLift.Y = -2.2 * _mascotHoverBlend - Math.Clamp(_mascotLiftSpring.Value, -5, 5);

        var sway = Math.Sin(_mascotTime * (mood == MascotMood.Sleeping ? 1.1 : 1.6)) * (mood == MascotMood.Sleeping ? 1.0 : 1.8)
                   + Math.Sin(_mascotTime * 0.73) * 0.5;
        var tourShake = 0.0;
        var shakeAge = _mascotTime - _tourShakeStart;
        if (_tourMascotAwake && shakeAge >= 0 && shakeAge < _tourShakeDuration)
        {
            // Клик мимо разрешённой области: утка качает головой, показывая, что так нельзя.
            var shakeU = shakeAge / Math.Max(0.1, _tourShakeDuration);
            tourShake = Math.Sin(shakeU * Math.PI * 6) * 4.5 * (1 - shakeU);
        }
        MascotTilt.Angle = Math.Clamp(sway + _mascotStageTilt + tourShake - _mascotTabKick * _mascotTabDirection * 1.5, -11, 11);
        MascotBodyLean.AngleX = Math.Clamp(_mascotLeanBaseCurrent + _mascotLeanSpring.Value * 0.4 + _mascotTabKick * _mascotTabDirection * 1.5, -5.5, 5.5);
        MascotBodyLean.AngleY = 0;

        var wingAudio = _mascotSpeaking
            ? Math.Sin(_mascotTime * 15) * (2 + _mascotPeak * 8)
            : _mascotPeak * 8;
        MascotWingAudio.Angle = Math.Clamp(wingAudio, -3, 11);
        MascotWingSpring.Angle = Math.Clamp(_mascotWingSpring.Value, -10, 14);
        var wingIdle = Math.Sin(_mascotTime * 2.4) * (mood == MascotMood.Sleeping ? 1.3 : 2.6)
                       + _mascotHoverBlend * 4 + microWing + wingIdleTarget
                       + (_mascotSpeaking ? Math.Sin(_mascotTime * 9) * _mascotPeak * 5 : 0);
        MascotWingRotate.Angle = Math.Clamp(wingIdle, -12, 16);

        var crestAudio = _mascotSpeaking
            ? Math.Sin(_mascotTime * 17 + 0.6) * (2 + _mascotPeak * 7)
            : _mascotPeak * 7;
        MascotCrestAudio.Angle = Math.Clamp(crestAudio, -3, 10);
        MascotCrestSpring.Angle = Math.Clamp(_mascotCrestSpring.Value, -14, 16);
        var crestIdle = Math.Sin(_mascotTime * 2.8 + 0.8) * (mood == MascotMood.Sleeping ? 1.2 : 2.4)
                        + microCrest - _mascotHoverBlend * 2.5 + (mood == MascotMood.Sleeping ? 4 : 0);
        MascotCrestRotate.Angle = Math.Clamp(crestIdle, -14, 16);

        WaterShift.X = ((_mascotTime * 12.5) % 40) - WaterMargin;
        WaterShift2.X = (32 - ((_mascotTime * (32.0 / 2.4)) % 32)) - WaterMargin;
        WaterLift.Y = Math.Sin(_mascotTime * 2.2) * 0.6 - _mascotDuckAmount * 0.5 + Math.Sin(_mascotTime * 8) * _mascotPeak * 0.4;
        WaterLift2.Y = Math.Sin(_mascotTime * 2.8 + 1.0) * 0.5 + _mascotDuckAmount * 0.4;
    }

    private double MascotSceneWidth => MascotScene != null && MascotScene.ActualWidth > 1 ? MascotScene.ActualWidth : 178;
    private double MascotSceneHeight => MascotScene != null && MascotScene.ActualHeight > 1 ? MascotScene.ActualHeight : 152;
    private double MascotWaterLineY() => MascotWaterSurfaceY;
    // Координаты сцены: Canvas сдвинут внутрь сцены на MascotCanvasInsetX.
    private double MascotDuckCenterX() =>
        Math.Min(MascotCanvasInsetX + MascotDuckCanvasCenterX, Math.Max(26, MascotSceneWidth - 30));

    private Brush MascotBrush(string key) => (Brush)FindResource(key);

    private static void PlaceMascotOverlay(Shape shape, double left, double top, double width, double height)
    {
        shape.Width = width;
        shape.Height = height;
        Canvas.SetLeft(shape, left);
        Canvas.SetTop(shape, top);
    }

    private void OnMascotDuckClick(Point p)
    {
        if (!_mascotInitialized) return;
        ShowDuckClickPhrase();
        if (_mascotReduceMotion) return;
        var duckCx = MascotDuckCenterX();
        var side = p.X < duckCx ? 1 : -1;

        // Утка отвечает на клик по себе: подпрыгивает, машет крылом, вскидывает хохолок, открывает клюв и просыпается.
        _mascotPulseSpring.Kick(1.6);
        _mascotLiftSpring.Kick(85);
        _mascotWingSpring.Kick(170);
        _mascotCrestSpring.Kick(200);
        _mascotHeadSpring.Kick(side * 110);
        _mascotLeanSpring.Kick(side * 65);
        _mascotClickBeakUntil = _mascotTime + 0.32;
        _mascotWakeStart = _mascotTime;
        _mascotWakeUntil = _mascotTime + 0.55;
        TriggerBlink(false);
    }

    private void OnMascotWaterClick(Point p)
    {
        if (!_mascotInitialized || _mascotReduceMotion || MascotOverlay == null) return;
        var w = MascotSceneWidth;
        var x = Math.Clamp(p.X, 6, Math.Max(6, w - 6));
        var y = MascotWaterLineY();

        AddRipple(x, y, 24, 0.8, 0, 0.85, 1.6);
        AddRipple(x, y, 36, 1.05, 0.07, 0.5, 1.2);
        SpawnBubblesNear(x, y - 3, 3 + _mascotRandom.Next(0, 3));

        _mascotPulseSpring.Kick(0.35);
        _mascotWingSpring.Kick(18);
        TriggerBlink(false);
    }

    private void AddRipple(double x, double y, double maxRadius, double life, double delay, double opacity, double thickness)
    {
        if (MascotOverlay == null) return;
        var ring = new Ellipse
        {
            Stroke = MascotBrush("WaterFoam"),
            StrokeThickness = thickness,
            Fill = null,
            Opacity = 0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ring, x);
        Canvas.SetTop(ring, y);
        MascotOverlay.Children.Add(ring);
        _mascotRipples.Add(new MascotRipple
        {
            Shape = ring,
            CenterX = x,
            CenterY = y,
            StartAt = _mascotTime + delay,
            Life = life,
            MaxRadius = maxRadius,
            Opacity = opacity
        });
    }

    private void AddBubble(double x, double startY, double rise, double life, double size, double startOpacity, double wobbleAmp, double wobbleFreq)
    {
        if (MascotOverlay == null) return;
        var shape = new Ellipse
        {
            Stroke = MascotBrush("WaterFoam"),
            StrokeThickness = 1,
            Fill = _mascotRandom.NextDouble() > 0.55 ? MascotBrush("WaterFoam") : null,
            Opacity = 0,
            IsHitTestVisible = false
        };
        MascotOverlay.Children.Add(shape);
        _mascotBubbles.Add(new MascotBubble
        {
            Shape = shape,
            BaseX = x,
            StartY = startY,
            Rise = rise,
            WobbleAmp = wobbleAmp,
            WobbleFreq = wobbleFreq,
            Phase = _mascotRandom.NextDouble() * Math.PI * 2,
            Life = life,
            Size = size,
            StartOpacity = startOpacity
        });
        PlaceMascotOverlay(shape, x - size / 2, startY - size / 2, size, size);
    }

    private void SpawnUnderwaterBubble()
    {
        if (MascotOverlay == null) return;
        var w = MascotSceneWidth;
        var h = MascotSceneHeight;
        var cx = Math.Clamp(MascotDuckCenterX() + (_mascotRandom.NextDouble() - 0.5) * 58, 8, Math.Max(8, w - 8));
        var size = 2.2 + _mascotRandom.NextDouble() * 3.2;
        var startY = h - 4 - _mascotRandom.NextDouble() * 8;
        var rise = 12 + _mascotRandom.NextDouble() * 15;
        var surfaceY = MascotWaterLineY() + 8 + _mascotRandom.NextDouble() * 6;
        var life = Math.Max(0.7, (startY - surfaceY) / rise);
        AddBubble(cx, startY, rise, life, size, 0.55 + _mascotRandom.NextDouble() * 0.35,
            1.4 + _mascotRandom.NextDouble() * 2.2, 4.5 + _mascotRandom.NextDouble() * 3);
    }

    private void SpawnBubblesNear(double x, double y, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var bx = x + (_mascotRandom.NextDouble() - 0.5) * 26;
            var by = y + (_mascotRandom.NextDouble() - 0.5) * 4;
            var size = 2.0 + _mascotRandom.NextDouble() * 3.0;
            AddBubble(bx, by, 18 + _mascotRandom.NextDouble() * 18, 0.55 + _mascotRandom.NextDouble() * 0.55,
                size, 0.6 + _mascotRandom.NextDouble() * 0.3, 1.6 + _mascotRandom.NextDouble() * 2.0,
                5.5 + _mascotRandom.NextDouble() * 3);
        }
    }

    private void SpawnBubbleBurst(int count) =>
        SpawnBubblesNear(MascotDuckCenterX(), MascotWaterLineY() - 2, count);

    private void SpawnBubblesAroundDuck(int count) =>
        SpawnBubblesNear(MascotDuckCenterX(), MascotWaterLineY() - 3, count);

    private void AddDroplet(double x, double y, double vx, double vy, double life, double size)
    {
        if (MascotOverlay == null) return;
        var shape = new Ellipse
        {
            Fill = MascotBrush("WaterFoam"),
            Opacity = 0,
            IsHitTestVisible = false
        };
        MascotOverlay.Children.Add(shape);
        _mascotDroplets.Add(new MascotDroplet
        {
            Shape = shape,
            X = x,
            Y = y,
            Vx = vx,
            Vy = vy,
            Life = life,
            Size = size,
            Opacity = 0.75 + _mascotRandom.NextDouble() * 0.2
        });
        PlaceMascotOverlay(shape, x - size / 2, y - size * 0.7, size, size * 1.4);
    }

    private void SpawnDroplets(double x, double y, int count)
    {
        for (var i = 0; i < count; i++)
        {
            AddDroplet(x + (_mascotRandom.NextDouble() - 0.5) * 22, y - _mascotRandom.NextDouble() * 3,
                (_mascotRandom.NextDouble() - 0.5) * 92, -(35 + _mascotRandom.NextDouble() * 75),
                0.55 + _mascotRandom.NextDouble() * 0.4, 1.8 + _mascotRandom.NextDouble() * 2.0);
        }
    }

    private void SpawnShakeDroplets()
    {
        var cx = MascotDuckCenterX();
        var y = MascotWaterLineY() - 12;
        for (var i = 0; i < 6; i++)
        {
            AddDroplet(cx + (_mascotRandom.NextDouble() - 0.5) * 38, y + _mascotRandom.NextDouble() * 9,
                (_mascotRandom.NextDouble() - 0.5) * 70, -(15 + _mascotRandom.NextDouble() * 48),
                0.45 + _mascotRandom.NextDouble() * 0.35, 1.5 + _mascotRandom.NextDouble() * 1.6);
        }
    }

    private void SpawnSplashEffects(double strength)
    {
        var cx = MascotDuckCenterX();
        var y = MascotWaterLineY();
        AddRipple(cx, y, 24 * strength, 0.75, 0, 0.78 * Math.Min(1.15, strength), 1.5);
        AddRipple(cx, y, 36 * strength, 1.05, 0.06, 0.46 * strength, 1.15);
        AddRipple(cx, y, 50 * strength, 1.3, 0.14, 0.28 * strength, 1.0);
        SpawnDroplets(cx, y, (int)Math.Round(5 + 5 * strength));
        SpawnBubbleBurst(3 + (int)Math.Round(4 * strength));
    }

    private void PlayDiveSplash(double strength)
    {
        if (DiveSplash == null) return;
        _mascotSplashStart = _mascotTime;
        _mascotSplashStrength = strength;
    }

    private void UpdateMascotSplash()
    {
        if (DiveSplash == null) return;
        if (double.IsNegativeInfinity(_mascotSplashStart))
        {
            DiveSplash.Opacity = 0;
            return;
        }
        const double duration = 0.68;
        var age = _mascotTime - _mascotSplashStart;
        if (age >= duration)
        {
            DiveSplash.Opacity = 0;
            _mascotSplashStart = double.NegativeInfinity;
            return;
        }
        var p = Math.Clamp(age / duration, 0, 1);
        DiveSplash.Opacity = Math.Sin(Math.PI * p) * Math.Min(1, _mascotSplashStrength);
        var s = (0.62 + 0.56 * (1 - Math.Pow(1 - p, 2.2))) * (0.9 + 0.1 * _mascotSplashStrength);
        DiveSplashScale.ScaleX = s;
        DiveSplashScale.ScaleY = s;
    }

    private void UpdateMascotOverlay(double dt)
    {
        if (MascotOverlay == null) return;

        for (var i = _mascotBubbles.Count - 1; i >= 0; i--)
        {
            var b = _mascotBubbles[i];
            b.Age += dt;
            if (b.Age >= b.Life)
            {
                MascotOverlay.Children.Remove(b.Shape);
                _mascotBubbles.RemoveAt(i);
                continue;
            }
            var p = b.Age / b.Life;
            var y = b.StartY - b.Rise * b.Age;
            var x = b.BaseX + Math.Sin(b.Age * b.WobbleFreq + b.Phase) * b.WobbleAmp;
            var fadeOut = p > 0.82 ? 1 - (p - 0.82) / 0.18 : 1;
            b.Shape.Opacity = b.StartOpacity * Math.Min(1, p * 10) * fadeOut;
            PlaceMascotOverlay(b.Shape, x - b.Size / 2, y - b.Size / 2, b.Size, b.Size);
        }

        for (var i = _mascotRipples.Count - 1; i >= 0; i--)
        {
            var r = _mascotRipples[i];
            var age = _mascotTime - r.StartAt;
            if (age < 0)
            {
                r.Shape.Opacity = 0;
                continue;
            }
            var p = age / r.Life;
            if (p >= 1)
            {
                MascotOverlay.Children.Remove(r.Shape);
                _mascotRipples.RemoveAt(i);
                continue;
            }
            var radius = 3 + r.MaxRadius * (1 - Math.Pow(1 - p, 2));
            var height = radius * MascotRippleFlatten;
            PlaceMascotOverlay(r.Shape, r.CenterX - radius, r.CenterY - height / 2, radius * 2, height);
            r.Shape.Opacity = r.Opacity * Math.Min(1, p * 8) * (1 - p);
        }

        for (var i = _mascotDroplets.Count - 1; i >= 0; i--)
        {
            var d = _mascotDroplets[i];
            d.Age += dt;
            if (d.Age >= d.Life)
            {
                MascotOverlay.Children.Remove(d.Shape);
                _mascotDroplets.RemoveAt(i);
                continue;
            }
            d.Vy += 210 * dt;
            d.X += d.Vx * dt;
            d.Y += d.Vy * dt;
            d.Shape.Opacity = d.Opacity * (1 - d.Age / d.Life);
            PlaceMascotOverlay(d.Shape, d.X - d.Size / 2, d.Y - d.Size * 0.7, d.Size, d.Size * 1.4);
        }
    }

    private void ClearMascotOverlay()
    {
        _mascotBubbles.Clear();
        _mascotRipples.Clear();
        _mascotDroplets.Clear();
        MascotOverlay?.Children.Clear();
    }

    private void ApplyMascotStaticPose()
    {
        if (MascotCanvas == null || MascotScene == null) return;
        var mood = EvaluateMascotMood();

        MascotHoverScale.ScaleX = 1;
        MascotHoverScale.ScaleY = 1;
        MascotPulse.ScaleX = 1;
        MascotPulse.ScaleY = 1;
        MascotBreath.ScaleX = 1;
        MascotBreath.ScaleY = 1;
        MascotSquash.ScaleX = 1;
        MascotSquash.ScaleY = 1;
        MascotBodyLean.AngleX = 0;
        MascotBodyLean.AngleY = 0;
        MascotTilt.Angle = mood switch
        {
            MascotMood.Sad => 3,
            MascotMood.Sleeping => 4,
            MascotMood.Searching => -1.5,
            _ => 0
        };
        MascotLift.X = 0;
        MascotLift.Y = 0;
        MascotDuck.X = 0;
        MascotDuck.Y = _mascotDucked ? MascotSubmergedDepth() : 0;

        MascotWingAudio.Angle = 0;
        MascotWingSpring.Angle = 0;
        MascotWingRotate.Angle = mood == MascotMood.Content ? 4 : 0;

        MascotHeadPose.Angle = mood switch
        {
            MascotMood.Searching => -3,
            MascotMood.Sad => 7.5,
            MascotMood.Sleeping => 6,
            MascotMood.Content => -4,
            _ => 0
        };
        MascotHeadTilt.Angle = 0;
        MascotHeadMove.X = 0;
        MascotHeadMove.Y = 0;

        MascotCrestAudio.Angle = 0;
        MascotCrestSpring.Angle = 0;
        MascotCrestRotate.Angle = mood == MascotMood.Sleeping ? 4 : 0;

        var beakOpen = mood switch
        {
            MascotMood.Searching => 3,
            MascotMood.Content => 5,
            MascotMood.Sad => 1.5,
            _ => 0
        };
        MascotBeakOpen.Angle = beakOpen;
        MascotBeakYawn.Angle = 0;
        MascotBeakUpperOpen.Angle = -Math.Clamp(beakOpen * 0.6, 0, 17);

        MascotGaze.X = 0;
        MascotGaze.Y = mood == MascotMood.Sad ? 1.3 : 0;
        var eyeScale = mood switch
        {
            MascotMood.Sleeping => 0.08,
            MascotMood.Sad => 0.84,
            MascotMood.Searching => 1.05,
            MascotMood.Content => 0.58,
            _ => 1
        };
        MascotEyeBlink.ScaleX = 1;
        MascotEyeBlink.ScaleY = eyeScale;
        MascotEyeGlint.Opacity = Math.Clamp((eyeScale - 0.35) / 0.45, 0, 1);
        MascotBlush.Opacity = mood switch
        {
            MascotMood.Searching => 0.30,
            MascotMood.Sad => 0.20,
            MascotMood.Sleeping => 0.22,
            MascotMood.Content => 0.62,
            _ => 0.34
        };
        MascotTear.Opacity = mood == MascotMood.Sad ? 0.75 : 0;
        MascotTearMove.Y = mood == MascotMood.Sad ? 2.4 : 0;

        if (DiveSplash != null) DiveSplash.Opacity = 0;
        if (DiveSplashScale != null)
        {
            DiveSplashScale.ScaleX = 0.7;
            DiveSplashScale.ScaleY = 0.7;
        }
        WaterShift.X = -WaterMargin;
        WaterShift2.X = -WaterMargin;
        WaterLift.Y = 0;
        WaterLift2.Y = 0;
    }

    private void UpdateWaterGeometry()
    {
        if (MascotScene == null || WaterPath1 == null || WaterPath2 == null) return;
        var width = MascotScene.ActualWidth > 1 ? MascotScene.ActualWidth : 178;
        var height = MascotScene.ActualHeight > 1 ? MascotScene.ActualHeight : 152;

        // Wave 1: 40 px period (crest every 40 px, half-segments every 20 px); fill reaches the bottom.
        var top1 = MascotWaterLineY() - 6;
        var fill1 = Math.Max(17, height - top1);
        var len1 = Math.Ceiling((width + WaterMargin * 2 + 80) / 40.0) * 40;
        var wave1 = new StringBuilder("M0,6 Q10,0 20,6");
        for (var x = 40.0; x <= len1 + 0.01; x += 20)
            wave1.Append(" T").Append(x.ToString("0", CultureInfo.InvariantCulture)).Append(",6");
        wave1.Append(" V").Append(fill1.ToString("0.##", CultureInfo.InvariantCulture)).Append(" H0 Z");
        WaterPath1.Width = len1;
        WaterPath1.Height = fill1;
        WaterPath1.Margin = new Thickness(0, top1, 0, 0);
        WaterPath1.Data = Geometry.Parse(wave1.ToString());

        // Wave 2: 32 px period (crest every 32 px, half-segments every 16 px); light surface fades into deep water.
        const double surfaceBand = 26;
        var top2 = MascotWaterLineY() + 5 - 4;
        var len2 = Math.Ceiling((width + WaterMargin * 2 + 64) / 32.0) * 32;
        var wave2 = new StringBuilder("M0,4 Q8,0 16,4");
        for (var x = 32.0; x <= len2 + 0.01; x += 16)
            wave2.Append(" T").Append(x.ToString("0", CultureInfo.InvariantCulture)).Append(",4");
        wave2.Append(" V").Append(surfaceBand.ToString("0.##", CultureInfo.InvariantCulture)).Append(" H0 Z");
        WaterPath2.Width = len2;
        WaterPath2.Height = surfaceBand;
        WaterPath2.Margin = new Thickness(0, top2, 0, 0);
        WaterPath2.Data = Geometry.Parse(wave2.ToString());
    }
}

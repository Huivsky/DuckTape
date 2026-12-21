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
using System.Windows.Media.Animation;

namespace DuckTape;

/// <summary>
/// Утка-рассказчица — это тот же маскот из левого нижнего угла, а не отдельная копия.
/// На приветствии он переезжает в центр карточки обучения, затем аккуратно возвращается
/// в угол и оттуда смотрит на шаг, кивает, говорит клювом и реагирует на действия.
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

    private enum TourMascotPlacement
    {
        Sidebar,
        Card,
        Corner
    }

    private TourMascotPlacement _tourMascotPlacement = TourMascotPlacement.Sidebar;
    private Rect _tourMascotCorner;
    private Size _tourMascotSize = new(179, 154);
    private Border? _tourMascotPlaceholder;
    private bool _tourMascotAnimating;
    private bool _tourMascotCardFlightPending;
    private bool _tourMascotAwake;
    private double _tourSpeakStart = -10;
    private double _tourSpeakUntil = -10;
    private double _tourSpeakDuration = 0.8;
    private double _tourShakeStart = -10;
    private double _tourShakeDuration = 0.5;
    private double _tourLookTargetX;
    private double _tourLookTargetY;
    private double _tourLookX;
    private double _tourLookY;
    private TourMascotReaction _tourMascotPendingReaction = TourMascotReaction.None;

    /// <summary>Сбрасывает речь, взгляд и реакции перед новым показом обучения.</summary>
    private void ResetTourMascotState()
    {
        _tourMascotPendingReaction = TourMascotReaction.None;
        _tourMascotCardFlightPending = false;
        _tourMascotAnimating = false;
        _tourSpeakStart = -10;
        _tourSpeakUntil = -10;
        _tourShakeStart = -10;
        _tourLookTargetX = 0;
        _tourLookTargetY = 0;
        _tourLookX = 0;
        _tourLookY = 0;
        _tourMascotAwake = false;
        if (MascotGaze != null)
        {
            MascotGaze.X = 0;
            MascotGaze.Y = 0;
        }
    }

    /// <summary>Запоминает место настоящего маскота в углу до того, как он переедет в карточку.</summary>
    private void CaptureTourMascotCorner()
    {
        if (MascotCard == null || TourLayer == null) return;
        if (_tourMascotPlacement != TourMascotPlacement.Sidebar) return;
        if (MascotCard.ActualWidth > 1 && MascotCard.ActualHeight > 1)
        {
            _tourMascotSize = new Size(MascotCard.ActualWidth, MascotCard.ActualHeight);
            var origin = MascotCard.TranslatePoint(new Point(0, 0), TourLayer);
            _tourMascotCorner = new Rect(origin.X, origin.Y, _tourMascotSize.Width, _tourMascotSize.Height);
        }
    }

    private Rect TourMascotCornerOrDefault()
    {
        if (!_tourMascotCorner.IsEmpty && _tourMascotCorner.Width > 1 && _tourMascotCorner.Height > 1)
            return _tourMascotCorner;
        var layerHeight = TourLayer != null && TourLayer.ActualHeight > 1 ? TourLayer.ActualHeight : 867;
        return new Rect(12, Math.Max(12, layerHeight - 18 - _tourMascotSize.Height),
            _tourMascotSize.Width, _tourMascotSize.Height);
    }

    /// <summary>Достаёт маскота из текущего родителя, оставляя в боковой панели невидимую заглушку её размера.</summary>
    private void DetachTourMascot()
    {
        if (MascotCard?.Parent is not Panel panel) return;
        if (ReferenceEquals(panel, MascotDock))
        {
            var index = MascotDock.Children.IndexOf(MascotCard);
            var width = MascotCard.ActualWidth > 1 ? MascotCard.ActualWidth : _tourMascotSize.Width;
            var height = MascotCard.ActualHeight > 1 ? MascotCard.ActualHeight : _tourMascotSize.Height;
            _tourMascotPlaceholder = new Border
            {
                Width = width,
                Height = height,
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            MascotDock.Children.Remove(MascotCard);
            if (index < 0 || index > MascotDock.Children.Count) index = MascotDock.Children.Count;
            MascotDock.Children.Insert(index, _tourMascotPlaceholder);
            return;
        }
        panel.Children.Remove(MascotCard);
    }

    /// <summary>Кладёт настоящего маскота в слой обучения в заданном прямоугольнике, поверх затемнения.</summary>
    private void PlaceTourMascotInLayer(Rect target)
    {
        if (MascotCard == null || TourLayer == null) return;
        if (!TourLayer.Children.Contains(MascotCard)) TourLayer.Children.Add(MascotCard);
        MascotCard.BeginAnimation(WidthProperty, null);
        MascotCard.BeginAnimation(HeightProperty, null);
        MascotCard.BeginAnimation(MarginProperty, null);
        MascotCard.RenderTransform = Transform.Identity;
        MascotCard.Width = target.Width;
        MascotCard.Height = target.Height;
        MascotCard.Margin = new Thickness(target.X, target.Y, 0, 0);
        MascotCard.HorizontalAlignment = HorizontalAlignment.Left;
        MascotCard.VerticalAlignment = VerticalAlignment.Top;
        MascotCard.IsHitTestVisible = false;
        Panel.SetZIndex(MascotCard, 1);
        if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Visible;
        _mascotHovered = false;
    }

    /// <summary>Приветствие: настоящий маскот переезжает в центр карточки обучения.</summary>
    private void TourMascotShowInCard()
    {
        if (MascotCard == null || TourMascotHost == null) return;
        TourMascotHost.Visibility = Visibility.Visible;
        if (_tourMascotPlacement == TourMascotPlacement.Card) return;
        if (_tourMascotPlacement == TourMascotPlacement.Sidebar) CaptureTourMascotCorner();

        DetachTourMascot();
        TourMascotHost.Children.Clear();
        TourMascotHost.Children.Add(MascotCard);
        MascotCard.BeginAnimation(WidthProperty, null);
        MascotCard.BeginAnimation(HeightProperty, null);
        MascotCard.BeginAnimation(MarginProperty, null);
        MascotCard.RenderTransform = Transform.Identity;
        MascotCard.Width = _tourMascotSize.Width;
        MascotCard.Height = _tourMascotSize.Height;
        MascotCard.Margin = new Thickness(0);
        MascotCard.HorizontalAlignment = HorizontalAlignment.Center;
        MascotCard.VerticalAlignment = VerticalAlignment.Top;
        MascotCard.IsHitTestVisible = true;
        Panel.SetZIndex(MascotCard, 0);
        if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Collapsed;
        _mascotHovered = false;
        _tourMascotPlacement = TourMascotPlacement.Card;
        _tourMascotAwake = true;
        ClearMascotOverlay();
        _tourMascotCardFlightPending = true;
    }

    /// <summary>Плавно выводит утку из угла в центр карточки; без движения — оставляет сразу на месте.</summary>
    private void TourMascotStartCardFlight()
    {
        if (!_tourMascotCardFlightPending) return;
        _tourMascotCardFlightPending = false;
        if (MascotCard == null || _tourMascotPlacement != TourMascotPlacement.Card) return;
        if (!IsLoaded || _mascotReduceMotion) return;

        var corner = TourMascotCornerOrDefault();
        var slot = MascotCard.TranslatePoint(new Point(0, 0), TourLayer);
        var dx = corner.X - slot.X;
        var dy = corner.Y - slot.Y;
        if (Math.Abs(dx) < 2 && Math.Abs(dy) < 2) return;

        var translate = new TranslateTransform(dx, dy);
        MascotCard.RenderTransform = translate;
        var duration = TimeSpan.FromMilliseconds(560);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var moveX = new DoubleAnimation(dx, 0, duration) { EasingFunction = ease };
        var moveY = new DoubleAnimation(dy, 0, duration) { EasingFunction = ease };
        moveX.Completed += (_, _) =>
        {
            if (MascotCard != null && _tourMascotPlacement == TourMascotPlacement.Card)
                MascotCard.RenderTransform = Transform.Identity;
        };
        translate.BeginAnimation(TranslateTransform.XProperty, moveX);
        translate.BeginAnimation(TranslateTransform.YProperty, moveY);
    }

    /// <summary>Утка возвращается в угол и оттуда следит за шагами; при желании — плавно.</summary>
    private void TourMascotShowInCorner(bool animate)
    {
        if (MascotCard == null || TourLayer == null) return;
        if (_tourMascotPlacement == TourMascotPlacement.Corner)
        {
            if (TourMascotHost != null) TourMascotHost.Visibility = Visibility.Collapsed;
            SyncTourMascotCorner();
            return;
        }
        if (_tourMascotPlacement == TourMascotPlacement.Sidebar) CaptureTourMascotCorner();
        var target = TourMascotCornerOrDefault();

        if (_tourMascotPlacement == TourMascotPlacement.Card && animate && IsLoaded && !_mascotReduceMotion)
        {
            TourMascotFlyToCorner(target);
            return;
        }

        DetachTourMascot();
        PlaceTourMascotInLayer(target);
        if (TourMascotHost != null)
        {
            TourMascotHost.Children.Clear();
            TourMascotHost.Visibility = Visibility.Collapsed;
        }
        _mascotHovered = false;
        _tourMascotPlacement = TourMascotPlacement.Corner;
        _tourMascotAwake = true;
        _tourMascotCardFlightPending = false;
        ClearMascotOverlay();
    }

    /// <summary>Карточка с уткой уезжает из центра обучения в свой угол между приветствием и шагами.</summary>
    private void TourMascotFlyToCorner(Rect target)
    {
        if (MascotCard == null || TourLayer == null) return;
        var start = MascotCard.TranslatePoint(new Point(0, 0), TourLayer);
        DetachTourMascot();
        if (TourMascotHost != null)
        {
            TourMascotHost.Children.Clear();
            TourMascotHost.Visibility = Visibility.Collapsed;
        }
        PlaceTourMascotInLayer(target);
        _mascotHovered = false;
        _tourMascotPlacement = TourMascotPlacement.Corner;
        _tourMascotAwake = true;
        ClearMascotOverlay();

        var dx = start.X - target.X;
        var dy = start.Y - target.Y;
        if (Math.Abs(dx) < 2 && Math.Abs(dy) < 2)
        {
            if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Visible;
            return;
        }

        _tourMascotAnimating = true;
        if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Collapsed;
        var translate = new TranslateTransform(dx, dy);
        MascotCard.RenderTransform = translate;
        var duration = TimeSpan.FromMilliseconds(560);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var moveX = new DoubleAnimation(dx, 0, duration) { EasingFunction = ease };
        var moveY = new DoubleAnimation(dy, 0, duration) { EasingFunction = ease };
        moveX.Completed += (_, _) => FinishTourMascotCornerFlight();
        translate.BeginAnimation(TranslateTransform.XProperty, moveX);
        translate.BeginAnimation(TranslateTransform.YProperty, moveY);
    }

    private void FinishTourMascotCornerFlight()
    {
        if (MascotCard == null || _tourMascotPlacement != TourMascotPlacement.Corner) return;
        MascotCard.RenderTransform = Transform.Identity;
        MascotCard.BeginAnimation(WidthProperty, null);
        MascotCard.BeginAnimation(HeightProperty, null);
        MascotCard.BeginAnimation(MarginProperty, null);
        if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Visible;
        _tourMascotAnimating = false;
    }

    /// <summary>Возвращает маскота на его обычное место в боковой панели.</summary>
    private void TourMascotReturnToSidebar()
    {
        if (MascotCard == null) return;
        _tourMascotCardFlightPending = false;
        _tourMascotAnimating = false;
        MascotCard.BeginAnimation(WidthProperty, null);
        MascotCard.BeginAnimation(HeightProperty, null);
        MascotCard.BeginAnimation(MarginProperty, null);
        MascotCard.RenderTransform = Transform.Identity;

        var index = -1;
        if (MascotDock != null && _tourMascotPlaceholder != null)
        {
            index = MascotDock.Children.IndexOf(_tourMascotPlaceholder);
            if (index >= 0) MascotDock.Children.RemoveAt(index);
            else index = -1;
            _tourMascotPlaceholder = null;
        }
        DetachTourMascot();
        if (MascotDock != null && !MascotDock.Children.Contains(MascotCard))
        {
            if (index < 0 || index > MascotDock.Children.Count) index = MascotDock.Children.Count;
            MascotDock.Children.Insert(index, MascotCard);
        }
        MascotCard.Width = double.NaN;
        MascotCard.Height = double.NaN;
        MascotCard.Margin = new Thickness(0);
        MascotCard.HorizontalAlignment = HorizontalAlignment.Stretch;
        MascotCard.VerticalAlignment = VerticalAlignment.Stretch;
        MascotCard.IsHitTestVisible = true;
        Panel.SetZIndex(MascotCard, 0);
        if (MascotInfoCard != null) MascotInfoCard.Visibility = Visibility.Visible;
        if (TourMascotHost != null)
        {
            TourMascotHost.Children.Clear();
            TourMascotHost.Visibility = Visibility.Collapsed;
        }
        _mascotHovered = false;
        _tourMascotPlacement = TourMascotPlacement.Sidebar;
        _tourMascotAwake = false;
        _tourSpeakStart = -10;
        _tourSpeakUntil = -10;
        _tourShakeStart = -10;
        _tourLookTargetX = 0;
        _tourLookTargetY = 0;
        _tourLookX = 0;
        _tourLookY = 0;
        if (MascotGaze != null)
        {
            MascotGaze.X = 0;
            MascotGaze.Y = 0;
        }
        ClearMascotOverlay();
    }

    /// <summary>При изменении размера окна держит утку в углу на месте её заглушки в боковой панели.</summary>
    private void SyncTourMascotCorner()
    {
        if (_tourMascotAnimating) return;
        if (_tourMascotPlacement != TourMascotPlacement.Corner || MascotCard?.Parent != TourLayer) return;
        Rect rect;
        if (_tourMascotPlaceholder?.Parent != null && _tourMascotPlaceholder.ActualWidth > 1 &&
            _tourMascotPlaceholder.ActualHeight > 1)
        {
            var p = _tourMascotPlaceholder.TranslatePoint(new Point(0, 0), TourLayer);
            rect = new Rect(p.X, p.Y, _tourMascotPlaceholder.ActualWidth, _tourMascotPlaceholder.ActualHeight);
            _tourMascotCorner = rect;
        }
        else
        {
            rect = TourMascotCornerOrDefault();
        }
        if (Math.Abs(MascotCard.Margin.Left - rect.X) < 0.01 &&
            Math.Abs(MascotCard.Margin.Top - rect.Y) < 0.01 &&
            Math.Abs(MascotCard.Width - rect.Width) < 0.01 &&
            Math.Abs(MascotCard.Height - rect.Height) < 0.01) return;
        MascotCard.BeginAnimation(WidthProperty, null);
        MascotCard.BeginAnimation(HeightProperty, null);
        MascotCard.BeginAnimation(MarginProperty, null);
        MascotCard.Width = rect.Width;
        MascotCard.Height = rect.Height;
        MascotCard.Margin = new Thickness(rect.X, rect.Y, 0, 0);
    }

    private void SetTourCardMode()
    {
        var large = _tourPhase == TourPhase.Welcome;
        if (large) TourMascotShowInCard();
        else TourMascotShowInCorner(animate: _tourMascotPlacement == TourMascotPlacement.Card);
        Grid.SetRow(TourCounter, large ? 1 : 0);
        Grid.SetRow(TourTitle, large ? 2 : 1);
        TourClose.Margin = large ? new Thickness(0, 6, 6, 0) : new Thickness(0);
        TourTitle.Margin = large ? new Thickness(0, 4, 0, 0) : new Thickness(0, 6, 0, 0);
    }

    /// <summary>Настройка «Уменьшить движение» поменялась прямо во время обучения.</summary>
    private void OnTourMascotSettingsChanged()
    {
        if (!_tourOpen) return;
        if (_settingsStore.Current.ReduceMotion)
        {
            _tourMascotCardFlightPending = false;
            _tourMascotAnimating = false;
            if (MascotCard != null) MascotCard.RenderTransform = Transform.Identity;
            _tourSpeakStart = -10;
            _tourSpeakUntil = -10;
            _tourShakeStart = -10;
            _tourLookTargetX = 0;
            _tourLookTargetY = 0;
            _tourLookX = 0;
            _tourLookY = 0;
            if (MascotGaze != null)
            {
                MascotGaze.X = 0;
                MascotGaze.Y = 0;
            }
        }
        if (MascotInfoCard != null && _tourMascotPlacement == TourMascotPlacement.Corner)
            MascotInfoCard.Visibility = Visibility.Visible;
    }

    /// <summary>Короткая реакция утки на событие шага.</summary>
    private void TourMascotReact(TourMascotReaction reaction)
    {
        if (reaction == TourMascotReaction.None || MascotCard == null) return;
        if (!_mascotInitialized || _mascotReduceMotion) return;
        switch (reaction)
        {
            case TourMascotReaction.Greet:
                TourMascotGreet();
                break;
            case TourMascotReaction.Happy:
                _mascotPulseSpring.Kick(1.3);
                _mascotLiftSpring.Kick(80);
                _mascotWingSpring.Kick(180);
                _mascotCrestSpring.Kick(190);
                _mascotHeadSpring.Kick(-25);
                TourMascotSpeak(0.6);
                TriggerBlink(false);
                SpawnBubblesAroundDuck(4);
                break;
            case TourMascotReaction.Sad:
                _mascotCrestSpring.Kick(-95);
                _mascotHeadSpring.Kick(-60);
                _mascotLeanSpring.Kick(-40);
                _mascotLiftSpring.Kick(-12);
                break;
            case TourMascotReaction.Shake:
                _tourShakeStart = _mascotTime;
                _tourShakeDuration = 0.5;
                _mascotCrestSpring.Kick(-55);
                _mascotHeadSpring.Kick(-30);
                break;
            case TourMascotReaction.Nod:
                _mascotHeadSpring.Kick(75);
                _mascotCrestSpring.Kick(45);
                TourMascotSpeak(0.35);
                break;
        }
    }

    private void TourMascotGreet()
    {
        if (!_mascotInitialized || _mascotReduceMotion) return;
        _mascotPulseSpring.Kick(0.9);
        _mascotLiftSpring.Kick(60);
        _mascotWingSpring.Kick(150);
        _mascotCrestSpring.Kick(170);
        _mascotHeadSpring.Kick(35);
        _mascotLeanSpring.Kick(30);
        TourMascotSpeak(1.2);
        TriggerBlink(false);
        SpawnBubblesAroundDuck(3);
    }

    /// <summary>Утка открывает клюв, будто произносит реплику шага.</summary>
    private void TourMascotSpeak(double duration = 0.7)
    {
        if (!_mascotInitialized || _mascotReduceMotion) return;
        _tourSpeakStart = _mascotTime;
        _tourSpeakDuration = Math.Max(0.2, duration);
        _tourSpeakUntil = _mascotTime + _tourSpeakDuration;
    }

    /// <summary>Направляет взгляд настоящего маскота к янтарной рамке шага.</summary>
    private void SetTourMascotLook(Rect hole, Point spot, Size card)
    {
        if (!_tourMascotAwake || MascotScene == null || TourLayer == null)
        {
            _tourLookTargetX = 0;
            _tourLookTargetY = 0;
            return;
        }

        if (hole.IsEmpty || hole.Width < 4 || hole.Height < 4)
        {
            _tourLookTargetX = 0;
            _tourLookTargetY = 0;
        }
        else
        {
            var center = new Point(hole.Left + hole.Width / 2, hole.Top + hole.Height / 2);
            Point local;
            try
            {
                local = TourLayer.TranslatePoint(center, MascotScene);
            }
            catch
            {
                local = center;
            }
            var eyeX = MascotCanvasInsetX + MascotEyeCanvasX;
            var eyeY = MascotEyeCanvasY;
            _tourLookTargetX = Math.Clamp((local.X - eyeX) / 210, -1, 1);
            _tourLookTargetY = Math.Clamp((local.Y - eyeY) / 170, -1, 1);
        }

        // Для тестов и первого кадра взгляд применяется сразу, дальше его плавно ведёт таймер маскота.
        _tourLookX = _tourLookTargetX;
        _tourLookY = _tourLookTargetY;
        _mascotGazeX = Math.Clamp(_tourLookX * 2.6, -3.2, 3.2);
        _mascotGazeY = Math.Clamp(_tourLookY * 1.8, -2.2, 2.4);
        if (MascotGaze != null)
        {
            MascotGaze.X = _mascotGazeX;
            MascotGaze.Y = _mascotGazeY;
        }
    }

    /// <summary>Прямоугольник маскота в углу, чтобы карточка шага его не перекрывала.</summary>
    private Rect TourMascotCornerRect()
    {
        if (_tourMascotPlacement != TourMascotPlacement.Corner || _tourMascotCorner.IsEmpty)
            return Rect.Empty;
        var rect = _tourMascotCorner;
        rect.Inflate(TourCalloutObstacleGap, TourCalloutObstacleGap);
        return rect;
    }
}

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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Интерактивное обучение первого запуска поверх главного окна: экран затемняется, нужный элемент
/// обводится янтарной рамкой в вырезе затемнения, рядом появляется карточка с пояснением.
/// Шаги идут по разделам и появляются только после того, как пользователь сам открыл вкладку.
/// Каждый шаг завершается реальным действием, а «Пропустить» пропускает только один шаг.
/// </summary>
public partial class MainWindow
{
    private const double TourCalloutGap = 18;
    private const double TourEdge = 14;
    private const double TourHolePad = 6;
    private static readonly TimeSpan TourCheckDuration = TimeSpan.FromSeconds(2.2);

    private enum TourPhase
    {
        Welcome,
        Category,
        Waiting,
        Done
    }

    private bool _tourOpen;
    private bool _tourReplay;
    private TourPhase _tourPhase = TourPhase.Welcome;
    private TourCategory? _tourCategory;
    private int _tourCategoryStep;
    private readonly Dictionary<string, int> _tourProgress = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _tourCheckTimer;

    internal bool TourActive => _tourOpen;

    /// <summary>Слой обучения виден и перехватывает ввод; в фазе ожидания следующей вкладки интерфейс свободен.</summary>
    private bool TourBlocking => _tourOpen && _tourPhase != TourPhase.Waiting;

    /// <summary>Запускает обучение поверх окна. При чистой установке подставляет найденные приложения.</summary>
    internal void StartTour(bool preselectDetected)
    {
        if (_tourOpen) return;
        var s = _settingsStore.Current;
        if (s.OnboardingCompleted && !_tourReplay) return;

        _tourOpen = true;
        if (preselectDetected) ApplyDetectedDefaults(s);

        _tourProgress.Clear();
        foreach (var category in OnboardingTour.Categories)
            _tourProgress[category.Pane] = 0;
        _tourPhase = TourPhase.Welcome;
        _tourCategory = null;
        _tourCategoryStep = 0;
        StopTourCheckTimer();

        TourLayer.Visibility = Visibility.Visible;
        SizeChanged -= Tour_SizeChanged;
        SizeChanged += Tour_SizeChanged;
        PreviewKeyDown -= Tour_PreviewKeyDown;
        PreviewKeyDown += Tour_PreviewKeyDown;
        PreviewGotKeyboardFocus -= Tour_PreviewGotKeyboardFocus;
        PreviewGotKeyboardFocus += Tour_PreviewGotKeyboardFocus;
        PreviewMouseDown -= Tour_PreviewMouseDown;
        PreviewMouseDown += Tour_PreviewMouseDown;
        PreviewMouseWheel -= Tour_PreviewMouseWheel;
        PreviewMouseWheel += Tour_PreviewMouseWheel;
        foreach (var scroll in new[] { PaneTape, PaneApps, SettingsScroll })
        {
            if (scroll == null) continue;
            scroll.ScrollChanged -= Tour_ScrollChanged;
            scroll.ScrollChanged += Tour_ScrollChanged;
        }
        ShowTourStep(animate: true);
    }

    /// <summary>
    /// Повторный показ обучения из справки «Как это работает»: начинает с приветствия,
    /// не трогает выбранные приложения и настройки.
    /// </summary>
    internal void StartTourFromHelp()
    {
        if (_tourOpen) return;
        _tourReplay = true;
        try
        {
            StartTour(preselectDetected: false);
        }
        finally
        {
            _tourReplay = false;
        }
    }

    private static bool IsAppPresent(string process)
    {
        try
        {
            return AppIconLocator.FindRunningExe(process) != null || AppIconLocator.FindInstalledExe(process) != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Чистая установка: подставляем найденные приложения вместо стандартного списка.</summary>
    private void ApplyDetectedDefaults(AppSettings current)
    {
        var sources = OnboardingCatalog.Detect(OnboardingCatalog.VoiceApps, null, IsAppPresent);
        var targets = OnboardingCatalog.Detect(OnboardingCatalog.MusicApps, null, IsAppPresent);
        var changed = false;
        if (current.Sources.Count == 0 && sources.Count > 0)
        {
            current.SetSources(sources);
            changed = true;
        }
        if (OnboardingCatalog.IsDefaultTargets(current.Targets) && targets.Count > 0)
        {
            current.Targets = OnboardingCatalog.TargetsFrom(targets);
            changed = true;
        }
        if (changed)
        {
            _settingsStore.Save();
            ReloadFromSettings();
        }
    }

    /// <summary>Элемент виден вместе со всеми предками вплоть до окна, даже если окно ещё не показано.</summary>
    private static bool IsShownInWindow(FrameworkElement element)
    {
        for (DependencyObject? node = element; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement el && el.Visibility != Visibility.Visible) return false;
            if (node is Window) break;
        }
        return true;
    }

    private int TourProgress(string pane) => _tourProgress.TryGetValue(pane, out var value) ? value : 0;

    private static int FlatStepIndex(TourCategory category, int stepIndex)
    {
        var offset = 0;
        foreach (var item in OnboardingTour.Categories)
        {
            if (string.Equals(item.Pane, category.Pane, StringComparison.OrdinalIgnoreCase))
                return Math.Clamp(offset + stepIndex, 0, OnboardingTour.LastStep);
            offset += item.Steps.Count;
        }
        return 0;
    }

    /// <summary>Ключ вкладки, которая открыта сейчас: с её шагов начнётся обучение.</summary>
    private string CurrentPaneKey()
    {
        if (PaneSettings.Visibility == Visibility.Visible) return OnboardingTour.PaneSettings;
        if (PaneApps.Visibility == Visibility.Visible) return OnboardingTour.PaneApps;
        return OnboardingTour.PaneTape;
    }

    /// <summary>Ждёт, пока пользователь сам откроет вкладку с оставшимися шагами; интерфейс при этом свободен.</summary>
    private void WaitForNextCategory()
    {
        StopTourCheckTimer();
        _tourPhase = TourPhase.Waiting;
        _tourCategory = null;
        _tourCategoryStep = 0;
        TourLayer.Visibility = Visibility.Collapsed;
        TourFrame.Opacity = 0;
        TourCalloutHost.BeginAnimation(OpacityProperty, null);
        if (TourCallout.IsKeyboardFocusWithin || TourCalloutHost.IsKeyboardFocusWithin)
            Keyboard.ClearFocus();
    }

    /// <summary>Открыта вкладка раздела: показываем её шаги, если они ещё не пройдены.</summary>
    internal void TourPaneOpened(string pane)
    {
        if (!_tourOpen) return;
        if (_tourPhase is TourPhase.Welcome or TourPhase.Done) return;
        var category = OnboardingTour.CategoryForPane(pane);
        if (category == null) return;

        var progress = TourProgress(category.Pane);
        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            string.Equals(_tourCategory.Pane, category.Pane, StringComparison.OrdinalIgnoreCase) &&
            _tourCategoryStep == progress)
            return;

        if (progress >= category.Steps.Count)
        {
            // Открыли уже пройденный раздел: прячем карточку и ждём вкладку с оставшимися шагами.
            if (_tourPhase == TourPhase.Category) WaitForNextCategory();
            return;
        }

        StopTourCheckTimer();
        if (category.Pane == OnboardingTour.PaneSettings) PrepareTourSettings();
        _tourPhase = TourPhase.Category;
        _tourCategory = category;
        _tourCategoryStep = progress;
        ShowTourStep(animate: true);
    }

    /// <summary>Настройки показывают одну карточку: для шагов обучения нужна карточка «Приглушение».</summary>
    private void PrepareTourSettings()
    {
        _activeSectionCard = "SettingsCardDuck";
        if (SettingsSearch != null && SettingsSearch.Text.Length > 0)
            SettingsSearch.Clear(); // Search_Changed сам применит выбранный раздел
        else
            ApplySearchFilter();
    }

    private void ShowTourStep(bool animate)
    {
        if (!_tourOpen) return;

        TourLayer.Visibility = Visibility.Visible;
        TourCheckNote.Text = "";
        ResetTourCheckFill();
        TourCheckRow.Visibility = Visibility.Collapsed;
        TourSkip.Visibility = Visibility.Collapsed;
        TourAllDone.Visibility = Visibility.Collapsed;
        TourNext.Visibility = Visibility.Collapsed;
        TourNext.Margin = new Thickness(0);
        TourCounter.Text = Loc.T("Обучение");

        switch (_tourPhase)
        {
            case TourPhase.Welcome:
                TourTitle.Text = Loc.T(OnboardingTour.Welcome.Title);
                TourBody.Text = Loc.T(OnboardingTour.Welcome.Body);
                TourAllDone.Visibility = Visibility.Visible;
                TourNext.Visibility = Visibility.Visible;
                TourNext.Content = Loc.T("Начать обучение");
                TourNext.Margin = new Thickness(0, 0, 0, 8);
                break;

            case TourPhase.Done:
                TourTitle.Text = Loc.T(OnboardingTour.Done.Title);
                TourBody.Text = Loc.T(OnboardingTour.Done.Body);
                TourNext.Visibility = Visibility.Visible;
                TourNext.Content = Loc.T("Завершить");
                break;

            case TourPhase.Category:
                if (_tourCategory == null || _tourCategoryStep < 0 || _tourCategoryStep >= _tourCategory.Steps.Count)
                    break;
                var category = _tourCategory;
                var step = category.Steps[_tourCategoryStep];
                TourTitle.Text = Loc.T(step.Title);
                TourBody.Text = Loc.T(step.Body);
                TourCounter.Text = Loc.F("{0} · шаг {1} из {2}", Loc.T(category.Title), _tourCategoryStep + 1, category.Steps.Count);
                TourSkip.Visibility = Visibility.Visible;
                TourCheckRow.Visibility = step.ShowCheck ? Visibility.Visible : Visibility.Collapsed;
                var s = _settingsStore.Current;
                s.OnboardingStep = FlatStepIndex(category, _tourCategoryStep);
                _settingsStore.Save();
                break;
        }

        TourFooter.Visibility = TourSkip.Visibility == Visibility.Visible ||
                               TourAllDone.Visibility == Visibility.Visible ||
                               TourNext.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateLayout();
        LayoutTour();
        FocusTourCard();
        if (animate) AnimateTourCallout();
    }

    /// <summary>
    /// Раскладывает вырез затемнения, рамку и карточку вокруг целевого элемента.
    /// Вырез обрезается по видимой области прокрутки, чтобы рамка не заходила на футер и заголовки.
    /// </summary>
    private void LayoutTour()
    {
        if (!TourBlocking) return;
        if (TourLayer.Visibility != Visibility.Visible) return;
        var layerW = TourLayer.ActualWidth;
        var layerH = TourLayer.ActualHeight;
        if (layerW <= 0 || layerH <= 0) return;

        string? targetName = null;
        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            _tourCategoryStep >= 0 && _tourCategoryStep < _tourCategory.Steps.Count)
            targetName = _tourCategory.Steps[_tourCategoryStep].Target;

        FrameworkElement? target = null;
        if (targetName != null) target = FindName(targetName) as FrameworkElement;

        var hole = Rect.Empty;
        if (target is not null && IsShownInWindow(target) && target.ActualWidth > 0 && target.ActualHeight > 0)
        {
            target.BringIntoView();
            UpdateLayout(); // прокрутка выбранного раздела применяется до расчёта рамки
            if (!IsShownInWindow(target))
            {
                target = null;
            }
        }
        if (target is not null && target.ActualWidth > 0 && target.ActualHeight > 0)
        {
            var origin = target.TranslatePoint(new Point(0, 0), TourLayer);
            hole = new Rect(
                origin.X - TourHolePad,
                origin.Y - TourHolePad,
                target.ActualWidth + TourHolePad * 2,
                target.ActualHeight + TourHolePad * 2);
            // Рамка обводит только видимую часть прокручиваемого содержимого, без футера и заголовков.
            for (DependencyObject? node = VisualTreeHelper.GetParent(target);
                 node != null && !ReferenceEquals(node, TourLayer);
                 node = VisualTreeHelper.GetParent(node))
            {
                if (node is System.Windows.Controls.ScrollContentPresenter presenter &&
                    presenter.ActualWidth > 0 && presenter.ActualHeight > 0)
                {
                    var p = presenter.TranslatePoint(new Point(0, 0), TourLayer);
                    hole.Intersect(new Rect(p.X, p.Y, presenter.ActualWidth, presenter.ActualHeight));
                }
            }
            hole.Intersect(new Rect(0, 0, layerW, layerH));
        }

        var full = new RectangleGeometry(new Rect(0, 0, layerW, layerH));
        if (hole.IsEmpty || hole.Width < 4 || hole.Height < 4)
        {
            hole = Rect.Empty;
            TourDim.Data = full;
            TourFrame.Opacity = 0;
        }
        else
        {
            TourDim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(hole, 12, 12));
            TourFrame.Width = hole.Width;
            TourFrame.Height = hole.Height;
            TourFrame.Margin = new Thickness(hole.X, hole.Y, 0, 0);
            TourFrame.Opacity = 1;
        }

        // Карточка: измеряем высоту при фиксированной ширине, затем ставим рядом с вырезом.
        TourCalloutHost.Measure(new Size(TourCalloutHost.Width, double.PositiveInfinity));
        var size = TourCalloutHost.DesiredSize;
        double x, y;
        if (hole.IsEmpty)
        {
            x = (layerW - size.Width) / 2;
            y = (layerH - size.Height) / 2;
        }
        else
        {
            var below = hole.Bottom + TourCalloutGap;
            var above = hole.Top - TourCalloutGap - size.Height;
            var right = hole.Right + TourCalloutGap;
            var left = hole.Left - TourCalloutGap - size.Width;
            if (below + size.Height <= layerH - TourEdge)
            {
                x = hole.Left + hole.Width / 2 - size.Width / 2;
                y = below;
            }
            else if (above >= TourEdge)
            {
                x = hole.Left + hole.Width / 2 - size.Width / 2;
                y = above;
            }
            else if (right + size.Width <= layerW - TourEdge)
            {
                x = right;
                y = hole.Top + hole.Height / 2 - size.Height / 2;
            }
            else if (left >= TourEdge)
            {
                x = left;
                y = hole.Top + hole.Height / 2 - size.Height / 2;
            }
            else
            {
                x = hole.Left + hole.Width / 2 - size.Width / 2;
                y = hole.Bottom - size.Height - TourCalloutGap;
            }
            x = Math.Clamp(x, TourEdge, Math.Max(TourEdge, layerW - size.Width - TourEdge));
            y = Math.Clamp(y, TourEdge, Math.Max(TourEdge, layerH - size.Height - TourEdge));
        }
        TourCalloutHost.Margin = new Thickness(x, y, 0, 0);
    }

    private void RelayoutTour()
    {
        if (!TourBlocking) return;
        UpdateLayout();
        LayoutTour();
    }

    private void AnimateTourCallout()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
        TourCalloutHost.BeginAnimation(OpacityProperty, fade);
        if (TourCalloutHost.RenderTransform is not TranslateTransform slide) slide = new TranslateTransform();
        TourCalloutHost.RenderTransform = slide;
        var move = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        slide.BeginAnimation(TranslateTransform.YProperty, move);
    }

    private void Tour_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutTour();

    private void Tour_ScrollChanged(object sender, ScrollChangedEventArgs e) => LayoutTour();

    /// <summary>Взаимодействовать можно только с карточкой обучения и элементом в жёлтой рамке.</summary>
    private bool IsTourAllowedElement(DependencyObject? node)
    {
        if (node == null) return false;
        if (ReferenceEquals(node, TourCallout) || TourCallout.IsAncestorOf(node)) return true;
        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            _tourCategoryStep >= 0 && _tourCategoryStep < _tourCategory.Steps.Count &&
            _tourCategory.Steps[_tourCategoryStep].Target is { } targetName &&
            FindName(targetName) is FrameworkElement target &&
            (ReferenceEquals(node, target) || target.IsAncestorOf(node)))
            return true;
        return false;
    }

    private void FocusTourCard()
    {
        if (!TourBlocking) return;
        if (!IsTourAllowedElement(Keyboard.FocusedElement as DependencyObject))
            TourCallout.Focus();
    }

    private void Tour_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!TourBlocking) return;
        if (e.NewFocus is DependencyObject node && IsTourAllowedElement(node)) return;
        e.Handled = true;
        if (!TourCallout.IsKeyboardFocusWithin) TourCallout.Focus();
    }

    /// <summary>Клики, наведение и колесо вне выреза и карточки перехватываются затемнением; это страхует от обхода.</summary>
    private void Tour_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!TourBlocking) return;
        if (!IsTourAllowedElement(e.OriginalSource as DependencyObject))
            e.Handled = true;
    }

    private void Tour_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (TourBlocking) e.Handled = true;
    }

    private void Tour_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!TourBlocking) return;
        if (e.Key == Key.Escape)
        {
            EndTour(openTape: false);
            e.Handled = true;
        }
    }

    private void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen) return;
        if (_tourPhase == TourPhase.Welcome)
        {
            // Сразу переходим к шагам текущей вкладки, без промежуточной карточки выбора раздела.
            _tourPhase = TourPhase.Waiting;
            TourPaneOpened(CurrentPaneKey());
        }
        else if (_tourPhase == TourPhase.Done)
        {
            EndTour(openTape: false);
        }
    }

    /// <summary>Пропускает ровно один шаг текущего раздела.</summary>
    private void TourSkip_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen || _tourPhase != TourPhase.Category) return;
        CompleteTourStep();
    }

    /// <summary>Кнопка «Я уже проходил обучение» есть только на стартовой карточке и пропускает всё обучение.</summary>
    private void TourAllDone_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen || _tourPhase != TourPhase.Welcome) return;
        EndTour(openTape: false);
    }

    private void TourClose_Click(object sender, RoutedEventArgs e) => EndTour(openTape: false);

    /// <summary>Реальное действие пользователя в интерфейсе: продвигает обучение, только если оно совпало с текущим шагом.</summary>
    internal void TourActionPerformed(TourAction action)
    {
        if (!_tourOpen || _tourPhase != TourPhase.Category || _tourCategory == null) return;
        if (_tourCategoryStep < 0 || _tourCategoryStep >= _tourCategory.Steps.Count) return;
        var step = _tourCategory.Steps[_tourCategoryStep];
        if (step.Action != action) return;
        CompleteTourStep();
    }

    private void CompleteTourStep()
    {
        StopTourCheckTimer();
        if (_tourPhase != TourPhase.Category || _tourCategory == null) return;
        var next = _tourCategoryStep + 1;
        _tourProgress[_tourCategory.Pane] = next;
        if (next >= _tourCategory.Steps.Count)
        {
            _tourCategory = null;
            _tourCategoryStep = 0;
            var allDone = OnboardingTour.Categories.All(category => TourProgress(category.Pane) >= category.Steps.Count);
            if (allDone)
            {
                _tourPhase = TourPhase.Done;
                ShowTourStep(animate: true);
            }
            else
            {
                WaitForNextCategory();
            }
            return;
        }
        _tourCategoryStep = next;
        ShowTourStep(animate: true);
    }

    private void StopTourCheckTimer()
    {
        if (_tourCheckTimer == null) return;
        _tourCheckTimer.Stop();
        _tourCheckTimer = null;
        ResetTourCheckFill();
    }

    /// <summary>Кнопка проверки снова без заливки и с полной шкалой.</summary>
    private void ResetTourCheckFill()
    {
        if (TourCheckFill == null || TourCheckFillScale == null) return;
        TourCheckFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        TourCheckFillScale.ScaleX = 1;
        TourCheckFill.Opacity = 0;
    }

    /// <summary>Мгновенно заливает кнопку проверки и убирает заливку справа налево за время проверки.</summary>
    private void StartTourCheckFill(TimeSpan duration)
    {
        if (TourCheckFill == null || TourCheckFillScale == null) return;
        TourCheckFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        TourCheckFillScale.ScaleX = 1;
        TourCheckFill.Opacity = 1;
        var fade = new DoubleAnimation(1, 0, duration);
        TourCheckFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, fade);
    }

    private void TourCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen || _tourPhase != TourPhase.Category || _tourCategory == null) return;
        if (_tourCategoryStep < 0 || _tourCategoryStep >= _tourCategory.Steps.Count) return;
        if (_tourCategory.Steps[_tourCategoryStep].Action != TourAction.TestDuck) return;
        if (_tourCheckTimer != null) return;

        var targets = _settingsStore.Current.Targets?.Count(t => t != null && !string.IsNullOrWhiteSpace(t.Process)) ?? 0;
        if (targets == 0)
        {
            TourCheckNote.Text = Loc.T("Сначала выберите хотя бы одну цель.");
            RelayoutTour();
            return;
        }
        StopTourCheckTimer();
        _engine.ForceDuck(TimeSpan.FromSeconds(2));
        TourCheckNote.Text = Loc.T("Проверяем: цели становятся тише на две секунды.");
        StartTourCheckFill(TourCheckDuration);
        RelayoutTour();
        var category = _tourCategory;
        var stepIndex = _tourCategoryStep;
        var timer = new DispatcherTimer { Interval = TourCheckDuration };
        timer.Tick += (_, _) => FinishTourCheck(timer, category, stepIndex);
        _tourCheckTimer = timer;
        timer.Start();
    }

    /// <summary>Проверка закончилась: возвращаем подпись и переходим к следующему шагу.</summary>
    private void FinishTourCheck(DispatcherTimer timer, TourCategory category, int stepIndex)
    {
        timer.Stop();
        if (ReferenceEquals(_tourCheckTimer, timer)) _tourCheckTimer = null;
        if (!_tourOpen || _tourPhase != TourPhase.Category || _tourCategory == null ||
            !string.Equals(_tourCategory.Pane, category.Pane, StringComparison.OrdinalIgnoreCase) ||
            _tourCategoryStep != stepIndex) return;
        TourCheckNote.Text = Loc.T("Готово: громкость вернулась.");
        RelayoutTour();
        TourActionPerformed(TourAction.TestDuck);
    }

    internal void EndTour(bool openTape)
    {
        if (!_tourOpen) return;
        _tourOpen = false;
        _tourPhase = TourPhase.Welcome;
        _tourCategory = null;
        _tourCategoryStep = 0;
        _tourProgress.Clear();
        StopTourCheckTimer();
        SizeChanged -= Tour_SizeChanged;
        PreviewKeyDown -= Tour_PreviewKeyDown;
        PreviewGotKeyboardFocus -= Tour_PreviewGotKeyboardFocus;
        PreviewMouseDown -= Tour_PreviewMouseDown;
        PreviewMouseWheel -= Tour_PreviewMouseWheel;
        foreach (var scroll in new[] { PaneTape, PaneApps, SettingsScroll })
        {
            if (scroll == null) continue;
            scroll.ScrollChanged -= Tour_ScrollChanged;
        }
        TourLayer.Visibility = Visibility.Collapsed;
        TourFrame.Opacity = 0;
        TourCalloutHost.BeginAnimation(OpacityProperty, null);
        TourCalloutHost.Opacity = 1;
        TourCalloutHost.RenderTransform = Transform.Identity;
        if (TourCallout.IsKeyboardFocusWithin || TourCalloutHost.IsKeyboardFocusWithin)
            Keyboard.ClearFocus();
        var s = _settingsStore.Current;
        s.OnboardingCompleted = true;
        s.OnboardingStep = 0;
        _settingsStore.Save();
        if (openTape) OpenTapeTab();
    }
}

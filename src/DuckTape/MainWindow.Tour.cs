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

    private enum TourPhase
    {
        Welcome,
        Choose,
        Category,
        Done
    }

    private bool _tourOpen;
    private bool _tourReplay;
    private TourPhase _tourPhase = TourPhase.Welcome;
    private TourCategory? _tourCategory;
    private int _tourCategoryStep;
    private readonly Dictionary<string, int> _tourProgress = new(StringComparer.OrdinalIgnoreCase);
    private bool _tourLanguageLoading;
    private DispatcherTimer? _tourCheckTimer;

    internal bool TourActive => _tourOpen;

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

    private string TourRemainingText()
    {
        var names = OnboardingTour.Categories
            .Where(category => TourProgress(category.Pane) < category.Steps.Count)
            .Select(category => "«" + Loc.T(category.Title) + "»")
            .ToList();
        if (names.Count == 0) return "";
        if (names.Count == 1) return names[0];
        return string.Join(", ", names.Take(names.Count - 1)) + " " + Loc.T("или") + " " + names[^1];
    }

    /// <summary>Открыта вкладка раздела: показываем её шаги, если они ещё не пройдены.</summary>
    internal void TourPaneOpened(string pane)
    {
        if (!_tourOpen) return;
        if (_tourPhase is TourPhase.Welcome or TourPhase.Done) return;
        var category = OnboardingTour.CategoryForPane(pane);
        if (category == null) return;

        var progress = TourProgress(category.Pane);
        if (progress >= category.Steps.Count)
        {
            // Открыли уже пройденный раздел, пока шёл другой: возвращаемся к выбору вкладки.
            if (_tourPhase == TourPhase.Category && _tourCategory != null &&
                !string.Equals(_tourCategory.Pane, category.Pane, StringComparison.OrdinalIgnoreCase))
            {
                StopTourCheckTimer();
                _tourPhase = TourPhase.Choose;
                _tourCategory = null;
                _tourCategoryStep = 0;
                ShowTourStep(animate: true);
            }
            return;
        }

        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            string.Equals(_tourCategory.Pane, category.Pane, StringComparison.OrdinalIgnoreCase) &&
            _tourCategoryStep == progress)
            return;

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

        TourCheckNote.Text = "";
        TourLangRow.Visibility = Visibility.Collapsed;
        TourCheckRow.Visibility = Visibility.Collapsed;
        TourSkip.Visibility = Visibility.Collapsed;
        TourAllDone.Visibility = Visibility.Collapsed;
        TourNext.Visibility = Visibility.Collapsed;
        TourCounter.Text = Loc.T("Обучение");

        switch (_tourPhase)
        {
            case TourPhase.Welcome:
                TourTitle.Text = Loc.T(OnboardingTour.Welcome.Title);
                TourBody.Text = Loc.T(OnboardingTour.Welcome.Body);
                TourLangRow.Visibility = Visibility.Visible;
                TourAllDone.Visibility = Visibility.Visible;
                TourNext.Visibility = Visibility.Visible;
                TourNext.Content = Loc.T("Начать обучение");
                RenderTourLanguage();
                break;

            case TourPhase.Choose:
                TourTitle.Text = Loc.T(OnboardingTour.Choose.Title);
                TourBody.Text = Loc.F(OnboardingTour.Choose.Body, TourRemainingText());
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

        TourFooter.Visibility = TourSkip.Visibility == Visibility.Visible || TourNext.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateLayout();
        LayoutTour();
        if (animate) AnimateTourCallout();
    }

    /// <summary>Раскладывает вырез затемнения, рамку и карточку вокруг целевого элемента.</summary>
    private void LayoutTour()
    {
        if (!_tourOpen) return;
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
        TourCallout.Measure(new Size(TourCallout.Width, double.PositiveInfinity));
        var size = TourCallout.DesiredSize;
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
        TourCallout.Margin = new Thickness(x, y, 0, 0);
    }

    private void RelayoutTour()
    {
        if (!_tourOpen) return;
        UpdateLayout();
        LayoutTour();
    }

    private void AnimateTourCallout()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
        TourCallout.BeginAnimation(OpacityProperty, fade);
        if (TourCallout.RenderTransform is not TranslateTransform slide) slide = new TranslateTransform();
        TourCallout.RenderTransform = slide;
        var move = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        slide.BeginAnimation(TranslateTransform.YProperty, move);
    }

    private void RenderTourLanguage()
    {
        _tourLanguageLoading = true;
        try
        {
            TourLangRu.IsChecked = Loc.Language != Loc.English;
            TourLangEn.IsChecked = Loc.Language == Loc.English;
        }
        finally
        {
            _tourLanguageLoading = false;
        }
    }

    private void Tour_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutTour();

    private void Tour_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        EndTour(openTape: false);
        e.Handled = true;
    }

    private void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen) return;
        if (_tourPhase == TourPhase.Welcome)
        {
            _tourPhase = TourPhase.Choose;
            ShowTourStep(animate: true);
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

    private void TourLanguage_Checked(object sender, RoutedEventArgs e)
    {
        if (_tourLanguageLoading) return;
        var lang = ReferenceEquals(sender, TourLangEn) ? Loc.English : Loc.Russian;
        _settingsStore.Current.Language = lang;
        _settingsStore.Save();
        if (Loc.Language != lang) Loc.SetLanguage(lang);
        else ShowTourStep(animate: false);
    }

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
            _tourPhase = allDone ? TourPhase.Done : TourPhase.Choose;
        }
        else
        {
            _tourCategoryStep = next;
        }
        ShowTourStep(animate: true);
    }

    private void StopTourCheckTimer()
    {
        if (_tourCheckTimer == null) return;
        _tourCheckTimer.Stop();
        _tourCheckTimer = null;
    }

    private void TourCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen || _tourPhase != TourPhase.Category || _tourCategory == null) return;
        if (_tourCategoryStep < 0 || _tourCategoryStep >= _tourCategory.Steps.Count) return;
        if (_tourCategory.Steps[_tourCategoryStep].Action != TourAction.TestDuck) return;

        var targets = _settingsStore.Current.Targets?.Count(t => t != null && !string.IsNullOrWhiteSpace(t.Process)) ?? 0;
        if (targets == 0)
        {
            TourCheckNote.Text = Loc.T("Сначала выберите хотя бы одну цель.");
            RelayoutTour();
            return;
        }
        _engine.ForceDuck(TimeSpan.FromSeconds(2));
        TourCheckNote.Text = Loc.T("Проверяем: цели становятся тише на две секунды.");
        RelayoutTour();
        StopTourCheckTimer();
        var category = _tourCategory;
        var stepIndex = _tourCategoryStep;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_tourCheckTimer, timer)) _tourCheckTimer = null;
            if (!_tourOpen || _tourPhase != TourPhase.Category || _tourCategory == null ||
                !string.Equals(_tourCategory.Pane, category.Pane, StringComparison.OrdinalIgnoreCase) ||
                _tourCategoryStep != stepIndex) return;
            TourCheckNote.Text = Loc.T("Готово: громкость вернулась.");
            RelayoutTour();
            TourActionPerformed(TourAction.TestDuck);
        };
        _tourCheckTimer = timer;
        timer.Start();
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
        TourLayer.Visibility = Visibility.Collapsed;
        TourCallout.BeginAnimation(OpacityProperty, null);
        var s = _settingsStore.Current;
        s.OnboardingCompleted = true;
        s.OnboardingStep = 0;
        _settingsStore.Save();
        if (openTape) OpenTapeTab();
    }
}

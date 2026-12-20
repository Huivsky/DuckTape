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
using System.Globalization;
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
/// Обучение первого запуска прямо поверх главного окна: экран затемняется, нужный элемент
/// обводится янтарной рамкой в вырезе затемнения, рядом появляется карточка с пояснением.
/// Шаги идут по настоящему интерфейсу и переключают вкладки сами.
/// </summary>
public partial class MainWindow
{
    private const double TourCalloutGap = 18;
    private const double TourEdge = 14;
    private const double TourHolePad = 6;

    private bool _tourOpen;
    private bool _tourReplay;
    private int _tourStep;
    private bool _tourGate;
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

        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        _tourGate = !_tourReplay &&
                    string.Equals(s.Language ?? "auto", "auto", StringComparison.OrdinalIgnoreCase) &&
                    culture is not ("ru" or "uk" or "be" or "kk" or "en");
        _tourStep = _tourGate ? 0 : Math.Clamp(_tourReplay ? 0 : s.OnboardingStep, 0, OnboardingTour.LastStep);

        OpenTapeTab();
        TourLayer.Visibility = Visibility.Visible;
        SizeChanged -= Tour_SizeChanged;
        SizeChanged += Tour_SizeChanged;
        PreviewKeyDown -= Tour_PreviewKeyDown;
        PreviewKeyDown += Tour_PreviewKeyDown;
        ShowTourStep(animate: true);
    }

    /// <summary>
    /// Повторный показ обучения из справки «Как это работает»: начинает с первого шага,
    /// не трогает выбранные приложения и настройки и не спрашивает язык повторно.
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

    private void ShowTourStep(bool animate)
    {
        if (!_tourOpen) return;
        var step = OnboardingTour.Steps[_tourStep];
        if (step.Pane == OnboardingTour.PaneApps) OpenAppsTab();
        else if (step.Pane == OnboardingTour.PaneSettings) OpenSettingsTab();
        else if (step.Pane == OnboardingTour.PaneTape) OpenTapeTab();

        TourCounter.Text = _tourGate
            ? Loc.T("Язык")
            : Loc.F("Шаг {0} из {1}", _tourStep + 1, OnboardingTour.Count);
        TourTitle.Text = Loc.T(step.Title);
        TourBody.Text = Loc.T(step.Body);
        TourLangRow.Visibility = step.ShowLanguage ? Visibility.Visible : Visibility.Collapsed;
        TourCheckRow.Visibility = step.ShowCheck && !_tourGate ? Visibility.Visible : Visibility.Collapsed;
        TourCheckNote.Text = "";
        var last = _tourStep == OnboardingTour.LastStep && !_tourGate;
        TourSkip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        TourBack.Visibility = _tourStep > 0 && !_tourGate ? Visibility.Visible : Visibility.Collapsed;
        TourNext.Content = last ? Loc.T("Открыть ленту") : Loc.T("Далее");
        RenderTourLanguage();

        UpdateLayout();
        LayoutTour();
        if (animate) AnimateTourCallout();
    }

    internal void SelectTourStep(int step)
    {
        if (!_tourOpen) return;
        _tourGate = false;
        _tourStep = Math.Clamp(step, 0, OnboardingTour.LastStep);
        var s = _settingsStore.Current;
        s.OnboardingStep = _tourStep;
        _settingsStore.Save();
        ShowTourStep(animate: true);
    }

    /// <summary>Раскладывает вырез затемнения, рамку и карточку вокруг целевого элемента.</summary>
    private void LayoutTour()
    {
        if (!_tourOpen) return;
        var layerW = TourLayer.ActualWidth;
        var layerH = TourLayer.ActualHeight;
        if (layerW <= 0 || layerH <= 0) return;

        var step = OnboardingTour.Steps[_tourStep];
        FrameworkElement? target = null;
        if (!_tourGate && step.Target != null) target = FindName(step.Target) as FrameworkElement;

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
        if (_tourStep >= OnboardingTour.LastStep) EndTour(openTape: true);
        else SelectTourStep(_tourStep + 1);
    }

    private void TourBack_Click(object sender, RoutedEventArgs e)
    {
        if (_tourStep > 0) SelectTourStep(_tourStep - 1);
    }

    private void TourSkip_Click(object sender, RoutedEventArgs e) => EndTour(openTape: false);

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

    private void TourCheck_Click(object sender, RoutedEventArgs e)
    {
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
        _tourCheckTimer?.Stop();
        _tourCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _tourCheckTimer.Tick += (_, _) =>
        {
            _tourCheckTimer?.Stop();
            if (!_tourOpen) return;
            TourCheckNote.Text = Loc.T("Готово: громкость вернулась.");
            RelayoutTour();
        };
        _tourCheckTimer.Start();
    }

    internal void EndTour(bool openTape)
    {
        if (!_tourOpen) return;
        _tourOpen = false;
        _tourGate = false;
        _tourCheckTimer?.Stop();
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

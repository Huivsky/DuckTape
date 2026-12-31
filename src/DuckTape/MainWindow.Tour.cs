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
    private const double TourCalloutObstacleGap = 6;
    private static readonly TimeSpan TourCheckDuration = TimeSpan.FromSeconds(2.2);

    private enum TourCalloutTailSide
    {
        None,
        Top,
        Bottom,
        Left,
        Right
    }

    private enum TourPhase
    {
        Welcome,
        Category,
        Switch,
        Waiting,
        Done
    }

    private bool _tourOpen;
    private bool _tourReplay;
    private TourPhase _tourPhase = TourPhase.Welcome;
    private TourCategory? _tourCategory;
    private int _tourCategoryStep;
    private string? _tourSwitchPane;
    private bool _tourAskOpenTape;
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
        RefreshDuckBubble();
        if (preselectDetected) ApplyDetectedDefaults(s);

        _tourProgress.Clear();
        foreach (var category in OnboardingTour.Categories)
            _tourProgress[category.Pane] = 0;
        _tourPhase = TourPhase.Welcome;
        _tourCategory = null;
        _tourCategoryStep = 0;
        _tourSwitchPane = null;
        _tourAskOpenTape = false;
        StopTourCheckTimer();
        if (_tourMascotPlacement != TourMascotPlacement.Sidebar) TourMascotReturnToSidebar();
        ResetTourMascotState();
        _tourMascotPendingReaction = TourMascotReaction.Greet;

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
        CaptureTourMascotCorner();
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

    /// <summary>Кнопка в боковом меню, которая открывает вкладку раздела.</summary>
    private static string TourNavTargetForPane(string pane) => pane switch
    {
        OnboardingTour.PaneApps => "NavApps",
        OnboardingTour.PaneSettings => "NavSettings",
        _ => "NavTape"
    };

    /// <summary>Следующий раздел с непройденными шагами после текущего, по кругу.</summary>
    private TourCategory? NextTourCategoryAfter(TourCategory? current)
    {
        var categories = OnboardingTour.Categories;
        var start = 0;
        if (current != null)
        {
            var index = categories.ToList().FindIndex(category =>
                string.Equals(category.Pane, current.Pane, StringComparison.OrdinalIgnoreCase));
            start = index >= 0 ? index + 1 : 0;
        }
        for (var offset = 0; offset < categories.Count; offset++)
        {
            var category = categories[(start + offset) % categories.Count];
            if (TourProgress(category.Pane) < category.Steps.Count) return category;
        }
        return null;
    }

    /// <summary>Ждёт, пока пользователь сам откроет вкладку с оставшимися шагами; интерфейс при этом свободен.</summary>
    private void WaitForNextCategory()
    {
        StopTourCheckTimer();
        TourMascotReturnToSidebar();
        _tourPhase = TourPhase.Waiting;
        _tourCategory = null;
        _tourCategoryStep = 0;
        _tourSwitchPane = null;
        _tourAskOpenTape = false;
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

        // Переход к следующему разделу засчитывается только по нужной вкладке из подсказки.
        if (_tourPhase == TourPhase.Switch &&
            !string.Equals(pane, _tourSwitchPane, StringComparison.OrdinalIgnoreCase))
            return;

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
        _tourSwitchPane = null;
        _tourAskOpenTape = false;
        _tourMascotPendingReaction = TourMascotReaction.Nod;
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

            case TourPhase.Switch:
                var nextCategory = _tourSwitchPane == null ? null : OnboardingTour.CategoryForPane(_tourSwitchPane);
                if (_tourAskOpenTape)
                {
                    TourTitle.Text = Loc.T("Начнём с «Ленты»");
                    TourBody.Text = Loc.T("Обучение начинается с главной вкладки: нажмите «Лента» в меню слева, там нас ждут первые шаги.");
                }
                else
                {
                    TourTitle.Text = Loc.T("Продолжим обучение");
                    TourBody.Text = nextCategory == null
                        ? Loc.T("Обучение")
                        : Loc.F("На этой вкладке мы всё разобрали. Нажмите «{0}» в меню слева, чтобы продолжить обучение: там нас ждут новые шаги.",
                            Loc.T(nextCategory.Title));
                }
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

        SetTourCardMode();
        var pendingReaction = _tourMascotPendingReaction;
        _tourMascotPendingReaction = TourMascotReaction.None;
        if (pendingReaction != TourMascotReaction.None)
            TourMascotReact(pendingReaction);
        else if (animate)
            TourMascotReact(_tourPhase is TourPhase.Welcome or TourPhase.Done
                ? TourMascotReaction.Greet
                : TourMascotReaction.Nod);
        if (animate) TourMascotSpeak(_tourPhase is TourPhase.Welcome or TourPhase.Done ? 0.8 : 0.6);

        UpdateLayout();
        LayoutTour();
        TourMascotStartCardFlight();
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
        SyncTourMascotCorner();
        var layerW = TourLayer.ActualWidth;
        var layerH = TourLayer.ActualHeight;
        if (layerW <= 0 || layerH <= 0) return;

        string? targetName = null;
        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            _tourCategoryStep >= 0 && _tourCategoryStep < _tourCategory.Steps.Count)
            targetName = _tourCategory.Steps[_tourCategoryStep].Target;
        else if (_tourPhase == TourPhase.Switch && _tourSwitchPane != null)
            targetName = TourNavTargetForPane(_tourSwitchPane);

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
            // По вертикали границу берём у ScrollViewer, а по бокам оставляем зазор: цель на всю
            // ширину карточки тоже должна иметь одинаковый отступ от рамки со всех сторон.
            for (DependencyObject? node = VisualTreeHelper.GetParent(target);
                 node != null && !ReferenceEquals(node, TourLayer);
                 node = VisualTreeHelper.GetParent(node))
            {
                if (node is ScrollViewer scroll &&
                    scroll.ActualWidth > 0 && scroll.ActualHeight > 0)
                {
                    var p = scroll.TranslatePoint(new Point(0, 0), TourLayer);
                    var top = Math.Max(hole.Top, p.Y);
                    var bottom = Math.Min(hole.Bottom, p.Y + scroll.ActualHeight);
                    hole = bottom - top >= 4 ? new Rect(hole.Left, top, hole.Width, bottom - top) : Rect.Empty;
                    break;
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

        // Карточка: берём её фактический размер после UpdateLayout. DesiredSize после ручного Measure
        // может остаться от прошлого шага и увести карточку на кликабельные кнопки.
        var cardWidth = TourCalloutHost.ActualWidth > 0 ? TourCalloutHost.ActualWidth : TourCalloutHost.Width;
        var cardHeight = TourCalloutHost.ActualHeight;
        if (cardHeight <= 0)
        {
            TourCalloutHost.InvalidateMeasure();
            TourCalloutHost.Measure(new Size(cardWidth, double.PositiveInfinity));
            cardHeight = TourCalloutHost.DesiredSize.Height;
        }
        if (double.IsNaN(cardWidth) || cardWidth <= 0) cardWidth = TourCalloutHost.DesiredSize.Width;
        var size = new Size(cardWidth, cardHeight);
        var spot = PlaceTourCallout(hole, size, layerW, layerH, target, out var tail);
        TourCalloutHost.Margin = new Thickness(spot.X, spot.Y, 0, 0);
        PositionTourCalloutTail(hole, size, spot, tail);
        SetTourMascotLook(hole, spot, size);
    }

    /// <summary>Ставит хвостик реплики на стороне карточки, обращённой к рамке, и прячет его у карточки по центру.</summary>
    private void PositionTourCalloutTail(Rect hole, Size size, Point spot, TourCalloutTailSide tail)
    {
        if (TourCalloutTailLayer == null || TourCalloutTail == null) return;
        if (tail == TourCalloutTailSide.None || hole.IsEmpty || size.Width <= 0 || size.Height <= 0)
        {
            TourCalloutTail.Visibility = Visibility.Collapsed;
            TourCalloutTailLayer.Clip = null;
            return;
        }

        const double half = 7;
        double left;
        double top;
        switch (tail)
        {
            case TourCalloutTailSide.Top:
                left = Math.Clamp(hole.Left + hole.Width / 2 - spot.X, 22, Math.Max(22, size.Width - 22)) - half;
                top = -half;
                TourCalloutTailLayer.Clip = new RectangleGeometry(new Rect(-20, -30, size.Width + 40, 31));
                break;
            case TourCalloutTailSide.Bottom:
                left = Math.Clamp(hole.Left + hole.Width / 2 - spot.X, 22, Math.Max(22, size.Width - 22)) - half;
                top = size.Height - half;
                TourCalloutTailLayer.Clip = new RectangleGeometry(new Rect(-20, size.Height - 1, size.Width + 40, 31));
                break;
            case TourCalloutTailSide.Left:
                left = -half;
                top = Math.Clamp(hole.Top + hole.Height / 2 - spot.Y, 22, Math.Max(22, size.Height - 22)) - half;
                TourCalloutTailLayer.Clip = new RectangleGeometry(new Rect(-30, -20, 31, size.Height + 40));
                break;
            default:
                left = size.Width - half;
                top = Math.Clamp(hole.Top + hole.Height / 2 - spot.Y, 22, Math.Max(22, size.Height - 22)) - half;
                TourCalloutTailLayer.Clip = new RectangleGeometry(new Rect(size.Width - 1, -20, 31, size.Height + 40));
                break;
        }
        Canvas.SetLeft(TourCalloutTail, left);
        Canvas.SetTop(TourCalloutTail, top);
        TourCalloutTail.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Выбирает место для карточки обучения: сначала вне выреза рядом с рамкой, а если места нет
    /// (цель занимает весь экран) — там, где карточка не перекрывает кликабельные элементы шага:
    /// кнопки, ползунки, переключатели и поля.
    /// </summary>
    private Point PlaceTourCallout(Rect hole, Size size, double layerW, double layerH, FrameworkElement? target, out TourCalloutTailSide tail)
    {
        tail = TourCalloutTailSide.None;
        var minX = TourEdge;
        var maxX = Math.Max(TourEdge, layerW - size.Width - TourEdge);
        var minY = TourEdge;
        var maxY = Math.Max(TourEdge, layerH - size.Height - TourEdge);
        double ClampX(double x) => Math.Clamp(x, minX, maxX);
        double ClampY(double y) => Math.Clamp(y, minY, maxY);

        if (hole.IsEmpty)
            return new Point(ClampX((layerW - size.Width) / 2), ClampY((layerH - size.Height) / 2));

        // Привычные места вокруг рамки: снизу, сверху, справа, слева.
        var centerX = hole.Left + hole.Width / 2 - size.Width / 2;
        var centerY = hole.Top + hole.Height / 2 - size.Height / 2;
        var belowY = hole.Bottom + TourCalloutGap;
        if (belowY >= minY && belowY <= maxY)
        {
            tail = TourCalloutTailSide.Top;
            return new Point(ClampX(centerX), belowY);
        }
        var aboveY = hole.Top - TourCalloutGap - size.Height;
        if (aboveY >= minY && aboveY <= maxY)
        {
            tail = TourCalloutTailSide.Bottom;
            return new Point(ClampX(centerX), aboveY);
        }
        var rightX = hole.Right + TourCalloutGap;
        if (rightX >= minX && rightX <= maxX)
        {
            tail = TourCalloutTailSide.Left;
            return new Point(rightX, ClampY(centerY));
        }
        var leftX = hole.Left - TourCalloutGap - size.Width;
        if (leftX >= minX && leftX <= maxX)
        {
            tail = TourCalloutTailSide.Right;
            return new Point(leftX, ClampY(centerY));
        }

        var obstacles = target is null ? new List<Rect>() : CollectTourObstacles(target, hole);
        var mascotCorner = TourMascotCornerRect();
        if (!mascotCorner.IsEmpty) obstacles.Add(mascotCorner);
        double ObstacleOverlap(Rect r)
        {
            var area = 0d;
            foreach (var obstacle in obstacles)
            {
                var inter = Rect.Intersect(r, obstacle);
                if (!inter.IsEmpty) area += inter.Width * inter.Height;
            }
            return area;
        }
        double HoleOverlap(Rect r)
        {
            var inter = Rect.Intersect(r, hole);
            return inter.IsEmpty ? 0 : inter.Width * inter.Height;
        }

        var xs = new SortedSet<double>
        {
            minX, maxX, ClampX(centerX),
            ClampX(hole.Left + TourHolePad), ClampX(hole.Right - size.Width - TourHolePad)
        };
        var ys = new SortedSet<double>
        {
            minY, maxY, ClampY(centerY),
            ClampY(hole.Top + TourHolePad), ClampY(hole.Bottom - size.Height - TourHolePad)
        };
        foreach (var obstacle in obstacles)
        {
            xs.Add(ClampX(obstacle.Left - size.Width));
            xs.Add(ClampX(obstacle.Right));
            xs.Add(ClampX(obstacle.Left + obstacle.Width / 2 - size.Width / 2));
            ys.Add(ClampY(obstacle.Top - size.Height));
            ys.Add(ClampY(obstacle.Bottom));
            ys.Add(ClampY(obstacle.Top + obstacle.Height / 2 - size.Height / 2));
        }
        for (var x = minX; x <= maxX; x += 16) xs.Add(x);
        for (var y = minY; y <= maxY; y += 16) ys.Add(y);

        var best = new Point(ClampX(centerX), ClampY(centerY));
        var bestObstacle = double.PositiveInfinity;
        var bestHole = double.PositiveInfinity;
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                var rect = new Rect(x, y, size.Width, size.Height);
                var obstacleArea = ObstacleOverlap(rect);
                if (obstacleArea > bestObstacle + 0.01) continue;
                var holeArea = HoleOverlap(rect);
                if (obstacleArea < bestObstacle - 0.01 ||
                    (Math.Abs(obstacleArea - bestObstacle) <= 0.01 && holeArea < bestHole - 0.01))
                {
                    best = new Point(x, y);
                    bestObstacle = obstacleArea;
                    bestHole = holeArea;
                    if (obstacleArea <= 0.01 && holeArea <= 0.01) return best;
                }
            }
        }
        return best;
    }

    /// <summary>Видимые кликабельные элементы цели в координатах слоя обучения, с запасом вокруг.</summary>
    private List<Rect> CollectTourObstacles(FrameworkElement target, Rect hole)
    {
        var list = new List<Rect>();
        void Walk(DependencyObject node)
        {
            if (node is UIElement el && el.Visibility != Visibility.Visible) return;
            if (IsTourClickable(node))
            {
                if (node is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
                {
                    var origin = fe.TranslatePoint(new Point(0, 0), TourLayer);
                    var rect = new Rect(origin.X, origin.Y, fe.ActualWidth, fe.ActualHeight);
                    rect.Inflate(TourCalloutObstacleGap, TourCalloutObstacleGap);
                    rect.Intersect(hole);
                    if (!rect.IsEmpty && rect.Width > 0.5 && rect.Height > 0.5) list.Add(rect);
                }
                return;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(target);
        return list;
    }

    private static bool IsTourClickable(DependencyObject node)
    {
        if (node is UIElement el && (!el.IsEnabled || !el.IsHitTestVisible)) return false;
        return node is System.Windows.Controls.Primitives.ButtonBase or Slider or ComboBox
            or System.Windows.Controls.Primitives.TextBoxBase
            || node is WaveformView { ThresholdDraggable: true };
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

    /// <summary>Родитель в визуальном дереве, а для текстовых Run и других ContentElement — в логическом.</summary>
    private static DependencyObject? VisualOrLogicalParent(DependencyObject node)
    {
        if (node is ContentElement content)
        {
            var parent = ContentOperations.GetParent(content);
            if (parent != null) return parent;
            return content is FrameworkContentElement element ? element.Parent : null;
        }
        if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
            return VisualTreeHelper.GetParent(node);
        return LogicalTreeHelper.GetParent(node);
    }

    /// <summary>
    /// Лежит ли узел внутри предка. Клик по надписи кнопки приходит как Run (ContentElement),
    /// а не Visual, поэтому поднимаемся и по логическому дереву.
    /// </summary>
    private static bool IsInsideElement(DependencyObject? ancestor, DependencyObject? node)
    {
        if (ancestor == null || node == null) return false;
        for (var current = node; current != null; current = VisualOrLogicalParent(current))
        {
            if (ReferenceEquals(current, ancestor)) return true;
            if (current is Window) break;
        }
        return false;
    }

    /// <summary>Взаимодействовать можно только с карточкой обучения и элементом в жёлтой рамке.</summary>
    private bool IsTourAllowedElement(DependencyObject? node)
    {
        if (node == null) return false;
        if (IsInsideElement(TourCallout, node)) return true;
        if (_tourPhase == TourPhase.Category && _tourCategory != null &&
            _tourCategoryStep >= 0 && _tourCategoryStep < _tourCategory.Steps.Count &&
            _tourCategory.Steps[_tourCategoryStep].Target is { } targetName &&
            FindName(targetName) is FrameworkElement target &&
            IsInsideElement(target, node))
            return true;
        if (_tourPhase == TourPhase.Switch && _tourSwitchPane != null &&
            FindName(TourNavTargetForPane(_tourSwitchPane)) is FrameworkElement nav &&
            IsInsideElement(nav, node))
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
        {
            e.Handled = true;
            TourMascotReact(TourMascotReaction.Shake);
        }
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
            return;
        }
        // В подсказке «Продолжим обучение» стрелки не должны переключать соседние вкладки RadioButton.
        if (_tourPhase == TourPhase.Switch &&
            e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
            e.Handled = true;
    }

    private void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen) return;
        if (_tourPhase == TourPhase.Welcome)
        {
            // Сразу переходим к шагам текущей вкладки; если открыта не «Лента», просим сначала открыть её.
            if (CurrentPaneKey() == OnboardingTour.PaneTape)
            {
                _tourPhase = TourPhase.Waiting;
                TourPaneOpened(OnboardingTour.PaneTape);
            }
            else
            {
                _tourPhase = TourPhase.Switch;
                _tourSwitchPane = OnboardingTour.PaneTape;
                _tourAskOpenTape = true;
                _tourMascotPendingReaction = TourMascotReaction.Nod;
                ShowTourStep(animate: true);
            }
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
        CompleteTourStep(skipped: true);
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

    private void CompleteTourStep(bool skipped = false)
    {
        StopTourCheckTimer();
        if (_tourPhase != TourPhase.Category || _tourCategory == null) return;
        var finished = _tourCategory;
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
                _tourMascotPendingReaction = skipped ? TourMascotReaction.Sad : TourMascotReaction.Happy;
                ShowTourStep(animate: true);
            }
            else
            {
                var nextCategory = NextTourCategoryAfter(finished);
                if (nextCategory != null)
                {
                    // Раздел пройден: утка просит открыть следующую вкладку, пока всё остальное заблокировано.
                    _tourPhase = TourPhase.Switch;
                    _tourSwitchPane = nextCategory.Pane;
                    _tourAskOpenTape = false;
                    _tourMascotPendingReaction = skipped ? TourMascotReaction.Sad : TourMascotReaction.Nod;
                    ShowTourStep(animate: true);
                }
                else
                {
                    WaitForNextCategory();
                }
            }
            return;
        }
        _tourCategoryStep = next;
        _tourMascotPendingReaction = skipped ? TourMascotReaction.Sad : TourMascotReaction.Happy;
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
            TourMascotReact(TourMascotReaction.Sad);
            RelayoutTour();
            return;
        }
        StopTourCheckTimer();
        _engine.ForceDuck(TimeSpan.FromSeconds(2));
        TourCheckNote.Text = Loc.T("Проверяем: цели становятся тише на две секунды.");
        TourMascotSpeak(0.5);
        TourMascotReact(TourMascotReaction.Nod);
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
        _tourSwitchPane = null;
        _tourAskOpenTape = false;
        _tourProgress.Clear();
        StopTourCheckTimer();
        TourMascotReturnToSidebar();
        _tourMascotPendingReaction = TourMascotReaction.None;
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
        RefreshDuckBubble();
        ShowDuckEvent(Loc.T("Обучение пройдено. Я на посту."));
    }
}

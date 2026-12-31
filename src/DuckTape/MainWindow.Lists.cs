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
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;
using Path = System.Windows.Shapes.Path;

namespace DuckTape;

/// <summary>
/// Списки: диагностика, цели на ленте и на странице «Приложения», «Сейчас звучат» и вопрос «Добавить X?».
/// </summary>
public partial class MainWindow
{
    // ──────────────────────── lists ────────────────────────

    private DateTime _lastDiagRender;

    private void RenderDiagnostics(EngineSnapshot snapshot)
    {
        _lastDiagRender = DateTime.UtcNow;
        var items = new List<string>();
        foreach (var s in snapshot.Sessions.Take(25))
        {
            var tag = s.IsSource ? "SRC" : s.IsTarget ? "TGT" : "   ";
            items.Add(string.Format(CultureInfo.InvariantCulture,
                "{0} {1,-18} pid {2,6} peak {3,3:0}% vol {4,3:0}%",
                tag, Trim(s.Process, 18), s.Pid, s.Peak * 100, s.Volume * 100));
        }
        DiagList.ItemsSource = items.Select(t => new TextBlock
        {
            Text = t,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = (Brush)FindResource("TextDim")
        }).ToList();
    }

    private string? _targetIconProcess;
    private string? _lastActiveTargetProcess;
    private readonly HashSet<string> _liveTargetProcesses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Приложение для заголовка и иконки карточки целей: пока цель звучит, показываем последнюю
    /// появившуюся активную цель; после остановки запоминаем её, чтобы карточка не возвращалась
    /// к «Цели». Если активных целей ещё не было, берём первое точное правило из настроек.
    /// </summary>
    private string ResolveTargetCardProcess(AppSettings settings, IReadOnlyList<SessionInfo> active)
    {
        var live = active
            .Where(s => s.IsTarget && settings.Targets.Any(t => t.Enabled && AudioDuckingEngine.IsProcessMatch(s.Process, t.Process)))
            .Select(s => s.Process)
            .Where(process => !string.IsNullOrWhiteSpace(process))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (live.Count > 0)
        {
            var added = live.Where(process => !_liveTargetProcesses.Contains(process)).ToList();
            _liveTargetProcesses.Clear();
            foreach (var process in live) _liveTargetProcesses.Add(process);
            if (added.Count > 0)
                _lastActiveTargetProcess = added[^1];
            else if (_lastActiveTargetProcess == null || !_liveTargetProcesses.Contains(_lastActiveTargetProcess))
                _lastActiveTargetProcess = live[0];
        }
        else
        {
            _liveTargetProcesses.Clear();
        }

        if (!string.IsNullOrEmpty(_lastActiveTargetProcess) &&
            settings.Targets.Any(t => t.Enabled && AudioDuckingEngine.IsProcessMatch(_lastActiveTargetProcess, t.Process)))
            return _lastActiveTargetProcess;

        var fallback = settings.Targets
            .FirstOrDefault(t => t.Enabled && !string.IsNullOrWhiteSpace(t.Process) && !t.Process.Contains('*'))?.Process;
        _lastActiveTargetProcess = fallback;
        return fallback ?? string.Empty;
    }

    private void UpdateTargetIcon()
    {
        var active = _lastSnapshot?.Sessions ?? new List<SessionInfo>();
        UpdateTargetIcon(ResolveTargetCardProcess(_settingsStore.Current, active));
    }

    private void UpdateTargetIcon(string process)
    {
        if (process == _targetIconProcess && TargetIconHost.Content != null) return;
        _targetIconProcess = process;
        TargetIconHost.Content = process.Length > 0 ? AppVisuals.CreateIcon(process, 36, 10) : HeadphonesTile();
        TargetIconHost.ToolTip = process.Length > 0 ? AppVisuals.DisplayName(process) : null;
    }

    private FrameworkElement HeadphonesTile() => new Border
    {
        Width = 36,
        Height = 36,
        CornerRadius = new CornerRadius(10),
        Background = (Brush)FindResource("GoodSoft"),
        BorderBrush = (Brush)FindResource("Good"),
        BorderThickness = new Thickness(1),
        Child = new Path
        {
            Data = (Geometry)FindResource("IconHeadphones"),
            Fill = (Brush)FindResource("Good"),
            Stretch = Stretch.Uniform,
            Width = 19,
            Height = 19
        }
    };

    /// <summary>Подпись под заголовком целей: «1 цель», «2 цели», «5 целей», как счётчик источников.</summary>
    private static string TargetsCaption(int count)
    {
        if (count <= 0) return Loc.T("Цели");
        var mod100 = count % 100;
        var mod10 = count % 10;
        var word = mod100 is >= 11 and <= 14 ? "целей"
            : mod10 == 1 ? "цель"
            : mod10 is >= 2 and <= 4 ? "цели"
            : "целей";
        return count + " " + Loc.T(word);
    }

    private void RenderTapeTargets(EngineSnapshot? snapshot = null)
    {
        var settings = _settingsStore.Current;
        var active = snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>();
        var cardProcess = ResolveTargetCardProcess(settings, active);
        UpdateTargetIcon(cardProcess);
        var rules = settings.Targets.Where(t => t.Enabled)
            .OrderByDescending(t => active.Any(s => s.IsTarget && AudioDuckingEngine.IsProcessMatch(s.Process, t.Process)))
            .ThenBy(t => t.Process).Take(5).ToList();

        // Заголовок карточки целей сделан как в макете: состояние списка или имя активной цели.
        // Сессия-источник не считается целью, даже если её имя совпало с правилом.
        var liveNames = active.Where(s => s.IsTarget && settings.Targets.Any(t => t.Enabled && AudioDuckingEngine.IsProcessMatch(s.Process, t.Process)))
            .Select(s => AppVisuals.DisplayName(s.Process)).Distinct().ToList();
        TapeTargetsTitle.Text = settings.Targets.Count == 0 ? Loc.T("Нет выбранных целей")
            : settings.Targets.Count(t => t.Enabled) == 0 ? Loc.T("Все цели выключены")
            : liveNames.Count == 0 ? Loc.T("Нет запущенных целей")
            : liveNames[0] + (liveNames.Count > 1 ? " +" + (liveNames.Count - 1) : "");
        TapeTargetsTitle.ToolTip = liveNames.Count > 1 ? string.Join(", ", liveNames) : null;
        TapeTargetsSubtitle.Text = TargetsCaption(settings.Targets.Count);

        // Заголовок и иконка показывают последнюю активную цель и после её остановки не
        // переименовываются обратно в «Цели»; если цели ещё не было, берётся первое точное правило.
        TargetNameText.Text = cardProcess.Length > 0 ? AppVisuals.DisplayName(cardProcess) : Loc.T("Цели");
        TargetNameText.ToolTip = liveNames.Count > 0 ? string.Join(", ", liveNames)
            : cardProcess.Length > 0 ? AppVisuals.DisplayName(cardProcess) : null;

        var tapeSig = string.Join(";", rules.Select(r =>
        {
            // Сначала ищем настоящую цель: при широком шаблоне (*browser) источник
            // не должен скрывать активную цель с тем же правилом.
            var match = active.FirstOrDefault(s => s.IsTarget && AudioDuckingEngine.IsProcessMatch(s.Process, r.Process))
                        ?? active.FirstOrDefault(s => AudioDuckingEngine.IsProcessMatch(s.Process, r.Process));
            // Громкость в подпись не кладём: она дёргается каждые 700 мс и ломает плавность.
            return r.Process + "|" + (match == null ? 0 : match.IsTarget ? 1 : 2) + "|" +
                   (r.LevelPercent ?? settings.DuckLevelPercent) + "|" +
                   (settings.VolumeLimitEnabled ? (r.LimitPercent ?? settings.VolumeLimitPercent) : 100);
        }));
        if (tapeSig == _tapeTargetsSignature && TapeTargetsPanel.Children.Count > 0) return;
        _tapeTargetsSignature = tapeSig;
        TapeTargetsPanel.Children.Clear();

        if (rules.Count == 0)
        {
            TapeTargetsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Пока ничего не выбрано."),
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 12
            });
            return;
        }

        foreach (var rule in rules)
        {
            var matched = active.FirstOrDefault(s => s.IsTarget && AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process))
                          ?? active.FirstOrDefault(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process));
            var live = matched != null && matched.IsTarget ? matched : null;
            var sourceOverlap = matched != null && matched.IsSource;
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = AppVisuals.CreateIcon(rule.Process, 28, 8);
            icon.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(icon);

            var name = new TextBlock
            {
                Text = AppVisuals.DisplayName(rule.Process),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var state = new TextBlock
            {
                Text = live != null ? (rule.LevelPercent ?? settings.DuckLevelPercent) + "%"
                    : sourceOverlap ? Loc.T("источник · не приглушается")
                    : Loc.T("не играет"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(live != null ? "Good" : sourceOverlap ? "Amber" : "TextDim"),
                ToolTip = sourceOverlap ? Loc.T("Это приложение является источником голоса, поэтому DuckTape его не приглушает.") : null
            };
            Grid.SetColumn(state, 2);
            row.Children.Add(state);

            TapeTargetsPanel.Children.Add(row);
        }
    }

    // Подпись списка целей: правила и то, что видно в строке (совпадение и громкость).
    private static string BuildTargetsSignature(AppSettings settings, IReadOnlyList<SessionInfo> active)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(settings.VolumeLimitEnabled ? '1' : '0').Append('|')
          .Append(settings.VolumeLimitPercent.ToString(CultureInfo.InvariantCulture)).Append(';');
        foreach (var rule in settings.Targets.OrderBy(t => t.Process, StringComparer.OrdinalIgnoreCase))
        {
            var matches = active.Where(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process)).ToList();
            var live = matches.FirstOrDefault(s => s.IsTarget);
            var source = matches.FirstOrDefault(s => s.IsSource);
            sb.Append(rule.Process).Append('|')
              .Append(rule.Enabled ? '1' : '0').Append('|')
              .Append(rule.LevelPercent?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
              .Append(rule.LimitPercent?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
              .Append(live?.Process ?? source?.Process ?? "-").Append('|')
              .Append(live != null ? 1 : source != null ? 2 : 0).Append('|')
              .Append(live == null ? "-" : ((int)Math.Round(live.Volume * 20)).ToString(CultureInfo.InvariantCulture))
              .Append(';');
        }
        return sb.ToString();
    }

    // Плавная подсветка карточки: цвет анимируется, а не подменяется новой кистью.
    private static void AnimateCardHover(Border card)
    {
        var idle = Color.FromRgb(0x0F, 0x18, 0x21);
        var hover = Color.FromRgb(0x1A, 0x27, 0x33);
        var brush = new SolidColorBrush(idle);
        card.Background = brush;
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var slide = new TranslateTransform();
        card.RenderTransform = slide;

        card.MouseEnter += (_, _) =>
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(hover, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(3, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        card.MouseLeave += (_, _) =>
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(idle, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
    }

    private void RenderTargets(EngineSnapshot? snapshot = null)
    {
        if (AppListBox == null) return;
        if ((DateTime.UtcNow - _lastTargetsRender).TotalMilliseconds < 700 && snapshot != null) return;
        // Пока тянут ползунок громкости цели, список не пересобираем, иначе ползунок вырвется из-под мыши.
        if (_targetLevelDragging && snapshot != null) return;
        _lastTargetsRender = DateTime.UtcNow;

        var settings = _settingsStore.Current;
        var active = snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>();
        MaybeAutoAddTargets(active);

        // Пересобираем список только когда он реально изменился: иначе тумблеры
        // пересоздаются каждые 700 мс, теряют состояние бегунка, наведение и фокус ввода.
        var signature = BuildTargetsSignature(settings, active);
        if (signature == _targetsSignature) return;
        _targetsSignature = signature;

        var rows = new List<UIElement>();
        foreach (var rule in settings.Targets.OrderBy(t => t.Process, StringComparer.OrdinalIgnoreCase))
        {
            var matches = active.Where(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process)).ToList();
            var live = matches.FirstOrDefault(s => s.IsTarget);
            var sourceOverlap = matches.FirstOrDefault(s => s.IsSource);
            var showsWildcard = rule.Process.IndexOf('*') >= 0;

            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = AppVisuals.CreateIcon(rule.Process, 32, 9);
            icon.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);

            var names = new StackPanel { Margin = new Thickness(11, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = AppVisuals.DisplayName(rule.Process), FontSize = 12, FontWeight = FontWeights.SemiBold });
            var targetMatches = matches.Where(s => s.IsTarget).ToList();
            var shownLive = targetMatches.FirstOrDefault();
            var matchText = shownLive != null
                ? (targetMatches.Count == 1
                    ? string.Format(CultureInfo.InvariantCulture, Loc.T("совпало: {0}.exe · играет · {1:0}%"), shownLive.Process, shownLive.Volume * 100)
                    : string.Format(CultureInfo.InvariantCulture, Loc.T("совпало: {0}.exe + ещё {1} · {2:0}%"), shownLive.Process, targetMatches.Count - 1, shownLive.Volume * 100))
                : sourceOverlap != null ? Loc.T("источник голоса · не приглушается")
                : showsWildcard ? Loc.T("шаблон · сейчас совпадений нет") : rule.Process + Loc.T(".exe · не запущено");
            names.Children.Add(new TextBlock
            {
                Text = matchText,
                FontSize = 11,
                Foreground = (Brush)FindResource(shownLive != null ? "Good" : sourceOverlap != null || showsWildcard ? "Amber" : "TextDim"),
                ToolTip = sourceOverlap != null && shownLive == null
                    ? Loc.T("Это приложение является источником голоса, поэтому DuckTape его не приглушает.")
                    : null
            });
            Grid.SetColumn(names, 1);
            grid.Children.Add(names);

            var level = BuildTargetLevel(rule, settings.DuckLevelPercent);
            Grid.SetColumn(level, 2);
            grid.Children.Add(level);

            var toggle = new CheckBox
            {
                Style = (Style)FindResource("Switch"),
                IsChecked = rule.Enabled,
                Tag = rule,
                Margin = new Thickness(12, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.82, 0.82)
            };
            toggle.Checked += TargetCheck_Changed;
            toggle.Unchecked += TargetCheck_Changed;
            Grid.SetColumn(toggle, 3);
            grid.Children.Add(toggle);

            var remove = new Button
            {
                Content = new System.Windows.Shapes.Path
                {
                    Data = (Geometry)FindResource("IconClose"),
                    Fill = (Brush)FindResource("TextDim"),
                    Stretch = Stretch.Uniform,
                    Width = 12,
                    Height = 12
                },
                Style = (Style)FindResource("IconButton"),
                Width = 30,
                Height = 28,
                Tag = rule,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T("Убрать из списка")
            };
            remove.MouseEnter += (_, _) => { if (remove.Content is System.Windows.Shapes.Path p) p.Fill = (Brush)FindResource("Danger"); };
            remove.MouseLeave += (_, _) => { if (remove.Content is System.Windows.Shapes.Path p) p.Fill = (Brush)FindResource("TextDim"); };
            remove.Click += RemoveTarget_Click;
            Grid.SetColumn(remove, 4);
            grid.Children.Add(remove);

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x18, 0x21)),
                BorderBrush = (Brush)FindResource(live != null ? "Line" : "PanelDeep"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Child = grid
            };
            AnimateCardHover(card);
            rows.Add(card);
        }

        AppListBox.ItemsSource = rows;

        // Мягкое появление при реальной пересборке списка.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            for (var i = 0; i < rows.Count; i++) AnimateListItemIn(rows[i], i);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AnimateListItemIn(UIElement el, int index)
    {
        if (_settingsStore.Current.ReduceMotion) { el.Opacity = 1; return; }
        // Переиспользуем transform карточки (hover держит X), анимируем только Y, чтобы не стирать подсветку.
        if (el.RenderTransform is not TranslateTransform tt)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        el.Opacity = 0;
        var delay = TimeSpan.FromMilliseconds(Math.Min(index * 22, 180));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = delay, EasingFunction = ease };
        var move = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = ease };
        el.BeginAnimation(UIElement.OpacityProperty, fade);
        tt.BeginAnimation(TranslateTransform.YProperty, move);
    }

    private void RenderNowPlaying(EngineSnapshot? snapshot = null)
    {
        if (NowPlayingPanel == null) return;
        var settings = _settingsStore.Current;
        var active = (snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>())
            .Where(s => !string.IsNullOrWhiteSpace(s.Process))
            .GroupBy(s => s.Process, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(s => s.Process, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        // Стабильный порядок по имени и пересборка только при изменении состава: иначе чипы прыгали каждую секунду.
        var sig = string.Join(";", active.Select(s =>
            s.Process + "|" + (s.IsSource ? 1 : 0) + "|" +
            (settings.Targets.FirstOrDefault(t => AudioDuckingEngine.IsProcessMatch(s.Process, t.Process))?.Process ?? "-")));
        if (sig == _nowPlayingSignature && NowPlayingPanel.Children.Count > 0) return;
        _nowPlayingSignature = sig;

        NowPlayingPanel.Children.Clear();
        if (active.Count == 0)
        {
            NowPlayingPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Сейчас никто не играет."),
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 12
            });
            return;
        }

        foreach (var session in active)
        {
            var isSource = session.IsSource;
            var matchedRule = settings.Targets.FirstOrDefault(t => AudioDuckingEngine.IsProcessMatch(session.Process, t.Process));
            var isTarget = matchedRule != null;

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = AppVisuals.CreateIcon(session.Process, 24, 7);
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            content.Children.Add(new TextBlock
            {
                Text = AppVisuals.DisplayName(session.Process),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0)
            });
            var badgeText = isSource
                ? Loc.T("источник")
                : isTarget
                    ? (matchedRule!.Process.IndexOf('*') >= 0
                        ? Loc.T("в целях (") + matchedRule.Process + ")"
                        : Loc.T("в целях"))
                    : Loc.T("+ в цели");
            content.Children.Add(new TextBlock
            {
                Text = badgeText,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(isSource ? "Amber" : isTarget ? "Good" : "TextDim")
            });

            var chip = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = content,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(9, 6, 11, 6),
                Tag = session.Process,
                IsEnabled = !isSource && !isTarget
            };
            chip.Click += NowPlayingChip_Click;
            NowPlayingPanel.Children.Add(chip);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            for (var i = 0; i < NowPlayingPanel.Children.Count; i++)
                AnimateListItemIn(NowPlayingPanel.Children[i], i);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void NowPlayingChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string process) return;
        _settingsStore.Current.Targets.Add(new TargetRule { Process = process, Enabled = true });
        _settingsStore.NotifyChanged();
        ShowDuckEvent(Loc.F("Добавила {0} в цели.", AppVisuals.DisplayName(process)));
        _lastTargetsRender = DateTime.MinValue;
        _targetsSignature = string.Empty;
        _nowPlayingSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        RenderTargets();
        RenderNowPlaying();
    }

    private void MaybeAutoAddTargets(IReadOnlyList<SessionInfo> sessions)
    {
        var settings = _settingsStore.Current;
        if (!settings.AutoAddNewTargets || sessions.Count == 0) return;

        // Не добавляем молча: кандидаты встают в очередь, а плашка на «Ленте» спрашивает «Добавить X?».
        var candidates = new[] { "spotify", "yandex", "music", "chrome", "msedge", "firefox", "opera", "browser", "vlc", "aimp", "foobar" };
        foreach (var session in sessions)
        {
            if (session.IsSource || string.IsNullOrWhiteSpace(session.Process) || session.Process.Equals("System", StringComparison.OrdinalIgnoreCase)) continue;
            if (!candidates.Any(c => session.Process.Contains(c, StringComparison.OrdinalIgnoreCase))) continue;
            if (_autoAddQueue.Contains(session.Process, StringComparer.OrdinalIgnoreCase)) continue;
            if (IsAutoAddSettled(settings, session.Process)) continue;
            _autoAddQueue.Add(session.Process);
        }
        ShowNextAutoAdd();
    }

    private static bool IsAutoAddSettled(AppSettings settings, string process) =>
        settings.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process))
        || settings.DeclinedTargets.Contains(process, StringComparer.OrdinalIgnoreCase);

    private void ShowNextAutoAdd()
    {
        if (DuckBubbleRoot == null) return;
        var settings = _settingsStore.Current;
        _autoAddQueue.RemoveAll(p => IsAutoAddSettled(settings, p));
        if (_autoAddQueue.Count == 0 || !settings.AutoAddNewTargets)
        {
            _autoAddProcess = "";
            RemoveDuckSlot("autoadd");
            return;
        }
        var process = _autoAddQueue[0];
        _autoAddProcess = process;
        ShowDuckSlot("autoadd", DuckPhrasePriority.AutoAdd,
            string.Format(CultureInfo.InvariantCulture, Loc.T("Добавить {0} в цели?"), AppVisuals.DisplayName(process)), null,
            new DuckPhraseButton(Loc.T("Не добавлять"), "autoadd-decline"),
            new DuckPhraseButton(Loc.T("Добавить"), "autoadd-accept", true));
    }

    private void AcceptAutoAdd()
    {
        if (string.IsNullOrEmpty(_autoAddProcess)) return;
        var process = _autoAddProcess;
        var settings = _settingsStore.Current;
        if (!settings.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process)))
            settings.Targets.Add(new TargetRule { Process = process, Enabled = true });
        settings.DeclinedTargets.RemoveAll(p => p.Equals(process, StringComparison.OrdinalIgnoreCase));
        Log.Info("targets", "auto-add accepted: " + process);
        _settingsStore.NotifyChanged();
        _targetsSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        _lastTargetsRender = DateTime.MinValue;
        RenderTargets();
        RenderTapeTargets();
        _autoAddProcess = "";
        ShowNextAutoAdd();
        ShowDuckEvent(Loc.F("Добавила {0} в цели.", AppVisuals.DisplayName(process)));
    }

    private void DeclineAutoAdd()
    {
        if (string.IsNullOrEmpty(_autoAddProcess)) return;
        var process = _autoAddProcess;
        var settings = _settingsStore.Current;
        if (!settings.DeclinedTargets.Contains(process, StringComparer.OrdinalIgnoreCase))
            settings.DeclinedTargets.Add(process);
        Log.Info("targets", "auto-add declined: " + process);
        _settingsStore.NotifyChanged();
        _autoAddProcess = "";
        ShowNextAutoAdd();
    }

    private static string Trim(string value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return "?";
        return value.Length <= max ? value : value[..(max - 1)] + "…";
    }
}

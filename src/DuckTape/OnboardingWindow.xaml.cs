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
using System.Windows.Threading;
using DuckTape.Audio;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Мастер первого запуска: источник голоса, цели, уровень приглушения и итоговая сводка.
/// Меняет настоящие настройки через <see cref="SettingsStore"/> и сразу показывает изменения
/// в главном окне. Язык можно переключить прямо в приветствии.
/// </summary>
public partial class OnboardingWindow : Window
{
    private const int SummaryStep = 3;
    private static readonly string[] StepTitles = { "Источник голоса", "Цели", "Уровень приглушения" };

    private readonly SettingsStore _store;
    private readonly AudioDuckingEngine _engine;
    private readonly Func<EngineSnapshot?> _snapshot;
    private readonly Action _onChanged;
    private readonly List<string> _sourceChoices;
    private readonly List<string> _targetChoices;
    private readonly List<string> _detectedSources;
    private readonly List<string> _detectedTargets;
    private int _step;
    private bool _languageGate;
    private bool _loading = true;
    private bool _finished;
    private bool _duckDirty;
    private DispatcherTimer? _checkTimer;
    private DispatcherTimer? _duckTimer;

    /// <summary>Пользователь нажал «Открыть ленту» в итоговой сводке.</summary>
    public bool OpenTapeRequested { get; private set; }

    public OnboardingWindow(
        SettingsStore store,
        AudioDuckingEngine engine,
        Func<EngineSnapshot?> snapshot,
        Action onChanged,
        bool preselectDetected)
    {
        _store = store;
        _engine = engine;
        _snapshot = snapshot;
        _onChanged = onChanged;
        InitializeComponent();

        _loading = true;
        var current = _store.Current;
        _detectedSources = Detect(OnboardingCatalog.VoiceApps);
        _detectedTargets = Detect(OnboardingCatalog.MusicApps);
        if (preselectDetected) ApplyDetectedDefaults(current);

        _sourceChoices = OnboardingCatalog.Detect(OnboardingCatalog.VoiceApps, current.EffectiveSources, IsPresent).ToList();
        var selectedTargets = current.Targets
            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Process))
            .Select(t => t.Process.Trim());
        _targetChoices = OnboardingCatalog.Detect(OnboardingCatalog.MusicApps, selectedTargets, IsPresent).ToList();

        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        _languageGate = string.Equals(current.Language ?? "auto", "auto", StringComparison.OrdinalIgnoreCase) &&
                        culture is not ("ru" or "uk" or "be" or "kk" or "en");
        _step = _languageGate ? 0 : Math.Clamp(current.OnboardingStep, 0, SummaryStep);

        DuckLevelSlider.PreviewMouseLeftButtonUp += (_, _) => FlushDuckLevel();
        DuckLevelSlider.LostMouseCapture += (_, _) => FlushDuckLevel();
        DuckLevelSlider.KeyUp += (_, _) => FlushDuckLevel();

        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _loading = false;
        RenderAll();
    }

    private static bool IsPresent(string process)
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

    private List<string> Detect(IEnumerable<string> catalog)
    {
        var list = new List<string>();
        foreach (var process in catalog)
            if (IsPresent(process)) list.Add(process);
        return list;
    }

    /// <summary>Чистая установка: подставляем найденные приложения вместо стандартного списка.</summary>
    private void ApplyDetectedDefaults(AppSettings current)
    {
        var changed = false;
        if (current.Sources.Count == 0 && _detectedSources.Count > 0)
        {
            current.SetSources(_detectedSources);
            changed = true;
        }
        if (OnboardingCatalog.IsDefaultTargets(current.Targets) && _detectedTargets.Count > 0)
        {
            current.Targets = OnboardingCatalog.TargetsFrom(_detectedTargets);
            changed = true;
        }
        if (changed)
        {
            _store.Save();
            _onChanged();
        }
    }

    private void Commit()
    {
        _store.NotifyChanged();
        _onChanged();
    }

    // ─────────── отрисовка ───────────

    private void RenderAll()
    {
        RenderSteps();
        RenderLanguageSwitch();
        RenderSourceChoices();
        RenderTargetChoices();
        RenderDuckLevel();
        RenderSummary();
        ShowCurrentStep();
        UpdateNavigation();
    }

    private void ShowCurrentStep()
    {
        StepLanguage.Visibility = _languageGate ? Visibility.Visible : Visibility.Collapsed;
        StepSources.Visibility = !_languageGate && _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        StepTargets.Visibility = !_languageGate && _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        StepDuck.Visibility = !_languageGate && _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        StepSummary.Visibility = !_languageGate && _step == SummaryStep ? Visibility.Visible : Visibility.Collapsed;
        StepsPanel.Visibility = _languageGate ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderSteps()
    {
        StepsPanel.Children.Clear();
        for (var i = 0; i < StepTitles.Length; i++)
        {
            if (i > 0)
                StepsPanel.Children.Add(new Border { Width = 24, Height = 1, Background = (Brush)FindResource("LineStrong"), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });

            var active = !_languageGate && _step == i;
            var done = !_languageGate && (_step > i || _step == SummaryStep);
            var item = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var circle = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = active ? (Brush)FindResource("Amber") : done ? (Brush)FindResource("GoodSoft") : (Brush)FindResource("PanelDeep"),
                BorderBrush = active ? (Brush)FindResource("AmberBright") : done ? (Brush)FindResource("Good") : (Brush)FindResource("LineStrong"),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = done ? "✓" : (i + 1).ToString(CultureInfo.InvariantCulture),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = active ? (Brush)FindResource("Bg") : done ? (Brush)FindResource("Good") : (Brush)FindResource("TextDim"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            item.Children.Add(circle);
            item.Children.Add(new TextBlock
            {
                Text = Loc.T(StepTitles[i]),
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = active ? (Brush)FindResource("Text") : done ? (Brush)FindResource("TextSoft") : (Brush)FindResource("TextDim"),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            StepsPanel.Children.Add(item);
        }
    }

    private void RenderLanguageSwitch()
    {
        var wasLoading = _loading;
        _loading = true;
        LangRuButton.IsChecked = Loc.Language != Loc.English;
        LangEnButton.IsChecked = Loc.Language == Loc.English;
        _loading = wasLoading;
    }

    private void RenderSourceChoices()
    {
        SourceChoices.Children.Clear();
        var selected = new HashSet<string>(_store.Current.EffectiveSources, StringComparer.OrdinalIgnoreCase);
        foreach (var process in _sourceChoices)
            SourceChoices.Children.Add(MakeChoice(process, selected.Contains(process), SourceChoice_Click));

        SourceNote.Text = selected.Count == 0
            ? Loc.T("Пока ничего не выбрано. Можно пропустить и выбрать источник позже в настройках.")
            : Loc.F("Выбрано: {0}. Любое из этих приложений включает приглушение.", string.Join(", ", selected.OrderBy(AppVisuals.DisplayName).Select(AppVisuals.DisplayName)));
    }

    private void RenderTargetChoices()
    {
        TargetChoices.Children.Clear();
        var targets = _store.Current.Targets ?? new List<TargetRule>();
        foreach (var process in _targetChoices)
        {
            var selected = targets.Any(t => t != null && AudioDuckingEngine.IsProcessMatch(process, t.Process));
            TargetChoices.Children.Add(MakeChoice(process, selected, TargetChoice_Click));
        }

        var count = targets.Count(t => t != null && !string.IsNullOrWhiteSpace(t.Process));
        TargetNote.Text = count == 0
            ? Loc.T("Целей пока нет. Без них приглушать нечего: добавьте хотя бы одно приложение.")
            : Loc.F("Отмечено приложений: {0}. Новые приложения можно добавить в любой момент.", count);
        UpdateNavigation();
    }

    private Button MakeChoice(string process, bool selected, RoutedEventHandler onClick)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = AppVisuals.CreateIcon(process, 32, 9);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(9, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = AppVisuals.DisplayName(process),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        text.Children.Add(new TextBlock
        {
            Text = process + ".exe",
            FontSize = 10.5,
            Foreground = (Brush)FindResource("TextDim"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var marker = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = selected ? (Brush)FindResource("Amber") : Brushes.Transparent,
            BorderBrush = selected ? (Brush)FindResource("Amber") : (Brush)FindResource("LineStrong"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = selected ? "✓" : "",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("Bg"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(marker, 2);
        grid.Children.Add(marker);

        var button = new Button
        {
            Content = grid,
            Tag = process,
            Width = 208,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = selected ? new SolidColorBrush(Color.FromRgb(0x33, 0x28, 0x17)) : (Brush)FindResource("PanelDeep"),
            BorderBrush = selected ? (Brush)FindResource("Amber") : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 8, 8)
        };
        button.Click += onClick;
        return button;
    }

    private void RenderDuckLevel()
    {
        var level = Math.Clamp(_store.Current.DuckLevelPercent, 0, 100);
        var wasLoading = _loading;
        _loading = true;
        DuckLevelSlider.Value = level;
        _loading = wasLoading;
        UpdateDuckLevelText(level);
        var targets = _store.Current.Targets?.Count(t => t != null && !string.IsNullOrWhiteSpace(t.Process)) ?? 0;
        CheckDuckButton.IsEnabled = targets > 0;
    }

    private void UpdateDuckLevelText(int level)
    {
        if (DuckLevelValue != null) DuckLevelValue.Text = level.ToString(CultureInfo.InvariantCulture) + "%";
        if (DuckLevelNote == null) return;
        DuckLevelNote.Text = level <= 5
            ? Loc.T("Почти тишина: музыка едва слышна.")
            : level <= 25
                ? Loc.T("Слышно, что играет, но речь не перебивает.")
                : level <= 60
                    ? Loc.T("Музыка остаётся на заднем плане.")
                    : Loc.T("Музыка становится лишь немного тише.");
    }

    private void RenderSummary()
    {
        var s = _store.Current;
        var sources = s.EffectiveSources;
        SummarySources.Text = sources.Count == 0
            ? Loc.T("не выбрано")
            : string.Join(", ", sources.Select(AppVisuals.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase));
        var targets = (s.Targets ?? new List<TargetRule>())
            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Process))
            .Select(t => AppVisuals.DisplayName(t.Process))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        SummaryTargets.Text = targets.Count == 0 ? Loc.T("ничего не выбрано") : string.Join(", ", targets);
        SummaryDuck.Text = Loc.F("Громкость целей во время разговора: {0}%.", s.DuckLevelPercent);
    }

    private void UpdateNavigation()
    {
        if (_languageGate)
        {
            SkipButton.Visibility = Visibility.Collapsed;
            StepCaption.Text = "";
            BackButton.Visibility = Visibility.Collapsed;
            NextButton.Visibility = Visibility.Collapsed;
            return;
        }
        SkipButton.Visibility = _step == SummaryStep ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = _step == SummaryStep ? Loc.T("Открыть ленту") : Loc.T("Далее");
        StepCaption.Text = _step == SummaryStep ? Loc.T("Итог") : Loc.F("Шаг {0} из 3", _step + 1);
    }

    // ─────────── обработчики ───────────

    private void Language_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var lang = ReferenceEquals(sender, LangEnButton) ? Loc.English : Loc.Russian;
        ChooseLanguage(lang);
    }

    private void LanguageRu_Click(object sender, RoutedEventArgs e) => ChooseLanguage(Loc.Russian);

    private void LanguageEn_Click(object sender, RoutedEventArgs e) => ChooseLanguage(Loc.English);

    private void ChooseLanguage(string lang)
    {
        _store.Current.Language = lang;
        _store.Save();
        if (_languageGate)
        {
            _languageGate = false;
            _step = Math.Clamp(_store.Current.OnboardingStep, 0, SummaryStep);
        }
        if (Loc.Language != lang)
        {
            Loc.SetLanguage(lang);
            return; // OnLanguageChanged перерисует окно
        }
        RenderAll();
    }

    private void OnLanguageChanged()
    {
        if (!IsLoaded) return;
        Loc.TranslateTree(this);
        CheckNote.Text = "";
        RenderAll();
    }

    private void SourceChoice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string process }) return;
        var current = _store.Current.EffectiveSources.ToList();
        if (current.RemoveAll(p => string.Equals(p, process, StringComparison.OrdinalIgnoreCase)) == 0)
            current.Add(process);
        _store.Current.SetSources(current);
        Commit();
        RenderSourceChoices();
        RenderSummary();
    }

    private void TargetChoice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string process }) return;
        var s = _store.Current;
        s.Targets ??= new List<TargetRule>();
        var matches = s.Targets.Where(t => t != null && AudioDuckingEngine.IsProcessMatch(process, t.Process)).ToList();
        if (matches.Count > 0)
        {
            foreach (var rule in matches) s.Targets.Remove(rule);
        }
        else
        {
            s.Targets.Add(new TargetRule { Process = process, Enabled = true });
        }
        Commit();
        RenderTargetChoices();
        RenderSummary();
    }

    private void PickSources_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_store, _snapshot(), SourcePickerWindow.PickerMode.Source) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedSources.Count == 0) return;
        _store.Current.SetSources(picker.SelectedSources);
        foreach (var process in picker.SelectedSources)
            if (!_sourceChoices.Any(p => string.Equals(p, process, StringComparison.OrdinalIgnoreCase)))
                _sourceChoices.Add(process);
        Commit();
        RenderAll();
    }

    private void PickTarget_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_store, _snapshot(), SourcePickerWindow.PickerMode.Target) { Owner = this };
        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedProcess)) return;
        var process = picker.SelectedProcess!;
        if (AudioDuckingEngine.IsVoiceAppSource(_store.Current, process))
        {
            MessageBox.Show(Loc.T("Это приложение уже выбрано источником голоса. Уберите его из источников или выберите другое приложение для приглушения."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var s = _store.Current;
        s.Targets ??= new List<TargetRule>();
        if (!s.Targets.Any(t => t != null && AudioDuckingEngine.IsProcessMatch(process, t.Process)))
            s.Targets.Add(new TargetRule { Process = process, Enabled = true });
        if (!_targetChoices.Any(p => string.Equals(p, process, StringComparison.OrdinalIgnoreCase)))
            _targetChoices.Add(process);
        Commit();
        RenderTargetChoices();
        RenderSummary();
    }

    private void DuckLevel_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || DuckLevelSlider == null) return;
        var level = (int)Math.Round(e.NewValue);
        _store.Current.DuckLevelPercent = level;
        UpdateDuckLevelText(level);
        _duckDirty = true;
        if (_duckTimer == null)
        {
            _duckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _duckTimer.Tick += (_, _) => FlushDuckLevel();
        }
        _duckTimer.Stop();
        _duckTimer.Start();
    }

    private void FlushDuckLevel()
    {
        if (_duckTimer != null) _duckTimer.Stop();
        if (!_duckDirty) return;
        _duckDirty = false;
        Commit();
        RenderSummary();
    }

    private void CheckDuck_Click(object sender, RoutedEventArgs e)
    {
        if ((_store.Current.Targets?.Count ?? 0) == 0)
        {
            CheckNote.Text = Loc.T("Сначала выберите хотя бы одну цель.");
            return;
        }
        _engine.ForceDuck(TimeSpan.FromSeconds(2));
        CheckNote.Text = Loc.T("Проверяем: цели становятся тише на две секунды.");
        _checkTimer?.Stop();
        _checkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _checkTimer.Tick += (_, _) =>
        {
            _checkTimer?.Stop();
            CheckNote.Text = Loc.T("Готово: громкость вернулась.");
        };
        _checkTimer.Start();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step <= 0) return;
        GoToStep(_step - 1);
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step < SummaryStep) GoToStep(_step + 1);
        else Finish(openTape: true);
    }

    private void GoToStep(int step)
    {
        FlushDuckLevel();
        _step = Math.Clamp(step, 0, SummaryStep);
        _store.Current.OnboardingStep = _step;
        _store.Save();
        _onChanged();
        RenderAll();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Finish(openTape: false);

    private void Finish(bool openTape)
    {
        FlushDuckLevel();
        _finished = true;
        OpenTapeRequested = openTape;
        var s = _store.Current;
        s.OnboardingCompleted = true;
        s.OnboardingStep = 0;
        _store.NotifyChanged();
        _onChanged();
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _checkTimer?.Stop();
        _duckTimer?.Stop();
        Loc.LanguageChanged -= OnLanguageChanged;
        if (!_finished)
        {
            if (!_languageGate)
            {
                var s = _store.Current;
                s.OnboardingStep = Math.Clamp(_step, 0, SummaryStep);
            }
            _store.Save();
        }
        base.OnClosing(e);
    }
}

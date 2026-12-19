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
using DuckTape.Audio;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape;

public partial class SourcePickerWindow : Window
{
    /// <summary>Source задаёт, откуда слушать голос, Target задаёт, что приглушать, Trigger задаёт, при каком приложении включать сценарий.</summary>
    public enum PickerMode { Source, Target, Trigger }

    private static readonly (string Process, string Hint)[] PopularSources =
    {
        ("Discord", Loc.T("голосовые каналы и звонки")),
        ("Telegram", Loc.T("звонки и видеочаты")),
        ("ms-teams", "Microsoft Teams"),
        ("Zoom", Loc.T("конференции")),
        ("Skype", Loc.T("звонки")),
        ("ts3client_win64", "TeamSpeak 3"),
    };

    private static readonly (string Process, string Hint)[] PopularTargets =
    {
        ("Spotify", Loc.T("музыка")),
        ("YandexMusic", Loc.T("Яндекс Музыка")),
        ("chrome", "Google Chrome"),
        ("msedge", "Microsoft Edge"),
        ("firefox", "Firefox"),
        ("browser", Loc.T("Яндекс Браузер")),
        ("vlc", "VLC"),
        ("AIMP", Loc.T("плеер")),
        ("foobar2000", Loc.T("плеер")),
    };

    private static readonly (string Process, string Hint)[] PopularTriggers =
    {
        ("obs64", "OBS Studio"),
        ("steam", "Steam"),
        ("Discord", Loc.T("голосовые каналы и звонки")),
        ("ms-teams", "Microsoft Teams"),
        ("Zoom", Loc.T("конференции")),
    };

    private readonly SettingsStore _store;
    private readonly EngineSnapshot? _snapshot;
    private readonly PickerMode _mode;
    private readonly HashSet<string> _selectedSources = new(StringComparer.OrdinalIgnoreCase);

    public string? SelectedProcess { get; private set; }
    public IReadOnlyList<string> SelectedSources { get; private set; } = Array.Empty<string>();

    public SourcePickerWindow(SettingsStore store, EngineSnapshot? snapshot, PickerMode mode)
    {
        _store = store;
        _snapshot = snapshot;
        _mode = mode;
        InitializeComponent();
        Loc.TranslateTree(this);

        if (mode == PickerMode.Source)
        {
            foreach (var source in _store.Current.EffectiveSources) _selectedSources.Add(source);
            TitleText.Text = Loc.T("Откуда слушать голос?");
            SubtitleText.Text = Loc.T("Отметьте одно или несколько приложений. Любое из них приглушит музыку.");
            HintText.Text = Loc.T("Клик по приложению включает или выключает его как источник.");
            MultiSourceNote.Visibility = Visibility.Visible;
            ApplySourcesButton.Visibility = Visibility.Visible;
        }
        else if (mode == PickerMode.Target)
        {
            TitleText.Text = Loc.T("Что делать тише?");
            SubtitleText.Text = Loc.T("Выбранное приложение будет приглушаться во время разговора.");
            HintText.Text = Loc.T("Совет: выбирайте из «Сейчас звучат», тогда имя процесса совпадёт точно.");
        }
        else if (mode == PickerMode.Trigger)
        {
            TitleText.Text = Loc.T("Когда включать профиль?");
            SubtitleText.Text = Loc.T("Профиль включится, пока запущено выбранное приложение, и вернёт прежние настройки, когда его закроют.");
            HintText.Text = Loc.T("Подойдёт любое приложение, даже беззвучное. Если его нет в списке, введите имя процесса.");
        }

        Build();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Cancel_Click(this, e); };
    }

    private void Build()
    {
        var current = "";
        var sessions = (_snapshot?.Sessions ?? new List<SessionInfo>())
            .Where(s => !string.IsNullOrWhiteSpace(s.Process))
            // Источник не может быть целью: движок его не приглушает. В списке целей
            // не показываем такие сессии, чтобы не предлагать неработающее правило.
            .Where(s => _mode != PickerMode.Target || !s.IsSource)
            .GroupBy(s => s.Process, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Peak).First())
            .OrderByDescending(s => s.IsSource)
            .ThenByDescending(s => s.Peak)
            .Take(12)
            .ToList();

        LiveList.Children.Clear();
        if (sessions.Count == 0)
        {
            var sourcesOnly = _mode == PickerMode.Target &&
                              (_snapshot?.Sessions ?? new List<SessionInfo>()).Any(s => s.IsSource);
            LiveList.Children.Add(new TextBlock
            {
                Text = sourcesOnly
                    ? Loc.T("Все звучащие приложения уже являются источниками голоса, поэтому их нельзя выбрать целью.")
                    : Loc.T("Сейчас Windows не видит ни одной аудиосессии. Запустите приложение, и оно появится здесь."),
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        foreach (var s in sessions)
        {
            var inTargets = _store.Current.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(s.Process, t.Process));
            var badge = s.IsSource ? Loc.T("источник") : inTargets ? Loc.T("в целях") : "";
            var sub = string.Format(CultureInfo.InvariantCulture, Loc.T("{0}.exe · сигнал {1:0}%"), s.Process, s.Peak * 100);
            LiveList.Children.Add(MakeChoice(s.Process, sub, badge, s.Peak,
                _mode == PickerMode.Source ? _selectedSources.Contains(s.Process) : string.Equals(s.Process, current, StringComparison.OrdinalIgnoreCase)));
        }

        PopularList.Children.Clear();
        var popular = _mode switch
        {
            PickerMode.Source => PopularSources,
            PickerMode.Trigger => PopularTriggers,
            _ => PopularTargets
        };
        foreach (var (process, hint) in popular)
        {
            if (sessions.Any(s => AudioDuckingEngine.IsProcessMatch(s.Process, process))) continue;
            PopularList.Children.Add(MakeChoice(process, process + ".exe · " + hint, "", 0,
                _mode == PickerMode.Source ? _selectedSources.Contains(process) : string.Equals(process, current, StringComparison.OrdinalIgnoreCase)));
        }

        // Вручную добавленные источники, которых нет ни в эфире, ни в популярных.
        if (_mode == PickerMode.Source)
        {
            foreach (var extra in _selectedSources.Where(x =>
                         !sessions.Any(s => AudioDuckingEngine.IsProcessMatch(s.Process, x)) &&
                         !PopularSources.Any(p => AudioDuckingEngine.IsProcessMatch(p.Process, x))).ToList())
                PopularList.Children.Insert(0, MakeChoice(extra, extra + Loc.T(".exe · добавлено вручную"), "", 0, true));
        }
    }

    private UIElement MakeChoice(string process, string sub, string badge, float peak, bool selected)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = AppVisuals.CreateIcon(process, 36, 10);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = AppVisuals.DisplayName(process), FontWeight = FontWeights.SemiBold, FontSize = 13 });
        text.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = (Brush)FindResource("TextDim") });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (!string.IsNullOrEmpty(badge))
        {
            var b = new Border
            {
                Background = (Brush)FindResource(badge == Loc.T("источник") ? "AmberSoft" : "GoodSoft"), // badge строится тем же Loc.T в той же сессии окна
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = badge, FontSize = 10, Foreground = (Brush)FindResource(badge == Loc.T("источник") ? "Amber" : "Good") }
            };
            Grid.SetColumn(b, 2);
            grid.Children.Add(b);
        }

        // мини-VU из 4 полосок
        var vu = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var level = Math.Clamp(peak * 3.0, 0, 1);
        for (var i = 0; i < 4; i++)
        {
            var h = 4 + 12 * level * (0.5 + 0.5 * Math.Sin(Math.PI * (i + 0.5) / 4));
            vu.Children.Add(new Border
            {
                Width = 4,
                Height = h,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = (Brush)FindResource(level > 0.05 ? "Amber" : "LineStrong")
            });
        }
        Grid.SetColumn(vu, 3);
        grid.Children.Add(vu);

        var button = new Button
        {
            Content = grid,
            Tag = process,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(selected ? Color.FromRgb(0x33, 0x28, 0x17) : Color.FromRgb(0x17, 0x23, 0x2E)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderBrush = (Brush)FindResource(selected ? "Amber" : "Line"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 7)
        };
        button.Click += Choice_Click;
        if (_mode == PickerMode.Source) button.ToolTip = selected ? Loc.T("Убрать источник") : Loc.T("Добавить источник");
        return button;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string process) return;
        if (_mode != PickerMode.Source)
        {
            Finish(process);
            return;
        }

        if (!_selectedSources.Add(process)) _selectedSources.Remove(process);
        Build();
    }

    private void ManualChoose_Click(object sender, RoutedEventArgs e)
    {
        var name = ManualBox.Text.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return;
        if (_mode == PickerMode.Source)
        {
            _selectedSources.Add(name);
            ManualBox.Clear();
            Build();
            return;
        }
        Finish(name);
    }

    private void Finish(string process)
    {
        SelectedProcess = process;
        DialogResult = true;
        Close();
    }

    private void ApplySources_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSources.Count == 0)
        {
            MessageBox.Show(Loc.T("Выберите хотя бы один источник голоса."), "DuckTape", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SelectedSources = _selectedSources.OrderBy(AppVisuals.DisplayName).ToList();
        SelectedProcess = SelectedSources[0];
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void PickerTitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
}

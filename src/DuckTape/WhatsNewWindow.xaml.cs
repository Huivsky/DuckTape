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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Встроенное «Что нового» и история версий. При обновлении показывает только версии
/// новее установленной раньше (включая пропущенные), из футера настроек — всю историю.
/// </summary>
public partial class WhatsNewWindow : Window
{
    private readonly IReadOnlyList<ReleaseNote> _notes;
    private readonly string _currentVersion;
    private readonly string? _previousVersion;
    private readonly bool _reduceMotion;

    public WhatsNewWindow(IReadOnlyList<ReleaseNote> notes, string currentVersion, string? previousVersion = null)
    {
        _notes = notes;
        _currentVersion = currentVersion;
        _previousVersion = previousVersion;
        InitializeComponent();
        if (!Feedback.IsAvailable) FeedbackButton.Visibility = Visibility.Collapsed;
        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        BuildContent();
        _reduceMotion = App.Store.Current.ReduceMotion;
        WindowReveal.Prepare(this, _reduceMotion);
        Loaded += (_, _) => WindowReveal.Play(this, _reduceMotion);
    }

    private void OnLanguageChanged()
    {
        if (!IsLoaded) return;
        Loc.TranslateTree(this);
        BuildContent();
    }

    private void BuildContent()
    {
        SubtitleText.Text = _previousVersion != null
            ? Loc.F("DuckTape обновлён с {0} до {1}", _previousVersion, _currentVersion)
            : Loc.F("История версий DuckTape до {0}", _currentVersion);

        ReleasesPanel.Children.Clear();
        foreach (var note in _notes)
            ReleasesPanel.Children.Add(BuildReleaseCard(note));
    }

    private FrameworkElement BuildReleaseCard(ReleaseNote note)
    {
        var panel = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(new Border
        {
            Background = (Brush)FindResource("AmberSoft"),
            BorderBrush = (Brush)FindResource("AmberDark"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 3, 9, 3),
            Child = new TextBlock
            {
                Text = note.Version,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("Amber")
            }
        });
        head.Children.Add(new TextBlock
        {
            Text = note.Date,
            Style = (Style)FindResource("Caption"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        });
        panel.Children.Add(head);

        foreach (var point in note.Points)
        {
            var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Border
            {
                Width = 5,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = (Brush)FindResource("Amber"),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 6, 10, 0)
            });
            var text = new TextBlock
            {
                Text = Loc.T(point),
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextSoft"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            panel.Children.Add(row);
        }

        return new Border
        {
            Style = (Style)FindResource("Card"),
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(16),
            Child = panel
        };
    }

    private void OpenChangelog_Click(object sender, RoutedEventArgs e) => MainWindow.OpenExternalChangelog();

    private void OpenFeedback_Click(object sender, RoutedEventArgs e) => MainWindow.OpenFeedbackForm();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}

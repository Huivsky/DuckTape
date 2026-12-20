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
using System.Windows.Input;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>Страница, для которой открыта справка «Как это работает».</summary>
public enum HelpPage
{
    Tape,
    Apps,
    Settings
}

/// <summary>
/// Встроенная справка «Как это работает» для конкретной открытой страницы: короткие
/// векторные схемы и пояснения без прокрутки. Открывается кнопкой «?» в заголовке панели.
/// </summary>
public partial class HelpWindow : Window
{
    public enum HelpResult
    {
        None,
        Tour
    }

    private readonly HelpPage _page;

    public HelpResult Result { get; private set; }

    public HelpWindow(HelpPage page = HelpPage.Tape)
    {
        _page = page;
        InitializeComponent();
        ApplyPage();
        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void ApplyPage()
    {
        TapeHelpPanel.Visibility = _page == HelpPage.Tape ? Visibility.Visible : Visibility.Collapsed;
        AppsHelpPanel.Visibility = _page == HelpPage.Apps ? Visibility.Visible : Visibility.Collapsed;
        SettingsHelpPanel.Visibility = _page == HelpPage.Settings ? Visibility.Visible : Visibility.Collapsed;
        HelpSubtitle.Text = Loc.T(_page switch
        {
            HelpPage.Apps => "Коротко о том, где звучит голос и что DuckTape делает тише.",
            HelpPage.Settings => "Коротко о том, как настроить приглушение, скорость возврата и защиту от эха.",
            _ => "Коротко о том, откуда DuckTape знает про голос и что делает с музыкой."
        });
    }

    private void OnLanguageChanged()
    {
        if (!IsLoaded) return;
        Loc.TranslateTree(this);
        ApplyPage();
    }

    private void StartTour_Click(object sender, RoutedEventArgs e)
    {
        Result = HelpResult.Tour;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}

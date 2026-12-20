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

/// <summary>
/// Встроенная справка «Как это работает»: две векторные схемы и короткие пояснения.
/// Открывается кнопкой «?» в заголовке и ссылкой в футере настроек.
/// </summary>
public partial class HelpWindow : Window
{
    public enum HelpResult
    {
        None,
        Settings,
        WhatsNew
    }

    public HelpResult Result { get; private set; }

    public HelpWindow()
    {
        InitializeComponent();
        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void OnLanguageChanged()
    {
        if (IsLoaded) Loc.TranslateTree(this);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        Result = HelpResult.Settings;
        Close();
    }

    private void OpenWhatsNew_Click(object sender, RoutedEventArgs e)
    {
        Result = HelpResult.WhatsNew;
        Close();
    }

    /// <summary>Полная история изменений остаётся ссылкой на GitHub.</summary>
    private void OpenChangelog_Click(object sender, RoutedEventArgs e) => MainWindow.OpenExternalChangelog();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}

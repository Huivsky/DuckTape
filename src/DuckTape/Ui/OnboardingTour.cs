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

using System.Collections.Generic;

namespace DuckTape.Ui;

/// <summary>
/// Шаг обучения первого запуска: окно затемняется, целевой элемент обводится рамкой,
/// рядом появляется короткая карточка с пояснением. Target — имя элемента главного окна,
/// Center — карточка по центру без подсветки (приветствие и финал).
/// </summary>
public sealed record TourStep(
    string Title,
    string Body,
    string? Target = null,
    string? Pane = null,
    bool Center = false,
    bool ShowLanguage = false,
    bool ShowCheck = false);

/// <summary>Сценарий обучения: шаги идут по настоящему интерфейсу, без отдельного мастера.</summary>
public static class OnboardingTour
{
    public const string PaneTape = "tape";
    public const string PaneApps = "apps";
    public const string PaneSettings = "settings";

    public static readonly IReadOnlyList<TourStep> Steps = new TourStep[]
    {
        new("Знакомство",
            "Покажу главное за минуту: куда нажимать и что где лежит. Можно пропустить в любой момент.",
            Center: true, ShowLanguage: true),
        new("Включение",
            "Пока кнопка горит, утка слушает голосовой чат и приглушает музыку. Выключите — и музыка перестанет уступать голосу.",
            Target: "MasterSwitch", Pane: PaneTape),
        new("Лента",
            "Слева голос, справа музыка. Когда в чате говорят, утка опускает громкость и плавно возвращает её.",
            Target: "TapeCard", Pane: PaneTape),
        new("Источник голоса",
            "Здесь приложения, в которых вы говорите: Discord, игра или что-то ещё. Любое из них включает приглушение.",
            Target: "AppsSourcesCard", Pane: PaneApps),
        new("Что становится тише",
            "Музыка, браузеры и игры. Имя со звёздочкой ловит семейство приложений: opera* поймает opera_gx.",
            Target: "AppsTargetsCard", Pane: PaneApps),
        new("Уровень приглушения",
            "Насколько тише становится музыка во время разговора. Кнопка «Проверить» опускает громкость на пару секунд.",
            Target: "SettingsCardDuck", Pane: PaneSettings, ShowCheck: true),
        new("Справка",
            "Кнопка «?» в заголовке панели открывает «Как это работает» со схемами. Она есть на «Ленте», в «Приложениях» и в «Настройках».",
            Target: "SettingsHelpBtn", Pane: PaneSettings),
        new("Готово",
            "Настройки можно менять в любой момент. DuckTape живёт в трее: нажмите на утку, чтобы открыть окно.",
            Center: true)
    };

    public static int Count => Steps.Count;
    public static int LastStep => Steps.Count - 1;
}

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
using System.Linq;

namespace DuckTape.Ui;

/// <summary>Действие, которое пользователь должен выполнить в интерфейсе, чтобы перейти к следующему шагу.</summary>
public enum TourAction
{
    None,
    TogglePower,
    AdjustLevel,
    OpenSources,
    OpenTargets,
    TestDuck,
    OpenHelp
}

/// <summary>
/// Шаг обучения первого запуска: окно затемняется, целевой элемент обводится рамкой,
/// рядом появляется короткая карточка с пояснением и просьбой выполнить действие.
/// Center — карточка по центру без подсветки (приветствие, выбор раздела и итог).
/// </summary>
public sealed record TourStep(
    string Title,
    string Body,
    string? Pane = null,
    string? Target = null,
    TourAction Action = TourAction.None,
    bool Center = false,
    bool ShowLanguage = false,
    bool ShowCheck = false);

/// <summary>Раздел обучения: шаги показываются только после того, как пользователь открыл его вкладку.</summary>
public sealed record TourCategory(string Pane, string Title, IReadOnlyList<TourStep> Steps);

/// <summary>Сценарий обучения: шаги идут по настоящему интерфейсу, без отдельного мастера.</summary>
public static class OnboardingTour
{
    public const string PaneTape = "tape";
    public const string PaneApps = "apps";
    public const string PaneSettings = "settings";

    public static readonly TourStep Welcome = new(
        "Знакомство",
        "Обучение идёт по разделам: шаги появятся, когда вы откроете нужную вкладку. Каждый шаг — короткое пояснение и действие в интерфейсе. Кнопка «Пропустить» пропускает один шаг, а если обучение уже пройдено — нажмите «Я уже проходил обучение».",
        Center: true, ShowLanguage: true);

    public static readonly TourStep Choose = new(
        "Разделы обучения",
        "Шаги идут по разделам и появляются только после того, как вы откроете вкладку. Откройте: {0}.",
        Center: true);

    public static readonly TourStep Done = new(
        "Готово",
        "Настройки можно менять в любой момент. DuckTape живёт в трее: нажмите на утку, чтобы открыть окно.",
        Center: true);

    public static readonly IReadOnlyList<TourCategory> Categories = new TourCategory[]
    {
        new(PaneTape, "Лента", new TourStep[]
        {
            new("Включение",
                "Нажмите на переключатель питания. Пока он включён, утка слушает голосовой чат и приглушает музыку; выключите — и музыка перестанет уступать голосу.",
                PaneTape, "MasterSwitch", TourAction.TogglePower),
            new("Лента",
                "Слева голос, справа музыка. Потяните ползунок DUCK LEVEL — он задаёт, насколько тихой станет музыка во время разговора.",
                PaneTape, "TapeCard", TourAction.AdjustLevel)
        }),
        new(PaneApps, "Приложения", new TourStep[]
        {
            new("Источник голоса",
                "Здесь приложения, в которых вы говорите: Discord, игра или что-то ещё. Нажмите «Выбрать источники», чтобы проверить или изменить список.",
                PaneApps, "AppsSourcesCard", TourAction.OpenSources),
            new("Что становится тише",
                "Музыка, браузеры и игры. Имя со звёздочкой ловит семейство приложений: opera* поймает opera_gx. Нажмите «Добавить приложение», чтобы выбрать цель.",
                PaneApps, "AppsTargetsCard", TourAction.OpenTargets)
        }),
        new(PaneSettings, "Настройки", new TourStep[]
        {
            new("Уровень приглушения",
                "Потяните ползунок «Насколько тише»: так задаётся громкость целей во время разговора. Значение сохраняется сразу.",
                PaneSettings, "SettingsCardDuck", TourAction.AdjustLevel),
            new("Проверка",
                "Нажмите «Проверить на пару секунд» — громкость целей опустится на две секунды, а затем вернётся. Так слышно, как работает приглушение.",
                PaneSettings, "SettingsCardDuck", TourAction.TestDuck, ShowCheck: true),
            new("Справка",
                "Нажмите на «?» в заголовке «Настроек» — откроется «Как это работает» со схемами. Кнопка «?» есть на «Ленте», в «Приложениях» и в «Настройках».",
                PaneSettings, "SettingsHelpBtn", TourAction.OpenHelp)
        })
    };

    public static readonly IReadOnlyList<TourStep> Steps =
        Categories.SelectMany(category => category.Steps).ToList();

    public static int Count => Steps.Count;
    public static int LastStep => Steps.Count - 1;

    public static TourCategory? CategoryForPane(string? pane) =>
        Categories.FirstOrDefault(category => string.Equals(category.Pane, pane, System.StringComparison.OrdinalIgnoreCase));
}

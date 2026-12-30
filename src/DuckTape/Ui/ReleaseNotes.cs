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

namespace DuckTape.Ui;

/// <summary>Заметки к версии для встроенного окна «Что нового». Точки — ключи словаря Loc.</summary>
public sealed record ReleaseNote(string Version, string Date, IReadOnlyList<string> Points);

/// <summary>
/// Встроенная история версий и выбор обновлений для показа. Чистые функции:
/// сравнение версий, пропущенные версии и отметка «уже видел» проверяются smoke-тестом.
/// </summary>
public static class ReleaseNotes
{
    public static readonly IReadOnlyList<ReleaseNote> All = new[]
    {
        new ReleaseNote("0.7.4", "30.12.2026", new[]
        {
            "Установщик и удаление стали безопаснее: в чужой папке установка не перезаписывает файлы, а удаление убирает только файлы DuckTape из манифеста установки.",
            "Повреждённый settings.json больше не мешает запуску: рядом сохраняется копия, а DuckTape стартует со значениями по умолчанию.",
            "Обновления защищены подписью: DuckTape принимает update.json только с проверенной подписью и скачивает установщик только из релиза этого репозитория.",
            "Громкость привязана к стабильному идентификатору аудиосессии, поэтому несколько сессий одного приложения больше не путаются между собой.",
            "Исходная громкость сохраняется до фактического восстановления: она не теряется после перезапуска приложения, смены устройства или сбоя."
        }),
        new ReleaseNote("0.7.3", "29.12.2026", new[]
        {
            "Меню в системном трее переделано: аккуратная тёмная панель, понятные пункты «Включить» / «Выключить», ручное приглушение с возвратом громкости и подменю профилей.",
            "В шапке меню трея теперь видны состояние и активный профиль, а подсказка иконки называет состояние словами.",
            "Исправлена неполная отрисовка окна после показа из трея: интерфейс сразу перерисовывается целиком."
        }),
        new ReleaseNote("0.7.2", "28.12.2026", new[]
        {
            "В «Настройках» и окне «Что нового» появилась ссылка «Оставить отзыв», а на «Ленте» после 10 минут работы и 15 секунд открытого окна показывается плашка с приглашением заполнить короткую Google Форму.",
            "Плашка не появляется сразу при запуске, показывается даже при выключенном DuckTape или подозрении на эхо и скрывается навсегда кнопкой «Потом».",
            "Форма занимает около минуты: 9 вопросов о версии, установке, приглушении и впечатлениях."
        }),
        new ReleaseNote("0.7.1", "28.12.2026", new[]
        {
            "Установка из Scoop, WinGet и Chocolatey больше не самообновляется в обход пакетного менеджера: обновление выполняется командой менеджера.",
            "Установщик стал примерно на 69 МБ меньше: single-file сборки DuckTape и установщика сжимаются.",
            "Эхо музыки больше не попадает в звукограмму источников: фильтр эха скрывает из неё фоновый сигнал голосового приложения."
        }),
        new ReleaseNote("0.7.0", "23.12.2026", new[]
        {
            "Автообновление перезапускает DuckTape тихо в трее: окно не открывается само, а «Что нового» появляется при первом открытии главного окна.",
            "При ручном обновлении кнопкой «Обновить» DuckTape сразу открывает главное окно и показывает «Что нового».",
            "Громкость перед выходом и обновлением возвращается плавно: приглушение и предел громкости отпускаются постепенно, без резкого скачка.",
            "DuckTape открыт под лицензией GPL-3.0-or-later: исходники доступны всем, а сборки можно свободно проверять и обсуждать."
        }),
        new ReleaseNote("0.6.4", "22.12.2026", new[]
        {
            "Карточка «Обновления» стала чище: версия в плашке, статус отдельной строкой, переключатели в колонку.",
            "«Что нового» — тихая ссылка слева, компактные кнопки проверки и обновления — справа.",
            "Предел громкости при смене профиля меняется плавно: звук больше не скачет мгновенно, в том числе во время разговора.",
            "Карточка «Обновления» в узком окне больше не растягивается по высоте.",
            "Свои уровни, пределы и переключатели приложений теперь сохраняются и в встроенные («Игры», «Работа», «Ночь»), и в обычные профили."
        }),
        new ReleaseNote("0.6.3", "22.12.2026", new[]
        {
            "Карточка «Обновления» компактная: версия и статус расположены рядом с переключателями, кнопки проверки и обновления — в одной строке.",
            "Значки «Проверить сейчас» и «Обновить до …» исправлены: стрелка загрузки стала крупнее и ровнее.",
            "DuckTape сам скачивает update.json с GitHub Releases и хранит копию в папке данных на случай сбоя сети.",
            "Дата и размер установщика в окне обновления теперь на языке интерфейса."
        }),
        new ReleaseNote("0.6.2", "22.12.2026", new[]
        {
            "Окно обновления и карточка «Обновления» стали компактнее: утка-маскот рядом с версией и статусом, кнопки занимают всю ширину карточки.",
            "Имя duck.log в сообщении об ошибке проверки или загрузки обновления стало ссылкой: журнал открывается по нажатию.",
            "Ссылка есть в карточке «Обновления» в настройках и в окне обновления.",
            "Если открыть журнал не удалось, DuckTape показывает сообщение с причиной."
        }),
        new ReleaseNote("0.6.1", "22.12.2026", new[]
        {
            "Сборка DuckTape и установщика проходит без предупреждений компилятора.",
            "Проверка обновлений надёжнее определяет путь к однофайловой сборке DuckTape.",
            "Публикация релиза использует актуальные версии действий GitHub Actions."
        }),
        new ReleaseNote("0.6.0", "22.12.2026", new[]
        {
            "DuckTape может сам проверять обновления в GitHub Releases и показывать доступную версию в настройках, футере и меню трея.",
            "Обновление скачивается в фоне, проверяется по размеру и SHA-256 и устанавливается тихим установщиком с перезапуском DuckTape.",
            "Проверка обновлений и установка сразу после загрузки включаются в настройках и по умолчанию выключены; версию можно пропустить.",
            "Portable-сборка проверяет обновления и открывает страницу релиза, не заменяя запущенный файл.",
            "Заметки к версии приходят из манифеста обновления на русском и английском."
        }),
        new ReleaseNote("0.5.0", "21.12.2026", new[]
        {
            "Первый запуск ведёт по шагам обучения: нужные элементы обводятся янтарной рамкой, а действия нужно выполнить самому. Приветствие и шаги ведёт настоящая утка-маскот из левого нижнего угла.",
            "Если обучение открыто не на «Ленте», утка сначала просит открыть её, а после раздела — перейти на следующую вкладку. Пропустить эти переходы нельзя.",
            "Справка «Как это работает» показывает векторные схемы и пояснения для открытой страницы без прокрутки. Из справки можно запустить обучение заново.",
            "Встроенное окно «Что нового» при обновлении и короткие подсказки на месте помогают заметить изменения и освоить разделы. Закрытые подсказки можно вернуть.",
            "Раздел «Профили» виден только при включённых профилях и стоит над «Диагностикой», окно подстраивается под панель профилей, а язык «Как в системе» определяется по Windows."
        }),
        new ReleaseNote("0.4.0", "19.12.2026", new[]
        {
            "Горячие клавиши стали компактнее: действие и его значение — секунды, минуты или проценты — настраиваются в одном чипе.",
            "Профили «Игры», «Работа» и «Ночь» выбираются из одного действия «Профиль», а старые привязки переводятся сами.",
            "Предел громкости не даёт музыке и играм играть громче выбранного уровня — общего или своего у каждой цели.",
            "Фильтр эха работает с любым голосовым приложением и не даёт музыке приглушать саму себя.",
            "Первый запуск затемняет окно и по шагам обводит нужные элементы рамкой с коротким пояснением рядом. Справка «Как это работает» и подсказки помогают разобраться с первых минут."
        }),
        new ReleaseNote("0.3.0", "18.12.2026", new[]
        {
            "Новые действия горячих клавиш: профили, пауза на 5–30 минут, громкость тише и громче, предел громкости и другие.",
            "Новый установщик: обновление поверх прежней версии, выбор папки и тихий режим; настройки и профили сохраняются.",
            "Предел громкости ограничивает музыку и игры выбранным уровнем и возвращает исходную громкость при выключении.",
            "Фильтр эха не даёт DuckTape приглушать музыку из-за её эха в голосовом чате."
        }),
        new ReleaseNote("0.2.0", "13.12.2026", new[]
        {
            "Профили настроек: встроенные «Игры», «Работа», «Ночь» и свои сценарии.",
            "Живые осциллограммы источника и целей, выбор устройства вывода и список активных аудиосессий.",
            "Микрофонный режим, мягкий возврат после долгого разговора и уважение ручной громкости.",
            "Автозапуск с Windows, работа в трее и глобальные горячие клавиши."
        })
    };

    /// <summary>Версия из установщика или настроек: до четырёх числовых частей через точку.</summary>
    public static bool TryParse(string? value, out int[] parts)
    {
        parts = Array.Empty<int>();
        var text = (value ?? "").Trim().TrimStart('v', 'V');
        if (text.Length == 0) return false;
        var chunks = text.Split('.');
        if (chunks.Length is < 1 or > 4) return false;
        var result = new int[chunks.Length];
        for (var i = 0; i < chunks.Length; i++)
            if (!int.TryParse(chunks[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out result[i]))
                return false;
        parts = result;
        return true;
    }

    public static int CompareVersions(string? left, string? right)
    {
        if (!TryParse(left, out var a) || !TryParse(right, out var b)) return 0;
        var length = Math.Max(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return 0;
    }

    /// <summary>
    /// Самая старая известная установленная версия: из подсказки установщика, прошлого запуска
    /// и просмотренного «Что нового». По ней видны все непросмотренные версии, даже если тихий
    /// запуск уже записал LastRunVersion. null означает чистую установку без прошлой версии.
    /// </summary>
    public static string? OldestKnownVersion(string? installerVersion, string? lastRunVersion, string? seenVersion)
    {
        string? oldest = null;
        foreach (var raw in new[] { installerVersion, lastRunVersion, seenVersion })
        {
            var version = (raw ?? "").Trim();
            if (version.Length == 0 || !TryParse(version, out _)) continue;
            if (oldest == null || CompareVersions(version, oldest) < 0) oldest = version;
        }
        return oldest;
    }

    /// <summary>Идёт ли обновление с более старой установленной версии на текущую.</summary>
    public static bool IsUpdate(string? previousVersion, string currentVersion)
    {
        if (!TryParse(previousVersion, out _) || !TryParse(currentVersion, out _)) return false;
        return CompareVersions(previousVersion, currentVersion) < 0;
    }

    /// <summary>
    /// Версии новее установленной у пользователя и не новее текущей, от новых к старым.
    /// Пустая или неизвестная прошлая версия ничего не показывает: чистая установка без «Что нового».
    /// </summary>
    public static IReadOnlyList<ReleaseNote> UpdatesSince(string? previousVersion, string currentVersion)
    {
        if (!TryParse(previousVersion, out _) || !TryParse(currentVersion, out _)) return Array.Empty<ReleaseNote>();
        if (CompareVersions(previousVersion, currentVersion) >= 0) return Array.Empty<ReleaseNote>();
        return All
            .Where(note => TryParse(note.Version, out _) &&
                           CompareVersions(note.Version, previousVersion) > 0 &&
                           CompareVersions(note.Version, currentVersion) <= 0)
            .OrderByDescending(note => note, Comparer<ReleaseNote>.Create((x, y) => CompareVersions(x.Version, y.Version)))
            .ToList();
    }

    /// <summary>Есть ли ещё не просмотренные заметки до текущей версии (пора показать «Что нового»).</summary>
    public static bool HasUnseen(string? seenVersion, string currentVersion)
    {
        if (!TryParse(currentVersion, out _) || !TryParse(seenVersion, out _))
            return string.IsNullOrWhiteSpace(seenVersion) &&
                   UpdatesSince("0.0.0", currentVersion).Count > 0;
        return CompareVersions(seenVersion, currentVersion) < 0 &&
               UpdatesSince(seenVersion, currentVersion).Count > 0;
    }
}

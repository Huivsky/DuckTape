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
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DuckTape.Ui;

/// <summary>
/// Локализация. Ключом служит русская строка (исходный язык интерфейса), значением является английский перевод.
/// Русский возвращает ключ как есть, поэтому отсутствующий перевод никогда не ломает UI.
/// XAML не размечается вручную: <see cref="TranslateTree"/> обходит окно и переводит
/// Text / Content / ToolTip / Header / Title, запоминая исходную русскую строку элемента.
/// </summary>
public static class Loc
{
    public const string Russian = "ru";
    public const string English = "en";

    public static string Language { get; private set; } = Russian;
    public static bool IsEnglish => Language == English;

    public static event Action? LanguageChanged;

    /// <summary>"auto" → язык Windows: русский/украинский/белорусский/казахский → ru, остальное → en.</summary>
    public static string Resolve(string? setting)
    {
        if (string.Equals(setting, English, StringComparison.OrdinalIgnoreCase)) return English;
        if (string.Equals(setting, Russian, StringComparison.OrdinalIgnoreCase)) return Russian;
        var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return ui is "ru" or "uk" or "be" or "kk" ? Russian : English;
    }

    public static void SetLanguage(string? setting)
    {
        var lang = Resolve(setting);
        if (lang == Language) return;
        Language = lang;
        LanguageChanged?.Invoke();
    }

    public static string T(string? ru)
    {
        if (string.IsNullOrEmpty(ru)) return ru ?? "";
        if (!IsEnglish) return ru;
        return En.TryGetValue(ru, out var en) ? en : ru;
    }

    public static string F(string ru, params object[] args) => string.Format(CultureInfo.InvariantCulture, T(ru), args);

    /// <summary>Подпись профиля. Сам идентификатор профиля в settings.json остаётся русским.</summary>
    public static string Profile(string id) => T(id);

    // ─────────── перевод дерева XAML ───────────

    private static readonly DependencyProperty SourceTextProperty = DependencyProperty.RegisterAttached(
        "SourceText", typeof(string), typeof(Loc), new PropertyMetadata(null));
    private static readonly DependencyProperty SourceContentProperty = DependencyProperty.RegisterAttached(
        "SourceContent", typeof(string), typeof(Loc), new PropertyMetadata(null));
    private static readonly DependencyProperty SourceToolTipProperty = DependencyProperty.RegisterAttached(
        "SourceToolTip", typeof(string), typeof(Loc), new PropertyMetadata(null));
    private static readonly DependencyProperty SourceTitleProperty = DependencyProperty.RegisterAttached(
        "SourceTitle", typeof(string), typeof(Loc), new PropertyMetadata(null));

    /// <summary>
    /// Переводит статический текст окна. Вызывать после InitializeComponent и после смены языка.
    /// Элементы, текст которых код меняет динамически (x:Name с подписью статуса), код
    /// перезаписывает сам через <see cref="T"/>, обход их не трогает, если строка не из словаря.
    /// </summary>
    public static void TranslateTree(DependencyObject root)
    {
        if (root == null) return;
        Visit(root, new HashSet<DependencyObject>());
    }

    private static void Visit(DependencyObject node, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(node)) return;

        switch (node)
        {
            case Window w:
                Swap(w, SourceTitleProperty, () => w.Title, v => w.Title = v);
                break;
            case TextBlock tb when tb.Inlines.Count <= 1:
                Swap(tb, SourceTextProperty, () => tb.Text, v => tb.Text = v);
                break;
            case HeaderedContentControl hc when hc.Header is string:
                Swap(hc, SourceTitleProperty, () => (string)hc.Header, v => hc.Header = v);
                break;
        }

        if (node is ContentControl cc && cc.Content is string && node is not Window)
            Swap(cc, SourceContentProperty, () => (string)cc.Content, v => cc.Content = v);

        if (node is FrameworkElement fe && fe.ToolTip is string)
            Swap(fe, SourceToolTipProperty, () => (string)fe.ToolTip, v => fe.ToolTip = v);

        // Логическое дерево видит свёрнутые панели и элементы, ещё не прошедшие шаблон.
        foreach (var child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject d) Visit(d, seen);

        if (node is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) Visit(VisualTreeHelper.GetChild(node, i), seen);
        }
    }

    private static void Swap(DependencyObject d, DependencyProperty store, Func<string?> get, Action<string> set)
    {
        var current = get();
        if (string.IsNullOrEmpty(current)) return;
        var source = (string?)d.GetValue(store);

        // Текст не менялся кодом с прошлого перевода, если он равен русскому оригиналу или его переводу.
        var untouched = source != null && (current == source || (En.TryGetValue(source, out var en) && current == en));
        if (!untouched)
        {
            // Код поставил новую строку (или первый проход): берём её как оригинал, только если она из словаря.
            if (!En.ContainsKey(current)) return;
            source = current;
            d.SetValue(store, source);
        }

        var target = T(source);
        if (current != target) set(target);
    }

    // ─────────── словарь RU → EN ───────────

    private static readonly Dictionary<string, string> En = new(StringComparer.Ordinal)
    {
        // окно и навигация
        ["Эта утка держит твою музыку потише"] = "This duck keeps your music down",
        ["Свернуть"] = "Minimize",
        ["В трей"] = "To tray",
        ["Лента"] = "Tape",
        ["Приложения"] = "Apps",
        ["Настройки"] = "Settings",
        ["Включить или выключить DuckTape"] = "Turn DuckTape on or off",
        ["Работает"] = "Running",
        ["Выключен"] = "Off",
        ["Выключить"] = "Turn off",

        // маскот
        ["Утка слушает"] = "Duck is listening",
        ["Утка нырнула"] = "Duck dived",
        ["Утка спит"] = "Duck is asleep",
        ["Утка отдыхает"] = "Duck is resting",
        ["Утка растеряна"] = "Duck is confused",
        ["Утка ждёт"] = "Duck is waiting",
        ["Discord найден · тихо"] = "Discord found · quiet",
        ["пауза"] = "paused",
        ["DuckTape выключен"] = "DuckTape is off",
        ["Музыка не приглушается, пока его не включить."] = "Music is not ducked until you turn it on.",
        ["Сначала добавьте приложения со звуком: без них приглушать нечего."] = "Add sound apps first: there is nothing to duck yet.",
        ["Включить"] = "Turn on",
        ["Музыка будто глушит сама себя. Включить фильтр эха?"] = "Music seems to be ducking itself. Turn on the echo filter?",
        ["Не сейчас"] = "Not now",
        ["фильтр эха включён"] = "echo filter enabled",
        ["источник · не приглушается"] = "source · not ducked",
        ["источник голоса · не приглушается"] = "voice source · not ducked",
        ["Это приложение является источником голоса, поэтому DuckTape его не приглушает."] = "This app is a voice source, so DuckTape does not duck it.",
        ["Это приложение уже выбрано источником голоса. Уберите его из источников или выберите другое приложение для приглушения."] = "This app is already a voice source. Remove it from sources or choose another app to duck.",
        ["Все звучащие приложения уже являются источниками голоса, поэтому их нельзя выбрать целью."] = "Every sounding app is already a voice source, so none can be a target.",
        ["Громкость целей во время разговора."] = "Target volume while someone talks.",
        ["Порог срабатывания, а не громкость приглушения."] = "The trigger threshold, not the duck volume.",
        ["нет устройства вывода"] = "no output device",
        [" не найдены"] = " not found",
        [" не найден"] = " not found",
        ["музыка тише"] = "music is lower",
        [" · тихо"] = " · quiet",

        // лента
        ["Звуковая лента"] = "Sound tape",
        ["Голос слева, музыка справа. Между ними работает DuckTape."] = "Voice on the left, music on the right. DuckTape works in between.",
        ["источник голоса"] = "voice source",
        [" источника голоса"] = " voice sources",
        ["Источник"] = "Source",
        ["Не выбран"] = "Not selected",
        ["любой из них включает приглушение"] = "any of them triggers ducking",
        ["Выбрать"] = "Choose",
        ["Сигнал"] = "Signal",
        ["порог 4%"] = "threshold 4%",
        ["порог "] = "threshold ",
        ["громкость целей во время разговора"] = "target volume while someone talks",
        ["Цели"] = "Targets",
        ["цель"] = "target",
        ["цели"] = "targets",
        ["целей"] = "targets",
        ["Нет выбранных целей"] = "No targets selected",
        ["Все цели выключены"] = "All targets disabled",
        ["Нет запущенных целей"] = "No targets running",
        ["Пики голоса за последние секунды. Пунктир обозначает порог: когда голос выше него, цели приглушаются. Пунктир можно тянуть мышью."] = "Voice peaks over the last few seconds. The dashed line shows the threshold: when the voice goes above it, targets get ducked. Drag the dashed line to change it.",
        ["Пики целей за последние секунды. Пунктир во время приглушения показывает, до какой громкости они убавлены"] = "Target peaks over the last few seconds. While ducking, the dashed line shows how far they are turned down",
        ["Вернуть звук"] = "Restore sound",
        ["Немедленно восстановить исходную громкость всех приложений"] = "Restore the original volume of all apps right now",
        ["громкость возвращена"] = "volume restored",
        ["Список"] = "List",
        ["Громкость"] = "Volume",
        ["цель 20%"] = "target 20%",
        ["Чувствительность к голосу"] = "Voice sensitivity",
        ["Очень чувствительно"] = "Very sensitive",
        ["Обычная"] = "Normal",
        ["Спокойная"] = "Relaxed",
        ["Только громкий голос"] = "Loud voice only",
        ["Как быстро"] = "How fast",
        ["Быстро"] = "Fast",
        ["Обычно"] = "Normal",
        ["Мягко"] = "Soft",
        ["Вернуть музыку через"] = "Bring music back after",
        ["Сразу"] = "At once",
        ["0,5 с"] = "0.5 s",
        ["1 с"] = "1 s",
        ["2 с"] = "2 s",
        ["Автозапуск вместе с Windows"] = "Start with Windows",
        ["Что становится тише"] = "What gets quieter",
        ["Добавить приложение"] = "Add app",
        ["до "] = "to ",

        // приложения
        ["Кого слушаем и кого делаем тише."] = "Who we listen to and who we make quieter.",
        ["Источники голоса"] = "Voice sources",
        ["Когда звук идёт из любого выбранного приложения, утка ныряет."] = "When any selected app plays sound, the duck dives.",
        ["Discord.exe · источник"] = "Discord.exe · source",
        [".exe · источник"] = ".exe · source",
        ["Выбрать источники"] = "Choose sources",
        ["Можно задать свой уровень для приложения. По умолчанию используется общий duck level."] = "You can set a custom level per app. By default the shared duck level is used.",
        ["Имя без * совпадает точно. * заменяет любой кусок: opera* поймает opera_gx, *browser* поймает любой Browser."] = "A name without * matches exactly. * stands for any part: opera* catches opera_gx, *browser* catches any Browser.",
        ["Указать имя процесса…"] = "Enter process name…",
        ["Предлагать новые приложения со звуком"] = "Suggest new apps that play sound",
        ["Плееры и браузеры: на «Ленте» появится вопрос «Добавить?». Игры и системные звуки не предлагаются"] = "Players and browsers: Tape will ask “Add?”. Games and system sounds are not suggested",
        ["Добавить {0} в цели?"] = "Add {0} to targets?",
        ["Не добавлять"] = "Don't add",
        ["Добавить"] = "Add",
        ["Сейчас звучат"] = "Playing now",
        ["Аудиосессии, которые Windows видит прямо сейчас. Под каждой указано совпавшее правило; кликните свободную сессию, чтобы добавить."] = "Audio sessions Windows sees right now. Each shows the matching rule; click a free session to add it.",
        ["Пока ничего не выбрано."] = "Nothing selected yet.",
        ["не играет"] = "not playing",
        ["совпало: {0}.exe · играет · {1:0}%"] = "matched: {0}.exe · playing · {1:0}%",
        ["совпало: {0}.exe + ещё {1} · {2:0}%"] = "matched: {0}.exe + {1} more · {2:0}%",
        ["шаблон · сейчас совпадений нет"] = "pattern · no matches right now",
        [".exe · не запущено"] = ".exe · not running",
        ["Свой уровень громкости, %"] = "Custom volume level, %",
        ["Любое значение; круглые притягиваются · Shift отключает притяжение"] = "Any value; round ones snap · hold Shift to disable snapping",
        ["Предел громкости"] = "Volume limit",
        ["Не давать музыке играть громче заданного уровня."] = "Never let music play louder than the set level.",
        ["Общий предел громкости"] = "Shared volume limit",
        ["Максимальная громкость целей. Свой предел цели важнее общего."] = "Maximum target volume. A target's own limit takes priority over the shared one.",
        ["Свой предел громкости, %"] = "Custom volume limit, %",
        ["Предел"] = "Limit",
        ["Уровень"] = "Level",
        ["Вернуть общий предел"] = "Back to the shared limit",
        ["Общий уровень приглушения"] = "Shared duck level",
        ["Подобрать порог автоматически"] = "Find the threshold automatically",
        ["5 с тишины и 5 с голоса на «Ленте»: порог подберётся сам."] = "5 s of silence and 5 s of voice in Tape: the threshold is set for you.",
        ["Шаг 1 из 2: тишина"] = "Step 1 of 2: silence",
        ["Шаг 2 из 2: голос"] = "Step 2 of 2: voice",
        ["Пусть никто не говорит ещё {0} с."] = "Keep quiet for {0} more s.",
        ["Говори сам или дождись собеседника ещё {0} с."] = "Speak, or let someone talk, for {0} more s.",
        ["Не получилось подобрать порог"] = "Couldn't find a threshold",
        ["Голос почти не громче тишины (тишина {0:0.#}%, голос {1:0.#}%). Говори громче или проверь источник."] = "The voice is barely louder than silence (silence {0:0.#}%, voice {1:0.#}%). Speak louder or check the source.",
        ["Нет сигнала от источника. Проверь, что выбран нужный источник, и не сворачивай окно во время замера."] = "No signal from the source. Check that the right source is selected and keep the window open while measuring.",
        ["Порог {0}% установлен"] = "Threshold set to {0}%",
        ["Тишина до {0:0.#}%, голос около {1:0.#}%. Пунктир на графике показывает новый порог."] = "Silence up to {0:0.#}%, voice around {1:0.#}%. The dashed line on the graph shows the new threshold.",
        ["Вернуть общий уровень"] = "Back to the shared level",
        ["Убрать из списка"] = "Remove from list",
        ["Сейчас никто не играет."] = "Nothing is playing right now.",
        ["источник"] = "source",
        ["в целях ("] = "in targets (",
        ["в целях"] = "in targets",
        ["+ в цели"] = "+ to targets",

        // настройки
        ["Приглушение"] = "Ducking",
        ["Насколько тише"] = "How much quieter",
        ["до 20%"] = "to 20%",
        ["Громкость целей во время разговора. При 20% слышно, что играет, но это не мешает."] = "Target volume during a conversation. At 20% you can hear them, but they don't get in the way.",
        ["Быстро: музыка уходит за 70 мс, возвращается за 220 мс."] = "Fast: music fades out in 70 ms and comes back in 220 ms.",
        ["Обычно: музыка уходит за 120 мс, возвращается за 450 мс."] = "Normal: music fades out in 120 ms and comes back in 450 ms.",
        ["Мягко: музыка уходит за 220 мс, возвращается за 1100 мс."] = "Soft: music fades out in 220 ms and comes back in 1100 ms.",
        ["Учитывать микрофон вместе с источниками"] = "Include my microphone along with sources",
        ["К сигналу из приложений голосового чата добавляется ваш микрофон"] = "Your microphone is added to the signal from voice chat apps",
        ["Приглушать только по моему микрофону"] = "Duck only from my microphone",
        ["Не учитывать звук из приложений, только микрофон"] = "Ignore app sound: microphone only",
        ["Учитывать микрофон"] = "Include microphone",
        ["Горячие клавиши"] = "Hotkeys",
        ["Работают во всей системе, даже когда окно спрятано в трей. Одна клавиша может выполнять несколько действий по порядку."] = "They work system-wide, even when the window is hidden in the tray. One hotkey can run several actions in order.",
        ["Добавить горячую клавишу"] = "Add hotkey",
        ["Пока нет ни одной горячей клавиши."] = "No hotkeys yet.",
        ["Добавить стандартные"] = "Add defaults",
        ["Ctrl+Alt+P ставит паузу, Ctrl+Alt+D приглушает сейчас. Уже назначенные клавиши не меняются."] = "Ctrl+Alt+P pauses, Ctrl+Alt+D ducks now. Existing hotkeys are not changed.",
        ["Приглушить по кнопке на"] = "Duck by button for",
        ["Сколько секунд держится принудительное приглушение из трея, меню и горячей клавиши. 0 означает работу до ручного возврата громкости."] = "How many seconds the manual duck from the tray, menu, and hotkey lasts. 0 means it lasts until volume is restored manually.",
        ["Нажмите сочетание… Esc отменяет"] = "Press a combo… Esc to cancel",
        ["Отменить запись"] = "Stop recording",
        ["Записать новое сочетание"] = "Record a new combo",
        ["Изменить"] = "Change",
        ["Включено"] = "Enabled",
        ["Удалить горячую клавишу"] = "Delete hotkey",
        ["Добавить действие"] = "Add action",
        ["Убрать действие"] = "Remove action",
        ["Добавьте хотя бы одно действие, иначе клавиша ничего не делает."] = "Add at least one action, otherwise the hotkey does nothing.",
        ["Нужна клавиша с Ctrl, Alt, Shift или Win. Esc отменяет"] = "Use Ctrl, Alt, Shift or Win with a key. Esc to cancel",
        [" уже назначено другой клавише. Esc отменяет"] = " is already used by another hotkey. Esc to cancel",
        ["Занята системой или другой программой"] = "Taken by Windows or another program",
        ["Нужна клавиша с Ctrl, Alt, Shift или Win"] = "Needs Ctrl, Alt, Shift or Win with a key",
        ["Такое сочетание уже есть выше"] = "This combo is already used above",
        ["Пауза / продолжить"] = "Pause / resume",
        ["Приглушить"] = "Duck",
        ["Приглушить сейчас"] = "Duck now",
        ["DuckTape вкл/выкл"] = "DuckTape on/off",
        ["Следующий профиль"] = "Next profile",
        ["Только микрофон"] = "Microphone only",
        ["Тише"] = "Quieter",
        ["Громче"] = "Louder",
        ["Открыть / скрыть окно"] = "Open / hide window",
        ["Пауза"] = "Pause",
        ["на"] = "for",
        ["до отмены"] = "until canceled",
        ["с"] = "s",
        ["мин"] = "min",
        ["Задать своё значение"] = "Set a custom value",
        ["Колесо мыши или стрелки меняют значение. Shift задаёт шаг 10."] = "Mouse wheel or arrow keys change the value. Shift for steps of 10.",
        ["Сбросить ручные изменения"] = "Reset manual changes",
        ["Вид уровня: до / на"] = "Level display: to / by",
        ["Вернуть громкость"] = "Restore volume",
        ["Открыть DuckTape"] = "Open DuckTape",
        ["Удалить"] = "Delete",
        ["Стартовать свёрнутым в трей"] = "Start minimized to tray",
        ["Закрывать в трей вместо выхода"] = "Close to tray instead of exiting",
        ["Язык интерфейса"] = "Interface language",
        ["Как в системе"] = "Same as system",
        ["Интерфейс и запуск"] = "Interface and startup",
        [" мс"] = " ms",
        ["выкл"] = "off",
        ["Фильтр щелчков: звуки короче этого времени не считаются голосом."] = "Click filter: sounds shorter than this are not treated as voice.",
        ["Диагностика"] = "Diagnostics",
        ["Устройство: не выбрано"] = "Device: not selected",
        ["Устройство: "] = "Device: ",
        ["Открыть папку настроек"] = "Open settings folder",
        ["Открыть duck.log с ошибками и событиями DuckTape"] = "Open duck.log with DuckTape errors and events",
        ["Открыть лог"] = "Open log",
        ["Сбросить настройки"] = "Reset settings",
        ["Вернуть все настройки к значениям по умолчанию?"] = "Reset all settings to their defaults?",
        ["Не удалось изменить автозапуск. Подробности записаны в duck.log в папке настроек."] = "Couldn't change autostart. Details are in duck.log in the settings folder.",
        ["Не удалось вернуть громкость. Подробности записаны в duck.log."] = "Couldn't restore the volume. Details are in duck.log.",
        ["Не удалось открыть папку настроек. Подробности записаны в duck.log."] = "Couldn't open the settings folder. Details are in duck.log.",
        ["Не удалось открыть duck.log: "] = "Couldn't open duck.log: ",

        // quick panel
        ["Главные параметры без лишних чисел"] = "Key settings without extra numbers",
        ["Закрыть"] = "Close",
        ["Порог задаётся пунктиром на графике голоса. Тихая речь часто не доходит до 20%, тогда снизьте порог."] = "The threshold is the dashed line on the voice graph. Quiet speech often stays below 20%, so lower the threshold then.",
        ["Предлагать новые цели"] = "Suggest new targets",

        // окно выбора
        ["Выбор приложения"] = "Choose an app",
        ["Откуда слушать голос?"] = "Where should we listen for voice?",
        ["Когда отсюда идёт звук, DuckTape приглушает музыку."] = "When sound comes from here, DuckTape lowers the music.",
        ["Отметьте одно или несколько приложений. Любое из них приглушит музыку."] = "Select one or more apps. Any of them will lower the music.",
        ["Клик по приложению включает или выключает его как источник."] = "Click an app to toggle it as a source.",
        ["Что делать тише?"] = "What should get quieter?",
        ["Выбранное приложение будет приглушаться во время разговора."] = "The selected app will be lowered during conversations.",
        ["Совет: выбирайте из «Сейчас звучат», тогда имя процесса совпадёт точно."] = "Tip: pick from Playing now so the process name matches exactly.",
        ["Сейчас Windows не видит ни одной аудиосессии. Запустите приложение, и оно появится здесь."] = "Windows doesn't see any audio sessions right now. Start an app and it will show up here.",
        ["{0}.exe · сигнал {1:0}%"] = "{0}.exe · signal {1:0}%",
        [".exe · добавлено вручную"] = ".exe · added manually",
        ["Убрать источник"] = "Remove source",
        ["Добавить источник"] = "Add source",
        ["Выберите хотя бы один источник голоса."] = "Select at least one voice source.",
        ["Популярные"] = "Popular",
        ["Другое приложение"] = "Other app",
        ["Имя без * требует точного совпадения. * заменяет любой кусок имени, например opera*"] = "A name without * is an exact match. * stands for any part of the name, e.g. opera*",
        ["Например: Discord, Telegram, chrome, YandexMusic. .exe писать не нужно."] = "For example: Discord, Telegram, chrome, YandexMusic. No need to type .exe.",
        ["Можно отметить несколько приложений. Изменения сохраняются после кнопки «Готово»."] = "You can select several apps. Changes are saved when you click Done.",
        ["Совет: выбирайте приложение из списка. В ручном имени * заменяет любой кусок: opera* поймает opera_gx."] = "Tip: pick an app from the list. In a typed name * stands for any part: opera* catches opera_gx.",
        ["Отмена"] = "Cancel",
        ["Готово"] = "Done",
        ["голосовые каналы и звонки"] = "voice channels and calls",
        ["звонки и видеочаты"] = "calls and video chats",
        ["конференции"] = "meetings",
        ["звонки"] = "calls",
        ["музыка"] = "music",
        ["Яндекс Музыка"] = "Yandex Music",
        ["Яндекс Браузер"] = "Yandex Browser",
        ["плеер"] = "player",

        // трей и запуск
        ["Профиль"] = "Profile",
        ["Профиль: {0}"] = "Profile: {0}",
        ["Слушает"] = "Listening",
        ["Приглушает"] = "Ducking",
        ["Нет источника"] = "Source missing",
        ["Нет устройства"] = "No output device",
        ["DuckTape: слушает"] = "DuckTape: listening",
        ["DuckTape: приглушает"] = "DuckTape: ducking",
        ["DuckTape: пауза"] = "DuckTape: paused",
        ["DuckTape: выключен"] = "DuckTape: off",
        ["DuckTape: нет источника"] = "DuckTape: source missing",
        ["DuckTape: нет устройства"] = "DuckTape: no output device",
        ["Выбрать профиль"] = "Choose a profile",
        ["Игры"] = "Gaming",
        ["Работа"] = "Work",
        ["Ночь"] = "Night",
        ["Приглушить сейчас ({0} с)"] = "Duck now ({0} s)",
        ["Выход"] = "Exit",
        ["DuckTape не смог запуститься: "] = "DuckTape failed to start: ",
        ["DuckTape уже запущен. Он работает в трее."] = "DuckTape is already running. It's in the tray.",


        // настройки v4: разделы, профили, устройства
        [" мс."] = " ms.",
        [" п.п."] = " pp",
        [" с"] = " s",
        ["»?"] = "\"?",
        ["Введите имя профиля."] = "Enter a profile name.",
        ["Введите новое имя профиля."] = "Enter a new profile name.",
        ["Встроенный профиль"] = "Built-in profile",
        ["Не удалось прочитать файл профиля."] = "Could not read the profile file.",
        ["Не удалось сохранить файл профиля."] = "Could not save the profile file.",
        ["Обновить список устройств"] = "Refresh the device list",
        ["Первая реакция на голос: примерно "] = "First reaction to voice: about ",
        ["Профиль DuckTape (*.json)|*.json|Все файлы (*.*)|*.*"] = "DuckTape profile (*.json)|*.json|All files (*.*)|*.*",
        ["Профиль импортирован: "] = "Profile imported: ",
        ["Профиль переименован: "] = "Profile renamed: ",
        ["Профиль сохранён в файл: "] = "Profile saved to file: ",
        ["Профиль сохранён: "] = "Profile saved: ",
        ["Профиль удалён."] = "Profile deleted.",
        ["Сбросить к умолчанию"] = "Reset to default",
        ["Свой профиль"] = "Custom profile",
        ["Такой профиль уже есть."] = "Such a profile already exists.",
        ["Удалить профиль «"] = "Delete profile \"",
        ["Это имя встроенного профиля, выберите другое."] = "This is the name of a built-in profile; choose another.",
        ["Это не файл профиля DuckTape."] = "This is not a DuckTape profile file.",
        ["без задержки"] = "no delay",
        ["быстро"] = "fast",
        ["мгновенно"] = "instant",
        ["мягкий"] = "soft",
        ["обычная"] = "normal",
        ["обычный"] = "normal",
        ["строгий"] = "strict",
        ["очень мягко"] = "very soft",
        ["очень чувствительно"] = "very sensitive",
        ["плавно"] = "smooth",
        ["почти сразу"] = "almost at once",
        ["спокойная"] = "calm",
        ["сразу"] = "at once",
        ["только громкий голос"] = "only a loud voice",

        // настройки v4: разделы, профили, устройства
        ["на "] = "quieter by ",
        ["% тише"] = "% quieter",
        ["Показывать"] = "Show as",
        ["на 80% тише"] = "80% quieter",
        ["Открыть или спрятать окно"] = "Open or hide the window",
        ["Включить / выключить"] = "Turn on / off",
        ["Ничего не делать"] = "Do nothing",
        ["Устройство Windows по умолчанию"] = "Windows default device",
        ["Микрофон Windows по умолчанию"] = "Windows default microphone",
        ["Пропало устройство вывода. Проверьте наушники или колонки."] = "The output device went away. Check your headphones or speakers.",
        ["Приложение-источник не найдено. Проверьте, запущено ли оно."] = "Source app not found. Check that it is running.",
        ["Приглушение на паузе."] = "Ducking is paused.",
        ["DuckTape выключен."] = "DuckTape is off.",

        // settings v4 UI: sections and friendly names
        ["Скорость одним щелчком"] = "Speed presets",
        ["Распознавание голоса"] = "Voice detection",
        ["Первая реакция на голос: примерно 150 мс."] = "First reaction to voice: about 150 ms.",
        ["Первая реакция на голос: примерно "] = "First reaction to voice: about ",
        [" мс."] = " ms.",
        ["Возврат музыки"] = "Music return",
        ["Устройства"] = "Devices",
        ["Игровые цели"] = "Game targets",
        ["Обычные цели"] = "Regular targets",
        ["Неизвестная версия настроек. Файл не изменён."] = "Unsupported settings version. The file was not modified.",
        ["Файл настроек пуст или повреждён."] = "The settings file is empty or corrupted.",
        ["Профили"] = "Profiles",
        ["Профиль заменяет параметры приглушения, распознавания и возврата, а также запоминает свои уровни и пределы для приложений. Сценарий дополнительно помнит источники и может включаться сам, пока запущено нужное приложение. Встроенные «Игры», «Работа», «Ночь» можно изменить кнопкой «Сохранить» или удалить; переименовывать можно только свои профили. Профили переносятся файлом."] = "A profile replaces ducking, detection and return settings and remembers its own levels and limits for apps. A scenario also remembers sources and can turn on by itself while a chosen app is running. Built-in Gaming, Work and Night profiles can be changed with Save or deleted; only custom profiles can be renamed. Profiles can be transferred as a file.",
        ["изменён"] = "modified",
        ["Сценарий: параметры, источники и цели"] = "Scenario: settings, sources and targets",
        ["Профиль: параметры и приложения"] = "Profile: settings and apps",
        ["Включается сам, пока запущено {0}"] = "Turns on by itself while {0} is running",
        ["Параметры изменены после выбора. Нажмите на профиль, чтобы вернуть его значения, или сохраните изменения кнопкой «Сохранить»."] = "Settings were changed after choosing the profile. Click the profile to restore its values, or save the changes with Save.",
        ["Нельзя удалить единственный профиль."] = "The only profile cannot be deleted.",
        ["Вернуть встроенные"] = "Restore built-ins",
        ["Вернуть встроенные «Игры», «Работа», «Ночь» к значениям по умолчанию"] = "Restore built-in Gaming, Work and Night profiles to defaults",
        ["Вернуть встроенные профили «Игры», «Работа», «Ночь» к значениям по умолчанию? Их изменения и удаление будут сброшены."] = "Restore built-in Gaming, Work and Night profiles to defaults? Their changes and deletion will be reset.",
        ["Встроенные профили возвращены к значениям по умолчанию."] = "Built-in profiles are restored to defaults.",
        ["«{0}» включается сам, пока запущено {1}, а когда его закроют, возвращает прежние настройки."] = "“{0}” turns on by itself while {1} is running and restores the previous settings when it closes.",
        ["«{0}» включается только вручную. Можно выбрать приложение, пока запущено которое он будет включаться сам."] = "“{0}” is turned on only manually. You can pick an app that turns it on while it is running.",
        ["«{0}» будет включаться, пока запущено {1}."] = "“{0}” will turn on while {1} is running.",
        ["«{0}» теперь включается только вручную."] = "“{0}” is now turned on only manually.",
        ["Сценарий сохранён: "] = "Scenario saved: ",
        ["Запомнить источники голоса"] = "Remember voice sources",
        ["Приложения с их уровнями и пределами сохраняются в профиль всегда; переключатель добавит в сценарий ещё и источники"] = "Apps with their levels and limits are always saved in the profile; the switch also adds sources to make a scenario",
        ["Включать по приложению…"] = "Turn on with an app…",
        ["Только вручную"] = "Manual only",
        ["Когда включать профиль?"] = "When should the profile turn on?",
        ["Профиль включится, пока запущено выбранное приложение, и вернёт прежние настройки, когда его закроют."] = "The profile turns on while the chosen app is running and restores the previous settings when it closes.",
        ["Подойдёт любое приложение, даже беззвучное. Если его нет в списке, введите имя процесса."] = "Any app works, even a silent one. If it isn't listed, type its process name.",
        ["Приложение закрыто, возвращён профиль «{0}»."] = "App closed, back to profile “{0}”.",
        ["Запущено {0}: включён профиль «{1}»."] = "{0} started: profile “{1}” is on.",
        ["Имя своего профиля"] = "Custom profile name",
        ["Сохранить как профиль"] = "Save as profile",
        ["Переименовать"] = "Rename",
        ["Экспорт в файл…"] = "Export to file…",
        ["Импорт из файла…"] = "Import from file…",
        ["Никогда не приглушать"] = "Never duck",
        ["Эти приложения не становятся тише, даже если попали под правило цели (например, *browser*)."] = "These apps never get quieter, even when they match a target rule (for example, *browser*).",
        ["Русский"] = "Русский",
        ["Как подписывать уровень приглушения в интерфейсе."] = "How to display the ducking level in the interface.",
        ["Как быстро музыка затихает"] = "How quickly music fades down",
        ["Время плавного опускания громкости. Меньшие значения звучат резче, но быстрее."] = "Time used to lower the volume. Lower values react faster but sound sharper.",
        ["Как плавно музыка возвращается"] = "How smoothly music returns",
        ["Время плавного возврата громкости после разговора."] = "Time used to restore the volume after speech.",
        ["Порог задаётся пунктиром на графике голоса в «Ленте», его можно тянуть мышью. Чем ниже порог, тем на более тихую речь реагирует DuckTape; тихий голос часто не доходит до 20%."] = "The threshold is the dashed line on the voice graph in Tape; you can drag it. A lower threshold lets DuckTape react to quieter speech; a quiet voice often stays below 20%.",
        ["Игнорировать звуки короче"] = "Ignore sounds shorter than",
        ["Фильтр щелчков и уведомлений"] = "Click and notification filter",
        ["Доля времени со звуком за 0,7 с: отсекает редкие всплески Discord в пустом войсе. 0 означает, что функция выключена."] = "Share of audible time over 0.7 s; filters rare Discord spikes in an empty call. 0 disables it.",
        ["Фильтр эха"] = "Echo filter",
        ["Любое голосовое приложение может возвращать приглушённую музыку в свою сессию, и она может приниматься за голос. Фильтр не даёт музыке приглушаться самой от себя, независимо от выбранного источника."] = "Any voice app can feed ducked music back into its own session, where it can be mistaken for voice. The filter stops music from ducking itself, regardless of the selected source.",
        ["Поправка на эхо"] = "Echo allowance",
        ["Сколько пика музыки может просачиваться в голосовое приложение. Чем больше значение, тем строже фильтр, но тихая речь может не пройти. 0 означает, что функция выключена."] = "How much of the music peak may leak into the voice app. Higher means a stricter filter, but quiet speech may not pass. 0 disables it.",
        ["Что нового"] = "What's new",
        ["Открыть список изменений в браузере"] = "Open the changelog in your browser",
        ["Не удалось открыть список изменений. Подробности записаны в duck.log."] = "Couldn't open the changelog. Details are in duck.log.",
        ["Задержка первой фразы после тишины"] = "Delay before the first phrase after silence",
        ["Отсекает одиночные звуки входа/выхода Discord. При 0 музыка затихает сразу по первой фразе."] = "Filters isolated Discord join/leave sounds. At 0, music fades as soon as the first phrase is detected.",
        ["Сколько ждать тишины перед возвратом"] = "Silence before music returns",
        ["Базовая пауза после последней реплики, прежде чем вернуть музыку."] = "Base pause after the last phrase before restoring music.",
        ["Не возвращать музыку в паузах разговора"] = "Keep music down during conversation pauses",
        ["Пока разговор продолжается, короткие паузы между фразами не поднимают громкость."] = "While a conversation continues, short gaps between phrases do not raise the volume.",
        ["Максимальная добавка к паузе"] = "Maximum extra hold",
        ["Насколько дольше ждать тишины в разгар разговора, сверх базовой паузы."] = "Extra silence to wait during an active conversation, on top of the base pause.",
        ["Мягкий возврат после долгого разговора"] = "Softer return after a long conversation",
        ["После длинного разговора музыка возвращается медленнее, чтобы не было скачка."] = "After a long conversation, music returns more slowly to avoid a sudden jump.",
        ["Во сколько раз дольше возвращать"] = "Maximum return multiplier",
        ["Во сколько раз медленнее возврат после полноценного разговора."] = "Maximum return-time multiplier after a full conversation.",
        ["Не трогать громкость, если я поменял её сам"] = "Respect volume changes I make",
        ["Если во время приглушения вы подвинули ползунок приложения, DuckTape не будет его перезаписывать."] = "If you move an app's volume slider while it is ducked, DuckTape will not overwrite your change.",
        ["Порог ручного изменения"] = "Manual-change threshold",
        ["На сколько процентных пунктов надо сдвинуть громкость, чтобы считаться ручным изменением."] = "How many percentage points count as a manual volume change.",
        ["Уменьшить анимации"] = "Reduce motion",
        ["Меньше движения: без покачивания утки, каскадов списков и слайдов вкладок."] = "Less motion: no duck bobbing, staggered lists or page slides.",
        ["Сила пульса DUCK"] = "DUCK pulse strength",
        ["Насколько круг DUCK увеличивается в такт голосу. 0 отключает пульс."] = "How much the DUCK circle grows with speech. 0 disables the pulse.",
        ["Одиночный клик по иконке в трее"] = "Single click on the tray icon",
        ["Что делает один клик по утке в трее."] = "Action performed by one click on the tray duck.",
        ["Двойной клик по иконке в трее"] = "Double click on the tray icon",
        ["Что делает двойной клик по утке в трее."] = "Action performed by a double click on the tray duck.",
        ["Уведомление при ошибке"] = "Notify on errors",
        ["Показывать системное уведомление, если пропало устройство или движок не смог приглушить."] = "Show a system notification if a device disappears or ducking fails.",
        ["Уведомление при выключении"] = "Notify when disabled",
        ["Показывать уведомление, когда DuckTape выключают или ставят на паузу, например горячей клавишей."] = "Show a notification when DuckTape is disabled or paused, for example by a hotkey.",
        ["Устройство вывода"] = "Output device",
        ["Чьи аудиосессии приглушать. По умолчанию используется устройство Windows."] = "Audio sessions to duck. The Windows default device is used by default.",
        ["Микрофон"] = "Microphone",
        ["С какого микрофона брать сигнал, когда микрофон учитывается."] = "Microphone used when the microphone is included.",

        // settings v6 UI: разделы, поиск, панель профилей
        ["Поиск настроек"] = "Search settings",
        ["Ничего не найдено"] = "Nothing found",
        ["Расширенные · возврат"] = "Advanced · return",
        ["Расширенные · фильтр сигнала"] = "Advanced · signal filter",
        ["Приложения и правила"] = "Apps and rules",
        ["Использовать профили"] = "Use profiles",
        ["Выбор появится внизу окна. При отключении вернутся обычные настройки."] = "The picker appears at the bottom of the window. Turning it off brings back the regular settings.",
        ["Назад"] = "Back",
        ["Сохранить"] = "Save",
        ["Сохранить как…"] = "Save as…",
        ["Управление"] = "Manage",
        ["Приглушение и возврат"] = "Ducking and return",
        ["Сигнал и устройства"] = "Signal and devices",
        ["Музыка возвращается сразу после тишины."] = "Music returns as soon as it is quiet.",
        ["Музыка возвращается через полсекунды тишины."] = "Music returns after half a second of silence.",
        ["Музыка возвращается через секунду тишины."] = "Music returns after a second of silence.",
        ["Музыка возвращается через две секунды тишины."] = "Music returns after two seconds of silence.",

        // обучение первого запуска: затемнение, рамка вокруг элемента и карточка с пояснением
        ["Обучение"] = "Tour",
        ["Закрыть обучение"] = "Close tour",
        ["Пропустить"] = "Skip",
        ["Начать обучение"] = "Start tour",
        ["Завершить"] = "Finish",
        ["Я уже проходил обучение"] = "I've already taken the tour",
        ["{0} · шаг {1} из {2}"] = "{0} · step {1} of {2}",
        ["Проверить на пару секунд"] = "Test for a couple of seconds",
        ["Источник голоса"] = "Voice source",
        ["Уровень приглушения"] = "Ducking level",
        ["Сначала выберите хотя бы одну цель."] = "Select at least one target first.",
        ["Проверяем: цели становятся тише на две секунды."] = "Testing: targets get quieter for two seconds.",
        ["Готово: громкость вернулась."] = "Done: the volume is back.",
        ["Знакомство"] = "Welcome",
        ["Привет! Я утка DuckTape. Я живу в левом нижнем углу и слежу за музыкой: когда в голосовом чате начинают говорить, я приглушаю её, а после тишины возвращаю. Давайте я покажу, как всё устроено: на каждом шаге выполните простое действие, а шаги появятся на вкладках, которые вы откроете. Потом я вернусь в свой угол и продолжу следить."] = "Hi! I'm the DuckTape duck. I live in the bottom-left corner and keep an eye on the music: when someone starts talking in voice chat, I lower it, and after the silence I bring it back. Let me show you around: each step asks you to do one simple action, and the steps appear on the tabs you open. After that I'll go back to my corner and keep watching.",
        ["Включение"] = "Power",
        ["Нажмите на переключатель питания. Пока он включён, утка слушает голосовой чат и приглушает музыку; выключите — и музыка перестанет уступать голосу."] = "Click the power switch. While it is on, the duck listens to voice chat and lowers the music; turn it off and the music stops making room for voice.",
        ["Слева голос, справа музыка. Потяните ползунок DUCK LEVEL — он задаёт, насколько тихой станет музыка во время разговора."] = "Voice on the left, music on the right. Drag the DUCK LEVEL slider: it sets how quiet the music gets during a conversation.",
        ["Здесь приложения, в которых вы говорите: Discord, игра или что-то ещё. Нажмите «Выбрать источники», чтобы проверить или изменить список."] = "These are the apps where you talk: Discord, a game or anything else. Click “Choose sources” to check or change the list.",
        ["Музыка, браузеры и игры. Имя со звёздочкой ловит семейство приложений: opera* поймает opera_gx. Нажмите «Добавить приложение», чтобы выбрать цель."] = "Music, browsers and games. A name with an asterisk matches a family of apps: opera* catches opera_gx. Click “Add app” to choose a target.",
        ["Потяните ползунок «Насколько тише»: так задаётся громкость целей во время разговора. Значение сохраняется сразу."] = "Drag the “How much quieter” slider: it sets target volume during a conversation. The value is saved right away.",
        ["Проверка"] = "Test",
        ["Нажмите «Проверить на пару секунд» — громкость целей опустится на две секунды, а затем вернётся. Так слышно, как работает приглушение."] = "Click “Test for a couple of seconds”: target volume drops for two seconds and then returns. This lets you hear how ducking works.",
        ["Справка"] = "Help",
        ["Нажмите на значок вопроса в заголовке настроек — откроется справка с пояснениями и схемами. Такой значок есть на каждой вкладке."] = "Click the question mark in the Settings header to open help with explanations and diagrams. Every tab has this icon.",
        ["Готово! Теперь я возвращаюсь в свой угол и продолжаю следить за музыкой. Настройки можно менять в любой момент. DuckTape живёт в трее: нажмите на утку, чтобы открыть окно."] = "Done! Now I'm going back to my corner and will keep watching the music. You can change the settings at any time. DuckTape lives in the tray: click the duck to open the window.",
        ["Продолжим обучение"] = "Let's keep going",
        ["На этой вкладке мы всё разобрали. Нажмите «{0}» в меню слева, чтобы продолжить обучение: там нас ждут новые шаги."] = "We've covered this tab. Click “{0}” in the menu on the left to continue the tour: new steps are waiting there.",
        ["Начнём с «Ленты»"] = "Start with the Tape",
        ["Обучение начинается с главной вкладки: нажмите «Лента» в меню слева, там нас ждут первые шаги."] = "The tour starts on the main tab: click “Tape” in the menu on the left, where the first steps are waiting.",

        // справка «Как это работает»
        ["Как это работает"] = "How it works",
        ["Коротко о том, откуда DuckTape знает про голос и что делает с музыкой."] = "A quick look at how DuckTape hears voice and what it does with the music.",
        ["Голос управляет музыкой"] = "Voice controls the music",
        ["DuckTape следит за громкостью речи в выбранных приложениях. Пока в голосовом чате кто-то говорит, музыка и браузеры становятся тише. Когда речь затихает, громкость возвращается."] = "DuckTape watches voice volume in the selected apps. While someone is talking in voice chat, music and browsers get quieter. When the speech stops, the volume comes back.",
        ["Голосовой чат"] = "Voice chat",
        ["Discord, Telegram или микрофон"] = "Discord, Telegram or a microphone",
        ["сравнивает громкость с порогом"] = "compares volume with the threshold",
        ["Музыка и браузеры"] = "Music and browsers",
        ["тише, пока звучит речь"] = "quieter while speech is playing",
        ["Что происходит с громкостью"] = "What happens to the volume",
        ["Сверху — голос в чате, снизу — громкость музыки. Затухание и возврат плавные, а пауза не даёт музыке дёргаться между фразами."] = "Voice chat is on top and music volume is below. Fade-down and return are smooth, and the pause keeps music from jumping between phrases.",
        ["Голос в чате"] = "Voice in chat",
        ["Громкость музыки"] = "Music volume",
        ["Тишина"] = "Silence",
        ["Речь идёт — музыка тише"] = "Speech is on — music is down",
        ["Музыка вернулась"] = "Music is back",
        ["Что важно знать"] = "Good to know",
        ["Понятно"] = "Got it",
        ["Показать обучение"] = "Show tour",
        ["Коротко о том, где звучит голос и что DuckTape делает тише."] = "A quick look at where voice comes from and what DuckTape makes quieter.",
        ["Коротко о том, как настроить приглушение, скорость возврата и защиту от эха."] = "A quick look at tuning ducking, return speed and echo protection.",
        ["Кого слушаем и кого делаем тише"] = "Who we listen to and who we make quieter",
        ["Источники — приложения, где звучит голос. Цели — музыка, браузеры и игры, которые становятся тише, пока кто-то говорит."] = "Sources are apps where voice is heard. Targets are music, browsers and games that get quieter while someone is talking.",
        ["Discord, Telegram, Zoom или микрофон"] = "Discord, Telegram, Zoom or a microphone",
        ["Spotify, браузеры и игры — тише во время речи"] = "Spotify, browsers and games — quieter while speech is playing",
        ["Имя со звёздочкой"] = "Name with an asterisk",
        ["Имя без * совпадает точно. * заменяет любой кусок: opera* поймает opera_gx, *browser* — любой браузер."] = "A name without * matches exactly. * stands for any piece: opera* catches opera_gx, *browser* catches any browser.",
        ["Источник — не цель"] = "A source is not a target",
        ["Приложение-источник не попадает в цели: голос из него не приглушается."] = "A source app never becomes a target: voice coming from it is not ducked.",
        ["Новые приложения"] = "New apps",
        ["Когда в новом приложении появляется звук, DuckTape спросит, добавить ли его в цели."] = "When a new app starts playing sound, DuckTape asks whether to add it to targets.",
        ["Свой уровень"] = "Custom level",
        ["У каждой цели может быть свой уровень и свой предел громкости."] = "Each target can have its own level and volume limit.",
        ["Ползунок «Насколько тише» задаёт громкость целей во время разговора. Кнопка «Проверить» опускает её на пару секунд."] = "The “How much quieter” slider sets target volume during a conversation. The “Test” button lowers it for a couple of seconds.",
        ["Скорость и возврат"] = "Speed and return",
        ["Плавность затухания и пауза перед возвратом музыки. Обычно хватает пресетов «Быстро», «Обычно» и «Мягко»."] = "Fade smoothness and the pause before music returns. The “Fast”, “Normal” and “Gentle” presets are usually enough.",
        ["Не даёт DuckTape принять эхо музыки в голосовом чате за голос и приглушить музыку саму по себе."] = "Stops DuckTape from mistaking music echo in voice chat for voice and ducking the music itself.",
        ["Профили и клавиши"] = "Profiles and keys",
        ["Профили меняют набор параметров одним щелчком. Горячие клавиши и меню трея настраиваются в своих разделах."] = "Profiles switch a whole set of settings in one click. Hotkeys and the tray menu are configured in their own sections.",

        // встроенное «Что нового»
        ["DuckTape обновлён с {0} до {1}"] = "DuckTape updated from {0} to {1}",
        ["История версий DuckTape до {0}"] = "DuckTape release history up to {0}",
        ["Первый запуск ведёт по шагам обучения: нужные элементы обводятся янтарной рамкой, а действия нужно выполнить самому. Приветствие и шаги ведёт настоящая утка-маскот из левого нижнего угла."] = "First launch walks you through the tour: the needed elements are outlined in amber and you perform each action yourself. A real duck mascot from the bottom-left corner leads the welcome and the steps.",
        ["Если обучение открыто не на «Ленте», утка сначала просит открыть её, а после раздела — перейти на следующую вкладку. Пропустить эти переходы нельзя."] = "If the tour is opened outside the Tape tab, the duck first asks you to open it and then to switch to the next tab after a section. These transitions cannot be skipped.",
        ["Справка «Как это работает» показывает векторные схемы и пояснения для открытой страницы без прокрутки. Из справки можно запустить обучение заново."] = "The “How it works” help shows vector diagrams and explanations for the open page without scrolling. You can restart the tour from the help window.",
        ["Встроенное окно «Что нового» при обновлении и короткие подсказки на месте помогают заметить изменения и освоить разделы. Закрытые подсказки можно вернуть."] = "The built-in “What’s new” window on update and short hints in place help you spot changes and learn the sections. Closed hints can be brought back.",
        ["Раздел «Профили» виден только при включённых профилях и стоит над «Диагностикой», окно подстраивается под панель профилей, а язык «Как в системе» определяется по Windows."] = "The Profiles section appears only when profiles are enabled and sits above Diagnostics, the window fits the profiles panel, and the “Same as system” language follows Windows.",

        // контекстные подсказки
        ["Тяните ползунок DUCK LEVEL или крутите колесо мыши над ним: так меняется громкость целей во время разговора."] = "Drag the DUCK LEVEL slider or scroll the mouse wheel over it to change target volume during a conversation.",
        ["Где вы говорите и что становится тише"] = "Where you talk and what gets quieter",
        ["Источники — приложения, где звучит голос; цели — музыка, браузеры и игры, которые приглушаются. Имя с * ловит семейство приложений: opera* поймает opera_gx, *browser* — любой браузер."] = "Sources are apps where voice is heard; targets are music, browsers and games that get quieter. A name with * matches a family of apps: opera* catches opera_gx, *browser* catches any browser.",
        ["Поиск идёт по привычным словам"] = "Search works with familiar words",
        ["Введите «порог», «атака», «возврат» или «трей» — останутся только подходящие разделы. А «?» в заголовке панели открывает справку со схемами."] = "Type “threshold”, “attack”, “return” or “tray” to keep only matching sections. And “?” in a pane header opens help with diagrams.",
        ["Короткие подсказки"] = "Short hints",
        ["Пояснения на «Ленте», в «Приложениях» и «Настройках». Закрытые можно вернуть этой кнопкой."] = "Tips on the Tape, Apps and Settings pages. Closed tips can be brought back with this button.",
        ["Показать подсказки снова"] = "Show hints again",
        ["Горячие клавиши стали компактнее: действие и его значение — секунды, минуты или проценты — настраиваются в одном чипе."] = "Hotkeys are more compact: the action and its value — seconds, minutes or percent — are set in one chip.",
        ["Профили «Игры», «Работа» и «Ночь» выбираются из одного действия «Профиль», а старые привязки переводятся сами."] = "Profiles “Games”, “Work” and “Night” are picked from one “Profile” action, and old bindings are migrated automatically.",
        ["Предел громкости не даёт музыке и играм играть громче выбранного уровня — общего или своего у каждой цели."] = "The volume limit keeps music and games from playing louder than the chosen level — shared or per target.",
        ["Фильтр эха работает с любым голосовым приложением и не даёт музыке приглушать саму себя."] = "The echo filter works with any voice app and stops music from ducking itself.",
        ["Первый запуск затемняет окно и по шагам обводит нужные элементы рамкой с коротким пояснением рядом. Справка «Как это работает» и подсказки помогают разобраться с первых минут."] = "First launch dims the window and walks through the interface step by step, outlining each element with a short note beside it. The “How it works” help and hints make the first minutes clear.",
        ["Новые действия горячих клавиш: профили, пауза на 5–30 минут, громкость тише и громче, предел громкости и другие."] = "New hotkey actions: profiles, pause for 5–30 minutes, volume down and up, volume limit, and more.",
        ["Новый установщик: обновление поверх прежней версии, выбор папки и тихий режим; настройки и профили сохраняются."] = "New installer: updates over the previous version, lets you choose the folder and supports silent mode; settings and profiles are kept.",
        ["Предел громкости ограничивает музыку и игры выбранным уровнем и возвращает исходную громкость при выключении."] = "The volume limit caps music and games at the chosen level and restores the original volume when turned off.",
        ["Фильтр эха не даёт DuckTape приглушать музыку из-за её эха в голосовом чате."] = "The echo filter stops DuckTape from ducking music because of its echo in voice chat.",
        ["Профили настроек: встроенные «Игры», «Работа», «Ночь» и свои сценарии."] = "Settings profiles: built-in “Games”, “Work”, “Night”, plus custom scenarios.",
        ["Живые осциллограммы источника и целей, выбор устройства вывода и список активных аудиосессий."] = "Live waveforms for the source and targets, output device selection, and a list of active audio sessions.",
        ["Микрофонный режим, мягкий возврат после долгого разговора и уважение ручной громкости."] = "Microphone mode, gentle return after a long conversation, and respect for manual volume changes.",
        ["Автозапуск с Windows, работа в трее и глобальные горячие клавиши."] = "Start with Windows, tray mode, and global hotkeys.",

        // заметки версии 0.7.6: пузырь утки, отзыв, обновления с подтверждением
        ["На «Ленте» над уткой появился пузырь с репликами и кнопками: подсказки, приглашение оставить отзыв, вопрос о добавлении приложения, предложение включить фильтр эха и обновления показываются по одному и по приоритету. Клик по утке показывает редкую живую реплику."] = "Tape now has a speech bubble above the duck with phrases and buttons: hints, the feedback invite, the add-app question, the echo filter offer and update offers appear one at a time in priority order. Clicking the duck shows a rare live phrase.",
        ["В пузыре можно сразу ответить на вопрос: принять или отклонить добавление приложения, включить фильтр эха, открыть форму отзыва или отложить приглашение на неделю. При открытой справке или обучении пузырь скрыт, а при «Уменьшить движение» обходится без анимации."] = "The bubble lets you answer right away: accept or decline adding an app, turn on the echo filter, open the feedback form or snooze the invite for a week. The bubble is hidden during help or the tour, and Reduce Motion skips the animation.",
        ["Если окно DuckTape открыто, обновление больше не перезапускает приложение без спроса: утка предлагает установить его кнопками «Обновить» и «Позже». При скрытом окне и включённой установке после загрузки обновление ставится тихо, а если окно открыли во время загрузки, установщик ждёт подтверждения."] = "When the DuckTape window is open, an update no longer restarts the app without asking: the duck offers to install it with Update and Later buttons. With the window hidden and install-after-download enabled, the update installs silently; if the window is opened during the download, the installer waits for confirmation.",
        ["Утка сообщает о смене профиля и микрофонного режима, добавлении цели, пропаже источника или устройства вывода, возврате после приглушения или паузы и о завершении обучения."] = "The duck reports profile and microphone mode changes, added targets, a missing source or output device, returning after ducking or pause, and tour completion.",
        ["Окно больше не обрезает подпись цели на «Ленте»: после удаления старых плашек его ширина не опускается ниже 1000 пикселей."] = "The window no longer clips the target label on Tape: after the old banners were removed, its width no longer drops below 1000 pixels.",

        // автообновление: окно, настройки, трей и заметки версии 0.6.0
        ["Обновление DuckTape"] = "DuckTape update",
        ["Доступно обновление"] = "Update available",
        ["Новая версия"] = "New version",
        ["Что изменилось"] = "What's changed",
        ["Portable-сборка проверяет обновления, но не заменяет себя сама. Скачайте новую версию со страницы релиза."] = "The portable build checks for updates but does not replace itself. Download the new version from the release page.",
        ["Страница релиза"] = "Release page",
        ["Пропустить эту версию"] = "Skip this version",
        ["Сразу установить после загрузки"] = "Install right after download",
        ["Позже"] = "Later",
        ["Обновить"] = "Update",
        ["DuckTape {0} готов обновиться до {1}."] = "DuckTape {0} is ready to update to {1}.",
        ["Опубликовано {0}"] = "Published {0}",
        ["Размер установщика: {0} МБ"] = "Installer size: {0} MB",
        ["Portable-сборку нужно скачать вручную: автоматическая замена работающего файла не выполняется."] = "The portable build must be downloaded manually: the running file is not replaced automatically.",
        ["Установщик загружен и проверен по размеру и SHA-256."] = "The installer is downloaded and verified by size and SHA-256.",
        ["Установщик будет проверен по размеру и SHA-256 перед запуском."] = "The installer will be verified by size and SHA-256 before launch.",
        ["Скачать новую версию"] = "Download new version",
        ["Установить и перезапустить"] = "Install and restart",
        ["Загрузка…"] = "Downloading…",
        ["Скачиваем установщик и проверяем контрольные данные."] = "Downloading the installer and checking its checksums.",
        ["Загрузка… {0}%"] = "Downloading… {0}%",
        ["Загрузка завершена."] = "Download complete.",
        ["Установщик загружен и проверен. Можно установить обновление и перезапустить DuckTape."] = "The installer is downloaded and verified. You can install the update and restart DuckTape.",
        ["Загрузка отменена."] = "Download canceled.",
        ["Не удалось скачать обновление. Подробности записаны в duck.log."] = "Could not download the update. Details are in duck.log.",
        ["Файл обновления не прошёл проверку. Скачайте его ещё раз."] = "The update file failed verification. Download it again.",
        ["Не удалось запустить установщик. Подробности записаны в duck.log."] = "Could not start the installer. Details are in duck.log.",
        ["Не удалось запустить установщик обновления. Подробности записаны в duck.log."] = "Could not start the update installer. Details are in duck.log.",
        ["Не удалось открыть страницу релиза. Подробности записаны в duck.log."] = "Could not open the release page. Details are in duck.log.",
        ["Обновления"] = "Updates",
        ["Версия {0}"] = "Version {0}",
        ["Проверять обновления автоматически"] = "Check for updates automatically",
        ["DuckTape сам проверяет GitHub Releases в фоне, не чаще раза в сутки. Ошибки сети пишутся только в лог."] = "DuckTape checks GitHub Releases in the background, at most once a day. Network errors are only written to the log.",
        ["Сразу устанавливать после загрузки"] = "Install right after download",
        ["После загрузки установщик проверит размер и SHA-256 и установит обновление, если окно DuckTape скрыто. Когда окно открыто, утка предложит установить обновление."] = "After download the installer verifies size and SHA-256 and installs the update while the DuckTape window is hidden. When the window is open, the duck offers to install the update.",
        ["Проверить сейчас"] = "Check now",
        ["Проверяем обновления…"] = "Checking for updates…",
        ["Обновлений нет: версия {0} — последняя."] = "No updates: version {0} is the latest.",
        ["Доступно обновление {0}."] = "Update {0} is available.",
        ["Не удалось проверить обновления. Подробности записаны в duck.log."] = "Could not check for updates. Details are in duck.log.",
        ["Версия {0} пропущена."] = "Version {0} was skipped.",
        ["Последняя проверка: {0}"] = "Last check: {0}",
        ["Проверка ещё не выполнялась."] = "No checks yet.",
        ["Обновить до {0}"] = "Update to {0}",
        ["Доступно обновление {0}"] = "Update {0} is available",
        ["Доступно обновление DuckTape {0}."] = "DuckTape update {0} is available.",
        ["Скачиваем обновление DuckTape {0}…"] = "Downloading DuckTape update {0}…",
        ["Устанавливаем обновление DuckTape {0}."] = "Installing DuckTape update {0}.",
        ["DuckTape может сам проверять обновления в GitHub Releases и показывать доступную версию в настройках, футере и меню трея."] = "DuckTape can check for updates on GitHub Releases by itself and show the available version in Settings, the footer and the tray menu.",
        ["Обновление скачивается в фоне, проверяется по размеру и SHA-256 и устанавливается тихим установщиком с перезапуском DuckTape."] = "The update is downloaded in the background, verified by size and SHA-256 and installed by the silent installer, which restarts DuckTape.",
        ["Проверка обновлений и установка сразу после загрузки включаются в настройках и по умолчанию выключены; версию можно пропустить."] = "Update checks and installing right after download are enabled in Settings and are off by default; a version can be skipped.",
        ["Portable-сборка проверяет обновления и открывает страницу релиза, не заменяя запущенный файл."] = "The portable build checks for updates and opens the release page without replacing the running file.",
        ["Заметки к версии приходят из манифеста обновления на русском и английском."] = "Release notes come from the update manifest in Russian and English.",
        ["Сборка DuckTape и установщика проходит без предупреждений компилятора."] = "Building DuckTape and the installer no longer produces compiler warnings.",
        ["Проверка обновлений надёжнее определяет путь к однофайловой сборке DuckTape."] = "Update checks detect the path to the single-file DuckTape build more reliably.",
        ["Публикация релиза использует актуальные версии действий GitHub Actions."] = "Release publishing uses current versions of the GitHub Actions.",
        ["Автообновление перезапускает DuckTape тихо в трее: окно не открывается само, а «Что нового» появляется при первом открытии главного окна."] = "Auto-update restarts DuckTape quietly in the tray: the window does not open on its own, and What's new appears the first time you open the main window.",
        ["При ручном обновлении кнопкой «Обновить» DuckTape сразу открывает главное окно и показывает «Что нового»."] = "When you update manually with the Update button, DuckTape opens the main window right away and shows What's new.",
        ["Громкость перед выходом и обновлением возвращается плавно: приглушение и предел громкости отпускаются постепенно, без резкого скачка."] = "Volume returns smoothly before exit and update: ducking and the volume limit are released gradually, with no abrupt jump.",
        ["DuckTape открыт под лицензией GPL-3.0-or-later: исходники доступны всем, а сборки можно свободно проверять и обсуждать."] = "DuckTape is released under GPL-3.0-or-later: the source code is available to everyone, and the builds are free to test and discuss.",
        ["Тихое обновление и закрытие перед установкой надёжнее: при сбое установщик снова запускает прежнюю версию и показывает ошибку, а на плавный возврат громкости и закрытие даётся больше времени."] = "Silent update and closing before installation are more reliable: on failure setup starts the previous version again and shows an error, and smooth volume restore and shutdown get more time.",
        ["Проверка и загрузка обновлений больше не зависают: чтение манифеста и установщика ограничено таймаутами, незавершённый файл удаляется, а старые установщики удаляются автоматически."] = "Update checks and downloads no longer hang: reading the manifest and installer is limited by timeouts, an unfinished file is deleted, and old installers are removed automatically.",
        ["Несколько аудиосессий одного процесса больше не делят сохранённую громкость: без стабильного ключа совпадение не угадывается."] = "Several audio sessions of one process no longer share a saved volume: without a stable key a match is not guessed.",
        ["Окно больше не зависает из-за медленного звукового драйвера: команды и настройки передаются звуковому движку без блокировки интерфейса, а списки настроек читаются из неизменяемого снимка."] = "The window no longer freezes because of a slow audio driver: commands and settings reach the audio engine without blocking the interface, and settings lists are read from an immutable snapshot.",
        ["Действия GitHub Actions в релизном workflow закреплены по хешу коммита, а не по тегу."] = "GitHub Actions in the release workflow are pinned to commit hashes instead of tags.",
        ["Установщик и удаление стали безопаснее: в чужой папке установка не перезаписывает файлы, а удаление убирает только файлы DuckTape из манифеста установки."] = "Installer and uninstall are safer: setup never overwrites files in a foreign folder, and uninstall removes only DuckTape files listed in the install manifest.",
        ["Повреждённый settings.json больше не мешает запуску: рядом сохраняется копия, а DuckTape стартует со значениями по умолчанию."] = "A corrupted settings.json no longer blocks startup: a copy is saved next to it, and DuckTape starts with default values.",
        ["Обновления защищены подписью: DuckTape принимает update.json только с проверенной подписью и скачивает установщик только из релиза этого репозитория."] = "Updates are signed: DuckTape accepts update.json only with a verified signature and downloads the installer only from this repository's release.",
        ["Громкость привязана к стабильному идентификатору аудиосессии, поэтому несколько сессий одного приложения больше не путаются между собой."] = "Volume is keyed by a stable audio session identifier, so multiple sessions of the same app no longer get mixed up.",
        ["Исходная громкость сохраняется до фактического восстановления: она не теряется после перезапуска приложения, смены устройства или сбоя."] = "The original volume is kept until it is actually restored: it survives an app restart, an output device change or a crash.",
        ["Меню в системном трее переделано: аккуратная тёмная панель, понятные пункты «Включить» / «Выключить», ручное приглушение с возвратом громкости и подменю профилей."] = "The system tray menu has been redesigned: a clean dark panel with clear Turn on / Turn off, manual duck with Restore volume, and a profiles submenu.",
        ["В шапке меню трея теперь видны состояние и активный профиль, а подсказка иконки называет состояние словами."] = "The tray menu header now shows the current state and active profile, and the icon tooltip describes the state in words.",
        ["Исправлена неполная отрисовка окна после показа из трея: интерфейс сразу перерисовывается целиком."] = "Fixed incomplete window rendering after restoring from the tray: the interface now redraws completely right away.",
        ["В «Настройках» и окне «Что нового» появилась ссылка «Оставить отзыв», а на «Ленте» после 10 минут работы и 15 секунд открытого окна показывается плашка с приглашением заполнить короткую Google Форму."] = "Settings and What's new now have a Leave feedback link, and after 10 minutes of use and 15 seconds with the window open, Tape shows a prompt to fill in a short Google Form.",
        ["Плашка не появляется сразу при запуске, показывается даже при выключенном DuckTape или подозрении на эхо и скрывается навсегда кнопкой «Потом»."] = "The prompt never appears right after launch, still shows when DuckTape is off or echo is suspected, and can be dismissed forever with Later.",
        ["Форма занимает около минуты: 9 вопросов о версии, установке, приглушении и впечатлениях."] = "The form takes about a minute: 9 questions about the version, installation, ducking and your impressions.",
        ["Установка из Scoop, WinGet и Chocolatey больше не самообновляется в обход пакетного менеджера: обновление выполняется командой менеджера."] = "Copies installed through Scoop, WinGet and Chocolatey no longer update themselves behind the package manager's back: updates run through the package manager command.",
        ["Установщик стал примерно на 69 МБ меньше: single-file сборки DuckTape и установщика сжимаются."] = "The installer is about 69 MB smaller: the single-file DuckTape and installer builds are now compressed.",
        ["Эхо музыки больше не попадает в звукограмму источников: фильтр эха скрывает из неё фоновый сигнал голосового приложения."] = "Music echo no longer shows up in the source waveform: the echo filter hides the voice app's background signal from it.",
        ["Карточка «Обновления» стала чище: версия в плашке, статус отдельной строкой, переключатели в колонку."] = "The Updates card is cleaner: the version sits in a badge, the status is on its own line, and the switches form one column.",
        ["«Что нового» — тихая ссылка слева, компактные кнопки проверки и обновления — справа."] = "What's new is a quiet link on the left, and compact check and update buttons are on the right.",
        ["Предел громкости при смене профиля меняется плавно: звук больше не скачет мгновенно, в том числе во время разговора."] = "The volume limit now transitions smoothly when switching profiles: sound no longer jumps instantly, even during a conversation.",
        ["Карточка «Обновления» в узком окне больше не растягивается по высоте."] = "The Updates card no longer stretches vertically in a narrow window.",
        ["Свои уровни, пределы и переключатели приложений теперь сохраняются и в встроенные («Игры», «Работа», «Ночь»), и в обычные профили."] = "Your per-app levels, limits and switches are now saved in both built-in (Gaming, Work, Night) and custom profiles.",
        ["Карточка «Обновления» компактная: версия и статус расположены рядом с переключателями, кнопки проверки и обновления — в одной строке."] = "The Updates card is compact: the version and status are next to the switches, and the check and update buttons are on one row.",
        ["Значки «Проверить сейчас» и «Обновить до …» исправлены: стрелка загрузки стала крупнее и ровнее."] = "The icons on the Check now and Update to … buttons are fixed: the download arrow is larger and cleaner.",
        ["DuckTape сам скачивает update.json с GitHub Releases и хранит копию в папке данных на случай сбоя сети."] = "DuckTape downloads update.json from GitHub Releases itself and keeps a copy in its data folder in case the network fails.",
        ["Дата и размер установщика в окне обновления теперь на языке интерфейса."] = "The installer date and size in the update window now follow the interface language.",
        ["Окно обновления и карточка «Обновления» стали компактнее: утка-маскот рядом с версией и статусом, кнопки занимают всю ширину карточки."] = "The update window and the Updates card are more compact: the duck mascot sits next to the version and status, and the buttons span the full card width.",
        ["Имя duck.log в сообщении об ошибке проверки или загрузки обновления стало ссылкой: журнал открывается по нажатию."] = "The duck.log name in update check or download errors is now a link that opens the log when clicked.",
        ["Ссылка есть в карточке «Обновления» в настройках и в окне обновления."] = "The link is available in the Updates card in Settings and in the update window.",
        ["Если открыть журнал не удалось, DuckTape показывает сообщение с причиной."] = "If the log cannot be opened, DuckTape shows a message with the reason.",
        ["DuckTape установлен через {0}. Обновляйте его командой {1} в терминале."] = "DuckTape is installed through {0}. Update it with the {1} command in a terminal.",
        ["DuckTape установлен через менеджер пакетов. Обновляйте его средствами этого менеджера."] = "DuckTape is installed through a package manager. Update it through that package manager.",

        // отзыв о тестировании: ссылки в настройках и «Что нового», реплика утки
        ["Оставить отзыв"] = "Leave feedback",
        ["Нравится DuckTape? Короткий отзыв очень поможет."] = "Enjoying DuckTape? A short review would really help.",
        ["Не удалось открыть форму отзыва. Подробности записаны в duck.log."] = "Could not open the feedback form. Details are in duck.log.",

        // реплики утки в пузыре
        ["Йоу?"] = "Yo?",
        ["Я на посту."] = "I'm on watch.",
        ["Тише, я слушаю."] = "Quiet, I'm listening.",
        ["Клюв на замок, я работаю."] = "Beak shut, I'm working.",
        ["Музыка под контролем."] = "Music is under control.",
        ["Включила профиль «{0}»."] = "Switched to the {0} profile.",
        ["Обновление {0} готово. Установить?"] = "Update {0} is ready. Install it?",
        ["Установить"] = "Install",
        ["Вышла версия {0}. Обновить сейчас?"] = "Version {0} is out. Update now?",
        ["Скачиваем обновление {0}…"] = "Downloading update {0}…",
        ["Не удалось скачать {0}. Повторить?"] = "Could not download {0}. Retry?",
        ["Повторить"] = "Retry",
        ["Не слышу голос. Проверь, выбрано ли приложение."] = "I can't hear any voice. Check which app is selected.",
        ["Открыть приложения"] = "Open Apps",
        ["Не вижу устройство вывода. Проверь звук в Windows."] = "I can't see the output device. Check sound in Windows.",
        ["Я снова слушаю."] = "I'm listening again.",
        ["Можно слушать дальше."] = "You can keep listening.",
        ["Обучение пройдено. Я на посту."] = "Tour complete. I'm on watch.",
        ["Добавила {0} в цели."] = "Added {0} to targets.",
        ["Слушаю только микрофон."] = "Listening to the microphone only.",
        ["Слушаю микрофон вместе с источниками."] = "Listening to the microphone along with sources.",
        ["Слушаю только приложения голосового чата."] = "Listening to voice chat apps only.",
    };

    /// <summary>Для smoke-теста: все ли ключи из списка имеют английский перевод.</summary>
    public static IEnumerable<string> MissingTranslations(IEnumerable<string> keys)
    {
        foreach (var k in keys) if (!En.ContainsKey(k)) yield return k;
    }

    /// <summary>Для smoke-теста: все ключи словаря, чтобы находить переводы без строки в коде.</summary>
    public static IReadOnlyCollection<string> Keys => En.Keys;
}

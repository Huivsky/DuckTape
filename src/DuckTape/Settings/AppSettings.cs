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
using System.Text.Json.Serialization;

namespace DuckTape.Settings;

public sealed class TargetRule
{
    public string Process { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int? LevelPercent { get; set; }

    /// <summary>Свой предел громкости цели, %. null означает общий предел из настроек.</summary>
    public int? LimitPercent { get; set; }

    public TargetRule Clone() => new TargetRule { Process = Process, Enabled = Enabled, LevelPercent = LevelPercent, LimitPercent = LimitPercent };
}

public enum TriggerMode
{
    VoiceApps,
    Microphone
}

public enum HotkeyAction
{
    TogglePause = 0,
    ForceDuck = 1,
    RestoreVolume = 2,
    // Значение 3 означает старое «Открыть DuckTape»; при загрузке переводится в ToggleWindow.
    OpenWindow = 3,
    ToggleMicrophoneMode = 4,
    // Значение 5 зарезервировано: старое переключение списка. Не использовать повторно.
    ToggleEnabled = 6,
    NextProfile = 7,
    // 8–10 означают старые отдельные профили; при загрузке переводятся в Profile с именем профиля.
    ProfileGames = 8,
    ProfileWork = 9,
    ProfileNight = 10,
    ToggleVolumeLimit = 11,
    MicrophoneOnly = 12,
    DuckLevelDown = 13,
    DuckLevelUp = 14,
    // Значение 15 означает старое «Скрыть окно»; при загрузке переводится в ToggleWindow.
    HideWindow = 15,
    // 16–18 означают старую паузу на фиксированное время; переводится в Pause с минутами.
    Pause5Minutes = 16,
    Pause15Minutes = 17,
    Pause30Minutes = 18,
    ResetManualVolume = 19,
    ToggleLevelDisplay = 20,
    Pause = 21,
    Profile = 22,
    ToggleWindow = 23
}

/// <summary>Что делает щелчок по иконке в трее.</summary>
public enum TrayClickAction
{
    ToggleWindow,
    TogglePause,
    ToggleEnabled,
    ForceDuck,
    RestoreVolume,
    None
}

/// <summary>Как показывать уровень приглушения: «до 20%» или «на 80% тише».</summary>
public enum DuckLevelDisplay
{
    LevelTo,
    QuieterBy
}

/// <summary>
/// Сохранённый пользователем набор параметров приглушения (свой профиль). Сценарий представляет собой профиль, который ещё хранит
/// источники и цели (<see cref="Sources"/>, <see cref="Targets"/>) и может включаться сам по запущенному приложению.
/// </summary>
public sealed class ProfilePreset
{
    public string Name { get; set; } = "";
    public int ThresholdPercent { get; set; } = 4;
    public int DuckLevelPercent { get; set; } = 20;
    public int AttackMs { get; set; } = 120;
    public int ReleaseMs { get; set; } = 450;
    public int HoldMs { get; set; } = 900;
    public int MinSignalMs { get; set; } = 60;
    public int VoiceDutyPercent { get; set; } = 35;
    public bool EchoGuardEnabled { get; set; } = true;
    public int EchoLeakPercent { get; set; } = 40;
    public int FirstPhraseDelayMs { get; set; }
    public bool TalkHoldEnabled { get; set; } = true;
    public int TalkHoldMaxMs { get; set; } = 1800;
    public bool SoftReleaseEnabled { get; set; } = true;
    public int SoftReleaseMaxPercent { get; set; } = 250;
    public bool VolumeLimitEnabled { get; set; }
    public int VolumeLimitPercent { get; set; } = 80;

    /// <summary>Сценарий: свои источники голоса. null означает, что профиль не меняет источники.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Sources { get; set; }

    /// <summary>Сценарий: свои цели (что приглушать) вместе с уровнями. null означает, что профиль не меняет цели.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TargetRule>? Targets { get; set; }

    /// <summary>Включать профиль самостоятельно, пока запущен этот процесс (шаблон как у целей). Пустое значение означает ручное включение.</summary>
    public string AutoProcess { get; set; } = "";

    /// <summary>Профиль хранит источники голоса (сценарий).</summary>
    [JsonIgnore]
    public bool HasSources => Sources != null && Sources.Count > 0;

    /// <summary>Профиль хранит настройки приложений (цели с уровнями, пределами и переключателями).</summary>
    [JsonIgnore]
    public bool HasTargets => Targets != null && Targets.Count > 0;

    /// <summary>Профиль хранит приложения (источники или цели), то есть является сценарием.</summary>
    [JsonIgnore]
    public bool HasApps => HasSources || HasTargets;

    public ProfilePreset Clone()
    {
        var copy = (ProfilePreset)MemberwiseClone();
        copy.Sources = Sources == null ? null : new List<string>(Sources);
        copy.Targets = Targets?.Select(t => t.Clone()).ToList();
        return copy;
    }
}

public sealed class HotkeyBinding
{
    public string Gesture { get; set; } = "Ctrl+Alt+D";

    /// <summary>Действия, которые выполняются по порядку при нажатии. Пустой список означает, что клавиша ничего не делает.</summary>
    public List<HotkeyAction> Actions { get; set; } = new List<HotkeyAction>();

    /// <summary>Одиночное действие из settings.json до версии 3. Читается только для миграции в <see cref="Actions"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HotkeyAction? Action { get; set; }

    /// <summary>«Приглушить»: своя длительность в секундах; null означает ManualDuckSeconds из настроек (0 означает отсутствие таймера).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ForceDuckSeconds { get; set; }

    /// <summary>«Пауза»: своя длительность в минутах; null означает паузу без автовозврата.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PauseMinutes { get; set; }

    /// <summary>«Тише»: своё значение в процентах; null означает 5%.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DuckDownPercent { get; set; }

    /// <summary>«Громче»: своё значение в процентах; null означает 5%.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DuckUpPercent { get; set; }

    /// <summary>«Профиль»: имя выбираемого профиля.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProfileName { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Приводит действия и их параметры к допустимым значениям после чтения файла.</summary>
    public void Normalize()
    {
        Actions ??= new List<HotkeyAction>();
        if (ForceDuckSeconds.HasValue) ForceDuckSeconds = System.Math.Clamp(ForceDuckSeconds.Value, 1, 600);
        if (PauseMinutes.HasValue) PauseMinutes = System.Math.Clamp(PauseMinutes.Value, 1, 600);
        if (DuckDownPercent.HasValue) DuckDownPercent = System.Math.Clamp(DuckDownPercent.Value, 1, 100);
        if (DuckUpPercent.HasValue) DuckUpPercent = System.Math.Clamp(DuckUpPercent.Value, 1, 100);
        ProfileName = string.IsNullOrWhiteSpace(ProfileName) ? null : ProfileName.Trim();
    }

    public HotkeyBinding Clone() => new HotkeyBinding
    {
        Gesture = Gesture,
        Actions = new List<HotkeyAction>(Actions ?? new List<HotkeyAction>()),
        ForceDuckSeconds = ForceDuckSeconds,
        PauseMinutes = PauseMinutes,
        DuckDownPercent = DuckDownPercent,
        DuckUpPercent = DuckUpPercent,
        ProfileName = ProfileName,
        Enabled = Enabled
    };
}

public sealed class AppSettings
{
    /// <summary>Текущая версия схемы настроек. Повышается, когда нужна миграция старых файлов.</summary>
    public const int CurrentVersion = 11;

    /// <summary>Версия схемы в файле. 0 или 1 означают версии до перехода на точное сопоставление процессов,
    /// 2 означает горячую клавишу с одним действием (<see cref="HotkeyBinding.Action"/>),
    /// 3 соответствует версиям до настраиваемой задержки первой фразы, устройств, исключений и своих профилей,
    /// 4 соответствует версиям до объединения целей в один рабочий список,
    /// 5 соответствует версиям до опции «Использовать профили» (<see cref="ShowProfiles"/>),
    /// 6 соответствует версиям до параметров действий горячих клавиш: профиль, пауза, своё время и процент,
    /// 7 соответствует версиям до обучения первого запуска, подсказок и просмотренных версий,
    /// 8 соответствует версиям до автообновления, пропуска версии и настройки немедленной установки,
    /// 9 соответствует версиям до счётчика работы и приглашения оставить отзыв,
    /// 10 соответствует версиям до недельной отсрочки приглашения оставить отзыв.</summary>
    public int SettingsVersion { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Оставлено для совместимости со старыми settings.json. Актуальный список хранится в <see cref="Sources"/>.</summary>
    public string SourceProcess { get; set; } = "Discord";

    /// <summary>Источники голоса. Пустой список означает «использовать SourceProcess».</summary>
    public List<string> Sources { get; set; } = new List<string>();
    public int ThresholdPercent { get; set; } = 4;
    public int DuckLevelPercent { get; set; } = 20;

    /// <summary>Сколько секунд держится принудительное приглушение из трея, меню и горячей клавиши. 0 означает отсутствие таймера и работу до ручного возврата громкости.</summary>
    public int ManualDuckSeconds { get; set; } = 0;

    /// <summary>Не давать целям играть громче заданного предела.</summary>
    public bool VolumeLimitEnabled { get; set; }

    /// <summary>Общий предел громкости целей, %. Свой предел у цели важнее.</summary>
    public int VolumeLimitPercent { get; set; } = 80;

    public int AttackMs { get; set; } = 120;
    public int ReleaseMs { get; set; } = 450;
    public int HoldMs { get; set; } = 900;
    public int MinSignalMs { get; set; } = 60;

    /// <summary>Доля времени выше порога за последние 700 мс, нужная чтобы счесть сигнал голосом.
    /// Отсекает короткие звуки Discord (уведомления, вход/выход, клики) при пустом войсе. 0 означает, что фильтр выключен.</summary>
    public int VoiceDutyPercent { get; set; } = 35;

    /// <summary>
    /// Отсекать эхо музыки в сессии голосового приложения, чтобы музыка не приглушалась
    /// от собственного отражения. При выключенной защите действует прежний порог без эхо-защиты.
    /// </summary>
    public bool EchoGuardEnabled { get; set; } = true;

    /// <summary>
    /// Ожидаемая доля пика музыки, которая просачивается в сессию голосового приложения (эхо), %.
    /// Сигнал источника ниже «пик цели × это значение × запас» считается фоном, а не голосом.
    /// Чем больше значение, тем строже фильтр. 0 означает, что фильтр эха выключен; когда сигнал берётся только с микрофона,
    /// фон целей не применяется.
    /// </summary>
    public int EchoLeakPercent { get; set; } = 40;

    /// <summary>Откуда брать сигнал: из приложений голосового чата, с микрофона или и оттуда и оттуда.</summary>
    public TriggerMode TriggerMode { get; set; } = TriggerMode.VoiceApps;

    /// <summary>
    /// Учитывать микрофон вместе со звуком источников: пик микрофона добавляется к пикам
    /// выбранных приложений. При включённом <see cref="TriggerMode.Microphone"/> источники
    /// игнорируются и используется только микрофон.
    /// </summary>
    public bool MicrophoneWithSources { get; set; }

    /// <summary>
    /// Сколько после тишины сигнал должен звучать, прежде чем музыка начнёт затихать (холодный старт).
    /// 0 означает немедленную реакцию: первая реакция определяется только <see cref="MinSignalMs"/> и фильтром щелчков.
    /// Раньше было зашито 1200 мс, из-за этого музыка уходила примерно через секунду.
    /// </summary>
    public int FirstPhraseDelayMs { get; set; }

    /// <summary>Не возвращать музыку в коротких паузах разговора (адаптивное удержание TalkHold).</summary>
    public bool TalkHoldEnabled { get; set; } = true;
    /// <summary>Максимальная добавка к удержанию в разгар разговора, мс.</summary>
    public int TalkHoldMaxMs { get; set; } = 1800;

    /// <summary>Возвращать музыку мягче после долгого разговора.</summary>
    public bool SoftReleaseEnabled { get; set; } = true;
    /// <summary>Во сколько раз (в процентах) дольше возврат после полноценного разговора: 250 = 2,5×.</summary>
    public int SoftReleaseMaxPercent { get; set; } = 250;

    /// <summary>Не трогать громкость приложения, которую пользователь сам поменял во время приглушения.</summary>
    public bool RespectManualVolume { get; set; } = true;
    /// <summary>На сколько процентных пунктов нужно сдвинуть ползунок, чтобы это считалось ручным изменением.</summary>
    public int ManualChangePercent { get; set; } = 3;

    /// <summary>Устройство вывода (ID Core Audio). Пустое значение означает устройство Windows по умолчанию.</summary>
    public string OutputDeviceId { get; set; } = "";
    /// <summary>Микрофон, когда он учитывается вместе с источниками или вместо них. Пустое значение означает устройство связи Windows по умолчанию.</summary>
    public string MicrophoneDeviceId { get; set; } = "";

    /// <summary>Приложения, которые никогда не приглушаются, даже если попали под правило цели.</summary>
    public List<string> NeverDuck { get; set; } = new List<string>();

    /// <summary>Как показывать уровень приглушения в интерфейсе.</summary>
    public DuckLevelDisplay DuckLevelDisplay { get; set; } = DuckLevelDisplay.LevelTo;

    /// <summary>Показывать уведомление Windows, если что-то пошло не так (пропало устройство, ошибка движка).</summary>
    public bool NotifyOnError { get; set; } = true;
    /// <summary>Показывать уведомление, когда DuckTape выключили или поставили на паузу (например, горячей клавишей).</summary>
    public bool NotifyOnDisable { get; set; }

    /// <summary>Меньше движения в интерфейсе: без покачивания утки, каскадов списков и слайдов вкладок.</summary>
    public bool ReduceMotion { get; set; }
    /// <summary>Сила пульса круга DUCK в такт голосу, 0–100%.</summary>
    public int DuckPulsePercent { get; set; } = 100;

    public TrayClickAction TrayClick { get; set; } = TrayClickAction.ToggleWindow;
    public TrayClickAction TrayDoubleClick { get; set; } = TrayClickAction.None;

    /// <summary>Профили пользователя. Изменённые встроенные профили хранятся здесь же под своим именем; удалённые перечислены в <see cref="DeletedBuiltInProfiles"/>.</summary>
    public List<ProfilePreset> CustomProfiles { get; set; } = new List<ProfilePreset>();

    /// <summary>Удалённые пользователем встроенные профили. Их можно вернуть к значениям по умолчанию.</summary>
    public List<string> DeletedBuiltInProfiles { get; set; } = new List<string>();

    /// <summary>Глобальные горячие клавиши. Пустой список означает отсутствие клавиш.</summary>
    public List<HotkeyBinding> Hotkeys { get; set; } = new List<HotkeyBinding>();

    public bool StartMinimized { get; set; }
    public bool AutoStart { get; set; }
    public bool CloseToTray { get; set; } = true;
    /// <summary>Предлагать новые плееры и браузеры в цели (вопрос «Добавить X?» на «Ленте», молча не добавляются).</summary>
    public bool AutoAddNewTargets { get; set; } = true;

    /// <summary>Приложения, которые пользователь отказался добавлять в цели: больше не предлагаются.</summary>
    public List<string> DeclinedTargets { get; set; } = new List<string>();
    public string Profile { get; set; } = "Игры";

    /// <summary>Панель выбора профиля внизу окна. Опция включает старое поведение: обычные настройки без панели.</summary>
    public bool ShowProfiles { get; set; }

    /// <summary>Язык интерфейса: "auto" (как в Windows), "ru" или "en".</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Обучение первого запуска пройдено или пропущено. У старых настроек всегда true, чтобы обучение не появлялось внезапно.</summary>
    public bool OnboardingCompleted { get; set; }

    /// <summary>Порядковый номер шага обучения первого запуска (0–6) для совместимости. После прохождения сбрасывается в 0.</summary>
    public int OnboardingStep { get; set; }

    /// <summary>Идентификаторы уже показанных (закрытых) контекстных подсказок. Кнопка «Показать подсказки снова» очищает список.</summary>
    public List<string> SeenHints { get; set; } = new List<string>();

    /// <summary>Версия DuckTape, которая работала в прошлый раз. Пустая строка означает, что версия ещё не записана.</summary>
    public string LastRunVersion { get; set; } = "";

    /// <summary>Версия, для которой пользователь уже видел встроенное «Что нового».</summary>
    public string SeenVersion { get; set; } = "";

    /// <summary>Проверять обновления в фоне не чаще раза в сутки. По умолчанию выключено.</summary>
    public bool AutoUpdateCheck { get; set; }

    /// <summary>После загрузки сразу установить обновление и перезапустить DuckTape без отдельного вопроса. По умолчанию выключено.</summary>
    public bool AutoInstallUpdate { get; set; }

    /// <summary>Версия, которую пользователь попросил больше не предлагать. Ручная проверка показывает её снова.</summary>
    public string SkippedUpdateVersion { get; set; } = "";

    /// <summary>Время последней проверки обновлений в UTC (ISO 8601). Пустая строка означает, что проверок ещё не было.</summary>
    public string LastUpdateCheckUtc { get; set; } = "";

    /// <summary>Сколько секунд DuckTape работал (включая работу в трее): после порога предлагаем оставить отзыв.</summary>
    public int FeedbackUsageSeconds { get; set; }

    /// <summary>Приглашение оставить отзыв больше не показывается: уже открыли форму отзыва.</summary>
    public bool FeedbackPromptDismissed { get; set; }

    /// <summary>До какого времени (UTC, ISO 8601) отложено приглашение оставить отзыв. Пусто — не отложено.</summary>
    public string FeedbackPromptSnoozedUntilUtc { get; set; } = "";

    public List<TargetRule> Targets { get; set; } = DefaultTargets();

    // Шаблоны: без * требуется точное имя процесса, с * подходит любой кусок (см. AudioDuckingEngine.IsProcessMatch).
    // Широкие правила (*yandex*, *browser*) заданы явно, чтобы ловить семейства, но не хватать лишнего.
    public static List<TargetRule> DefaultTargets() => new List<TargetRule>
    {
        new TargetRule { Process = "Spotify" },
        new TargetRule { Process = "*yandexmusic*" },
        new TargetRule { Process = "Яндекс Музыка" },
        new TargetRule { Process = "chrome" },
        new TargetRule { Process = "msedge" },
        new TargetRule { Process = "firefox" },
        new TargetRule { Process = "opera*" },
        new TargetRule { Process = "*browser" },
        new TargetRule { Process = "AIMP" },
        new TargetRule { Process = "foobar2000" },
        new TargetRule { Process = "vlc" },
    };

    /// <summary>Источники с учётом миграции со старого одиночного поля.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> EffectiveSources
    {
        get
        {
            if (Sources != null && Sources.Count > 0) return Sources;
            return string.IsNullOrWhiteSpace(SourceProcess)
                ? System.Array.Empty<string>()
                : new[] { SourceProcess };
        }
    }

    public void SetSources(IEnumerable<string> processes)
    {
        Sources = processes
            .Select(p => (p ?? "").Trim())
            .Where(p => p.Length > 0)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        SourceProcess = Sources.Count > 0 ? Sources[0] : "";
    }

    /// <summary>
    /// Правила целей, записанные до перехода на точное сопоставление (версия &lt; 2).
    /// Раньше имя сравнивалось двусторонним Contains, поэтому <c>opera</c> ловил <c>opera_gx</c>,
    /// а <c>browser</c> ловил <c>YandexBrowser</c>. После ужесточения такие правила перестали работать,
    /// поэтому при загрузке старого файла они заменяются эквивалентными шаблонами.
    /// </summary>
    private static readonly Dictionary<string, string> LegacyTargetUpgrades = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
    {
        ["opera"] = "opera*",
        ["browser"] = "*browser*",
        ["yandexmusic"] = "*yandexmusic*",
        ["yandex"] = "*yandex*",
        ["music"] = "*music*",
        ["chrome"] = "chrome",      // точное имя и раньше было корректным, оставляем как есть
        ["msedge"] = "msedge",
        ["firefox"] = "firefox",
        ["vlc"] = "vlc",
    };

    /// <summary>
    /// Приводит правила целей из старого файла к шаблонам нового сопоставления.
    /// Возвращает число изменённых правил. Чистая функция проверяется тестом.
    /// </summary>
    public static int UpgradeLegacyTargets(List<TargetRule> targets)
    {
        if (targets == null || targets.Count == 0) return 0;
        var changed = 0;
        var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var rule in targets)
        {
            var name = (rule.Process ?? "").Trim();
            if (name.Length == 0 || name.IndexOf('*') >= 0) { seen.Add(name); continue; }
            if (name.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (!LegacyTargetUpgrades.TryGetValue(name, out var upgraded)) { seen.Add(name); continue; }
            if (string.Equals(upgraded, rule.Process, System.StringComparison.OrdinalIgnoreCase)) { seen.Add(name); continue; }
            // Не плодим дубликат, если нужный шаблон уже есть в списке.
            if (targets.Any(t => string.Equals(t.Process, upgraded, System.StringComparison.OrdinalIgnoreCase)) || !seen.Add(upgraded)) continue;
            rule.Process = upgraded;
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// Переносит старое одиночное <see cref="HotkeyBinding.Action"/> в список <see cref="HotkeyBinding.Actions"/>.
    /// Возвращает число перенесённых привязок. Чистая функция проверяется тестом.
    /// </summary>
    public static int MigrateHotkeys(List<HotkeyBinding>? hotkeys)
    {
        if (hotkeys == null) return 0;
        var migrated = 0;
        foreach (var h in hotkeys)
        {
            if (h == null) continue;
            h.Actions ??= new List<HotkeyAction>();
            if (h.Action.HasValue)
            {
                if (!h.Actions.Contains(h.Action.Value)) h.Actions.Insert(0, h.Action.Value);
                h.Action = null;
                migrated++;
            }
            // Старые отдельные профили и пауза на фиксированное время → общие действия с параметром.
            for (var i = 0; i < h.Actions.Count; i++)
            {
                switch (h.Actions[i])
                {
                    case HotkeyAction.ProfileGames:
                        h.Actions[i] = HotkeyAction.Profile;
                        if (string.IsNullOrWhiteSpace(h.ProfileName)) h.ProfileName = "Игры";
                        break;
                    case HotkeyAction.ProfileWork:
                        h.Actions[i] = HotkeyAction.Profile;
                        if (string.IsNullOrWhiteSpace(h.ProfileName)) h.ProfileName = "Работа";
                        break;
                    case HotkeyAction.ProfileNight:
                        h.Actions[i] = HotkeyAction.Profile;
                        if (string.IsNullOrWhiteSpace(h.ProfileName)) h.ProfileName = "Ночь";
                        break;
                    case HotkeyAction.Pause5Minutes:
                        h.Actions[i] = HotkeyAction.Pause;
                        if (!h.PauseMinutes.HasValue) h.PauseMinutes = 5;
                        break;
                    case HotkeyAction.Pause15Minutes:
                        h.Actions[i] = HotkeyAction.Pause;
                        if (!h.PauseMinutes.HasValue) h.PauseMinutes = 15;
                        break;
                    case HotkeyAction.Pause30Minutes:
                        h.Actions[i] = HotkeyAction.Pause;
                        if (!h.PauseMinutes.HasValue) h.PauseMinutes = 30;
                        break;
                    case HotkeyAction.OpenWindow:
                    case HotkeyAction.HideWindow:
                        h.Actions[i] = HotkeyAction.ToggleWindow;
                        break;
                }
            }
            var seen = new HashSet<HotkeyAction>();
            h.Actions = h.Actions.Where(a => seen.Add(a)).ToList();
        }
        // Удаляем только отменённое действие, сохраняя порядок остальных команд сочетания.
        hotkeys.RemoveAll(h => h == null ||
            (h.Actions.RemoveAll(a => (int)a == 5) > 0 && h.Actions.Count == 0));
        return migrated;
    }

    /// <summary>
    /// Стандартные горячие клавиши: пауза и «приглушить сейчас». Выдаются только при первом запуске
    /// (нет settings.json) или по кнопке «Добавить стандартные»: в существующие настройки молча не добавляются.
    /// Буквы P и D выбраны так, чтобы Ctrl+Alt (= AltGr) не перехватывал символы немецкой и польской раскладок.
    /// </summary>
    public static List<HotkeyBinding> DefaultHotkeys() => new List<HotkeyBinding>
    {
        new HotkeyBinding { Gesture = "Ctrl+Alt+P", Actions = new List<HotkeyAction> { HotkeyAction.TogglePause } },
        new HotkeyBinding { Gesture = "Ctrl+Alt+D", Actions = new List<HotkeyAction> { HotkeyAction.ForceDuck } }
    };

    /// <summary>Запасные комбинации, если стандартная уже занята другой клавишей пользователя.</summary>
    private static string[] DefaultHotkeyAlternatives(string gesture) => new[] { gesture, gesture.Replace("Ctrl+Alt+", "Ctrl+Alt+Shift+") };

    /// <summary>Нет ли уже всех стандартных действий у каких-нибудь клавиш (тогда кнопка «Добавить стандартные» не нужна).</summary>
    public static bool HasDefaultHotkeys(List<HotkeyBinding>? hotkeys) =>
        hotkeys != null && DefaultHotkeys().All(d => hotkeys.Any(h => h?.Actions != null && h.Actions.Contains(d.Actions[0])));

    /// <summary>
    /// Добавляет недостающие стандартные клавиши. Пропускает действие, которое уже есть у какой-либо клавиши;
    /// если комбинация занята, берёт запасную с Shift, а если занята и она, не добавляет. Существующие
    /// клавиши не меняются. <paramref name="normalizeGesture"/> приводит строку к единому виду (порядок модификаторов).
    /// Возвращает число добавленных. Чистая функция проверяется тестом.
    /// </summary>
    public static int AddMissingDefaultHotkeys(List<HotkeyBinding> hotkeys, System.Func<string?, string> normalizeGesture)
    {
        var added = 0;
        foreach (var def in DefaultHotkeys())
        {
            var action = def.Actions[0];
            if (hotkeys.Any(h => h?.Actions != null && h.Actions.Contains(action))) continue;

            var free = DefaultHotkeyAlternatives(def.Gesture).FirstOrDefault(candidate =>
                !hotkeys.Any(h => h != null && string.Equals(normalizeGesture(h.Gesture), normalizeGesture(candidate), System.StringComparison.OrdinalIgnoreCase)));
            if (free == null) continue;

            def.Gesture = free;
            hotkeys.Add(def);
            added++;
        }
        return added;
    }

    public AppSettings Clone() => new AppSettings
    {
        SettingsVersion = SettingsVersion,
        Enabled = Enabled,
        SourceProcess = SourceProcess,
        Sources = new List<string>(Sources ?? new List<string>()),
        ThresholdPercent = ThresholdPercent,
        DuckLevelPercent = DuckLevelPercent,
        ManualDuckSeconds = ManualDuckSeconds,
        AttackMs = AttackMs,
        ReleaseMs = ReleaseMs,
        HoldMs = HoldMs,
        MinSignalMs = MinSignalMs,
        VoiceDutyPercent = VoiceDutyPercent,
        EchoGuardEnabled = EchoGuardEnabled,
        EchoLeakPercent = EchoLeakPercent,
        TriggerMode = TriggerMode,
        MicrophoneWithSources = MicrophoneWithSources,
        Hotkeys = (Hotkeys ?? new List<HotkeyBinding>()).Select(h => h.Clone()).ToList(),
        FirstPhraseDelayMs = FirstPhraseDelayMs,
        TalkHoldEnabled = TalkHoldEnabled,
        TalkHoldMaxMs = TalkHoldMaxMs,
        SoftReleaseEnabled = SoftReleaseEnabled,
        SoftReleaseMaxPercent = SoftReleaseMaxPercent,
        VolumeLimitEnabled = VolumeLimitEnabled,
        VolumeLimitPercent = VolumeLimitPercent,
        RespectManualVolume = RespectManualVolume,
        ManualChangePercent = ManualChangePercent,
        OutputDeviceId = OutputDeviceId,
        MicrophoneDeviceId = MicrophoneDeviceId,
        NeverDuck = new List<string>(NeverDuck ?? new List<string>()),
        DuckLevelDisplay = DuckLevelDisplay,
        NotifyOnError = NotifyOnError,
        NotifyOnDisable = NotifyOnDisable,
        ReduceMotion = ReduceMotion,
        DuckPulsePercent = DuckPulsePercent,
        TrayClick = TrayClick,
        TrayDoubleClick = TrayDoubleClick,
        CustomProfiles = (CustomProfiles ?? new List<ProfilePreset>()).Select(p => p.Clone()).ToList(),
        DeletedBuiltInProfiles = new List<string>(DeletedBuiltInProfiles ?? new List<string>()),
        StartMinimized = StartMinimized,
        AutoStart = AutoStart,
        CloseToTray = CloseToTray,
        AutoAddNewTargets = AutoAddNewTargets,
        DeclinedTargets = new List<string>(DeclinedTargets ?? new List<string>()),
        Profile = Profile,
        ShowProfiles = ShowProfiles,
        Language = Language,
        OnboardingCompleted = OnboardingCompleted,
        OnboardingStep = OnboardingStep,
        SeenHints = new List<string>(SeenHints ?? new List<string>()),
        LastRunVersion = LastRunVersion,
        SeenVersion = SeenVersion,
        AutoUpdateCheck = AutoUpdateCheck,
        AutoInstallUpdate = AutoInstallUpdate,
        SkippedUpdateVersion = SkippedUpdateVersion,
        LastUpdateCheckUtc = LastUpdateCheckUtc,
        FeedbackUsageSeconds = FeedbackUsageSeconds,
        FeedbackPromptDismissed = FeedbackPromptDismissed,
        FeedbackPromptSnoozedUntilUtc = FeedbackPromptSnoozedUntilUtc,
        Targets = (Targets ?? new List<TargetRule>()).Select(t => t.Clone()).ToList()
    };

    /// <summary>Встроенные профили и их значения по умолчанию. Пользователь может изменить или удалить их в интерфейсе.</summary>
    public static readonly string[] BuiltInProfiles = { "Игры", "Работа", "Ночь" };

    public static string? CanonicalBuiltInName(string? name) =>
        BuiltInProfiles.FirstOrDefault(p => string.Equals(p, name, System.StringComparison.OrdinalIgnoreCase));

    public static bool IsBuiltInProfile(string? name) => CanonicalBuiltInName(name) != null;

    /// <summary>Значения встроенного профиля по умолчанию.</summary>
    public static (int DuckLevel, int Hold, int Attack, int Release, int Threshold) BuiltInValues(string? profile) => CanonicalBuiltInName(profile) switch
    {
        "Работа" => (30, 1200, 150, 600, 5),
        "Ночь" => (8, 1500, 90, 700, 3),
        _ => (18, 800, 110, 420, 4)
    };

    /// <summary>Сохранённый профиль по имени: свой или изменённый встроенный. Для нетронутого встроенного возвращается null.</summary>
    public ProfilePreset? FindProfile(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : (CustomProfiles ?? new List<ProfilePreset>())
            .FirstOrDefault(p => p != null && string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase));

    /// <summary>Профили, доступные для выбора: не удалённые встроенные, затем свои и изменённые встроенные по алфавиту.</summary>
    public IReadOnlyList<string> AvailableProfileNames()
    {
        var deleted = DeletedBuiltInProfiles ?? new List<string>();
        var names = BuiltInProfiles
            .Where(name => !deleted.Any(d => string.Equals(d, name, System.StringComparison.OrdinalIgnoreCase)))
            .ToList();
        names.AddRange((CustomProfiles ?? new List<ProfilePreset>())
            .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name) && !IsBuiltInProfile(p.Name))
            .Select(p => p.Name.Trim())
            .OrderBy(n => n, System.StringComparer.CurrentCultureIgnoreCase));
        return names;
    }

    public bool HasProfile(string? name) =>
        !string.IsNullOrWhiteSpace(name) && AvailableProfileNames().Any(n => string.Equals(n, name, System.StringComparison.OrdinalIgnoreCase));

    public bool HasBuiltInOverrides =>
        (DeletedBuiltInProfiles?.Count ?? 0) > 0 ||
        (CustomProfiles ?? new List<ProfilePreset>()).Any(p => p != null && IsBuiltInProfile(p.Name));

    /// <summary>Сохраняет свой профиль или изменённый встроенный, заменяя прежний с тем же именем.</summary>
    public void SaveProfilePreset(ProfilePreset preset)
    {
        if (preset == null || string.IsNullOrWhiteSpace(preset.Name)) return;
        preset.Name = CanonicalBuiltInName(preset.Name) ?? preset.Name.Trim();
        CustomProfiles ??= new List<ProfilePreset>();
        var existing = FindProfile(preset.Name);
        if (existing != null) CustomProfiles[CustomProfiles.IndexOf(existing)] = preset;
        else CustomProfiles.Add(preset);
        DeletedBuiltInProfiles?.RemoveAll(n => string.Equals(n, preset.Name, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Удаляет профиль по имени: свой из списка, встроенный вместе с изменениями и с пометкой об удалении.
    /// Активный профиль заменяется первым оставшимся. Последний доступный профиль удалить нельзя.
    /// </summary>
    public bool DeleteProfile(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var builtIn = CanonicalBuiltInName(name);
        var preset = FindProfile(name);
        if (builtIn == null && preset == null) return false;
        var remaining = AvailableProfileNames().Where(n => !string.Equals(n, name, System.StringComparison.OrdinalIgnoreCase)).ToList();
        if (remaining.Count == 0) return false;

        CustomProfiles ??= new List<ProfilePreset>();
        if (preset != null) CustomProfiles.Remove(preset);
        if (builtIn != null)
        {
            DeletedBuiltInProfiles ??= new List<string>();
            if (!DeletedBuiltInProfiles.Any(n => string.Equals(n, builtIn, System.StringComparison.OrdinalIgnoreCase)))
                DeletedBuiltInProfiles.Add(builtIn);
        }
        if (string.Equals(Profile, name, System.StringComparison.OrdinalIgnoreCase))
            ApplyProfile(remaining[0]);
        return true;
    }

    /// <summary>Возвращает встроенные профили к значениям по умолчанию: убирает изменения и снимает удаление.</summary>
    public bool RestoreBuiltInProfiles()
    {
        CustomProfiles ??= new List<ProfilePreset>();
        DeletedBuiltInProfiles ??= new List<string>();
        var changed = HasBuiltInOverrides;
        CustomProfiles.RemoveAll(p => p != null && IsBuiltInProfile(p.Name));
        DeletedBuiltInProfiles.Clear();
        return changed;
    }

    /// <summary>
    /// Текущие параметры отличаются от активного профиля: после выбора что-то подвинули. У нетронутого встроенного
    /// сравниваются его пять значений, у сохранённого профиля (своего или изменённого встроенного) сравниваются все поля и приложения.
    /// Чистая функция.
    /// </summary>
    public bool IsProfileModified()
    {
        var preset = FindProfile(Profile);
        if (preset != null) return IsPresetModified(preset);
        if (!IsBuiltInProfile(Profile)) return false;
        var v = BuiltInValues(Profile);
        return DuckLevelPercent != v.DuckLevel || HoldMs != v.Hold || AttackMs != v.Attack || ReleaseMs != v.Release || ThresholdPercent != v.Threshold ||
               (Targets ?? new List<TargetRule>()).Any(t => t != null && (!t.Enabled || t.LevelPercent.HasValue || t.LimitPercent.HasValue));
    }

    private bool IsPresetModified(ProfilePreset p)
    {
        if (p.ThresholdPercent != ThresholdPercent || p.DuckLevelPercent != DuckLevelPercent || p.AttackMs != AttackMs ||
            p.ReleaseMs != ReleaseMs || p.HoldMs != HoldMs || p.MinSignalMs != MinSignalMs || p.VoiceDutyPercent != VoiceDutyPercent ||
            p.EchoGuardEnabled != EchoGuardEnabled || p.EchoLeakPercent != EchoLeakPercent ||
            p.FirstPhraseDelayMs != FirstPhraseDelayMs || p.TalkHoldEnabled != TalkHoldEnabled || p.TalkHoldMaxMs != TalkHoldMaxMs ||
            p.SoftReleaseEnabled != SoftReleaseEnabled || p.SoftReleaseMaxPercent != SoftReleaseMaxPercent ||
            p.VolumeLimitEnabled != VolumeLimitEnabled || p.VolumeLimitPercent != VolumeLimitPercent)
            return true;
        if (p.Sources != null && p.Sources.Count > 0 &&
            !new HashSet<string>(p.Sources, System.StringComparer.OrdinalIgnoreCase).SetEquals(EffectiveSources))
            return true;
        if (p.Targets != null && p.Targets.Count > 0 &&
            !new HashSet<string>(p.Targets.Select(TargetKey)).SetEquals((Targets ?? new List<TargetRule>()).Select(TargetKey)))
            return true;
        return false;
    }

    private static string TargetKey(TargetRule t) =>
        (t.Process ?? "").Trim().ToLowerInvariant() + "|" + t.Enabled + "|" +
        (t.LevelPercent.HasValue ? t.LevelPercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + "|" +
        (t.LimitPercent.HasValue ? t.LimitPercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

    /// <summary>
    /// Снимок текущих параметров как профиль. С <paramref name="includeApps"/> запоминаются приложения (цели с их
    /// уровнями, пределами и переключателями), а с <paramref name="includeSources"/> ещё и источники голоса.
    /// </summary>
    public ProfilePreset CaptureProfile(string name, bool includeApps = false, bool includeSources = true) => new ProfilePreset
    {
        Sources = includeApps && includeSources ? EffectiveSources.ToList() : null,
        Targets = includeApps ? (this.Targets ?? DefaultTargets()).Select(t => t.Clone()).ToList() : null,
        Name = (name ?? "").Trim(),
        ThresholdPercent = ThresholdPercent,
        DuckLevelPercent = DuckLevelPercent,
        AttackMs = AttackMs,
        ReleaseMs = ReleaseMs,
        HoldMs = HoldMs,
        MinSignalMs = MinSignalMs,
        VoiceDutyPercent = VoiceDutyPercent,
        EchoGuardEnabled = EchoGuardEnabled,
        EchoLeakPercent = EchoLeakPercent,
        FirstPhraseDelayMs = FirstPhraseDelayMs,
        TalkHoldEnabled = TalkHoldEnabled,
        TalkHoldMaxMs = TalkHoldMaxMs,
        SoftReleaseEnabled = SoftReleaseEnabled,
        SoftReleaseMaxPercent = SoftReleaseMaxPercent,
        VolumeLimitEnabled = VolumeLimitEnabled,
        VolumeLimitPercent = VolumeLimitPercent
    };

    public void ApplyPreset(ProfilePreset preset)
    {
        Profile = preset.Name;
        ThresholdPercent = preset.ThresholdPercent;
        DuckLevelPercent = preset.DuckLevelPercent;
        AttackMs = preset.AttackMs;
        ReleaseMs = preset.ReleaseMs;
        HoldMs = preset.HoldMs;
        MinSignalMs = preset.MinSignalMs;
        VoiceDutyPercent = preset.VoiceDutyPercent;
        EchoGuardEnabled = preset.EchoGuardEnabled;
        EchoLeakPercent = preset.EchoLeakPercent;
        FirstPhraseDelayMs = preset.FirstPhraseDelayMs;
        TalkHoldEnabled = preset.TalkHoldEnabled;
        TalkHoldMaxMs = preset.TalkHoldMaxMs;
        SoftReleaseEnabled = preset.SoftReleaseEnabled;
        SoftReleaseMaxPercent = preset.SoftReleaseMaxPercent;
        VolumeLimitEnabled = preset.VolumeLimitEnabled;
        VolumeLimitPercent = preset.VolumeLimitPercent;
        if (preset.Sources != null && preset.Sources.Count > 0) SetSources(preset.Sources);
        if (preset.Targets != null && preset.Targets.Count > 0) Targets = preset.Targets.Select(t => t.Clone()).ToList();
        Normalize();
    }

    /// <summary>
    /// Приводит значения к допустимым диапазонам (файл мог быть отредактирован руками или пришёл
    /// из импорта). Возвращает число исправленных полей. Чистая функция проверяется тестом.
    /// </summary>
    public int Normalize()
    {
        var fixes = 0;
        int Clamp(int value, int min, int max)
        {
            var c = System.Math.Clamp(value, min, max);
            if (c != value) fixes++;
            return c;
        }

        ThresholdPercent = Clamp(ThresholdPercent, 1, 50);
        DuckLevelPercent = Clamp(DuckLevelPercent, 0, 100);
        ManualDuckSeconds = Clamp(ManualDuckSeconds, 0, 600);
        AttackMs = Clamp(AttackMs, 10, 2000);
        ReleaseMs = Clamp(ReleaseMs, 20, 5000);
        HoldMs = Clamp(HoldMs, 0, 10000);
        MinSignalMs = Clamp(MinSignalMs, 0, 1000);
        VoiceDutyPercent = Clamp(VoiceDutyPercent, 0, 90);
        EchoLeakPercent = Clamp(EchoLeakPercent, 0, 100);
        FirstPhraseDelayMs = Clamp(FirstPhraseDelayMs, 0, 3000);
        TalkHoldMaxMs = Clamp(TalkHoldMaxMs, 0, 5000);
        SoftReleaseMaxPercent = Clamp(SoftReleaseMaxPercent, 100, 500);
        ManualChangePercent = Clamp(ManualChangePercent, 1, 50);
        DuckPulsePercent = Clamp(DuckPulsePercent, 0, 100);
        VolumeLimitPercent = Clamp(VolumeLimitPercent, 10, 100);
        FeedbackUsageSeconds = Clamp(FeedbackUsageSeconds, 0, int.MaxValue);

        if (!System.Enum.IsDefined(TrayClick)) { TrayClick = TrayClickAction.ToggleWindow; fixes++; }
        if (!System.Enum.IsDefined(TrayDoubleClick)) { TrayDoubleClick = TrayClickAction.None; fixes++; }
        if (!System.Enum.IsDefined(DuckLevelDisplay)) { DuckLevelDisplay = DuckLevelDisplay.LevelTo; fixes++; }
        if (!System.Enum.IsDefined(TriggerMode)) { TriggerMode = TriggerMode.VoiceApps; fixes++; }
        // Режим «только микрофон» не существует без включённого микрофона; старые настройки
        // с TriggerMode.Microphone получают оба флага, чтобы поведение не изменилось.
        if (TriggerMode == TriggerMode.Microphone && !MicrophoneWithSources)
        {
            MicrophoneWithSources = true;
            fixes++;
        }

        OutputDeviceId ??= "";
        MicrophoneDeviceId ??= "";
        OnboardingStep = Clamp(OnboardingStep, 0, Ui.OnboardingTour.LastStep);
        SeenHints = (SeenHints ?? new List<string>())
            .Select(n => (n ?? "").Trim())
            .Where(n => n.Length > 0)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        LastRunVersion = (LastRunVersion ?? "").Trim();
        SeenVersion = (SeenVersion ?? "").Trim();
        var skippedUpdate = (SkippedUpdateVersion ?? "").Trim();
        if (skippedUpdate.Length > 0 && !Ui.ReleaseNotes.TryParse(skippedUpdate, out _))
        {
            skippedUpdate = "";
            fixes++;
        }
        SkippedUpdateVersion = skippedUpdate;
        var lastUpdateCheck = (LastUpdateCheckUtc ?? "").Trim();
        if (lastUpdateCheck.Length > 0 &&
            !System.DateTimeOffset.TryParse(lastUpdateCheck, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out _))
        {
            lastUpdateCheck = "";
            fixes++;
        }
        LastUpdateCheckUtc = lastUpdateCheck;
        var feedbackSnooze = (FeedbackPromptSnoozedUntilUtc ?? "").Trim();
        if (feedbackSnooze.Length > 0 &&
            !System.DateTimeOffset.TryParse(feedbackSnooze, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out _))
        {
            feedbackSnooze = "";
            fixes++;
        }
        FeedbackPromptSnoozedUntilUtc = feedbackSnooze;
        NeverDuck = (NeverDuck ?? new List<string>())
            .Select(n => (n ?? "").Trim())
            .Where(n => n.Length > 0)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        DeclinedTargets = (DeclinedTargets ?? new List<string>())
            .Select(n => (n ?? "").Trim())
            .Where(n => n.Length > 0)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var target in Targets ?? new List<TargetRule>())
        {
            if (target == null) continue;
            target.Process = (target.Process ?? "").Trim();
            if (target.LevelPercent.HasValue) target.LevelPercent = Clamp(target.LevelPercent.Value, 0, 100);
            if (target.LimitPercent.HasValue) target.LimitPercent = Clamp(target.LimitPercent.Value, 10, 100);
        }
        Hotkeys ??= new List<HotkeyBinding>();
        foreach (var binding in Hotkeys)
        {
            if (binding == null) continue;
            binding.Normalize();
        }
        DeletedBuiltInProfiles = (DeletedBuiltInProfiles ?? new List<string>())
            .Select(n => CanonicalBuiltInName((n ?? "").Trim()))
            .Where(n => n != null)
            .Select(n => n!)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (IsBuiltInProfile(Profile))
            DeletedBuiltInProfiles.RemoveAll(n => string.Equals(n, CanonicalBuiltInName(Profile), System.StringComparison.OrdinalIgnoreCase));
        var deletedBuiltIns = DeletedBuiltInProfiles;
        CustomProfiles = (CustomProfiles ?? new List<ProfilePreset>())
            .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name) &&
                        !(IsBuiltInProfile(p.Name) && deletedBuiltIns.Any(d => string.Equals(d, CanonicalBuiltInName(p.Name), System.StringComparison.OrdinalIgnoreCase))))
            .GroupBy(p => p.Name.Trim(), System.StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        foreach (var preset in CustomProfiles)
        {
            preset.Name = CanonicalBuiltInName(preset.Name) ?? preset.Name.Trim();
            preset.ThresholdPercent = Clamp(preset.ThresholdPercent, 1, 50);
            preset.DuckLevelPercent = Clamp(preset.DuckLevelPercent, 0, 100);
            preset.AttackMs = Clamp(preset.AttackMs, 10, 2000);
            preset.ReleaseMs = Clamp(preset.ReleaseMs, 20, 5000);
            preset.HoldMs = Clamp(preset.HoldMs, 0, 10000);
            preset.MinSignalMs = Clamp(preset.MinSignalMs, 0, 1000);
            preset.VoiceDutyPercent = Clamp(preset.VoiceDutyPercent, 0, 90);
            preset.EchoLeakPercent = Clamp(preset.EchoLeakPercent, 0, 100);
            preset.FirstPhraseDelayMs = Clamp(preset.FirstPhraseDelayMs, 0, 3000);
            preset.TalkHoldMaxMs = Clamp(preset.TalkHoldMaxMs, 0, 5000);
            preset.SoftReleaseMaxPercent = Clamp(preset.SoftReleaseMaxPercent, 100, 500);
            preset.VolumeLimitPercent = Clamp(preset.VolumeLimitPercent, 10, 100);

            preset.AutoProcess = (preset.AutoProcess ?? "").Trim();
            if (preset.AutoProcess.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase)) preset.AutoProcess = preset.AutoProcess[..^4];
            if (preset.Sources != null)
                preset.Sources = preset.Sources
                    .Select(n => (n ?? "").Trim())
                    .Where(n => n.Length > 0)
                    .Distinct(System.StringComparer.OrdinalIgnoreCase)
                    .ToList();
            if (preset.Targets != null)
            {
                preset.Targets = preset.Targets
                    .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Process))
                    .GroupBy(t => t.Process.Trim(), System.StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();
                foreach (var target in preset.Targets)
                {
                    target.Process = target.Process.Trim();
                    if (target.LevelPercent.HasValue) target.LevelPercent = Clamp(target.LevelPercent.Value, 0, 100);
                    if (target.LimitPercent.HasValue) target.LimitPercent = Clamp(target.LimitPercent.Value, 10, 100);
                }
            }
        }
        return fixes;
    }

    public void ApplyProfile(string profile)
    {
        var stored = FindProfile(profile);
        if (stored != null)
        {
            ApplyPreset(stored);
            return;
        }

        var canonical = CanonicalBuiltInName(profile);
        Profile = canonical ?? profile;
        var v = BuiltInValues(canonical ?? profile);
        DuckLevelPercent = v.DuckLevel; HoldMs = v.Hold; AttackMs = v.Attack; ReleaseMs = v.Release; ThresholdPercent = v.Threshold;
        // Нетронутый встроенный профиль не хранит свои настройки приложений, поэтому возвращает
        // приложениям общие уровни и включает их — иначе они остались бы от прошлого профиля.
        foreach (var target in Targets ?? new List<TargetRule>())
        {
            if (target == null) continue;
            target.Enabled = true;
            target.LevelPercent = null;
            target.LimitPercent = null;
        }
    }
}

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
}

public enum TriggerMode
{
    VoiceApps,
    Microphone
}

public enum HotkeyAction
{
    TogglePause,
    ForceDuck,
    RestoreVolume,
    OpenWindow,
    ToggleMicrophoneMode,
    ToggleInverseMode
}

public sealed class HotkeyBinding
{
    public string Gesture { get; set; } = "Ctrl+Alt+D";

    /// <summary>Действия, которые выполняются по порядку при нажатии. Пустой список — клавиша ничего не делает.</summary>
    public List<HotkeyAction> Actions { get; set; } = new List<HotkeyAction>();

    /// <summary>Одиночное действие из settings.json до версии 3. Читается только для миграции в <see cref="Actions"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HotkeyAction? Action { get; set; }

    public bool Enabled { get; set; } = true;

    public HotkeyBinding Clone() => new HotkeyBinding
    {
        Gesture = Gesture,
        Actions = new List<HotkeyAction>(Actions ?? new List<HotkeyAction>()),
        Enabled = Enabled
    };
}

public sealed class AppSettings
{
    /// <summary>Текущая версия схемы настроек. Повышается, когда нужна миграция старых файлов.</summary>
    public const int CurrentVersion = 3;

    /// <summary>Версия схемы в файле. 0 или 1 — до перехода на точное сопоставление процессов,
    /// 2 — горячая клавиша с одним действием (<see cref="HotkeyBinding.Action"/>).</summary>
    public int SettingsVersion { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Оставлено для совместимости со старыми settings.json. Актуальный список — <see cref="Sources"/>.</summary>
    public string SourceProcess { get; set; } = "Discord";

    /// <summary>Источники голоса. Пустой список означает «использовать SourceProcess».</summary>
    public List<string> Sources { get; set; } = new List<string>();
    public int ThresholdPercent { get; set; } = 4;
    public int DuckLevelPercent { get; set; } = 20;
    public int AttackMs { get; set; } = 120;
    public int ReleaseMs { get; set; } = 450;
    public int HoldMs { get; set; } = 900;
    public int MinSignalMs { get; set; } = 60;

    /// <summary>Доля времени выше порога за последние 700 мс, нужная чтобы счесть сигнал голосом.
    /// Отсекает короткие звуки Discord (уведомления, вход/выход, клики) при пустом войсе. 0 — выключено.</summary>
    public int VoiceDutyPercent { get; set; } = 35;

    /// <summary>Откуда брать сигнал: из приложений голосового чата или с микрофона.</summary>
    public TriggerMode TriggerMode { get; set; } = TriggerMode.VoiceApps;

    /// <summary>Инверсный режим использует отдельный список игр вместо музыкальных целей.</summary>
    public bool InverseMode { get; set; }
    public List<TargetRule> GameTargets { get; set; } = new List<TargetRule>();

    /// <summary>Глобальные горячие клавиши. Пустой список — клавиш нет.</summary>
    public List<HotkeyBinding> Hotkeys { get; set; } = new List<HotkeyBinding>();

    public bool StartMinimized { get; set; }
    public bool AutoStart { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoAddNewTargets { get; set; } = true;
    public string Profile { get; set; } = "Игры";

    /// <summary>Язык интерфейса: "auto" (как в Windows), "ru" или "en".</summary>
    public string Language { get; set; } = "auto";
    public List<TargetRule> Targets { get; set; } = DefaultTargets();

    // Шаблоны: без * — точное имя процесса, с * — любой кусок (см. AudioDuckingEngine.IsProcessMatch).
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

    /// <summary>Список, который сейчас приглушается: игры в инверсном режиме, иначе музыка.</summary>
    [JsonIgnore]
    public List<TargetRule> ActiveTargets
    {
        get
        {
            if (!InverseMode) return Targets ??= DefaultTargets();
            return GameTargets ??= new List<TargetRule>();
        }
    }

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
    /// а <c>browser</c> — <c>YandexBrowser</c>. После ужесточения такие правила перестали работать,
    /// поэтому при загрузке старого файла они заменяются эквивалентными шаблонами.
    /// </summary>
    private static readonly Dictionary<string, string> LegacyTargetUpgrades = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
    {
        ["opera"] = "opera*",
        ["browser"] = "*browser*",
        ["yandexmusic"] = "*yandexmusic*",
        ["yandex"] = "*yandex*",
        ["music"] = "*music*",
        ["chrome"] = "chrome",      // точное имя и раньше было корректным — оставляем как есть
        ["msedge"] = "msedge",
        ["firefox"] = "firefox",
        ["vlc"] = "vlc",
    };

    /// <summary>
    /// Приводит правила целей из старого файла к шаблонам нового сопоставления.
    /// Возвращает число изменённых правил. Чистая функция — проверяется тестом.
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
    /// Возвращает число перенесённых привязок. Чистая функция — проверяется тестом.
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
        }
        hotkeys.RemoveAll(h => h == null);
        return migrated;
    }

    public AppSettings Clone() => new AppSettings
    {
        SettingsVersion = SettingsVersion,
        Enabled = Enabled,
        SourceProcess = SourceProcess,
        Sources = new List<string>(Sources ?? new List<string>()),
        ThresholdPercent = ThresholdPercent,
        DuckLevelPercent = DuckLevelPercent,
        AttackMs = AttackMs,
        ReleaseMs = ReleaseMs,
        HoldMs = HoldMs,
        MinSignalMs = MinSignalMs,
        VoiceDutyPercent = VoiceDutyPercent,
        TriggerMode = TriggerMode,
        InverseMode = InverseMode,
        GameTargets = (GameTargets ?? new List<TargetRule>()).Select(t => new TargetRule { Process = t.Process, Enabled = t.Enabled, LevelPercent = t.LevelPercent }).ToList(),
        Hotkeys = (Hotkeys ?? new List<HotkeyBinding>()).Select(h => h.Clone()).ToList(),
        StartMinimized = StartMinimized,
        AutoStart = AutoStart,
        CloseToTray = CloseToTray,
        AutoAddNewTargets = AutoAddNewTargets,
        Profile = Profile,
        Language = Language,
        Targets = Targets.Select(t => new TargetRule { Process = t.Process, Enabled = t.Enabled, LevelPercent = t.LevelPercent }).ToList()
    };

    public void ApplyProfile(string profile)
    {
        Profile = profile;
        switch (profile)
        {
            case "Работа":
                DuckLevelPercent = 30; HoldMs = 1200; AttackMs = 150; ReleaseMs = 600; ThresholdPercent = 5; break;
            case "Ночь":
                DuckLevelPercent = 8; HoldMs = 1500; AttackMs = 90; ReleaseMs = 700; ThresholdPercent = 3; break;
            default:
                DuckLevelPercent = 18; HoldMs = 800; AttackMs = 110; ReleaseMs = 420; ThresholdPercent = 4; break;
        }
    }
}

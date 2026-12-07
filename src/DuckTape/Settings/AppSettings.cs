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

public sealed class AppSettings
{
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
    public bool StartMinimized { get; set; }
    public bool AutoStart { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoAddNewTargets { get; set; } = true;
    public string Profile { get; set; } = "Игры";
    public List<TargetRule> Targets { get; set; } = DefaultTargets();

    public static List<TargetRule> DefaultTargets() => new List<TargetRule>
    {
        new TargetRule { Process = "Spotify" },
        new TargetRule { Process = "YandexMusic" },
        new TargetRule { Process = "Яндекс Музыка" },
        new TargetRule { Process = "chrome" },
        new TargetRule { Process = "msedge" },
        new TargetRule { Process = "firefox" },
        new TargetRule { Process = "opera" },
        new TargetRule { Process = "browser" },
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

    public AppSettings Clone() => new AppSettings
    {
        Enabled = Enabled,
        SourceProcess = SourceProcess,
        Sources = new List<string>(Sources ?? new List<string>()),
        ThresholdPercent = ThresholdPercent,
        DuckLevelPercent = DuckLevelPercent,
        AttackMs = AttackMs,
        ReleaseMs = ReleaseMs,
        HoldMs = HoldMs,
        MinSignalMs = MinSignalMs,
        StartMinimized = StartMinimized,
        AutoStart = AutoStart,
        CloseToTray = CloseToTray,
        AutoAddNewTargets = AutoAddNewTargets,
        Profile = Profile,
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

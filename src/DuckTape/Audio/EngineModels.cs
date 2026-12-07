using System.Collections.Generic;

namespace DuckTape.Audio;

public enum EngineStatus
{
    Off,
    Listening,
    Ducking,
    SourceMissing,
    DeviceMissing
}

public sealed class SessionInfo
{
    public string Process { get; set; } = "";
    public uint Pid { get; set; }
    public float Volume { get; set; }
    public float Peak { get; set; }
    public bool IsSource { get; set; }
    public bool IsTarget { get; set; }
}

public sealed class EngineSnapshot
{
    public EngineStatus Status { get; set; }
    public double SourcePeak { get; set; }
    public double DuckAmount { get; set; }
    public bool Speaking { get; set; }
    public bool Paused { get; set; }
    public string DeviceName { get; set; } = "";
    public int TargetLevelPercent { get; set; }
    public List<SessionInfo> Sessions { get; set; } = new List<SessionInfo>();
}

public sealed class DuckEvent
{
    public System.DateTime At { get; set; }
    public string Text { get; set; } = "";
}

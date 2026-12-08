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

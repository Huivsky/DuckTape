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
using DuckTape.Audio;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape.Tray;

public enum TrayMenuStatusKind
{
    Off,
    Paused,
    Listening,
    Ducking,
    Error
}

public sealed record TrayProfileItem(string Name, string DisplayName, bool IsActive, bool IsModified, string ModifiedText);

/// <summary>Готовое состояние меню трея на момент открытия или обновления.</summary>
public sealed class TrayMenuModel
{
    public TrayMenuStatusKind StatusKind { get; init; }
    public string StatusText { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public string PowerActionText { get; init; } = "";
    public string ForceDuckActionText { get; init; } = "";
    public IReadOnlyList<TrayProfileItem> Profiles { get; init; } = Array.Empty<TrayProfileItem>();
    public string? UpdateText { get; init; }
}

/// <summary>
/// Собирает подписи меню и подсказку иконки из настроек и состояния движка.
/// Вынесено отдельно от WPF и WinForms, чтобы проверяться без реального трея.
/// </summary>
public static class TrayMenuModelFactory
{
    public const int TooltipMaxLength = 63;

    public static TrayMenuModel Build(
        AppSettings settings,
        bool paused,
        EngineStatus lastStatus,
        bool forceDucked,
        string? availableVersion)
    {
        var effectiveStatus = !settings.Enabled || paused ? EngineStatus.Off : lastStatus;
        var statusKind = effectiveStatus switch
        {
            EngineStatus.Listening => TrayMenuStatusKind.Listening,
            EngineStatus.Ducking => TrayMenuStatusKind.Ducking,
            EngineStatus.SourceMissing or EngineStatus.DeviceMissing => TrayMenuStatusKind.Error,
            _ when settings.Enabled && paused => TrayMenuStatusKind.Paused,
            _ => TrayMenuStatusKind.Off
        };
        var statusText = statusKind switch
        {
            TrayMenuStatusKind.Listening => Loc.T("Слушает"),
            TrayMenuStatusKind.Ducking => Loc.T("Приглушает"),
            TrayMenuStatusKind.Paused => Loc.T("Пауза"),
            TrayMenuStatusKind.Error => effectiveStatus == EngineStatus.DeviceMissing
                ? Loc.T("Нет устройства")
                : Loc.T("Нет источника"),
            _ => Loc.T("Выключен")
        };

        var profiles = settings.AvailableProfileNames()
            .Select(name =>
            {
                var active = string.Equals(name, settings.Profile, StringComparison.OrdinalIgnoreCase);
                return new TrayProfileItem(name, Loc.T(name), active, active && settings.IsProfileModified(), Loc.T("изменён"));
            })
            .ToList();

        return new TrayMenuModel
        {
            StatusKind = statusKind,
            StatusText = statusText,
            ProfileName = Loc.T(settings.Profile ?? ""),
            PowerActionText = settings.Enabled && !paused ? Loc.T("Выключить") : Loc.T("Включить"),
            ForceDuckActionText = forceDucked
                ? Loc.T("Вернуть громкость")
                : ManualDuckText(settings.ManualDuckSeconds),
            Profiles = profiles,
            UpdateText = string.IsNullOrWhiteSpace(availableVersion)
                ? null
                : Loc.F("Доступно обновление {0}", availableVersion)
        };
    }

    public static string ManualDuckText(int seconds)
    {
        seconds = Math.Clamp(seconds, 0, 600);
        return seconds > 0
            ? Loc.F("Приглушить сейчас ({0} с)", seconds)
            : Loc.T("Приглушить сейчас");
    }

    /// <summary>Короткая подсказка иконки трея: состояние словами, не длиннее лимита NotifyIcon.</summary>
    public static string Tooltip(AppSettings settings, bool paused, EngineStatus lastStatus)
    {
        string key;
        if (!settings.Enabled) key = "DuckTape: выключен";
        else if (paused) key = "DuckTape: пауза";
        else
        {
            key = lastStatus switch
            {
                EngineStatus.Ducking => "DuckTape: приглушает",
                EngineStatus.SourceMissing => "DuckTape: нет источника",
                EngineStatus.DeviceMissing => "DuckTape: нет устройства",
                EngineStatus.Off => "DuckTape: выключен",
                _ => "DuckTape: слушает"
            };
        }

        var text = Loc.T(key);
        return text.Length > TooltipMaxLength ? text.Substring(0, TooltipMaxLength) : text;
    }
}

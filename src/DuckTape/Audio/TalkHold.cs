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

namespace DuckTape.Audio;

/// <summary>
/// Удержание приглушения «по ходу разговора». Чистая логика без COM и таймеров.
///
/// Проблема: человек говорит, делает короткую паузу между фразами (вдохнуть, подумать),
/// и продолжает. Если держать музыку приглушённой только фиксированный <c>HoldMs</c>,
/// в каждую такую паузу музыка успевает всплыть и тут же нырнуть обратно — получается
/// раздражающая «скачка» громкости.
///
/// Решение: пока идёт активный разговор, удержание само растягивается. Мы копим
/// «активность разговора» 0..1: она растёт, пока звучит голос, и медленно спадает в тишине.
/// Фактическое удержание = <c>HoldMs</c> + активность × <see cref="BridgeMs"/>. В разгар
/// разговора паузы до ~2 с не отпускают музыку, а когда разговор по-настоящему закончился,
/// активность за несколько секунд спадает, и музыка возвращается в обычный срок.
/// </summary>
public sealed class TalkHold
{
    /// <summary>За сколько секунд непрерывного голоса активность доходит до максимума.</summary>
    public const double RiseSeconds = 1.2;

    /// <summary>За сколько секунд тишины активность спадает с максимума до нуля.</summary>
    public const double FallSeconds = 3.5;

    /// <summary>Максимальная добавка к удержанию в разгар разговора по умолчанию, мс (настройка <c>TalkHoldMaxMs</c>).</summary>
    public const double BridgeMs = 1800;

    private double _activity;
    private DateTime? _lastAt;
    private DateTime _lastVoiceAt = DateTime.MinValue;

    /// <summary>Текущая активность разговора 0..1. Для диагностики.</summary>
    public double Activity => _activity;

    /// <summary>Фактическое удержание на прошлом замере, мс. Для диагностики.</summary>
    public double EffectiveHoldMs { get; private set; }

    public void Reset()
    {
        _activity = 0;
        _lastAt = null;
        _lastVoiceAt = DateTime.MinValue;
        EffectiveHoldMs = 0;
    }

    /// <summary>
    /// Принимает очередной замер (звучит ли сейчас голос) и возвращает true, пока музыку
    /// нужно держать приглушённой с учётом адаптивного удержания.
    /// </summary>
    public bool Update(bool voiceNow, DateTime now, int baseHoldMs, double bridgeMs = BridgeMs)
    {
        var dt = _lastAt.HasValue ? (now - _lastAt.Value).TotalSeconds : 0;
        if (dt < 0 || dt > 2) dt = 0; // старт, сброс или долгий разрыв таймера
        _lastAt = now;

        if (voiceNow)
        {
            // При первом же тике голоса слегка поднимаем активность, даже если dt ещё 0.
            _activity = Math.Min(1.0, _activity + Math.Max(dt, 0.001) / RiseSeconds);
            _lastVoiceAt = now;
        }
        else
        {
            _activity = Math.Max(0.0, _activity - dt / FallSeconds);
        }

        EffectiveHoldMs = Math.Max(0, baseHoldMs) + _activity * Math.Max(0, bridgeMs);

        if (_lastVoiceAt == DateTime.MinValue) return voiceNow;
        return (now - _lastVoiceAt).TotalMilliseconds <= EffectiveHoldMs;
    }
}

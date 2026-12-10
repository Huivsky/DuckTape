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

namespace DuckTape.Audio;

/// <summary>
/// Решает, считать ли сигнал источника голосом. Чистая логика без COM и таймеров,
/// чтобы её можно было проверять тестом на синтетических последовательностях.
///
/// Две ступени фильтра ложного приглушения:
///  1) minSignalMs — сигнал должен держаться выше порога непрерывно хотя бы столько;
///  2) dutyPercent — за последние <see cref="WindowMs"/> доля времени выше порога должна
///     быть не ниже этого значения. Редкие короткие всплески Discord в пустом войсе
///     (уведомления, вход/выход, щелчки) дают низкую долю и отсекаются, а речь держит
///     высокую. 0 — вторая ступень выключена.
/// </summary>
public sealed class VoiceGate
{
    public const double WindowMs = 700;

    /// <summary>
    /// Пока с последнего подтверждённого голоса прошло не больше этого времени, короткий провал
    /// сигнала (пауза между словами, дыхание) не заставляет заново набирать minSignalMs.
    /// Иначе каждая пауза в 100 мс съедала бы начало следующей фразы.
    /// </summary>
    public const double ReArmMs = 400;

    /// <summary>
    /// Холодный старт по умолчанию для вызовов без явного значения (синтетические тесты). После долгой
    /// тишины первый сигнал должен прожить дольше обычного: замер Discord показал одиночные звуки
    /// входа/выхода до 1,14 с, 1,2 с отсекают их. В приложении значение берётся из настройки
    /// <c>FirstPhraseDelayMs</c> (по умолчанию 0 — реакция сразу). После подтверждённой речи ворота
    /// остаются тёплыми, поэтому следующие фразы начинаются без этой задержки.
    /// </summary>
    public const double ColdStartMs = 1200;

    /// <summary>Сколько после подтверждённого голоса разговор считается продолжающимся.</summary>
    public const double ConversationWarmMs = 5000;

    private readonly Queue<Slice> _window = new Queue<Slice>();
    private DateTime? _runSince;
    private DateTime? _lastAboveAt;
    private DateTime? _lastVoiceAt;
    private DateTime? _lastSampleAt;
    private bool _lastSampleAbove;

    private readonly struct Slice
    {
        public readonly DateTime At;
        public readonly double DurationMs;
        public readonly bool Above;

        public Slice(DateTime at, double durationMs, bool above)
        {
            At = at;
            DurationMs = durationMs;
            Above = above;
        }
    }

    /// <summary>
    /// Примерная задержка первой реакции на голос после тишины, мс: сколько непрерывного сигнала
    /// нужно, чтобы ворота открылись. Показывается пользователю рядом с настройками.
    /// </summary>
    public static double FirstReactionMs(int minSignalMs, int dutyPercent, double coldStartMs)
    {
        var continuity = Math.Max(0, minSignalMs);
        if (dutyPercent <= 0) return continuity;
        var density = WindowMs * Math.Clamp(dutyPercent, 0, 100) / 100.0;
        return Math.Max(Math.Max(continuity, Math.Max(0, coldStartMs)), density);
    }

    /// <summary>Доля времени выше порога в текущем окне, 0–100. Для диагностики.</summary>
    public double DutyPercent { get; private set; }

    public void Reset()
    {
        _window.Clear();
        _runSince = null;
        _lastAboveAt = null;
        _lastVoiceAt = null;
        _lastSampleAt = null;
        _lastSampleAbove = false;
        DutyPercent = 0;
    }

    /// <summary>Принимает очередной замер и возвращает true, если сейчас звучит голос.</summary>
    public bool Update(bool above, DateTime now, int minSignalMs, int dutyPercent, double coldStartMs = ColdStartMs)
    {
        // Интервал между замерами относим к состоянию предыдущего замера.
        if (_lastSampleAt.HasValue)
        {
            var sliceMs = (now - _lastSampleAt.Value).TotalMilliseconds;
            if (sliceMs > 0 && sliceMs < 2000)
                _window.Enqueue(new Slice(now, sliceMs, _lastSampleAbove));
            else if (sliceMs >= 2000)
                _window.Clear(); // долгий разрыв (сон, пауза таймера): старое окно недействительно
        }
        _lastSampleAt = now;
        _lastSampleAbove = above;

        var cutoff = now.AddMilliseconds(-WindowMs);
        while (_window.Count > 0 && _window.Peek().At < cutoff)
            _window.Dequeue();

        double total = 0, aboveMs = 0;
        foreach (var slice in _window)
        {
            total += slice.DurationMs;
            if (slice.Above) aboveMs += slice.DurationMs;
        }
        // Пока окно не наполнилось (старт, сброс, долгий разрыв), недостающее время
        // считаем тишиной: иначе первый же щелчок после запуска дал бы долю 100%.
        DutyPercent = aboveMs / Math.Max(total, WindowMs) * 100.0;

        if (!above)
        {
            // Короткая пауза между словами (<= ReArmMs) не рвёт прогон активности; долгая — рвёт.
            if (_lastAboveAt.HasValue && (now - _lastAboveAt.Value).TotalMilliseconds > ReArmMs)
                _runSince = null;
            return false;
        }

        // Прогон активности: начинается при первом сигнале и продолжается через паузы короче ReArmMs.
        // Так один непрерывный звук Discord и бугристая речь меряются одинаково — по возрасту прогона,
        // а не по длине одного непрерывного куска, которого у настоящей речи почти не бывает.
        if (!_runSince.HasValue ||
            (_lastAboveAt.HasValue && (now - _lastAboveAt.Value).TotalMilliseconds > ReArmMs))
            _runSince = now;
        _lastAboveAt = now;

        var sinceVoiceMs = _lastVoiceAt.HasValue ? (now - _lastVoiceAt.Value).TotalMilliseconds : double.PositiveInfinity;
        var conversationWarm = sinceVoiceMs <= ConversationWarmMs;
        // Холодный старт работает только вместе с фильтром плотности: duty=0 означает «без фильтров».
        var requiredSignalMs = conversationWarm || dutyPercent <= 0
            ? Math.Max(0, minSignalMs)
            : Math.Max(Math.Max(0, coldStartMs), minSignalMs);
        if ((now - _runSince.Value).TotalMilliseconds < requiredSignalMs)
            return false;

        // Задержка начала приглушения при речи после тишины = WindowMs * dutyPercent / 100
        // (при 35% это около 245 мс). Это цена за отсечение коротких всплесков.
        if (dutyPercent > 0 && DutyPercent < dutyPercent)
            return false;

        _lastVoiceAt = now;
        return true;
    }
}

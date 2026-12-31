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

namespace DuckTape.Ui;

/// <summary>Приоритет реплики утки: чем больше значение, тем важнее показать её первой.</summary>
public enum DuckPhrasePriority
{
    Event = 10,
    Hint = 20,
    Feedback = 30,
    Echo = 40,
    AutoAdd = 50,
    Update = 60,
    Click = 70
}

/// <summary>Кнопка под репликой. Действие обрабатывает окно по идентификатору.</summary>
public sealed record DuckPhraseButton(string Label, string ActionId, bool Primary = false);

/// <summary>Одна реплика в пузыре утки. Lifetime задаёт время жизни для коротких событий и кликов.</summary>
public sealed record DuckPhrase(
    string Id,
    DuckPhrasePriority Priority,
    string Text,
    IReadOnlyList<DuckPhraseButton>? Buttons = null,
    TimeSpan? Lifetime = null);

/// <summary>
/// Очередь реплик с одним активным пузырём. В слотах хранятся предложения по идентификатору:
/// повторная установка обновляет текст и сбрасывает срок жизни, а приоритет решает, что видно.
/// </summary>
public sealed class DuckPhraseQueue
{
    private sealed class Entry
    {
        public DuckPhrase Phrase = null!;
        public DateTime? ExpiresAtUtc;
        public long Sequence;
    }

    private readonly Dictionary<string, Entry> _slots = new(StringComparer.Ordinal);
    private long _sequence;

    public DuckPhrase? Current { get; private set; }
    public DateTime? NextExpiryUtc { get; private set; }

    public bool Set(DuckPhrase phrase, DateTime utcNow)
    {
        if (phrase == null || string.IsNullOrWhiteSpace(phrase.Id)) return false;
        PruneExpired(utcNow);
        if (_slots.TryGetValue(phrase.Id, out var existing) && SamePhrase(existing.Phrase, phrase))
            return false;
        var expires = phrase.Lifetime is { } lifetime && lifetime > TimeSpan.Zero
            ? utcNow + lifetime
            : (DateTime?)null;
        _slots[phrase.Id] = new Entry
        {
            Phrase = phrase,
            ExpiresAtUtc = expires,
            Sequence = ++_sequence
        };
        return Recompute();
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !_slots.Remove(id)) return false;
        return Recompute();
    }

    public bool Prune(DateTime utcNow)
    {
        if (!PruneExpired(utcNow)) return false;
        return Recompute();
    }

    public void Clear()
    {
        _slots.Clear();
        Recompute();
    }

    private static bool SamePhrase(DuckPhrase a, DuckPhrase b)
    {
        if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal) ||
            a.Priority != b.Priority ||
            !string.Equals(a.Text, b.Text, StringComparison.Ordinal) ||
            a.Lifetime != b.Lifetime)
            return false;
        var ac = a.Buttons?.Count ?? 0;
        var bc = b.Buttons?.Count ?? 0;
        if (ac != bc) return false;
        for (var i = 0; i < ac; i++)
        {
            var x = a.Buttons![i];
            var y = b.Buttons![i];
            if (x.Primary != y.Primary ||
                !string.Equals(x.Label, y.Label, StringComparison.Ordinal) ||
                !string.Equals(x.ActionId, y.ActionId, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private bool PruneExpired(DateTime utcNow)
    {
        List<string>? expired = null;
        foreach (var pair in _slots)
        {
            if (pair.Value.ExpiresAtUtc is { } until && until <= utcNow)
                (expired ??= new List<string>()).Add(pair.Key);
        }
        if (expired == null) return false;
        foreach (var id in expired) _slots.Remove(id);
        return true;
    }

    private bool Recompute()
    {
        DuckPhrase? best = null;
        DuckPhrase? bestPhrase = null;
        var bestSequence = long.MinValue;
        DateTime? next = null;
        foreach (var entry in _slots.Values)
        {
            if (entry.ExpiresAtUtc is { } until && (next == null || until < next)) next = until;
            if (best != null)
            {
                var priority = (int)entry.Phrase.Priority;
                var bestPriority = (int)best.Priority;
                if (priority < bestPriority || (priority == bestPriority && entry.Sequence <= bestSequence))
                    continue;
            }
            bestPhrase = entry.Phrase;
            bestSequence = entry.Sequence;
            best = bestPhrase;
        }

        var changed = !ReferenceEquals(Current, bestPhrase) || NextExpiryUtc != next;
        Current = bestPhrase;
        NextExpiryUtc = next;
        return changed;
    }
}

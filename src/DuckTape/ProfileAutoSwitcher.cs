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
using System.Threading;
using System.Windows.Threading;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Автопереключение сценариев: пока запущено приложение из <see cref="ProfilePreset.AutoProcess"/>, действует этот
/// профиль; когда приложение закрыли, возвращаются параметры, которые были до переключения.
/// Если во время автопрофиля пользователь сам выбрал другой, DuckTape не спорит и ждёт, пока приложение
/// закроют. Процессы опрашиваются раз в 5 с в пуле потоков и только если есть хотя бы одно правило;
/// решение и смена профиля выполняются в UI-потоке, как и любая другая правка настроек.
/// </summary>
public sealed class ProfileAutoSwitcher : IDisposable
{
    private readonly SettingsStore _store;
    private readonly Dispatcher _dispatcher;
    private readonly Action<string> _onSwitched;
    private readonly Timer _timer;
    private readonly HashSet<string> _suppressed = new(StringComparer.OrdinalIgnoreCase);
    private string? _autoProfile;
    private ProfilePreset? _returnState;
    private volatile bool _hasRules;
    private int _busy;
    private volatile bool _disposed;

    public ProfileAutoSwitcher(SettingsStore store, Dispatcher dispatcher, Action<string> onSwitched)
    {
        _store = store;
        _dispatcher = dispatcher;
        _onSwitched = onSwitched;
        RefreshRules(store.Current);
        store.Changed += RefreshRules;
        _timer = new Timer(Tick, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
    }

    private void RefreshRules(AppSettings settings) =>
        _hasRules = _autoProfile != null ||
                    (settings.CustomProfiles ?? new List<ProfilePreset>()).Any(p => !string.IsNullOrWhiteSpace(p.AutoProcess));

    private void Tick(object? state)
    {
        if (_disposed || !_hasRules) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var running = RunningProcessNames();
            _dispatcher.BeginInvoke(new Action(() =>
            {
                try { Apply(running); }
                catch (Exception ex) { Log.Warn("profile.auto", ex); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            }));
        }
        catch (Exception ex)
        {
            Log.Warn("profile.auto", ex);
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private static HashSet<string> RunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            try { names.Add(process.ProcessName); }
            catch (InvalidOperationException) { /* процесс успел завершиться, просто пропускаем */ }
            finally { process.Dispose(); }
        }
        return names;
    }

    private void Apply(HashSet<string> running)
    {
        if (_disposed) return;
        var s = _store.Current;
        var rules = (s.CustomProfiles ?? new List<ProfilePreset>())
            .Where(p => !string.IsNullOrWhiteSpace(p.AutoProcess))
            .ToList();
        // Отказ пользователя действует, пока приложение не закроют.
        _suppressed.RemoveWhere(name => !rules.Any(r =>
            string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase) && ProfileAutoRules.IsRunning(r.AutoProcess, running)));

        var (action, rule) = ProfileAutoRules.Decide(s.Profile, rules, running, _autoProfile, _suppressed);
        switch (action)
        {
            case AutoAction.Forget:
                Log.Info("profile.auto", "Профиль выбран вручную, автопереключение ждёт закрытия приложения: " + _autoProfile);
                _suppressed.Add(_autoProfile!);
                _autoProfile = null;
                _returnState = null;
                break;

            case AutoAction.Return:
            {
                var back = _returnState;
                var from = _autoProfile;
                _autoProfile = null;
                _returnState = null;
                if (back == null) break;
                s.ApplyPreset(back);
                _store.NotifyChanged();
                Log.Info("profile.auto", "Приложение закрыто, возвращён профиль " + back.Name + " (был " + from + ")");
                _onSwitched(string.Format(Loc.T("Приложение закрыто, возвращён профиль «{0}»."), Loc.T(back.Name)));
                break;
            }

            case AutoAction.SwitchTo when rule != null:
                _returnState = s.CaptureProfile(s.Profile, rule.HasApps);
                _autoProfile = rule.Name;
                s.ApplyPreset(rule);
                _store.NotifyChanged();
                Log.Info("profile.auto", "Запущено " + rule.AutoProcess + ", включён профиль " + rule.Name + " (вернётся " + _returnState.Name + ")");
                _onSwitched(string.Format(Loc.T("Запущено {0}: включён профиль «{1}»."), AppVisuals.DisplayName(rule.AutoProcess), rule.Name));
                break;
        }
        RefreshRules(s);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _store.Changed -= RefreshRules;
        _timer.Dispose();
    }
}

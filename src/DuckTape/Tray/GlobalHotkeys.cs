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
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape.Tray;

/// <summary>
/// Глобальные горячие клавиши поверх RegisterHotKey. Сообщения ловит скрытое
/// message-only окно, поэтому клавиши работают и когда окно DuckTape спрятано в трей.
/// </summary>
public sealed class GlobalHotkeys : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly Action<HotkeyAction, HotkeyBinding> _onTriggered;
    private readonly HwndSource _source;
    private readonly Dictionary<int, HotkeyBinding> _registered = new();
    private int _nextId = 0xD0C0;
    private bool _disposed;

    public GlobalHotkeys(Action<HotkeyAction, HotkeyBinding> onTriggered)
    {
        _onTriggered = onTriggered ?? throw new ArgumentNullException(nameof(onTriggered));
        var parameters = new HwndSourceParameters("DuckTape.Hotkeys")
        {
            // HWND_MESSAGE: окно не рисуется и не попадает в список окон.
            ParentWindow = new IntPtr(-3)
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// Перерегистрирует все включённые комбинации. Возвращает ошибку для каждой привязки, которую
    /// Windows не отдала (занята системой или другой программой) или которая записана неверно.
    /// </summary>
    public IReadOnlyDictionary<HotkeyBinding, string> Apply(IEnumerable<HotkeyBinding>? bindings)
    {
        UnregisterAll();
        var list = (bindings ?? Array.Empty<HotkeyBinding>()).Where(b => b != null).ToList();
        var errors = new Dictionary<HotkeyBinding, string>(Validate(list));

        foreach (var binding in list)
        {
            if (!binding.Enabled || errors.ContainsKey(binding)) continue;
            if (binding.Actions == null || binding.Actions.Count == 0) continue; // нечего выполнять, и регистрировать незачем
            if (!TryParse(binding.Gesture, out var mods, out var vk, out _)) continue;

            var id = _nextId++;
            if (RegisterHotKey(_source.Handle, id, mods | ModNoRepeat, vk))
                _registered[id] = binding.Clone(); // снимок настроек действия на момент регистрации
            else
                errors[binding] = Loc.T("Занята системой или другой программой");
        }

        return errors;
    }

    /// <summary>
    /// Ошибки записи без обращения к Windows: нет модификатора или мусор, повтор той же комбинации
    /// у другой включённой привязки. Чистая логика проверяется smoke-тестом.
    /// </summary>
    public static Dictionary<HotkeyBinding, string> Validate(IReadOnlyList<HotkeyBinding> bindings)
    {
        var errors = new Dictionary<HotkeyBinding, string>();
        var owners = new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in bindings)
        {
            if (binding == null || !binding.Enabled) continue;
            if (!TryParse(binding.Gesture, out _, out _, out var normalized))
            {
                errors[binding] = Loc.T("Нужна клавиша с Ctrl, Alt, Shift или Win");
                continue;
            }
            if (owners.ContainsKey(normalized))
                errors[binding] = Loc.T("Такое сочетание уже есть выше");
            else
                owners[normalized] = binding;
        }
        return errors;
    }

    /// <summary>Выполняет действия по порядку; сбой одного не мешает остальным. Возвращает число выполненных.</summary>
    public static int Execute(IEnumerable<HotkeyAction> actions, Action<HotkeyAction> run)
    {
        var done = 0;
        foreach (var action in actions)
        {
            try { run(action); done++; }
            catch (Exception ex) { Log.Warn("hotkey.invoke", ex); }
        }
        return done;
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered.Keys.ToList())
        {
            try { UnregisterHotKey(_source.Handle, id); }
            catch (Exception ex) { Log.Warn("hotkey.unregister", ex); }
        }
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey) return IntPtr.Zero;
        if (!_registered.TryGetValue(wParam.ToInt32(), out var binding)) return IntPtr.Zero;

        handled = true;
        Execute(binding.Actions ?? new List<HotkeyAction>(), action => _onTriggered(action, binding));
        return IntPtr.Zero;
    }

    /// <summary>
    /// Разбирает строку вида «Ctrl+Alt+D». Чистая логика без WinAPI проверяется smoke-тестом.
    /// Требуется хотя бы один модификатор, иначе клавиша перехватывала бы ввод во всей системе.
    /// </summary>
    public static bool TryParse(string? gesture, out uint modifiers, out uint virtualKey, out string normalized)
    {
        modifiers = 0;
        virtualKey = 0;
        normalized = "";
        if (string.IsNullOrWhiteSpace(gesture)) return false;

        var keyName = "";
        foreach (var raw in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;

            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control": modifiers |= ModControl; continue;
                case "alt": modifiers |= ModAlt; continue;
                case "shift": modifiers |= ModShift; continue;
                case "win":
                case "windows": modifiers |= ModWin; continue;
            }

            if (keyName.Length > 0) return false; // две обычные клавиши в одной комбинации
            keyName = part;
        }

        if (modifiers == 0 || keyName.Length == 0) return false;
        if (!Enum.TryParse<Key>(keyName, true, out var key) || key == Key.None) return false;

        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return false;
        virtualKey = (uint)vk;

        var parts = new List<string>(4);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        normalized = string.Join("+", parts);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            UnregisterAll();
            _source.RemoveHook(WndProc);
            _source.Dispose();
        }
        catch (Exception ex) { Log.Warn("hotkey.dispose", ex); }
    }
}

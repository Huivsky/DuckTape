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
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DuckTape.Settings;

namespace DuckTape.Ui;

/// <summary>
/// Общий слой привязки настроек к окну. Один и тот же параметр показан в нескольких местах — на «Ленте»,
/// в выезжающей панели Quick setup и на странице «Настройки». Каждый параметр регистрируется
/// здесь один раз вместе со всеми своими элементами, а <see cref="Refresh"/> переносит значения из
/// <see cref="AppSettings"/> во все места сразу. Обратное направление (элемент → настройки) остаётся
/// в обработчиках событий окна. Вызывать из потока интерфейса, под флагом «идёт загрузка»,
/// чтобы обработчики не сохраняли настройки обратно.
/// </summary>
public sealed class SettingsMirror
{
    private readonly List<Action<AppSettings>> _views = new();

    /// <summary>Число зарегистрированных представлений.</summary>
    public int Count => _views.Count;

    /// <summary>Произвольное обновление: подписи, подсказки, составные элементы.</summary>
    public void Add(Action<AppSettings> refresh) => _views.Add(refresh);

    /// <summary>Обновление, которое читает настройки само.</summary>
    public void Add(Action refresh) => _views.Add(_ => refresh());

    /// <summary>Несколько ползунков одного числового параметра.</summary>
    public void Sliders(Func<AppSettings, double> get, params Slider[] sliders) => _views.Add(s =>
    {
        var value = get(s);
        foreach (var slider in sliders)
            if (Math.Abs(slider.Value - value) > 0.001) slider.Value = value;
    });

    /// <summary>Несколько переключателей одного флага.</summary>
    public void Toggles(Func<AppSettings, bool> get, params ToggleButton[] toggles) => _views.Add(s =>
    {
        var value = get(s);
        foreach (var toggle in toggles) toggle.IsChecked = value;
    });

    /// <summary>Вариант выбора (радиокнопки в нескольких местах): отмечен, когда <paramref name="isSelected"/> истинно.</summary>
    public void Option(Func<AppSettings, bool> isSelected, params ToggleButton[] buttons) => Toggles(isSelected, buttons);

    public void Clear() => _views.Clear();

    public void Refresh(AppSettings settings)
    {
        foreach (var view in _views) view(settings);
    }
}

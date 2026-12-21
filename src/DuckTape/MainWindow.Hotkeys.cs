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
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;
using Path = System.Windows.Shapes.Path;

namespace DuckTape;

/// <summary>
/// Горячие клавиши на странице «Настройки»: карточки, запись сочетания, действия, стандартные клавиши; показ окна по клавише.
/// </summary>
public partial class MainWindow
{
    // ──────────────────── горячие клавиши ────────────────────

    /// <summary>Показать окно по глобальной горячей клавише, даже если оно скрыто в трее.</summary>
    public void ShowFromExternal()
    {
        var wasHidden = !IsVisible || WindowState == WindowState.Minimized;
        var reduceMotion = _settingsStore.Current.ReduceMotion;
        if (wasHidden) WindowReveal.Prepare(this, reduceMotion);
        Show();
        WindowState = WindowState.Normal;
        Activate();
        if (wasHidden) WindowReveal.Play(this, reduceMotion);
    }

    /// <summary>Открыть окно по горячей клавише или скрыть его, если оно уже открыто.</summary>
    public void ToggleFromExternal()
    {
        if (IsVisible && WindowState != WindowState.Minimized)
            Hide();
        else
            ShowFromExternal();
    }

    private string HotkeyActionName(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePause => Loc.T("Пауза / продолжить"),
        HotkeyAction.ForceDuck => Loc.T("Приглушить"),
        HotkeyAction.RestoreVolume => Loc.T("Вернуть громкость"),
        HotkeyAction.ToggleWindow or HotkeyAction.OpenWindow or HotkeyAction.HideWindow => Loc.T("Открыть / скрыть окно"),
        HotkeyAction.ToggleMicrophoneMode => Loc.T("Учитывать микрофон"),
        HotkeyAction.ToggleEnabled => Loc.T("DuckTape вкл/выкл"),
        HotkeyAction.NextProfile => Loc.T("Следующий профиль"),
        HotkeyAction.Profile or HotkeyAction.ProfileGames or HotkeyAction.ProfileWork or HotkeyAction.ProfileNight => Loc.T("Профиль"),
        HotkeyAction.ToggleVolumeLimit => Loc.T("Предел громкости"),
        HotkeyAction.MicrophoneOnly => Loc.T("Только микрофон"),
        HotkeyAction.DuckLevelDown => Loc.T("Тише"),
        HotkeyAction.DuckLevelUp => Loc.T("Громче"),
        HotkeyAction.Pause or HotkeyAction.Pause5Minutes or HotkeyAction.Pause15Minutes or HotkeyAction.Pause30Minutes => Loc.T("Пауза"),
        HotkeyAction.ResetManualVolume => Loc.T("Сбросить ручные изменения"),
        HotkeyAction.ToggleLevelDisplay => Loc.T("Вид уровня: до / на"),
        _ => action.ToString()
    };

    private static string HotkeyActionIcon(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePause => "IconPause",
        HotkeyAction.ForceDuck => "IconVolumeDown",
        HotkeyAction.RestoreVolume => "IconVolumeUp",
        HotkeyAction.ToggleWindow or HotkeyAction.OpenWindow or HotkeyAction.HideWindow => "IconWindow",
        HotkeyAction.ToggleMicrophoneMode => "IconMic",
        HotkeyAction.ToggleEnabled => "IconPower",
        HotkeyAction.NextProfile => "IconRefresh",
        HotkeyAction.Profile or HotkeyAction.ProfileGames or HotkeyAction.ProfileWork or HotkeyAction.ProfileNight => "IconDuck",
        HotkeyAction.ToggleVolumeLimit => "IconVolumeUp",
        HotkeyAction.MicrophoneOnly => "IconMic",
        HotkeyAction.DuckLevelDown => "IconVolumeDown",
        HotkeyAction.DuckLevelUp => "IconVolumeUp",
        HotkeyAction.Pause or HotkeyAction.Pause5Minutes or HotkeyAction.Pause15Minutes or HotkeyAction.Pause30Minutes => "IconPause",
        HotkeyAction.ResetManualVolume => "IconRefresh",
        HotkeyAction.ToggleLevelDisplay => "IconActivity",
        _ => "IconActivity"
    };

    // Пункты меню «Добавить действие»; старые отдельные профили и паузы не показываются, они переводятся при загрузке.
    private static readonly HotkeyAction[] HotkeyActionChoices =
    {
        HotkeyAction.TogglePause, HotkeyAction.ForceDuck, HotkeyAction.RestoreVolume, HotkeyAction.ToggleWindow,
        HotkeyAction.ToggleMicrophoneMode, HotkeyAction.ToggleEnabled, HotkeyAction.NextProfile, HotkeyAction.Profile,
        HotkeyAction.ToggleVolumeLimit, HotkeyAction.MicrophoneOnly, HotkeyAction.DuckLevelDown, HotkeyAction.DuckLevelUp,
        HotkeyAction.Pause, HotkeyAction.ResetManualVolume, HotkeyAction.ToggleLevelDisplay
    };

    // Привязка, для которой сейчас записывается новое сочетание (карточка с янтарной рамкой).
    private HotkeyBinding? _recordingHotkey;
    private TextBlock? _recordingPreview;
    // Ошибка записи, которую ещё не сохранили (например, нажата клавиша без модификатора).
    private readonly Dictionary<HotkeyBinding, string> _hotkeyDraftErrors = new();

    private Path MakeIcon(string key, double size, string brush = "TextSoft") => new Path
    {
        Data = (Geometry)FindResource(key),
        Fill = (Brush)FindResource(brush),
        Stretch = Stretch.Uniform,
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void RenderHotkeys()
    {
        if (HotkeysPanel == null) return;
        HotkeysPanel.Children.Clear();
        var list = _settingsStore.Current.Hotkeys ??= new List<HotkeyBinding>();
        if (AddDefaultHotkeysButton != null)
            AddDefaultHotkeysButton.Visibility = AppSettings.HasDefaultHotkeys(list) ? Visibility.Collapsed : Visibility.Visible;

        if (list.Count == 0)
        {
            HotkeysPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Пока нет ни одной горячей клавиши."),
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(0, 0, 0, 8)
            });
            return;
        }

        foreach (var binding in list.ToArray())
            HotkeysPanel.Children.Add(BuildHotkeyCard(binding));
    }

    private string? HotkeyErrorFor(HotkeyBinding binding)
    {
        if (_hotkeyDraftErrors.TryGetValue(binding, out var draft)) return draft;
        return App.LastHotkeyErrors.TryGetValue(binding, out var error) ? error : null;
    }

    private Border BuildHotkeyCard(HotkeyBinding binding)
    {
        var recording = ReferenceEquals(binding, _recordingHotkey);
        var error = recording ? null : HotkeyErrorFor(binding);

        var root = new StackPanel();

        // Верхняя строка: клавиши-капсулы | «Изменить» | тумблер | удалить.
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement keys;
        if (recording)
        {
            _recordingPreview = new TextBlock
            {
                Text = Loc.T("Нажмите сочетание… Esc отменяет"),
                Foreground = (Brush)FindResource("Amber"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            keys = _recordingPreview;
        }
        else
        {
            keys = BuildKeycaps(binding.Gesture);
        }
        top.Children.Add(keys);

        var edit = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            Padding = new Thickness(9, 5, 11, 5),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = binding,
            ToolTip = recording ? Loc.T("Отменить запись") : Loc.T("Записать новое сочетание")
        };
        var editContent = new StackPanel { Orientation = Orientation.Horizontal };
        editContent.Children.Add(MakeIcon(recording ? "IconClose" : "IconEdit", 11));
        editContent.Children.Add(new TextBlock { Text = recording ? Loc.T("Отмена") : Loc.T("Изменить"), Margin = new Thickness(6, 0, 0, 0) });
        edit.Content = editContent;
        edit.Click += EditHotkey_Click;
        Grid.SetColumn(edit, 1);
        top.Children.Add(edit);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("Switch"),
            IsChecked = binding.Enabled,
            Tag = binding,
            Margin = new Thickness(12, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Включено")
        };
        toggle.Checked += HotkeyEnabled_Changed;
        toggle.Unchecked += HotkeyEnabled_Changed;
        Grid.SetColumn(toggle, 2);
        top.Children.Add(toggle);

        var remove = new Button
        {
            Style = (Style)FindResource("DangerIconButton"),
            Content = new Path { Data = (Geometry)FindResource("IconClose"), Fill = (Brush)FindResource("Danger"), Stretch = Stretch.Uniform, Width = 11, Height = 11 },
            Tag = binding,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Удалить горячую клавишу")
        };
        remove.Click += RemoveHotkey_Click;
        Grid.SetColumn(remove, 3);
        top.Children.Add(remove);
        root.Children.Add(top);

        // Действия: чипы с иконками и крестиком + «Добавить действие».
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var actionList = binding.Actions ??= new List<HotkeyAction>();
        for (var i = 0; i < actionList.Count; i++)
            actions.Children.Add(BuildActionChip(binding, i));

        var add = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            Padding = new Thickness(9, 5, 11, 5),
            Margin = new Thickness(0, 0, 6, 6),
            Tag = binding,
            IsEnabled = actionList.Count < HotkeyActionChoices.Length
        };
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(MakeIcon("IconPlus", 10));
        addContent.Children.Add(new TextBlock { Text = Loc.T("Добавить действие"), Margin = new Thickness(6, 0, 0, 0) });
        add.Content = addContent;
        add.Click += AddHotkeyAction_Click;
        actions.Children.Add(add);
        root.Children.Add(actions);

        if (actionList.Count == 0 && error == null && !recording)
        {
            root.Children.Add(new TextBlock
            {
                Text = Loc.T("Добавьте хотя бы одно действие, иначе клавиша ничего не делает."),
                Style = (Style)FindResource("Caption"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (error != null)
        {
            var errorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            errorRow.Children.Add(MakeIcon("IconClose", 9, "Danger"));
            errorRow.Children.Add(new TextBlock
            {
                Text = error,
                Foreground = (Brush)FindResource("Danger"),
                FontSize = 11,
                Margin = new Thickness(6, 0, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            root.Children.Add(errorRow);
        }

        return new Border
        {
            Background = (Brush)FindResource(recording ? "AmberSoft" : "PanelDeep"),
            BorderBrush = (Brush)FindResource(recording ? "Amber" : error != null ? "Danger" : "Line"),
            BorderThickness = new Thickness(recording || error != null ? 1.5 : 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Opacity = binding.Enabled || recording ? 1 : 0.62,
            Child = root
        };
    }

    private static string KeyLabel(string part) => part switch
    {
        "Ctrl" or "Alt" or "Shift" or "Win" => part,
        _ when part.Length == 2 && part[0] == 'D' && char.IsDigit(part[1]) => part[1..],
        _ when part.StartsWith("NumPad", StringComparison.Ordinal) => "Num " + part[6..],
        "OemPlus" => "=", "OemMinus" => "-", "OemComma" => ",", "OemPeriod" => ".",
        "Oem3" or "OemTilde" => "`", "Oem2" or "OemQuestion" => "/", "Oem5" or "OemPipe" => "\\",
        "Oem1" or "OemSemicolon" => ";", "Oem7" or "OemQuotes" => "'",
        "Oem4" or "OemOpenBrackets" => "[", "Oem6" or "OemCloseBrackets" => "]",
        "Return" => "Enter", "Next" => "PgDn", "Prior" => "PgUp", "Capital" => "Caps",
        "Snapshot" => "PrtSc", "Back" => "Backspace",
        _ => part
    };

    private WrapPanel BuildKeycaps(string? gesture)
    {
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var parts = (gesture ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) parts = new[] { "?" };
        foreach (var raw in parts)
        {
            var label = KeyLabel(raw.Trim());
            panel.Children.Add(new Border
            {
                Style = (Style)FindResource("Keycap"),
                Margin = new Thickness(0, 2, 5, 2),
                Child = new TextBlock
                {
                    Text = label,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = (Brush)FindResource("Text")
                }
            });
        }
        return panel;
    }

    private enum AmountUnit { Seconds, Minutes, Percent }

    private string FormatAmount(int value, AmountUnit unit)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return unit switch
        {
            AmountUnit.Seconds when value >= 60 =>
                (value % 60 == 0)
                    ? (value / 60).ToString(CultureInfo.InvariantCulture) + " " + Loc.T("мин")
                    : (value / 60).ToString(CultureInfo.InvariantCulture) + " " + Loc.T("мин") + " " +
                      (value % 60).ToString(CultureInfo.InvariantCulture) + " " + Loc.T("с"),
            AmountUnit.Seconds => text + " " + Loc.T("с"),
            AmountUnit.Minutes => text + " " + Loc.T("мин"),
            _ => text + "%"
        };
    }

    /// <summary>
    /// Серое «на» и числовой спиннер рядом с действием: включает своё время или процент.
    /// Значение меняется колесом мыши, стрелками на спиннере и клавиатурой; секунды от 60 показываются
    /// как минуты и секунды. Без установленного значения «на» скрыто и плавно раскрывается при наведении
    /// на рамку чипа; при установленном значении «на» и спиннер видны всегда. Возвращает обработчик наведения.
    /// </summary>
    private Action<bool> AddAmountEditor(StackPanel row, HotkeyBinding binding, int min, int max, int defaultValue,
        AmountUnit unit, Func<HotkeyBinding, int?> get, Action<HotkeyBinding, int?> set)
    {
        int CurrentValue() => Math.Clamp(get(binding) ?? defaultValue, min, max);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("InlineToggle"),
            Content = Loc.T("на"),
            IsChecked = get(binding).HasValue,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = Loc.T("Задать своё значение")
        };

        var valueText = new TextBlock
        {
            Text = FormatAmount(CurrentValue(), unit),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Text"),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            MinWidth = 28
        };

        var stepper = new Border
        {
            Background = (Brush)FindResource("PanelDeep"),
            BorderBrush = (Brush)FindResource("LineStrong"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Height = 24,
            Padding = new Thickness(5, 0, 1, 0),
            Margin = new Thickness(5, 0, 0, 0),
            Cursor = Cursors.SizeNS,
            Focusable = true,
            FocusVisualStyle = null,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Колесо мыши или стрелки меняют значение. Shift задаёт шаг 10."),
            Visibility = toggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed
        };

        var stepGrid = new Grid();
        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stepGrid.Children.Add(valueText);

        var arrows = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0)
        };

        void ChangeBy(int delta)
        {
            if (toggle.IsChecked != true) return;
            var next = Math.Clamp(CurrentValue() + delta, min, max);
            if (next == CurrentValue() && get(binding) == next) return;
            set(binding, next);
            valueText.Text = FormatAmount(next, unit);
            _settingsStore.NotifyChanged();
        }

        FrameworkElement MakeArrow(bool up, int delta)
        {
            var path = new Path
            {
                Data = Geometry.Parse(up ? "M0,4 L3.5,0.5 L7,4" : "M0,0.5 L3.5,4 L7,0.5"),
                Stroke = (Brush)FindResource("TextDim"),
                StrokeThickness = 1.3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 7,
                Height = 4.5,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var hit = new Border
            {
                Width = 16,
                Height = 11,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = path
            };
            hit.MouseEnter += (_, _) => path.Stroke = (Brush)FindResource("Amber");
            hit.MouseLeave += (_, _) => path.Stroke = (Brush)FindResource("TextDim");
            hit.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                ChangeBy(delta);
            };
            return hit;
        }

        arrows.Children.Add(MakeArrow(true, 1));
        arrows.Children.Add(MakeArrow(false, -1));
        Grid.SetColumn(arrows, 1);
        stepGrid.Children.Add(arrows);
        stepper.Child = stepGrid;

        stepper.MouseLeftButtonDown += (_, _) => stepper.Focus();
        stepper.MouseWheel += (_, e) =>
        {
            if (toggle.IsChecked != true) return;
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            ChangeBy(e.Delta > 0 ? step : -step);
            e.Handled = true;
        };
        stepper.KeyDown += (_, e) =>
        {
            if (toggle.IsChecked != true) return;
            var big = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            switch (e.Key)
            {
                case Key.Up: ChangeBy(big); e.Handled = true; break;
                case Key.Down: ChangeBy(-big); e.Handled = true; break;
                case Key.PageUp: ChangeBy(10); e.Handled = true; break;
                case Key.PageDown: ChangeBy(-10); e.Handled = true; break;
            }
        };

        var revealContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        revealContent.Children.Add(toggle);
        revealContent.Children.Add(stepper);
        var reveal = new Border
        {
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center,
            Child = revealContent,
            Width = toggle.IsChecked == true ? double.NaN : 0,
            Opacity = toggle.IsChecked == true ? 1 : 0
        };

        var hovered = false;
        var revealVersion = 0;
        bool IsOpen() => toggle.IsChecked == true || hovered;

        double MeasureRevealWidth()
        {
            revealContent.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(revealContent.DesiredSize.Width);
        }

        void SetReveal(bool animate)
        {
            revealVersion++;
            var version = revealVersion;
            var open = IsOpen();
            stepper.Visibility = toggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            var target = MeasureRevealWidth();
            var current = double.IsNaN(reveal.Width) ? reveal.ActualWidth : reveal.Width;
            reveal.BeginAnimation(FrameworkElement.WidthProperty, null);
            reveal.BeginAnimation(UIElement.OpacityProperty, null);

            if (!animate || _settingsStore.Current.ReduceMotion)
            {
                reveal.Width = open ? double.NaN : 0;
                reveal.Opacity = open ? 1 : 0;
                return;
            }

            if (open)
            {
                var from = current > 0.5 ? current : 0;
                reveal.Width = from;
                reveal.Opacity = target > 0 ? Math.Clamp(current / target, 0, 1) : 0;
                var widthAnim = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(190))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                var fadeAnim = new DoubleAnimation(1, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                widthAnim.Completed += (_, _) =>
                {
                    if (version != revealVersion) return;
                    reveal.Width = double.NaN;
                    reveal.BeginAnimation(FrameworkElement.WidthProperty, null);
                    reveal.Opacity = 1;
                };
                reveal.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
                reveal.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
            }
            else
            {
                if (current <= 0.5)
                {
                    reveal.Width = 0;
                    reveal.Opacity = 0;
                    return;
                }
                reveal.Width = current;
                var widthAnim = new DoubleAnimation(current, 0, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                var fadeAnim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
                widthAnim.Completed += (_, _) =>
                {
                    if (version != revealVersion) return;
                    reveal.Width = 0;
                    reveal.BeginAnimation(FrameworkElement.WidthProperty, null);
                    reveal.Opacity = 0;
                };
                reveal.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
                reveal.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
            }
        }

        void Sync()
        {
            var on = toggle.IsChecked == true;
            if (on)
            {
                if (!get(binding).HasValue)
                {
                    var value = Math.Clamp(defaultValue, min, max);
                    set(binding, value);
                    valueText.Text = FormatAmount(value, unit);
                }
            }
            else if (get(binding).HasValue)
            {
                set(binding, null);
            }
            SetReveal(true);
            _settingsStore.NotifyChanged();
        }

        toggle.Checked += (_, _) => Sync();
        toggle.Unchecked += (_, _) => Sync();

        row.Children.Add(reveal);
        return hovering =>
        {
            if (hovered == hovering) return;
            hovered = hovering;
            SetReveal(true);
        };
    }

    /// <summary>Кнопка выбора конкретного профиля для действия «Профиль».</summary>
    private void AddProfilePicker(StackPanel row, HotkeyBinding binding)
    {
        var s = _settingsStore.Current;
        var names = s.AvailableProfileNames();
        var name = names.FirstOrDefault(n => string.Equals(n, binding.ProfileName, StringComparison.OrdinalIgnoreCase))
                   ?? names.FirstOrDefault(n => string.Equals(n, s.Profile, StringComparison.OrdinalIgnoreCase))
                   ?? names.FirstOrDefault() ?? "";
        if (!string.IsNullOrEmpty(name)) binding.ProfileName = name;

        var picker = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Выбрать профиль")
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = Loc.Profile(name),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        });
        content.Children.Add(new Path
        {
            Data = (Geometry)FindResource("IconChevronDown"),
            Fill = (Brush)FindResource("TextDim"),
            Stretch = Stretch.Uniform,
            Width = 9,
            Height = 9,
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        picker.Content = content;
        picker.Click += (_, _) =>
        {
            var fresh = _settingsStore.Current.AvailableProfileNames();
            if (fresh.Count == 0) return;
            var menu = new ContextMenu { PlacementTarget = picker, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var profileName in fresh)
            {
                var item = new MenuItem { Header = Loc.Profile(profileName), Tag = profileName };
                if (string.Equals(profileName, binding.ProfileName, StringComparison.OrdinalIgnoreCase))
                    item.Icon = new Path { Data = (Geometry)FindResource("IconActivity"), Fill = (Brush)FindResource("Amber"), Stretch = Stretch.Uniform, Width = 12, Height = 12 };
                item.Click += (_, _) =>
                {
                    binding.ProfileName = profileName;
                    SaveHotkeys();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        row.Children.Add(picker);
    }

    private Border BuildActionChip(HotkeyBinding binding, int index)
    {
        var action = binding.Actions[index];
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (binding.Actions.Count > 1)
        {
            row.Children.Add(new TextBlock
            {
                Text = (index + 1).ToString(CultureInfo.InvariantCulture),
                Style = (Style)FindResource("Mono"),
                Foreground = (Brush)FindResource("TextDim"),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        row.Children.Add(MakeIcon(HotkeyActionIcon(action), 13, "Amber"));
        row.Children.Add(new TextBlock
        {
            Text = HotkeyActionName(action),
            FontSize = 12,
            Foreground = (Brush)FindResource("TextSoft"),
            Margin = new Thickness(7, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        Action<bool>? hover = null;
        switch (action)
        {
            case HotkeyAction.ForceDuck:
                var manualDuck = Math.Clamp(_settingsStore.Current.ManualDuckSeconds, 0, 600);
                hover = AddAmountEditor(row, binding, 1, 600, manualDuck > 0 ? manualDuck : 10,
                    AmountUnit.Seconds, b => b.ForceDuckSeconds, (b, v) => b.ForceDuckSeconds = v);
                break;
            case HotkeyAction.Pause:
                hover = AddAmountEditor(row, binding, 1, 600, 5,
                    AmountUnit.Minutes, b => b.PauseMinutes, (b, v) => b.PauseMinutes = v);
                break;
            case HotkeyAction.DuckLevelDown:
                hover = AddAmountEditor(row, binding, 1, 100, 5,
                    AmountUnit.Percent, b => b.DuckDownPercent, (b, v) => b.DuckDownPercent = v);
                break;
            case HotkeyAction.DuckLevelUp:
                hover = AddAmountEditor(row, binding, 1, 100, 5,
                    AmountUnit.Percent, b => b.DuckUpPercent, (b, v) => b.DuckUpPercent = v);
                break;
            case HotkeyAction.Profile:
                AddProfilePicker(row, binding);
                break;
        }
        var remove = new Button
        {
            Style = (Style)FindResource("DangerIconButton"),
            Width = 22,
            Height = 22,
            Padding = new Thickness(5),
            Content = new Path { Data = (Geometry)FindResource("IconClose"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform },
            Tag = (binding, index),
            ToolTip = Loc.T("Убрать действие"),
            VerticalAlignment = VerticalAlignment.Center
        };
        remove.MouseEnter += (_, _) => { if (remove.Content is Path p) p.Fill = (Brush)FindResource("Danger"); };
        remove.MouseLeave += (_, _) => { if (remove.Content is Path p) p.Fill = (Brush)FindResource("TextDim"); };
        remove.Click += RemoveHotkeyAction_Click;
        row.Children.Add(remove);

        var chip = new Border
        {
            Background = (Brush)FindResource("PanelSoft"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 3, 3, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Child = row
        };
        if (hover != null)
        {
            chip.MouseEnter += (_, _) => hover(true);
            chip.MouseLeave += (_, _) => hover(false);
        }
        return chip;
    }

    private void SaveHotkeys()
    {
        _settingsStore.NotifyChanged(); // App.OnSettingsChanged перерегистрирует клавиши
        RenderHotkeys();
    }

    private void AddHotkey_Click(object sender, RoutedEventArgs e)
    {
        StopHotkeyRecording(save: false);
        var list = _settingsStore.Current.Hotkeys ??= new List<HotkeyBinding>();
        var binding = new HotkeyBinding { Gesture = SuggestGesture(list), Actions = new List<HotkeyAction> { HotkeyAction.TogglePause } };
        list.Add(binding);
        SaveHotkeys();
    }

    /// <summary>«Добавить стандартные»: пауза и «приглушить сейчас», если их ещё нет. Существующие клавиши не меняются.</summary>
    private void AddDefaultHotkeys_Click(object sender, RoutedEventArgs e)
    {
        StopHotkeyRecording(save: false);
        var list = _settingsStore.Current.Hotkeys ??= new List<HotkeyBinding>();
        var added = AppSettings.AddMissingDefaultHotkeys(list, NormalizeGesture);
        Log.Info("hotkeys", "Добавлены стандартные клавиши: " + added);
        SaveHotkeys();
    }

    private static string NormalizeGesture(string? gesture) =>
        Tray.GlobalHotkeys.TryParse(gesture, out _, out _, out var normalized) ? normalized : (gesture ?? "").Trim();

    /// <summary>Подбирает свободную комбинацию, чтобы новая строка не дублировала существующую.</summary>
    private static string SuggestGesture(List<HotkeyBinding> list)
    {
        foreach (var key in new[] { "D", "M", "R", "P", "K", "L", "J", "U" })
        {
            var candidate = "Ctrl+Alt+" + key;
            if (!list.Any(h => string.Equals(h.Gesture, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return "Ctrl+Alt+D";
    }

    private void RemoveHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HotkeyBinding binding }) return;
        if (ReferenceEquals(binding, _recordingHotkey)) StopHotkeyRecording(save: false);
        _hotkeyDraftErrors.Remove(binding);
        _settingsStore.Current.Hotkeys?.Remove(binding);
        SaveHotkeys();
    }

    private void HotkeyEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is not CheckBox { Tag: HotkeyBinding binding } box) return;
        binding.Enabled = box.IsChecked == true;
        SaveHotkeys();
    }

    private void AddHotkeyAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HotkeyBinding binding } button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var action in HotkeyActionChoices)
        {
            if (binding.Actions.Contains(action)) continue;
            var item = new MenuItem
            {
                Header = HotkeyActionName(action),
                Icon = MakeIcon(HotkeyActionIcon(action), 14, "Amber"),
                Tag = (binding, action)
            };
            item.Click += (_, _) =>
            {
                if (binding.Actions.Contains(action)) return;
                binding.Actions.Add(action);
                if (action == HotkeyAction.Profile)
                {
                    var s = _settingsStore.Current;
                    var names = s.AvailableProfileNames();
                    binding.ProfileName = names.FirstOrDefault(n => string.Equals(n, s.Profile, StringComparison.OrdinalIgnoreCase))
                                          ?? names.FirstOrDefault();
                }
                SaveHotkeys();
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) return;
        menu.IsOpen = true;
    }

    private void RemoveHotkeyAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: (HotkeyBinding binding, int index) }) return;
        if (index >= 0 && index < binding.Actions.Count)
        {
            var removed = binding.Actions[index];
            binding.Actions.RemoveAt(index);
            if (!binding.Actions.Contains(removed))
            {
                switch (removed)
                {
                    case HotkeyAction.ForceDuck: binding.ForceDuckSeconds = null; break;
                    case HotkeyAction.Pause: binding.PauseMinutes = null; break;
                    case HotkeyAction.DuckLevelDown: binding.DuckDownPercent = null; break;
                    case HotkeyAction.DuckLevelUp: binding.DuckUpPercent = null; break;
                    case HotkeyAction.Profile: binding.ProfileName = null; break;
                }
            }
        }
        SaveHotkeys();
    }

    private void EditHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HotkeyBinding binding }) return;
        if (ReferenceEquals(binding, _recordingHotkey))
        {
            StopHotkeyRecording(save: false);
            return;
        }
        StopHotkeyRecording(save: false);
        _recordingHotkey = binding;
        _hotkeyDraftErrors.Remove(binding);
        App.SuspendHotkeys(true);
        PreviewKeyDown += RecordHotkey_PreviewKeyDown;
        RenderHotkeys();
        Keyboard.Focus(this);
    }

    private void StopHotkeyRecording(bool save)
    {
        if (_recordingHotkey == null) return;
        PreviewKeyDown -= RecordHotkey_PreviewKeyDown;
        _recordingHotkey = null;
        _recordingPreview = null;
        if (save) _settingsStore.NotifyChanged();
        else App.SuspendHotkeys(false);
        RenderHotkeys();
    }

    private void RecordHotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var binding = _recordingHotkey;
        if (binding == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;

        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            StopHotkeyRecording(save: false);
            return;
        }

        var parts = new List<string>();
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            // Пока зажаты только модификаторы, показываем, что уже набрано.
            if (_recordingPreview != null && parts.Count > 0)
                _recordingPreview.Text = string.Join(" + ", parts) + " + …";
            return;
        }

        parts.Add(key.ToString());
        if (!Tray.GlobalHotkeys.TryParse(string.Join("+", parts), out _, out _, out var normalized))
        {
            if (_recordingPreview != null)
                _recordingPreview.Text = Loc.T("Нужна клавиша с Ctrl, Alt, Shift или Win. Esc отменяет");
            return;
        }

        var duplicate = (_settingsStore.Current.Hotkeys ?? new List<HotkeyBinding>())
            .Any(h => !ReferenceEquals(h, binding) && h.Enabled &&
                      Tray.GlobalHotkeys.TryParse(h.Gesture, out _, out _, out var other) &&
                      string.Equals(other, normalized, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            if (_recordingPreview != null)
                _recordingPreview.Text = normalized + Loc.T(" уже назначено другой клавише. Esc отменяет");
            return;
        }

        binding.Gesture = normalized;
        StopHotkeyRecording(save: true);
    }

    /// <summary>Показывает ошибки регистрации на карточках (например, сочетание занято другой программой).</summary>
    private void ShowHotkeyErrors() => RenderHotkeys();
}

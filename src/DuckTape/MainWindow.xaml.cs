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

public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore;
    private readonly AudioDuckingEngine _engine;
    private bool _quickOpen;
    private bool _waveShown;
    private double _wavePhase;

    private bool _loading = true;
    private EngineSnapshot? _lastSnapshot;
    private DateTime _lastListRender = DateTime.MinValue;
    private DateTime _lastTargetsRender = DateTime.MinValue;
    private string _targetsSignature = string.Empty;
    private bool _targetLevelDragging;
    private readonly List<string> _autoAddQueue = new();
    private string _nowPlayingSignature = string.Empty;
    private string _tapeTargetsSignature = string.Empty;
    private bool _mascotDucked;
    private DateTime _musicSubFlashUntil = DateTime.MinValue;

    public MainWindow()
    {
        _settingsStore = App.Store;
        _engine = App.Engine ?? throw new InvalidOperationException("Audio engine is not started");
        InitializeComponent();
        _loading = false;
        WindowIcons.Attach(this);
        SourceWave.ThresholdDraggable = true;
        SourceWave.ThresholdDragged += SourceWave_ThresholdDragged;
        // Окно ушло в фон или в трей посреди записи сочетания — запись отменяется, клавиши возвращаются.
        Deactivated += (_, _) => StopHotkeyRecording(save: false);

        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;

        _engine.SnapshotChanged += OnSnapshot;

        Loaded += (_, _) => { ReloadFromSettings(); StartMascotIdle(); };
        Closing += MainWindow_Closing;
        IsVisibleChanged += (_, _) => UpdateEngineUiState();
        StateChanged += (_, _) => UpdateEngineUiState();
    }

    // ──────────────────── settings <-> ui ────────────────────

    public void ReloadFromSettings()
    {
        _loading = true;
        try
        {
            var s = _settingsStore.Current;

            MasterSwitch.IsChecked = s.Enabled;
            SetMasterText(s.Enabled);

            var sources = s.EffectiveSources;
            var first = sources.Count > 0 ? sources[0] : "Discord";
            var sourceName = sources.Count switch
            {
                0 => Loc.T("Не выбран"),
                1 => AppVisuals.DisplayName(first),
                _ => AppVisuals.DisplayName(first) + " +" + (sources.Count - 1)
            };
            SourceNameText.Text = sourceName;
            SourceSubText.Text = sources.Count > 1 ? sources.Count + Loc.T(" источника голоса") : Loc.T("источник голоса");
            AppsSourceName.Text = sources.Count <= 1 ? sourceName : string.Join(", ", sources.Select(AppVisuals.DisplayName));
            AppsSourceSub.Text = sources.Count <= 1 ? first + Loc.T(".exe · источник") : Loc.T("любой из них включает приглушение");
            SourceIconHost.Content = AppVisuals.CreateIcon(first, 36, 10);
            AppsSourceIconHost.Content = AppVisuals.CreateIcon(first, 36, 10);
            UpdateTargetIcon();
            RenderSourceChips(sources);

            DuckFaderSlider.Value = s.DuckLevelPercent;
            StLevel.Value = s.DuckLevelPercent;
            DuckFaderLabel.Text = s.DuckLevelPercent + "%";
            StLevelOut.Text = DuckLevelCaption(s.DuckLevelPercent);
            MusicTargetText.Text = DuckLevelCaption(s.DuckLevelPercent);

            QsSens.Value = s.ThresholdPercent;
            PanelSens.Value = s.ThresholdPercent;
            SourceThresholdText.Text = Loc.T("порог ") + s.ThresholdPercent + "%";

            var speed = s.AttackMs <= 80 ? "fast" : (s.AttackMs >= 180 || s.ReleaseMs >= 900 ? "soft" : "normal");
            QsSpeedFast.IsChecked = StSpeedFast.IsChecked = speed == "fast";
            QsSpeedSoft.IsChecked = StSpeedSoft.IsChecked = speed == "soft";
            QsSpeedNormal.IsChecked = StSpeedNormal.IsChecked = speed == "normal";
            PanelSpeedFast.IsChecked = speed == "fast";
            PanelSpeedSoft.IsChecked = speed == "soft";
            PanelSpeedNormal.IsChecked = speed == "normal";
            SpeedHint.Text = speed switch
            {
                "fast" => Loc.T("Быстро: музыка уходит за 70 мс, возвращается за 220 мс."),
                "soft" => Loc.T("Мягко: музыка уходит за 220 мс, возвращается за 1100 мс."),
                _ => Loc.T("Обычно: музыка уходит за 120 мс, возвращается за 450 мс.")
            };

            var hold = s.HoldMs <= 100 ? "0" : s.HoldMs <= 700 ? "05" : s.HoldMs <= 1400 ? "1" : "2";
            QsReturn0.IsChecked = StReturn0.IsChecked = hold == "0";
            QsReturn05.IsChecked = StReturn05.IsChecked = hold == "05";
            QsReturn1.IsChecked = StReturn1.IsChecked = hold == "1";
            QsReturn2.IsChecked = StReturn2.IsChecked = hold == "2";
            PanelReturn0.IsChecked = hold == "0";
            PanelReturn05.IsChecked = hold == "05";
            PanelReturn1.IsChecked = hold == "1";
            PanelReturn2.IsChecked = hold == "2";

            QsAutostart.IsChecked = StAutostart.IsChecked = PanelAutostart.IsChecked = s.AutoStart;
            QsTray.IsChecked = StTray.IsChecked = PanelTray.IsChecked = s.CloseToTray;
            QsAutoAdd.IsChecked = AppsAutoAdd.IsChecked = PanelAutoAdd.IsChecked = s.AutoAddNewTargets;
            StStartMin.IsChecked = s.StartMinimized;
            var lang = (s.Language ?? "auto").ToLowerInvariant();
            LangAuto.IsChecked = lang != Loc.Russian && lang != Loc.English;
            LangRu.IsChecked = lang == Loc.Russian;
            LangEn.IsChecked = lang == Loc.English;
            StMicrophoneMode.IsChecked = s.TriggerMode == TriggerMode.Microphone;
            StInverseMode.IsChecked = s.InverseMode;
            RenderHotkeys();

            FooterText.Text = "DuckTape 0.1.0 · " + SettingsStore.SettingsPath;

            RenderTargets();
            RenderNowPlaying();
            ReloadSettingsPage();
        }
        finally
        {
            _loading = false;
        }
    }

    private void SetSensLabels(int threshold)
    {
        var text = threshold.ToString(CultureInfo.InvariantCulture) + "% · " +
                   (threshold <= 5 ? Loc.T("Очень чувствительно") : threshold <= 15 ? Loc.T("Обычная") : threshold <= 30 ? Loc.T("Спокойная") : Loc.T("Только громкий голос"));
        if (QsSensOut != null) QsSensOut.Text = text;
        if (PanelSensOut != null) PanelSensOut.Text = text;
    }

    /// <summary>«до 20%» или «на 80% тише» — как выбрал пользователь в настройках.</summary>
    private string DuckLevelCaption(int level)
    {
        level = Math.Clamp(level, 0, 100);
        return _settingsStore.Current.DuckLevelDisplay == DuckLevelDisplay.QuieterBy
            ? Loc.T("на ") + (100 - level) + Loc.T("% тише")
            : Loc.T("до ") + level + "%";
    }

    public void OpenSettingsTab()
    {
        NavSettings.IsChecked = true;
        SwitchPane(PaneSettings);
    }

    // ──────────────────── горячие клавиши ────────────────────

    /// <summary>Показать окно по глобальной горячей клавише, даже если оно скрыто в трее.</summary>
    public void ShowFromExternal()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.16));
        BeginAnimation(OpacityProperty, fade);
    }

    private static string HotkeyActionName(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePause => Loc.T("Пауза / продолжить"),
        HotkeyAction.ForceDuck => Loc.T("Приглушить на 10 секунд"),
        HotkeyAction.RestoreVolume => Loc.T("Вернуть громкость"),
        HotkeyAction.OpenWindow => Loc.T("Открыть DuckTape"),
        HotkeyAction.ToggleMicrophoneMode => Loc.T("Микрофонный режим"),
        HotkeyAction.ToggleInverseMode => Loc.T("Инверсный режим"),
        _ => action.ToString()
    };

    private static string HotkeyActionIcon(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePause => "IconPause",
        HotkeyAction.ForceDuck => "IconVolumeDown",
        HotkeyAction.RestoreVolume => "IconVolumeUp",
        HotkeyAction.OpenWindow => "IconWindow",
        HotkeyAction.ToggleMicrophoneMode => "IconMic",
        HotkeyAction.ToggleInverseMode => "IconSwap",
        _ => "IconActivity"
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
                Text = Loc.T("Нажмите сочетание… Esc — отмена"),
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
            IsEnabled = actionList.Count < Enum.GetValues<HotkeyAction>().Length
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
        if (parts.Length == 0) parts = new[] { "—" };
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

        return new Border
        {
            Background = (Brush)FindResource("PanelSoft"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 3, 3, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Child = row
        };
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

    /// <summary>«Добавить стандартные»: пауза и «тише на 10 с», если их ещё нет. Существующие клавиши не меняются.</summary>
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
        foreach (var action in Enum.GetValues<HotkeyAction>())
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
                if (!binding.Actions.Contains(action)) binding.Actions.Add(action);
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
        if (index >= 0 && index < binding.Actions.Count) binding.Actions.RemoveAt(index);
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
            // Пока зажаты только модификаторы — показываем, что уже набрано.
            if (_recordingPreview != null && parts.Count > 0)
                _recordingPreview.Text = string.Join(" + ", parts) + " + …";
            return;
        }

        parts.Add(key.ToString());
        if (!Tray.GlobalHotkeys.TryParse(string.Join("+", parts), out _, out _, out var normalized))
        {
            if (_recordingPreview != null)
                _recordingPreview.Text = Loc.T("Нужна клавиша с Ctrl, Alt, Shift или Win. Esc — отмена");
            return;
        }

        var duplicate = (_settingsStore.Current.Hotkeys ?? new List<HotkeyBinding>())
            .Any(h => !ReferenceEquals(h, binding) && h.Enabled &&
                      Tray.GlobalHotkeys.TryParse(h.Gesture, out _, out _, out var other) &&
                      string.Equals(other, normalized, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            if (_recordingPreview != null)
                _recordingPreview.Text = normalized + Loc.T(" уже назначено другой клавише. Esc — отмена");
            return;
        }

        binding.Gesture = normalized;
        StopHotkeyRecording(save: true);
    }

    /// <summary>Показывает ошибки регистрации на карточках (например, сочетание занято другой программой).</summary>
    private void ShowHotkeyErrors() => RenderHotkeys();

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (App.IsExiting) return;
        if (_settingsStore.Current.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }
    }

    // ──────────────────────── snapshot ────────────────────────

    private void OnSnapshot(EngineSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        if (!IsVisibleCached) return;
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private volatile bool _isVisibleCached;
    private bool IsVisibleCached => _isVisibleCached;

    private void UpdateEngineUiState()
    {
        _isVisibleCached = IsVisible && WindowState != WindowState.Minimized;
        _engine.SetUiVisible(_isVisibleCached);
        SetTapeDucked(_tapeDucked); // лента не ползёт, пока окно скрыто
        if (_isVisibleCached && _lastSnapshot != null)
            Dispatcher.BeginInvoke(() => ApplySnapshot(_lastSnapshot));
    }

    private void ApplySnapshot(EngineSnapshot snapshot)
    {
        _lastSnapshot = snapshot;

        var ducking = snapshot.DuckAmount > 0.05;
        var peak01 = Math.Clamp(snapshot.SourcePeak, 0, 1);
        var peakPercent = peak01 * 100.0;

        SourcePeakText.Text = peakPercent.ToString("0", CultureInfo.InvariantCulture) + "%";
        SourcePeakText.Foreground = (Brush)FindResource(snapshot.Speaking ? "Amber" : "TextDim");

        var musicVol = 100 - snapshot.DuckAmount * (100 - snapshot.TargetLevelPercent);
        musicVol = Math.Clamp(musicVol, snapshot.TargetLevelPercent, 100);
        MusicVolumeText.Text = musicVol.ToString("0", CultureInfo.InvariantCulture) + "%";

        // Осциллограммы — реальные пики: источник — голос (пунктир — порог), цели — самая громкая из целей;
        // пока идёт приглушение, пунктир у целей показывает, до какой громкости они убавлены.
        SourceWave.Threshold = WaveformView.Scale(_settingsStore.Current.ThresholdPercent / 100.0);
        SourceWave.Push(peak01);
        CollectCalibrationSample(peak01);
        var targetPeak = snapshot.Sessions.Where(s => s.IsTarget).Select(s => (double)s.Peak).DefaultIfEmpty(0).Max();
        TargetWave.Ceiling = ducking ? WaveformView.Scale(musicVol / 100.0) : double.NaN;
        TargetWave.Push(targetPeak);

        UpdateDuckNode(snapshot.Speaking || ducking, peak01, ducking);

        SetMascot(snapshot);

        var targetCount = snapshot.Sessions.Count(s => s.IsTarget);
        // Не перезаписывать подпись, если показываем флэш от восстановления.
        if (DateTime.UtcNow >= _musicSubFlashUntil)
        {
            MusicSubText.Text = targetCount switch
            {
                0 => Loc.T("целей не слышно"),
                1 => AppVisuals.DisplayName(snapshot.Sessions.First(s => s.IsTarget).Process),
                _ => targetCount + Loc.T(" приложения в эфире")
            };
        }

        DeviceLabel.Text = string.IsNullOrWhiteSpace(snapshot.DeviceName)
            ? Loc.T("Устройство: —")
            : Loc.T("Устройство: ") + snapshot.DeviceName;

        if ((DateTime.UtcNow - _lastListRender).TotalMilliseconds < 1000) return;
        _lastListRender = DateTime.UtcNow;

        if (PaneSettings.Visibility == Visibility.Visible && (DateTime.UtcNow - _lastDiagRender).TotalMilliseconds >= 500)
            RenderDiagnostics(snapshot);
        if (PaneApps.Visibility == Visibility.Visible)
        {
            RenderTargets(snapshot);
            RenderNowPlaying(snapshot);
        }
        if (PaneTape.Visibility == Visibility.Visible)
            RenderTapeTargets(snapshot);
    }

    private void SetMascot(EngineSnapshot snapshot)
    {
        string title, sub;
        var ducked = snapshot.DuckAmount > 0.05;

        if (snapshot.Paused || !snapshot.Paused && snapshot.Status == EngineStatus.Off)
        {
            title = snapshot.Paused ? Loc.T("Утка спит") : Loc.T("Утка отдыхает");
            sub = snapshot.Paused ? Loc.T("пауза") : Loc.T("DuckTape выключен");
        }
        else if (snapshot.Status == EngineStatus.DeviceMissing)
        {
            title = Loc.T("Утка растеряна");
            sub = Loc.T("нет устройства вывода");
        }
        else if (snapshot.Status == EngineStatus.SourceMissing)
        {
            title = Loc.T("Утка ждёт");
            sub = SourcesLabel() + (_settingsStore.Current.EffectiveSources.Count > 1 ? Loc.T(" не найдены") : Loc.T(" не найден"));
        }
        else if (ducked)
        {
            title = Loc.T("Утка нырнула");
            sub = Loc.T("музыка тише");
        }
        else
        {
            title = Loc.T("Утка слушает");
            sub = SourcesLabel() + Loc.T(" · тихо");
        }

        MascotTitle.Text = title;
        MascotSub.Text = sub;

        if (ducked != _mascotDucked)
        {
            _mascotDucked = ducked;
            MascotCard.BorderBrush = (Brush)FindResource(ducked ? "Amber" : "Line");
            AnimateMascotDive(ducked);
        }
    }

    // ──────────────────── mascot ────────────────────

    private void StartMascotIdle()
    {
        if (_settingsStore.Current.ReduceMotion) { AnimateMascotDive(_mascotDucked); return; }
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

        // лёгкое покачивание на воде
        MascotTilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-2.6, 3, TimeSpan.FromSeconds(1.7))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });

        // дыхание: тело чуть сжимается и расширяется
        MascotBreath.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 1.035, TimeSpan.FromSeconds(1.35))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        MascotBreath.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.99, TimeSpan.FromSeconds(1.35))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });

        // крыло мягко шевелится
        MascotWingRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-2, -11, TimeSpan.FromSeconds(1.05))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });

        StartMascotBlink();

        WaterShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 40, TimeSpan.FromSeconds(3.2))
        { RepeatBehavior = RepeatBehavior.Forever });
        WaterShift2.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(32, 0, TimeSpan.FromSeconds(2.4))
        { RepeatBehavior = RepeatBehavior.Forever });
        AnimateMascotDive(_mascotDucked);
    }

    // редкое моргание: держим глаз открытым, затем быстрый двойной клип по Y
    private void StartMascotBlink()
    {
        var blink = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.2))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.32))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.44))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.2))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.32))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.44))));
        MascotEyeBlink.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
    }

    private void AnimateMascotDive(bool dive)
    {
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        // сначала плавный переход в новое положение, затем бесконечное покачивание вокруг него
        var from = dive ? 34.0 : 0.0;
        var to = dive ? 39.0 : 3.0;
        var period = dive ? 0.85 : 1.35;
        var move = new DoubleAnimation(from, TimeSpan.FromMilliseconds(dive ? 340 : 420))
        { EasingFunction = new CubicEase { EasingMode = dive ? EasingMode.EaseIn : EasingMode.EaseOut } };
        move.Completed += (_, _) =>
        {
            if (_mascotDucked != dive) return;
            MascotDuck.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds(period))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        };
        MascotDuck.BeginAnimation(TranslateTransform.YProperty, move);

        // при нырке — наклон головой вниз и короткий всплеск воды
        MascotTilt.BeginAnimation(RotateTransform.AngleProperty, null);
        if (dive)
        {
            MascotTilt.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(10, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            PlayDiveSplash();
        }
        else
        {
            var back = new DoubleAnimation(-2.6, 3, TimeSpan.FromSeconds(1.7))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
            MascotTilt.BeginAnimation(RotateTransform.AngleProperty, back);
        }
    }

    private void PlayDiveSplash()
    {
        if (DiveSplash == null) return;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620))));
        DiveSplash.BeginAnimation(OpacityProperty, fade);
        var grow = new DoubleAnimation(0.6, 1.1, TimeSpan.FromMilliseconds(620)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        DiveSplashScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        DiveSplashScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    // ──────────────────── duck node ────────────────────

    private double _waveAmp;
    private DateTime _lastDuckPulseAt = DateTime.MinValue;

    private void UpdateDuckNode(bool voice, double peak01, bool ducking)
    {
        SetTapeDucked(ducking);
        // Пульс круга DUCK в такт голосу: короткие толчки масштаба при каждой заметной «волне».
        var pulseStrength = Math.Clamp(_settingsStore.Current.DuckPulsePercent, 0, 100) / 100.0;
        if (_settingsStore.Current.ReduceMotion) pulseStrength = 0;
        if (voice && peak01 > 0.08 && pulseStrength > 0 && (DateTime.UtcNow - _lastDuckPulseAt).TotalMilliseconds > 180)
        {
            _lastDuckPulseAt = DateTime.UtcNow;
            var amp = 1.0 + Math.Min(0.09, peak01 * 0.35) * pulseStrength;
            var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(260) };
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(amp, KeyTime.FromPercent(0.35), new SineEase { EasingMode = EasingMode.EaseOut }));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0), new CubicEase { EasingMode = EasingMode.EaseOut }));
            DuckNodePulse.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            DuckNodePulse.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }
        if (voice != _waveShown)
        {
            _waveShown = voice;
            var d = TimeSpan.FromMilliseconds(300);
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            // утка «тает» в волну: сжимается по вертикали, растягивается по горизонтали и исчезает
            DuckNodeDuck.BeginAnimation(OpacityProperty, new DoubleAnimation(voice ? 0 : 1, d) { EasingFunction = ease });
            DuckNodeDuckScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(voice ? 1.55 : 1, d) { EasingFunction = ease });
            DuckNodeDuckScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(voice ? 0.12 : 1, d) { EasingFunction = ease });
            DuckWave.BeginAnimation(OpacityProperty, new DoubleAnimation(voice ? 1 : 0, d) { EasingFunction = ease });
        }

        if (!voice)
        {
            _waveAmp *= 0.72;
            return;
        }

        // амплитуда плавно тянется к громкости источника, без резких скачков
        var targetAmp = 1.5 + Math.Min(1, peak01 * 4.5) * 9;
        _waveAmp += (targetAmp - _waveAmp) * 0.3;
        _wavePhase += 0.5;
        const int n = 24;
        var points = new PointCollection(n + 1);
        for (var i = 0; i <= n; i++)
        {
            var x = i * (40.0 / n);
            var env = Math.Sin(Math.PI * i / n);
            points.Add(new Point(x, 13 + Math.Sin(_wavePhase + i * 0.65) * _waveAmp * env));
        }
        DuckWave.Points = points;
    }

    // Узел и лента в состоянии «приглушено», как .ducked в design/concepts/ducktape-v2.html: янтарная заливка узла,
    // тёмная волна, свечение, яркая лента, которая ползёт от источника к целям.
    private bool _tapeDucked;
    private bool _tapeCrawling;

    private void SetTapeDucked(bool ducked)
    {
        var reduce = _settingsStore.Current.ReduceMotion;
        if (ducked != _tapeDucked)
        {
            _tapeDucked = ducked;
            var d = TimeSpan.FromMilliseconds(reduce ? 1 : 300);
            DuckNodeFill.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(ducked ? Color.FromRgb(0xF0, 0xAD, 0x42) : Color.FromRgb(0x17, 0x22, 0x2D), d));
            DuckNodeHalo.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(ducked ? Color.FromRgb(0x3A, 0x2F, 0x1A) : Color.FromRgb(0x1E, 0x2A, 0x34), d));
            DuckNodeInk.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(ducked ? Color.FromRgb(0x17, 0x20, 0x2A) : Color.FromRgb(0xF0, 0xAD, 0x42), d));
            DuckNodeGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, new DoubleAnimation(ducked ? 0.55 : 0, d));
            TapeBand.BeginAnimation(OpacityProperty, new DoubleAnimation(ducked ? 0.9 : 0.35, TimeSpan.FromMilliseconds(reduce ? 1 : 400)));
        }

        // ползёт только пока окно на экране и анимации не отключены; сдвиг на один период полос (26 px) за 0.6 с
        var crawl = ducked && !reduce && _isVisibleCached;
        if (crawl == _tapeCrawling) return;
        _tapeCrawling = crawl;
        TapeBandShift.BeginAnimation(TranslateTransform.XProperty, crawl
            ? new DoubleAnimation(0, 26, TimeSpan.FromMilliseconds(600)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    // ──────────────────── power / sources ────────────────────

    private string SourcesLabel()
    {
        var sources = _settingsStore.Current.EffectiveSources;
        return sources.Count switch
        {
            0 => Loc.T("Источник"),
            1 => AppVisuals.DisplayName(sources[0]),
            _ => AppVisuals.DisplayName(sources[0]) + " +" + (sources.Count - 1)
        };
    }

    private void SetMasterText(bool on)
    {
        if (MasterLabel != null) MasterLabel.Text = on ? Loc.T("Работает") : Loc.T("Выключен");
        if (MasterSub != null) MasterSub.Text = on ? Loc.T("нажми, чтобы выключить") : Loc.T("нажми, чтобы включить");
        if (DisabledBanner != null) DisabledBanner.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    private void EnableFromBanner_Click(object sender, RoutedEventArgs e) => MasterSwitch.IsChecked = true;

    private void RenderSourceChips(IReadOnlyList<string> sources)
    {
        SourceChipsPanel.Children.Clear();
        SourceChipsPanel.Visibility = sources.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (sources.Count <= 1) return;
        foreach (var source in sources)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new ContentControl { Content = AppVisuals.CreateIcon(source, 16, 4), Width = 16, Height = 16, Focusable = false });
            row.Children.Add(new TextBlock { Text = AppVisuals.DisplayName(source), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextSoft") });
            SourceChipsPanel.Children.Add(new Border
            {
                Child = row,
                Background = (Brush)FindResource("PanelSoft"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 6)
            });
        }
    }

    // ──────────────────── quick panel ────────────────────

    private void SetQuickPanel(bool open)
    {
        _quickOpen = open;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(220);
        QuickPanel.IsHitTestVisible = open;
        QuickPanel.IsEnabled = open;
        QuickPanelTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(open ? 0 : 330, d) { EasingFunction = ease });
        QuickChevronRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 90 : -90, d) { EasingFunction = ease });
        if (open)
        {
            QuickPanel.Visibility = Visibility.Visible;
            QuickOverlay.Opacity = 0;
            QuickOverlay.Visibility = Visibility.Visible;
            QuickOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
        }
        else
        {
            var fade = new DoubleAnimation(0, d);
            fade.Completed += (_, _) =>
            {
                if (_quickOpen) return;
                QuickOverlay.Visibility = Visibility.Collapsed;
                QuickPanel.Visibility = Visibility.Collapsed;
            };
            QuickOverlay.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void QuickPanel_Toggle(object sender, RoutedEventArgs e) => SetQuickPanel(!_quickOpen);
    private void QuickPanel_Close(object sender, RoutedEventArgs e) => SetQuickPanel(false);
    private void QuickOverlay_Click(object sender, MouseButtonEventArgs e) => SetQuickPanel(false);

    // ──────────────────────── lists ────────────────────────

    private DateTime _lastDiagRender;

    private void RenderDiagnostics(EngineSnapshot snapshot)
    {
        _lastDiagRender = DateTime.UtcNow;
        var items = new List<string>();
        foreach (var s in snapshot.Sessions.Take(25))
        {
            var tag = s.IsSource ? "SRC" : s.IsTarget ? "TGT" : "   ";
            items.Add(string.Format(CultureInfo.InvariantCulture,
                "{0} {1,-18} pid {2,6} peak {3,3:0}% vol {4,3:0}%",
                tag, Trim(s.Process, 18), s.Pid, s.Peak * 100, s.Volume * 100));
        }
        DiagList.ItemsSource = items.Select(t => new TextBlock
        {
            Text = t,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = (Brush)FindResource("TextDim")
        }).ToList();
    }

    private string? _targetIconProcess;

    /// <summary>Иконка карточки «Цели» — первое включённое приложение списка (шаблоны с * пропускаются);
    /// если таких нет — наушники.</summary>
    private void UpdateTargetIcon()
    {
        var first = _settingsStore.Current.ActiveTargets
            .FirstOrDefault(t => t.Enabled && !string.IsNullOrWhiteSpace(t.Process) && !t.Process.Contains('*'))?.Process ?? string.Empty;
        if (first == _targetIconProcess && TargetIconHost.Content != null) return;
        _targetIconProcess = first;
        TargetIconHost.Content = first.Length > 0 ? AppVisuals.CreateIcon(first, 36, 10) : HeadphonesTile();
        TargetIconHost.ToolTip = first.Length > 0 ? AppVisuals.DisplayName(first) : null;
    }

    private FrameworkElement HeadphonesTile() => new Border
    {
        Width = 36,
        Height = 36,
        CornerRadius = new CornerRadius(10),
        Background = (Brush)FindResource("GoodSoft"),
        BorderBrush = (Brush)FindResource("Good"),
        BorderThickness = new Thickness(1),
        Child = new Path
        {
            Data = (Geometry)FindResource("IconHeadphones"),
            Fill = (Brush)FindResource("Good"),
            Stretch = Stretch.Uniform,
            Width = 19,
            Height = 19
        }
    };

    private void RenderTapeTargets(EngineSnapshot? snapshot = null)
    {
        UpdateTargetIcon();
        var settings = _settingsStore.Current;
        var active = snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>();
        var rules = settings.ActiveTargets.Where(t => t.Enabled)
            .OrderByDescending(t => active.Any(s => AudioDuckingEngine.IsProcessMatch(s.Process, t.Process)))
            .ThenBy(t => t.Process).Take(5).ToList();

        var tapeSig = string.Join(";", rules.Select(r =>
        {
            var l = active.FirstOrDefault(s => AudioDuckingEngine.IsProcessMatch(s.Process, r.Process));
            // Громкость в подпись не кладём: она дёргается каждые 700 мс и ломает плавность.
            return r.Process + "|" + (l != null ? 1 : 0) + "|" + (r.LevelPercent ?? settings.DuckLevelPercent);
        }));
        if (tapeSig == _tapeTargetsSignature && TapeTargetsPanel.Children.Count > 0) return;
        _tapeTargetsSignature = tapeSig;
        TapeTargetsPanel.Children.Clear();

        if (rules.Count == 0)
        {
            TapeTargetsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Пока ничего не выбрано."),
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 12
            });
            return;
        }

        foreach (var rule in rules)
        {
            var live = active.FirstOrDefault(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process));
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = AppVisuals.CreateIcon(rule.Process, 28, 8);
            icon.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(icon);

            var name = new TextBlock
            {
                Text = AppVisuals.DisplayName(rule.Process),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var state = new TextBlock
            {
                Text = live != null ? (rule.LevelPercent ?? settings.DuckLevelPercent) + "%" : Loc.T("не играет"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(live != null ? "Good" : "TextDim")
            };
            Grid.SetColumn(state, 2);
            row.Children.Add(state);

            TapeTargetsPanel.Children.Add(row);
        }
    }

    // Подпись списка целей: правила и то, что видно в строке (совпадение и громкость).
    private static string BuildTargetsSignature(AppSettings settings, IReadOnlyList<SessionInfo> active)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var rule in settings.ActiveTargets.OrderBy(t => t.Process, StringComparer.OrdinalIgnoreCase))
        {
            var matches = active.Where(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process)).ToList();
            var live = matches.FirstOrDefault();
            sb.Append(rule.Process).Append('|')
              .Append(rule.Enabled ? '1' : '0').Append('|')
              .Append(rule.LevelPercent?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
              .Append(live?.Process ?? "-").Append('|')
              .Append(matches.Count > 0 ? 1 : 0).Append('|')
              .Append(live == null ? "-" : ((int)Math.Round(live.Volume * 20)).ToString(CultureInfo.InvariantCulture))
              .Append(';');
        }
        return sb.ToString();
    }

    // Плавная подсветка карточки: цвет анимируется, а не подменяется новой кистью.
    private static void AnimateCardHover(Border card)
    {
        var idle = Color.FromRgb(0x0F, 0x18, 0x21);
        var hover = Color.FromRgb(0x1A, 0x27, 0x33);
        var brush = new SolidColorBrush(idle);
        card.Background = brush;
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var slide = new TranslateTransform();
        card.RenderTransform = slide;

        card.MouseEnter += (_, _) =>
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(hover, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(3, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        card.MouseLeave += (_, _) =>
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(idle, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
    }

    private void RenderTargets(EngineSnapshot? snapshot = null)
    {
        if (AppListBox == null) return;
        if ((DateTime.UtcNow - _lastTargetsRender).TotalMilliseconds < 700 && snapshot != null) return;
        // Пока тянут ползунок громкости цели, список не пересобираем — иначе ползунок вырвется из-под мыши.
        if (_targetLevelDragging && snapshot != null) return;
        _lastTargetsRender = DateTime.UtcNow;

        var settings = _settingsStore.Current;
        var active = snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>();
        MaybeAutoAddTargets(active);

        // Пересобираем список только когда он реально изменился: иначе тумблеры
        // пересоздаются каждые 700 мс, теряют состояние бегунка, наведение и фокус ввода.
        var signature = BuildTargetsSignature(settings, active);
        if (signature == _targetsSignature) return;
        _targetsSignature = signature;

        var rows = new List<UIElement>();
        foreach (var rule in settings.ActiveTargets.OrderBy(t => t.Process, StringComparer.OrdinalIgnoreCase))
        {
            var matches = active.Where(s => AudioDuckingEngine.IsProcessMatch(s.Process, rule.Process)).ToList();
            var live = matches.FirstOrDefault();
            var showsWildcard = rule.Process.IndexOf('*') >= 0;

            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = AppVisuals.CreateIcon(rule.Process, 32, 9);
            icon.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);

            var names = new StackPanel { Margin = new Thickness(11, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = AppVisuals.DisplayName(rule.Process), FontSize = 12, FontWeight = FontWeights.SemiBold });
            var matchText = live != null
                ? (matches.Count == 1
                    ? string.Format(CultureInfo.InvariantCulture, Loc.T("совпало: {0}.exe · играет · {1:0}%"), live.Process, live.Volume * 100)
                    : string.Format(CultureInfo.InvariantCulture, Loc.T("совпало: {0}.exe + ещё {1} · {2:0}%"), live.Process, matches.Count - 1, live.Volume * 100))
                : showsWildcard ? Loc.T("шаблон · сейчас совпадений нет") : rule.Process + Loc.T(".exe · не запущено");
            names.Children.Add(new TextBlock
            {
                Text = matchText,
                FontSize = 11,
                Foreground = (Brush)FindResource(live != null ? "Good" : showsWildcard ? "Amber" : "TextDim")
            });
            Grid.SetColumn(names, 1);
            grid.Children.Add(names);

            var level = BuildTargetLevel(rule, settings.DuckLevelPercent);
            Grid.SetColumn(level, 2);
            grid.Children.Add(level);

            var toggle = new CheckBox
            {
                Style = (Style)FindResource("Switch"),
                IsChecked = rule.Enabled,
                Tag = rule,
                Margin = new Thickness(12, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.82, 0.82)
            };
            toggle.Checked += TargetCheck_Changed;
            toggle.Unchecked += TargetCheck_Changed;
            Grid.SetColumn(toggle, 3);
            grid.Children.Add(toggle);

            var remove = new Button
            {
                Content = new System.Windows.Shapes.Path
                {
                    Data = (Geometry)FindResource("IconClose"),
                    Fill = (Brush)FindResource("TextDim"),
                    Stretch = Stretch.Uniform,
                    Width = 12,
                    Height = 12
                },
                Style = (Style)FindResource("IconButton"),
                Width = 30,
                Height = 28,
                Tag = rule,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T("Убрать из списка")
            };
            remove.MouseEnter += (_, _) => { if (remove.Content is System.Windows.Shapes.Path p) p.Fill = (Brush)FindResource("Danger"); };
            remove.MouseLeave += (_, _) => { if (remove.Content is System.Windows.Shapes.Path p) p.Fill = (Brush)FindResource("TextDim"); };
            remove.Click += RemoveTarget_Click;
            Grid.SetColumn(remove, 4);
            grid.Children.Add(remove);

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x18, 0x21)),
                BorderBrush = (Brush)FindResource(live != null ? "Line" : "PanelDeep"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Child = grid
            };
            AnimateCardHover(card);
            rows.Add(card);
        }

        AppListBox.ItemsSource = rows;

        // Мягкое появление при реальной пересборке списка.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            for (var i = 0; i < rows.Count; i++) AnimateListItemIn(rows[i], i);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AnimateListItemIn(UIElement el, int index)
    {
        if (_settingsStore.Current.ReduceMotion) { el.Opacity = 1; return; }
        // Переиспользуем transform карточки (hover держит X), анимируем только Y, чтобы не стирать подсветку.
        if (el.RenderTransform is not TranslateTransform tt)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        el.Opacity = 0;
        var delay = TimeSpan.FromMilliseconds(Math.Min(index * 22, 180));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = delay, EasingFunction = ease };
        var move = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = ease };
        el.BeginAnimation(UIElement.OpacityProperty, fade);
        tt.BeginAnimation(TranslateTransform.YProperty, move);
    }

    private void RenderNowPlaying(EngineSnapshot? snapshot = null)
    {
        if (NowPlayingPanel == null) return;
        var settings = _settingsStore.Current;
        var active = (snapshot?.Sessions ?? _lastSnapshot?.Sessions ?? new List<SessionInfo>())
            .Where(s => !string.IsNullOrWhiteSpace(s.Process))
            .GroupBy(s => s.Process, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(s => s.Process, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        // Стабильный порядок по имени и пересборка только при изменении состава: иначе чипы прыгали каждую секунду.
        var sig = string.Join(";", active.Select(s =>
            s.Process + "|" + (s.IsSource ? 1 : 0) + "|" +
            (settings.ActiveTargets.FirstOrDefault(t => AudioDuckingEngine.IsProcessMatch(s.Process, t.Process))?.Process ?? "-")));
        if (sig == _nowPlayingSignature && NowPlayingPanel.Children.Count > 0) return;
        _nowPlayingSignature = sig;

        NowPlayingPanel.Children.Clear();
        if (active.Count == 0)
        {
            NowPlayingPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Сейчас никто не играет."),
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 12
            });
            return;
        }

        foreach (var session in active)
        {
            var isSource = session.IsSource;
            var matchedRule = settings.ActiveTargets.FirstOrDefault(t => AudioDuckingEngine.IsProcessMatch(session.Process, t.Process));
            var isTarget = matchedRule != null;

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = AppVisuals.CreateIcon(session.Process, 24, 7);
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            content.Children.Add(new TextBlock
            {
                Text = AppVisuals.DisplayName(session.Process),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0)
            });
            var badgeText = isSource
                ? Loc.T("источник")
                : isTarget
                    ? (matchedRule!.Process.IndexOf('*') >= 0
                        ? Loc.T("в целях (") + matchedRule.Process + ")"
                        : Loc.T("в целях"))
                    : Loc.T("+ в цели");
            content.Children.Add(new TextBlock
            {
                Text = badgeText,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(isSource ? "Amber" : isTarget ? "Good" : "TextDim")
            });

            var chip = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = content,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(9, 6, 11, 6),
                Tag = session.Process,
                IsEnabled = !isSource && !isTarget
            };
            chip.Click += NowPlayingChip_Click;
            NowPlayingPanel.Children.Add(chip);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            for (var i = 0; i < NowPlayingPanel.Children.Count; i++)
                AnimateListItemIn(NowPlayingPanel.Children[i], i);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void NowPlayingChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string process) return;
        _settingsStore.Current.ActiveTargets.Add(new TargetRule { Process = process, Enabled = true });
        _settingsStore.NotifyChanged();
        _lastTargetsRender = DateTime.MinValue;
        _targetsSignature = string.Empty;
        _nowPlayingSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        RenderTargets();
        RenderNowPlaying();
    }

    private void MaybeAutoAddTargets(IReadOnlyList<SessionInfo> sessions)
    {
        var settings = _settingsStore.Current;
        // В инверсном режиме список игр собирается только вручную: белый список ниже про музыку и браузеры.
        if (!settings.AutoAddNewTargets || settings.InverseMode || sessions.Count == 0) return;

        // Не добавляем молча: кандидаты встают в очередь, а плашка на «Ленте» спрашивает «Добавить X?».
        var candidates = new[] { "spotify", "yandex", "music", "chrome", "msedge", "firefox", "opera", "browser", "vlc", "aimp", "foobar" };
        foreach (var session in sessions)
        {
            if (session.IsSource || string.IsNullOrWhiteSpace(session.Process) || session.Process.Equals("System", StringComparison.OrdinalIgnoreCase)) continue;
            if (!candidates.Any(c => session.Process.Contains(c, StringComparison.OrdinalIgnoreCase))) continue;
            if (_autoAddQueue.Contains(session.Process, StringComparer.OrdinalIgnoreCase)) continue;
            if (IsAutoAddSettled(settings, session.Process)) continue;
            _autoAddQueue.Add(session.Process);
        }
        ShowNextAutoAdd();
    }

    private static bool IsAutoAddSettled(AppSettings settings, string process) =>
        settings.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process))
        || settings.DeclinedTargets.Contains(process, StringComparer.OrdinalIgnoreCase);

    private void ShowNextAutoAdd()
    {
        if (AutoAddBanner == null) return;
        var settings = _settingsStore.Current;
        _autoAddQueue.RemoveAll(p => IsAutoAddSettled(settings, p));
        if (_autoAddQueue.Count == 0 || !settings.AutoAddNewTargets || settings.InverseMode)
        {
            AutoAddBanner.Visibility = Visibility.Collapsed;
            return;
        }
        var process = _autoAddQueue[0];
        AutoAddBanner.Tag = process;
        AutoAddTitle.Text = string.Format(CultureInfo.InvariantCulture, Loc.T("Добавить {0} в цели?"), AppVisuals.DisplayName(process));
        AutoAddBanner.Visibility = Visibility.Visible;
    }

    private void AutoAddAccept_Click(object sender, RoutedEventArgs e)
    {
        if (AutoAddBanner.Tag is not string process) return;
        var settings = _settingsStore.Current;
        if (!settings.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process)))
            settings.Targets.Add(new TargetRule { Process = process, Enabled = true });
        settings.DeclinedTargets.RemoveAll(p => p.Equals(process, StringComparison.OrdinalIgnoreCase));
        Log.Info("targets", "auto-add accepted: " + process);
        _settingsStore.NotifyChanged();
        _targetsSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        _lastTargetsRender = DateTime.MinValue;
        RenderTargets();
        RenderTapeTargets();
        ShowNextAutoAdd();
    }

    private void AutoAddDecline_Click(object sender, RoutedEventArgs e)
    {
        if (AutoAddBanner.Tag is not string process) return;
        var settings = _settingsStore.Current;
        if (!settings.DeclinedTargets.Contains(process, StringComparer.OrdinalIgnoreCase))
            settings.DeclinedTargets.Add(process);
        Log.Info("targets", "auto-add declined: " + process);
        _settingsStore.NotifyChanged();
        ShowNextAutoAdd();
    }

    private static string Trim(string value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        return value.Length <= max ? value : value[..(max - 1)] + "…";
    }

    // ──────────────────────── handlers ────────────────────────

    private void SaveSetting(Action<AppSettings> apply)
    {
        if (_loading) return;
        apply(_settingsStore.Current);
        _settingsStore.NotifyChanged();
    }

    private void MasterSwitch_Checked(object sender, RoutedEventArgs e)
    {
        SetMasterText(true);
        SaveSetting(s => s.Enabled = true);
    }

    private void MasterSwitch_Unchecked(object sender, RoutedEventArgs e)
    {
        SetMasterText(false);
        SaveSetting(s => s.Enabled = false);
    }

    private void DuckFader_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var value = (int)Math.Round(e.NewValue);

        _loading = true;
        try
        {
            if (!ReferenceEquals(sender, DuckFaderSlider) && DuckFaderSlider != null) DuckFaderSlider.Value = value;
            if (!ReferenceEquals(sender, StLevel) && StLevel != null) StLevel.Value = value;
        }
        finally { _loading = false; }

        if (DuckFaderLabel != null)
        {
            DuckFaderLabel.Text = value + "%";
            // Подпись коротко «пружинит» при изменении значения.
            if (DuckFaderLabelScale != null && !_loading)
            {
                var bump = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(240) };
                bump.KeyFrames.Add(new EasingDoubleKeyFrame(1.22, KeyTime.FromPercent(0.4), new SineEase { EasingMode = EasingMode.EaseOut }));
                bump.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }));
                DuckFaderLabelScale.BeginAnimation(ScaleTransform.ScaleXProperty, bump);
                DuckFaderLabelScale.BeginAnimation(ScaleTransform.ScaleYProperty, bump);
            }
        }
        if (StLevelOut != null) StLevelOut.Text = DuckLevelCaption(value);
        if (MusicTargetText != null) MusicTargetText.Text = DuckLevelCaption(value);
        SaveSetting(s => s.DuckLevelPercent = value);
    }

    private void Sens_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var value = (int)Math.Round(e.NewValue);

        _loading = true;
        try
        {
            if (!ReferenceEquals(sender, QsSens) && QsSens != null) QsSens.Value = value;
            if (!ReferenceEquals(sender, PanelSens) && PanelSens != null) PanelSens.Value = value;
        }
        finally { _loading = false; }

        SetSensLabels(value);
        if (SourceThresholdText != null) SourceThresholdText.Text = Loc.T("порог ") + value + "%";
        SaveSetting(s => s.ThresholdPercent = value);
    }

    // Пунктир порога на осциллограмме источника тянется мышью — это тот же порог, что «Чувствительность к голосу».
    // Шкала графика — корень из уровня (WaveformView.Scale), поэтому процент = значение²; диапазон как у ползунка, 1–50 %.
    private void SourceWave_ThresholdDragged(double display01, bool final)
    {
        var percent = Math.Clamp((int)Math.Round(display01 * display01 * 100), 1, 50);
        SourceWave.Threshold = WaveformView.Scale(percent / 100.0);
        if (PanelSens != null && (int)Math.Round(PanelSens.Value) != percent)
            PanelSens.Value = percent; // → Sens_ValueChanged: Quick setup, подпись «порог N%» и сохранение
        if (final) SyncSettingsRows();
    }

    private void Speed_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var fast = ReferenceEquals(sender, QsSpeedFast) || ReferenceEquals(sender, StSpeedFast) || ReferenceEquals(sender, PanelSpeedFast);
        var soft = ReferenceEquals(sender, QsSpeedSoft) || ReferenceEquals(sender, StSpeedSoft) || ReferenceEquals(sender, PanelSpeedSoft);

        if (fast) SaveSetting(s => { s.AttackMs = 70; s.ReleaseMs = 220; });
        else if (soft) SaveSetting(s => { s.AttackMs = 220; s.ReleaseMs = 1100; });
        else SaveSetting(s => { s.AttackMs = 120; s.ReleaseMs = 450; });

        ReloadFromSettings();
    }

    private void Return_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var ms = 900;
        if (ReferenceEquals(sender, QsReturn0) || ReferenceEquals(sender, StReturn0) || ReferenceEquals(sender, PanelReturn0)) ms = 100;
        else if (ReferenceEquals(sender, QsReturn05) || ReferenceEquals(sender, StReturn05) || ReferenceEquals(sender, PanelReturn05)) ms = 500;
        else if (ReferenceEquals(sender, QsReturn1) || ReferenceEquals(sender, StReturn1) || ReferenceEquals(sender, PanelReturn1)) ms = 1000;
        else if (ReferenceEquals(sender, QsReturn2) || ReferenceEquals(sender, StReturn2) || ReferenceEquals(sender, PanelReturn2)) ms = 2000;

        SaveSetting(s => s.HoldMs = ms);
        ReloadFromSettings();
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = ((CheckBox)sender).IsChecked == true;
        _loading = true;
        try
        {
            if (QsAutostart != null) QsAutostart.IsChecked = on;
            if (StAutostart != null) StAutostart.IsChecked = on;
            if (PanelAutostart != null) PanelAutostart.IsChecked = on;
        }
        finally { _loading = false; }

        if (!AutoStart.Set(on))
        {
            MessageBox.Show(Loc.T("Не удалось изменить автозапуск. Подробности записаны в duck.log в папке настроек."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
            on = AutoStart.IsEnabled();
            _loading = true;
            try
            {
                if (QsAutostart != null) QsAutostart.IsChecked = on;
                if (StAutostart != null) StAutostart.IsChecked = on;
                if (PanelAutostart != null) PanelAutostart.IsChecked = on;
            }
            finally { _loading = false; }
        }
        SaveSetting(s => s.AutoStart = on);
    }

    private void Tray_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = ((CheckBox)sender).IsChecked == true;
        _loading = true;
        try
        {
            if (QsTray != null) QsTray.IsChecked = on;
            if (StTray != null) StTray.IsChecked = on;
            if (PanelTray != null) PanelTray.IsChecked = on;
        }
        finally { _loading = false; }

        SaveSetting(s => s.CloseToTray = on);
    }

    private void AutoAdd_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = ((CheckBox)sender).IsChecked == true;
        _loading = true;
        try
        {
            if (QsAutoAdd != null) QsAutoAdd.IsChecked = on;
            if (AppsAutoAdd != null) AppsAutoAdd.IsChecked = on;
            if (PanelAutoAdd != null) PanelAutoAdd.IsChecked = on;
        }
        finally { _loading = false; }

        SaveSetting(s => s.AutoAddNewTargets = on);
        ShowNextAutoAdd();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var microphone = StMicrophoneMode.IsChecked == true;
        var inverse = StInverseMode.IsChecked == true;
        SaveSetting(s =>
        {
            s.TriggerMode = microphone ? TriggerMode.Microphone : TriggerMode.VoiceApps;
            s.InverseMode = inverse;
        });
        _lastTargetsRender = DateTime.MinValue;
        ReloadFromSettings();
    }

    private void StartMin_Changed(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.StartMinimized = StStartMin.IsChecked == true);

    private void Language_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = sender == LangRu ? Loc.Russian : sender == LangEn ? Loc.English : "auto";
        SaveSetting(s => s.Language = value);
        Loc.SetLanguage(value);
    }

    /// <summary>Живая смена языка: статический текст переводится обходом, динамический — перерисовкой.</summary>
    private void OnLanguageChanged()
    {
        Dispatcher.Invoke(() =>
        {
            Loc.TranslateTree(this);
            _lastTargetsRender = DateTime.MinValue;
            _lastListRender = DateTime.MinValue;
            ReloadFromSettings();
            Loc.TranslateTree(this);
        });
    }

    private void TargetCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is CheckBox cb && cb.Tag is TargetRule rule)
        {
            rule.Enabled = cb.IsChecked == true;
            _settingsStore.NotifyChanged();
            _targetsSignature = string.Empty;
            RenderTapeTargets();
        }
    }

    // Своя громкость цели при приглушении: ползунок 0–90 % (как общий уровень), цифра и кнопка
    // «вернуть общий». Пока своего уровня нет, цифра серая и показывает общий уровень.
    private FrameworkElement BuildTargetLevel(TargetRule rule, int sharedLevel)
    {
        var own = rule.LevelPercent.HasValue;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 90,
            Value = Math.Clamp(rule.LevelPercent ?? sharedLevel, 0, 90),
            Width = 104,
            SmallChange = 1,
            LargeChange = 5,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Свой уровень громкости, %")
        };
        var value = new TextBlock
        {
            Width = 38,
            FontSize = 12,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var reset = new Button
        {
            Content = new Path { Data = (Geometry)FindResource("IconRefresh"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform, Width = 11, Height = 11 },
            Style = (Style)FindResource("IconButton"),
            Width = 24,
            Height = 24,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Вернуть общий уровень")
        };

        void Show(int percent, bool isOwn)
        {
            value.Text = percent.ToString(CultureInfo.InvariantCulture) + "%";
            value.FontWeight = isOwn ? FontWeights.SemiBold : FontWeights.Normal;
            value.Foreground = (Brush)FindResource(isOwn ? "Text" : "TextDim");
            value.ToolTip = isOwn ? Loc.T("Свой уровень громкости, %") : Loc.T("Общий уровень приглушения");
            reset.Visibility = isOwn ? Visibility.Visible : Visibility.Hidden;
        }
        Show((int)slider.Value, own);

        slider.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            var percent = (int)Math.Round(e.NewValue);
            if (rule.LevelPercent == percent) return;
            rule.LevelPercent = percent;
            Show(percent, true);
            _settingsStore.NotifyChanged();
            // Строка уже показывает новое значение — не даём списку пересобраться из-за него.
            _targetsSignature = BuildTargetsSignature(_settingsStore.Current, _lastSnapshot?.Sessions ?? new List<SessionInfo>());
        };
        slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragStartedEvent,
            new System.Windows.Controls.Primitives.DragStartedEventHandler((_, _) => _targetLevelDragging = true));
        slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) => _targetLevelDragging = false));
        reset.MouseEnter += (_, _) => { if (reset.Content is Path p) p.Fill = (Brush)FindResource("Amber"); };
        reset.MouseLeave += (_, _) => { if (reset.Content is Path p) p.Fill = (Brush)FindResource("TextDim"); };
        reset.Click += (_, _) =>
        {
            rule.LevelPercent = null;
            _settingsStore.NotifyChanged();
            _targetsSignature = string.Empty;
            _tapeTargetsSignature = string.Empty;
            RenderTargets();
            RenderTapeTargets();
        };

        panel.Children.Add(slider);
        panel.Children.Add(value);
        panel.Children.Add(reset);
        return panel;
    }

    private void AddTarget_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_settingsStore, _lastSnapshot, SourcePickerWindow.PickerMode.Target) { Owner = this };
        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedProcess)) return;

        var process = picker.SelectedProcess!;
        if (!_settingsStore.Current.ActiveTargets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process)))
        {
            _settingsStore.Current.ActiveTargets.Add(new TargetRule { Process = process, Enabled = true });
            _settingsStore.NotifyChanged();
        }
        _lastTargetsRender = DateTime.MinValue;
        _targetsSignature = string.Empty;
        _nowPlayingSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        RenderTargets();
        RenderNowPlaying();
        RenderTapeTargets();
    }

    private void RemoveTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not TargetRule rule) return;
        _settingsStore.Current.ActiveTargets.Remove(rule);
        _settingsStore.NotifyChanged();
        _lastTargetsRender = DateTime.MinValue;
        _targetsSignature = string.Empty;
        _nowPlayingSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        RenderTargets();
        RenderNowPlaying();
        RenderTapeTargets();
    }

    private void ChangeSource_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_settingsStore, _lastSnapshot, SourcePickerWindow.PickerMode.Source) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedSources.Count == 0) return;

        SaveSetting(s => s.SetSources(picker.SelectedSources));
        ReloadFromSettings();
    }

    private void GotoApps_Click(object sender, RoutedEventArgs e)
    {
        NavApps.IsChecked = true;
        SwitchPane(PaneApps);
    }

    /// <summary>
    /// «Вернуть звук» на карточке музыки: снимает приглушение прямо сейчас и возвращает
    /// исходные уровни всем целям, не дожидаясь тишины в войсе.
    /// </summary>
    private void RestoreVolume_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _engine.RestoreNow();
            FlashMusicSub(Loc.T("громкость возвращена"));
        }
        catch (Exception ex)
        {
            Log.Warn("ui.restore-volume", ex);
            MessageBox.Show(Loc.T("Не удалось вернуть громкость. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Короткая подсветка подписи под «Музыкой», чтобы действие было заметно.</summary>
    private void FlashMusicSub(string text)
    {
        _musicSubFlashUntil = DateTime.UtcNow.AddSeconds(2);
        MusicSubText.Text = text;
        MusicSubText.BeginAnimation(OpacityProperty, null);
        MusicSubText.Opacity = 1;
        var fade = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(260))
        {
            AutoReverse = false,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        MusicSubText.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>«Точные параметры»: страница настроек с начала — там все регуляторы с числами.</summary>
    private void OpenFineSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_quickOpen) SetQuickPanel(false);
        NavSettings.IsChecked = true;
        SwitchPane(PaneSettings);
        PaneSettings.ScrollToTop();
        if (_lastSnapshot != null) RenderDiagnostics(_lastSnapshot);
    }

    private void OpenSettingsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(SettingsStore.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = SettingsStore.Folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn("ui.open-settings-folder", ex);
            MessageBox.Show(Loc.T("Не удалось открыть папку настроек. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!Log.TryOpen(out var error))
        {
            MessageBox.Show(Loc.T("Не удалось открыть duck.log: ") + error, "DuckTape",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(Loc.T("Вернуть все настройки к значениям по умолчанию?"), "DuckTape",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var fresh = new AppSettings { AutoStart = _settingsStore.Current.AutoStart };
        var current = _settingsStore.Current;
        current.Enabled = fresh.Enabled;
        current.SetSources(new[] { fresh.SourceProcess });
        current.ThresholdPercent = fresh.ThresholdPercent;
        current.DuckLevelPercent = fresh.DuckLevelPercent;
        current.AttackMs = fresh.AttackMs;
        current.ReleaseMs = fresh.ReleaseMs;
        current.HoldMs = fresh.HoldMs;
        current.MinSignalMs = fresh.MinSignalMs;
        current.VoiceDutyPercent = fresh.VoiceDutyPercent;
        current.TriggerMode = fresh.TriggerMode;
        current.InverseMode = fresh.InverseMode;
        current.StartMinimized = fresh.StartMinimized;
        current.CloseToTray = fresh.CloseToTray;
        current.AutoAddNewTargets = fresh.AutoAddNewTargets;
        current.DeclinedTargets = new List<string>();
        current.Profile = fresh.Profile;
        current.Language = fresh.Language;
        Loc.SetLanguage(fresh.Language);
        current.Targets = AppSettings.DefaultTargets();
        _settingsStore.NotifyChanged();

        _lastTargetsRender = DateTime.MinValue;
        ReloadFromSettings();
    }

    private void SwitchPane(UIElement pane)
    {
        if (PaneTape == null || PaneApps == null || PaneSettings == null) return;

        // Анимация появления активной панели: слайд снизу + fade in.
        static void FadeIn(UIElement el)
        {
            el.Visibility = Visibility.Visible;
            el.Opacity = 0;
            var tt = new TranslateTransform(0, 14);
            el.RenderTransform = tt;
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            var da = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.18));
            var dt = new System.Windows.Media.Animation.DoubleAnimation(14, 0, TimeSpan.FromSeconds(0.18));
            dt.EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, da);
            tt.BeginAnimation(TranslateTransform.YProperty, dt);
        }

        static void Hide(UIElement el)
        {
            el.Visibility = Visibility.Collapsed;
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.RenderTransform = null;
        }

        if (pane != PaneTape) Hide(PaneTape);
        if (pane != PaneApps) Hide(PaneApps);
        if (pane != PaneSettings) Hide(PaneSettings);
        FadeIn(pane);

        if (pane == PaneSettings && HotkeysPanel != null) ReloadSettingsPage();
        if (pane == PaneApps)
        {
            _lastTargetsRender = DateTime.MinValue;
            RenderTargets();
            RenderNowPlaying();
        }
        else if (pane == PaneTape)
        {
            RenderTapeTargets();
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (ReferenceEquals(sender, NavTape)) SwitchPane(PaneTape);
        else if (ReferenceEquals(sender, NavApps)) SwitchPane(PaneApps);
        else if (ReferenceEquals(sender, NavSettings)) SwitchPane(PaneSettings);
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsStore.Current.CloseToTray) Hide();
        else App.RequestExit();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            DragMove();
    }
}

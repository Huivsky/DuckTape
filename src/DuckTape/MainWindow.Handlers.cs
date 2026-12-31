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
using System.Windows.Controls.Primitives;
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
/// Обработчики элементов окна: переключатели, регуляторы, цели, навигация и заголовок окна.
/// </summary>
public partial class MainWindow
{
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
        if (!_loading) TourActionPerformed(TourAction.TogglePower);
    }

    private void MasterSwitch_Unchecked(object sender, RoutedEventArgs e)
    {
        SetMasterText(false);
        SaveSetting(s => s.Enabled = false);
        if (!_loading) TourActionPerformed(TourAction.TogglePower);
    }

    private void DuckFader_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var slider = sender as Slider;
        var dragging = Mouse.LeftButton == MouseButtonState.Pressed;
        // Любое целое доступно при перетаскивании; круглые 5 % притягиваются.
        // Shift убирает притяжение. Неподвижный бегунок (клавиши, колесо) просто округляем.
        var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || !dragging;
        var value = SliderMath.SnapLevel(e.NewValue, fine);

        _loading = true;
        try
        {
            // Пока тянем мышью, сам бегунок не трогаем: иначе магнитная зона запирает его
            // на круглом значении и соседние целые не выбрать. На отпускании вызывается SnapLevelSlider.
            if (!dragging && slider != null && Math.Abs(slider.Value - value) > 0.001) slider.Value = value;
            if (DuckFaderSlider != null && !ReferenceEquals(slider, DuckFaderSlider) && Math.Abs(DuckFaderSlider.Value - value) > 0.001) DuckFaderSlider.Value = value;
            if (StLevel != null && !ReferenceEquals(slider, StLevel) && Math.Abs(StLevel.Value - value) > 0.001) StLevel.Value = value;
            if (PanelLevel != null && !ReferenceEquals(slider, PanelLevel) && Math.Abs(PanelLevel.Value - value) > 0.001) PanelLevel.Value = value;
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
        if (PanelLevelOut != null) PanelLevelOut.Text = DuckLevelCaption(value);
        if (LevelInput != null && !LevelInput.IsKeyboardFocused) LevelInput.Text = value.ToString(CultureInfo.InvariantCulture);
        SaveSetting(s => s.DuckLevelPercent = value);
        TourActionPerformed(TourAction.AdjustLevel);
    }

    /// <summary>После отпускания бегунка ставим его точно на сохранённое целое (магнитная доводка).</summary>
    private void LevelSlider_DragCompleted(object? sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        SnapLevelSlider(sender);

    private void LevelSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        SnapLevelSlider(sender);

    private void SnapLevelSlider(object? sender)
    {
        if (_loading || sender is not Slider slider) return;
        var value = Math.Clamp(_settingsStore.Current.DuckLevelPercent, 0, 100);
        if (Math.Abs(slider.Value - value) <= 0.001) return;
        _loading = true;
        try { slider.Value = value; }
        finally { _loading = false; }
    }

    /// <summary>Ручной ввод уровня приглушения числом: «20» = до 20%.</summary>
    private void LevelInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || LevelInput == null || !LevelInput.IsKeyboardFocused) return;
        if (!int.TryParse(LevelInput.Text.Trim(), out var value)) return;
        value = Math.Clamp(value, 0, 100);

        _loading = true;
        try
        {
            if (DuckFaderSlider != null) DuckFaderSlider.Value = value;
            if (StLevel != null) StLevel.Value = value;
            if (PanelLevel != null) PanelLevel.Value = value;
        }
        finally { _loading = false; }

        if (StLevelOut != null) StLevelOut.Text = DuckLevelCaption(value);
        if (MusicTargetText != null) MusicTargetText.Text = DuckLevelCaption(value);
        if (PanelLevelOut != null) PanelLevelOut.Text = DuckLevelCaption(value);
        SaveSetting(s => s.DuckLevelPercent = value);
        TourActionPerformed(TourAction.AdjustLevel);
    }

    private void Sens_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var value = Math.Clamp((int)Math.Round(e.NewValue), 1, 50);

        _loading = true;
        try
        {
            if (PanelSens != null && Math.Abs(PanelSens.Value - value) > 0.001) PanelSens.Value = value;
        }
        finally { _loading = false; }

        SetSensLabels(value);
        if (SourceThresholdText != null) SourceThresholdText.Text = Loc.T("порог ") + value + "%";
        SaveSetting(s => s.ThresholdPercent = value);
    }

    // Пунктир порога на осциллограмме источника тянется мышью; это тот же порог, что «Чувствительность к голосу».
    // Шкала графика представляет собой корень из уровня (WaveformView.Scale), поэтому процент = значение²; диапазон как у ползунка, 1–50 %.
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
        var fast = ReferenceEquals(sender, StSpeedFast) || ReferenceEquals(sender, PanelSpeedFast);
        var soft = ReferenceEquals(sender, StSpeedSoft) || ReferenceEquals(sender, PanelSpeedSoft);

        if (fast) SaveSetting(s => { s.AttackMs = 70; s.ReleaseMs = 220; });
        else if (soft) SaveSetting(s => { s.AttackMs = 220; s.ReleaseMs = 1100; });
        else SaveSetting(s => { s.AttackMs = 120; s.ReleaseMs = 450; });

        ReloadFromSettings();
    }

    private void Return_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var ms = 900;
        if (ReferenceEquals(sender, StReturn0) || ReferenceEquals(sender, PanelReturn0)) ms = 100;
        else if (ReferenceEquals(sender, StReturn05) || ReferenceEquals(sender, PanelReturn05)) ms = 500;
        else if (ReferenceEquals(sender, StReturn1) || ReferenceEquals(sender, PanelReturn1)) ms = 1000;
        else if (ReferenceEquals(sender, StReturn2) || ReferenceEquals(sender, PanelReturn2)) ms = 2000;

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
            if (StAutostart != null) StAutostart.IsChecked = on;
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
                if (StAutostart != null) StAutostart.IsChecked = on;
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
            if (StTray != null) StTray.IsChecked = on;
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
            if (AppsAutoAdd != null) AppsAutoAdd.IsChecked = on;
            if (RulesAutoAdd != null) RulesAutoAdd.IsChecked = on;
        }
        finally { _loading = false; }

        SaveSetting(s => s.AutoAddNewTargets = on);
        ShowNextAutoAdd();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender == StMicrophoneOnly)
        {
            // Галочка «только микрофон» включает старый микрофонный режим: источники не слушаем.
            var only = StMicrophoneOnly.IsChecked == true;
            SaveSetting(s =>
            {
                s.TriggerMode = only ? TriggerMode.Microphone : TriggerMode.VoiceApps;
                if (only) s.MicrophoneWithSources = true;
            });
        }
        else
        {
            var microphone = StMicrophoneMode.IsChecked == true;
            SaveSetting(s =>
            {
                s.MicrophoneWithSources = microphone;
                if (!microphone) s.TriggerMode = TriggerMode.VoiceApps;
            });
        }
        _lastTargetsRender = DateTime.MinValue;
        ReloadFromSettings();
        var current = _settingsStore.Current;
        if (current.TriggerMode == TriggerMode.Microphone)
            ShowDuckEvent(Loc.T("Слушаю только микрофон."));
        else if (current.MicrophoneWithSources)
            ShowDuckEvent(Loc.T("Слушаю микрофон вместе с источниками."));
        else
            ShowDuckEvent(Loc.T("Слушаю только приложения голосового чата."));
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

    /// <summary>Живая смена языка: статический текст переводится обходом, динамический перерисовывается.</summary>
    private void OnLanguageChanged()
    {
        Dispatcher.Invoke(() =>
        {
            Loc.TranslateTree(this);
            BuildSectionsToc();
            BuildSettingsRows(); // строки настроек заново на новом языке
            _lastTargetsRender = DateTime.MinValue;
            _lastListRender = DateTime.MinValue;
            ReloadFromSettings();
            Loc.TranslateTree(this);
            RefreshDuckPhraseLanguage();
            if (_tourOpen && TourBlocking) ShowTourStep(animate: false);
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
    // Когда включён предел громкости, под уровнем появляется второй ползунок предела 10–100 %.
    private FrameworkElement BuildTargetLevel(TargetRule rule, int sharedLevel)
    {
        var settings = _settingsStore.Current;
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
            TickFrequency = 5,
            IsSnapToTickEnabled = false,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Свой уровень громкости, %") + " · " + Loc.T("Любое значение; круглые притягиваются · Shift отключает притяжение")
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

        var syncing = false;
        void SnapThumb()
        {
            var target = (double)Math.Clamp(rule.LevelPercent ?? sharedLevel, 0, 90);
            if (Math.Abs(slider.Value - target) <= 0.001) return;
            syncing = true;
            try { slider.Value = target; }
            finally { syncing = false; }
        }

        slider.ValueChanged += (_, e) =>
        {
            if (_loading || syncing) return;
            var dragging = Mouse.LeftButton == MouseButtonState.Pressed;
            var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || !dragging;
            var percent = Math.Clamp(SliderMath.SnapLevel(e.NewValue, fine), 0, 90);
            if (rule.LevelPercent == percent) return;
            rule.LevelPercent = percent;
            Show(percent, true);
            _settingsStore.NotifyChanged();
            // Строка уже показывает новое значение, поэтому не даём списку пересобраться из-за него.
            _targetsSignature = BuildTargetsSignature(_settingsStore.Current, _lastSnapshot?.Sessions ?? new List<SessionInfo>());
        };
        slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragStartedEvent,
            new System.Windows.Controls.Primitives.DragStartedEventHandler((_, _) => _targetLevelDragging = true));
        slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) =>
            {
                _targetLevelDragging = false;
                SnapThumb();
            }));
        slider.PreviewMouseLeftButtonUp += (_, _) => SnapThumb();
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

        if (!settings.VolumeLimitEnabled) return panel;

        var limitPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var levelLabel = new TextBlock
        {
            Text = Loc.T("Уровень"),
            FontSize = 11,
            Foreground = (Brush)FindResource("TextDim"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        var limitLabel = new TextBlock
        {
            Text = Loc.T("Предел"),
            FontSize = 11,
            Foreground = (Brush)FindResource("TextDim"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        var limitOwn = rule.LimitPercent.HasValue;
        var limitSlider = new Slider
        {
            Minimum = 10,
            Maximum = 100,
            Value = Math.Clamp(rule.LimitPercent ?? settings.VolumeLimitPercent, 10, 100),
            Width = 104,
            SmallChange = 1,
            LargeChange = 5,
            TickFrequency = 5,
            IsSnapToTickEnabled = false,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Свой предел громкости, %") + " · " + Loc.T("Любое значение; круглые притягиваются · Shift отключает притяжение")
        };
        var limitValue = new TextBlock
        {
            Width = 38,
            FontSize = 12,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var limitReset = new Button
        {
            Content = new Path { Data = (Geometry)FindResource("IconRefresh"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform, Width = 11, Height = 11 },
            Style = (Style)FindResource("IconButton"),
            Width = 24,
            Height = 24,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Вернуть общий предел")
        };

        void ShowLimit(int percent, bool isOwn)
        {
            limitValue.Text = percent.ToString(CultureInfo.InvariantCulture) + "%";
            limitValue.FontWeight = isOwn ? FontWeights.SemiBold : FontWeights.Normal;
            limitValue.Foreground = (Brush)FindResource(isOwn ? "Text" : "TextDim");
            limitValue.ToolTip = isOwn ? Loc.T("Свой предел громкости, %") : Loc.T("Общий предел громкости");
            limitReset.Visibility = isOwn ? Visibility.Visible : Visibility.Hidden;
        }
        ShowLimit((int)limitSlider.Value, limitOwn);

        var limitSyncing = false;
        void SnapLimitThumb()
        {
            var target = (double)Math.Clamp(rule.LimitPercent ?? settings.VolumeLimitPercent, 10, 100);
            if (Math.Abs(limitSlider.Value - target) <= 0.001) return;
            limitSyncing = true;
            try { limitSlider.Value = target; }
            finally { limitSyncing = false; }
        }

        limitSlider.ValueChanged += (_, e) =>
        {
            if (_loading || limitSyncing) return;
            var dragging = Mouse.LeftButton == MouseButtonState.Pressed;
            var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || !dragging;
            var percent = Math.Clamp(SliderMath.SnapValue(e.NewValue, 5, fine, 10, 100), 10, 100);
            if (rule.LimitPercent == percent) return;
            rule.LimitPercent = percent;
            ShowLimit(percent, true);
            _settingsStore.NotifyChanged();
            _targetsSignature = BuildTargetsSignature(_settingsStore.Current, _lastSnapshot?.Sessions ?? new List<SessionInfo>());
        };
        limitSlider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragStartedEvent,
            new System.Windows.Controls.Primitives.DragStartedEventHandler((_, _) => _targetLevelDragging = true));
        limitSlider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) =>
            {
                _targetLevelDragging = false;
                SnapLimitThumb();
            }));
        limitSlider.PreviewMouseLeftButtonUp += (_, _) => SnapLimitThumb();
        limitReset.MouseEnter += (_, _) => { if (limitReset.Content is Path p) p.Fill = (Brush)FindResource("Amber"); };
        limitReset.MouseLeave += (_, _) => { if (limitReset.Content is Path p) p.Fill = (Brush)FindResource("TextDim"); };
        limitReset.Click += (_, _) =>
        {
            rule.LimitPercent = null;
            _settingsStore.NotifyChanged();
            _targetsSignature = string.Empty;
            _tapeTargetsSignature = string.Empty;
            RenderTargets();
            RenderTapeTargets();
        };

        limitPanel.Children.Add(limitSlider);
        limitPanel.Children.Add(limitValue);
        limitPanel.Children.Add(limitReset);

        // Колонка подписи общая для обеих строк: ползунки уровня и предела стоят ровно
        // друг под другом, как и проценты с кнопкой возврата.
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(panel, 0);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        Grid.SetRow(levelLabel, 0);
        Grid.SetColumn(levelLabel, 0);
        grid.Children.Add(levelLabel);
        Grid.SetRow(limitLabel, 1);
        Grid.SetColumn(limitLabel, 0);
        grid.Children.Add(limitLabel);
        Grid.SetRow(limitPanel, 1);
        Grid.SetColumn(limitPanel, 1);
        grid.Children.Add(limitPanel);
        return grid;
    }

    private void AddTarget_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_settingsStore, _lastSnapshot, SourcePickerWindow.PickerMode.Target) { Owner = this };
        var picked = false;
        RunTourPickerAction(TourAction.OpenTargets, () => picked = picker.ShowDialog() == true);
        if (!picked || string.IsNullOrWhiteSpace(picker.SelectedProcess)) return;

        var process = picker.SelectedProcess!;
        if (AudioDuckingEngine.IsVoiceAppSource(_settingsStore.Current, process))
        {
            MessageBox.Show(Loc.T("Это приложение уже выбрано источником голоса. Уберите его из источников или выберите другое приложение для приглушения."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var added = false;
        if (!_settingsStore.Current.Targets.Any(t => AudioDuckingEngine.IsProcessMatch(process, t.Process)))
        {
            _settingsStore.Current.Targets.Add(new TargetRule { Process = process, Enabled = true });
            _settingsStore.NotifyChanged();
            added = true;
        }
        if (added) ShowDuckEvent(Loc.F("Добавила {0} в цели.", AppVisuals.DisplayName(process)));
        _lastTargetsRender = DateTime.MinValue;
        _targetsSignature = string.Empty;
        _nowPlayingSignature = string.Empty;
        _tapeTargetsSignature = string.Empty;
        RenderTargets();
        RenderNowPlaying();
        RenderTapeTargets();
        RelayoutTour();
    }

    private void RemoveTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not TargetRule rule) return;
        _settingsStore.Current.Targets.Remove(rule);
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
        var picked = false;
        RunTourPickerAction(TourAction.OpenSources, () => picked = picker.ShowDialog() == true);
        if (!picked || picker.SelectedSources.Count == 0) return;

        SaveSetting(s => s.SetSources(picker.SelectedSources));
        ReloadFromSettings();
        RelayoutTour();
    }

    /// <summary>Шаг обучения с окном выбора завершается, когда окно закрылось, а не в момент открытия.</summary>
    private void RunTourPickerAction(TourAction action, Action openPicker)
    {
        openPicker();
        TourActionPerformed(action);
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

    /// <summary>«Точные параметры»: страница настроек открывается с начала, там все регуляторы с числами.</summary>
    private void OpenFineSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_quickOpen) SetQuickPanel(false);
        NavSettings.IsChecked = true;
        SwitchPane(PaneSettings);
        SettingsScroll.ScrollToTop();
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

    /// <summary>Полный список изменений на GitHub: отдельная ссылка, не встроенная история версий.</summary>
    internal static void OpenExternalChangelog()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = ChangelogUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn("ui.open-changelog", ex);
            MessageBox.Show(Loc.T("Не удалось открыть список изменений. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void HelpBtn_Click(object sender, RoutedEventArgs e)
    {
        var page = ReferenceEquals(sender, AppsHelpBtn) ? HelpPage.Apps
            : ReferenceEquals(sender, SettingsHelpBtn) ? HelpPage.Settings
            : ReferenceEquals(sender, TapeHelpBtn) ? HelpPage.Tape
            : PaneSettings.Visibility == Visibility.Visible ? HelpPage.Settings
            : PaneApps.Visibility == Visibility.Visible ? HelpPage.Apps
            : HelpPage.Tape;
        OpenHelp(page);
    }

    private void DismissHint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string id) return;
        DismissHint(id);
    }

    private void DismissHint(string id)
    {
        if (!Hints.MarkSeen(_settingsStore.Current, id)) return;
        _settingsStore.Save();
        SyncHints();
    }

    private void ShowHintsAgain_Click(object sender, RoutedEventArgs e)
    {
        Hints.Reset(_settingsStore.Current);
        _settingsStore.Save();
        SyncHints();
    }

    /// <summary>Показывает те контекстные подсказки, уроки которых ещё не закрыты (SeenHints).</summary>
    private void SyncHints()
    {
        if (AppsHint == null || SettingsHint == null) return;
        var s = _settingsStore.Current;
        HintReveal.SetVisible(AppsHint, !Hints.IsSeen(s, Hints.Apps));
        HintReveal.SetVisible(SettingsHint, !Hints.IsSeen(s, Hints.Settings));
        if (DuckBubbleRoot == null) return;
        if (!Hints.IsSeen(s, Hints.Tape))
        {
            ShowDuckSlot("hint-tape", DuckPhrasePriority.Hint,
                Loc.T("Тяните ползунок DUCK LEVEL или крутите колесо мыши над ним: так меняется громкость целей во время разговора."),
                null, new DuckPhraseButton(Loc.T("Понятно"), "hint-tape-ok", true));
        }
        else
        {
            RemoveDuckSlot("hint-tape");
        }
    }

    /// <summary>Встроенная справка «Как это работает» для открытой страницы. Из неё можно запустить обучение заново.</summary>
    internal void OpenHelp(HelpPage page = HelpPage.Tape)
    {
        if (_helpOpen) return;
        TourActionPerformed(TourAction.OpenHelp);
        _helpOpen = true;
        RefreshDuckBubble();
        try
        {
            var help = new HelpWindow(page) { Owner = this };
            help.ShowDialog();
            if (help.Result == HelpWindow.HelpResult.Tour) StartTourFromHelp();
        }
        finally
        {
            _helpOpen = false;
            RefreshDuckBubble();
        }
    }

    /// <summary>Заметки текущей версии просмотрены: метка новой версии сбрасывается.</summary>
    internal void MarkWhatsNewSeen()
    {
        var s = _settingsStore.Current;
        if (string.Equals(s.SeenVersion, App.AppVersion, StringComparison.OrdinalIgnoreCase)) return;
        s.SeenVersion = App.AppVersion;
        _settingsStore.Save();
        BuildFooter();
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
        current.EchoGuardEnabled = fresh.EchoGuardEnabled;
        current.EchoLeakPercent = fresh.EchoLeakPercent;
        current.VolumeLimitEnabled = fresh.VolumeLimitEnabled;
        current.VolumeLimitPercent = fresh.VolumeLimitPercent;
        current.TriggerMode = fresh.TriggerMode;
        current.MicrophoneWithSources = fresh.MicrophoneWithSources;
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
        if (_tourOpen)
        {
            // Во время обучения вкладка открывается сразу: рамка должна совпасть с панелью с первого кадра.
            pane.BeginAnimation(OpacityProperty, null);
            pane.RenderTransform = null;
            pane.Opacity = 1;
            pane.Visibility = Visibility.Visible;
        }
        else
        {
            FadeIn(pane);
        }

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
        OnMascotTabChanged(pane == PaneTape ? 0 : pane == PaneApps ? 1 : 2);
        if (_tourOpen)
            TourPaneOpened(pane == PaneApps ? OnboardingTour.PaneApps
                : pane == PaneSettings ? OnboardingTour.PaneSettings
                : OnboardingTour.PaneTape);
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (ReferenceEquals(sender, NavTape)) SwitchPane(PaneTape);
        else if (ReferenceEquals(sender, NavApps)) SwitchPane(PaneApps);
        else if (ReferenceEquals(sender, NavSettings)) SwitchPane(PaneSettings);
    }

    /// <summary>Клик по уже открытой вкладке тоже считается открытием раздела для обучения.</summary>
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (!_tourOpen) return;
        TourPaneOpened(ReferenceEquals(sender, NavApps) ? OnboardingTour.PaneApps
            : ReferenceEquals(sender, NavSettings) ? OnboardingTour.PaneSettings
            : OnboardingTour.PaneTape);
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsStore.Current.CloseToTray) Hide();
        else App.RequestExit();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Окно фиксированного размера: заголовок только перетаскивает его, без разворачивания.
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    // ──────────────────── разделы настроек: поиск и оглавление ────────────────────

    /// <summary>Разделы страницы «Настройки»: имя раздела и его карточка (x:Name в Tag).</summary>
    private static readonly (string Title, string Card)[] SettingsSections =
    {
        ("Приглушение", "SettingsCardDuck"),
        ("Возврат музыки", "SettingsCardRelease"),
        ("Распознавание голоса", "SettingsCardVoice"),
        ("Устройства", "SettingsCardDevices"),
        ("Приложения и правила", "SettingsCardRules"),
        ("Горячие клавиши", "SettingsCardHotkeys"),
        ("Интерфейс и запуск", "SettingsCardUi"),
        ("Обновления", "SettingsCardUpdates"),
        ("Профили", "ProfileManager"),
        ("Диагностика", "SettingsCardDiagnostics"),
    };

    /// <summary>Профили показываются в оглавлении настроек только при включённом переключателе «Использовать профили».</summary>
    private bool SectionVisible(string card) =>
        card != "ProfileManager" || _settingsStore.Current.ShowProfiles;

    private bool? _tocProfilesShown;

    /// <summary>Активный раздел настроек: видна только его карточка; поиск временно показывает совпадающие разделы.</summary>
    private string _activeSectionCard = "SettingsCardDuck";

    /// <summary>Оглавление слева: кнопки-разделы, поиск подсвечивает активный раздел и прячет пустые.</summary>
    private void BuildSectionsToc()
    {
        if (SectionList == null) return;
        _tocProfilesShown = _settingsStore.Current.ShowProfiles;
        SectionList.Children.Clear();
        foreach (var (title, card) in SettingsSections)
        {
            if (!SectionVisible(card)) continue;
            var button = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = Loc.T(title),
                Tag = card,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 2)
            };
            button.Click += SettingsToc_Click;
            SectionList.Children.Add(button);
        }
        HighlightToc();
    }

    /// <summary>Видимость раздела «Профили» в оглавлении следует за переключателем «Использовать профили».</summary>
    private void SyncProfilesToc()
    {
        var show = _settingsStore.Current.ShowProfiles;
        if (_tocProfilesShown == show) return;
        if (!show && _activeSectionCard == "ProfileManager") _activeSectionCard = "SettingsCardDuck";
        BuildSectionsToc();
    }

    /// <summary>Поиск по настройкам: карточки без совпадений в тексте прячутся, «Ничего не найдено» показывается, когда пусто.</summary>
    private void Search_Changed(object sender, TextChangedEventArgs e) => ApplySearchFilter();

    private void SearchPlaceholder_FocusChanged(object sender, KeyboardFocusChangedEventArgs e) =>
        UpdateSearchPlaceholder(e.RoutedEvent == Keyboard.GotKeyboardFocusEvent);

    /// <summary>Подсказка поиска видна только в пустом поле без фокуса, иначе она наезжает на каретку.</summary>
    private void UpdateSearchPlaceholder(bool? focused = null)
    {
        if (SearchPlaceholder == null || SettingsSearch == null) return;
        var isFocused = focused ?? SettingsSearch.IsKeyboardFocusWithin;
        SearchPlaceholder.Visibility = SettingsSearch.Text.Length == 0 && !isFocused
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ApplySearchFilter()
    {
        UpdateSearchPlaceholder();
        if (SectionList == null) return; // ещё идёт InitializeComponent

        var query = SettingsSearch.Text.Trim();
        if (query.Length == 0)
        {
            ShowSectionCard(_activeSectionCard);
            if (NoMatches != null) HintReveal.SetVisible(NoMatches, false);
            return;
        }

        var visible = 0;
        foreach (var (title, card) in SettingsSections)
        {
            if (FindName(card) is not FrameworkElement element) continue;
            if (!SectionVisible(card))
            {
                element.Visibility = Visibility.Collapsed;
                continue;
            }
            var match = TextOf(element).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        Loc.T(title).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            element.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) visible++;
        }
        if (NoMatches != null) HintReveal.SetVisible(NoMatches, visible == 0);
    }

    /// <summary>Режим разделов, как в макете: видна только карточка выбранного раздела, оглавление подсвечено.</summary>
    private void ShowSectionCard(string cardName)
    {
        if (cardName == "ProfileManager" && !_settingsStore.Current.ShowProfiles)
            cardName = "SettingsCardDuck";
        foreach (var (_, card) in SettingsSections)
            if (FindName(card) is FrameworkElement element)
                element.Visibility = SectionVisible(card) && card == cardName ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
        HighlightToc();
        UpdateCompactSection();
    }

    /// <summary>Подсветка активного раздела в оглавлении.</summary>
    private void HighlightToc()
    {
        if (SectionList == null) return;
        foreach (var child in SectionList.Children.OfType<Button>())
        {
            var active = child.Tag as string == _activeSectionCard;
            child.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            child.Opacity = active ? 1 : 0.78;
        }
    }

    /// <summary>Кнопка раздела в узкой колонке показывает имя активного раздела.</summary>
    private void UpdateCompactSection()
    {
        if (CompactSection == null) return;
        var current = SettingsSections.FirstOrDefault(s => s.Card == _activeSectionCard && SectionVisible(s.Card));
        CompactSection.Content = Loc.T(current.Title ?? "Приглушение");
    }

    /// <summary>Весь текст карточки в одну строку: подписи, подсказки, значения рядов.</summary>
    private static string TextOf(DependencyObject root)
    {
        var text = new System.Text.StringBuilder();
        CollectText(root, text);
        return text.ToString();
    }

    private static void CollectText(DependencyObject node, System.Text.StringBuilder text)
    {
        if (node is System.Windows.Controls.TextBlock block) { text.AppendLine(block.Text); return; }
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++) CollectText(System.Windows.Media.VisualTreeHelper.GetChild(node, i), text);
    }

    /// <summary>Кнопка-раздел в узкой колонке: показывает только активный раздел, раскрывает меню со списком.</summary>
    private void SectionMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        foreach (var (title, card) in SettingsSections)
        {
            if (!SectionVisible(card)) continue;
            var item = new MenuItem { Header = Loc.T(title), Tag = card };
            item.Click += SettingsToc_Click;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>«Назад» из менеджера профилей: вернуться к выбранному разделу.</summary>
    private void BackToSection_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSectionCard == "ProfileManager") _activeSectionCard = "SettingsCardDuck";
        if (SettingsSearch.Text.Length == 0) ApplySearchFilter();
        else SettingsSearch.Clear();
    }

    /// <summary>Сброс уровня приглушения к значению активного профиля (кнопка ↺ у ползунка).</summary>
    private void LevelReset_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var preset = s.FindProfile(s.Profile);
        var def = preset?.DuckLevelPercent ?? AppSettings.BuiltInValues(s.Profile).DuckLevel;
        SaveSetting(x => x.DuckLevelPercent = def);
        ReloadFromSettings();
    }

    // ──────────────────── профили: включение панели ────────────────────

    /// <summary>Переключатель «Использовать профили»: показывает или скрывает панель профилей внизу окна.</summary>
    private void UseProfiles_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveSetting(s => s.ShowProfiles = UseProfiles.IsChecked == true);
        ReloadFromSettings();
        ApplySearchFilter();
    }

    /// <summary>«Сохранить» в панели профилей: сохранить изменения в активный профиль, в том числе встроенный.</summary>
    private void ProfileSave_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var builtIn = AppSettings.IsBuiltInProfile(s.Profile);
        var existing = s.FindProfile(s.Profile);
        if (existing != null || builtIn)
        {
            // Изменённый встроенный или свой профиль обновляется на месте. Приложения с их уровнями
            // и пределами сохраняются в любой профиль; сценарий дополнительно хранит источники и автопереключение.
            var includeSources = existing?.HasSources == true;
            var preset = s.CaptureProfile(AppSettings.CanonicalBuiltInName(s.Profile) ?? s.Profile, includeApps: true, includeSources);
            if (existing != null) preset.AutoProcess = existing.AutoProcess;
            s.SaveProfilePreset(preset);
            s.Profile = preset.Name;
        }
        else
        {
            // Имя активно, но сохранённого профиля нет (файл правили руками), поэтому создаём его по текущим значениям.
            var preset = s.CaptureProfile(s.Profile, includeApps: true);
            s.SaveProfilePreset(preset);
            s.Profile = preset.Name;
        }
        if (builtIn || (existing != null && string.Equals(_selectedProfile, existing.Name, StringComparison.OrdinalIgnoreCase)))
            _selectedProfile = s.Profile;
        SetProfileStatus(Loc.T("Профиль сохранён: ") + s.Profile);

        _settingsStore.NotifyChanged();
        ReloadFromSettings();
    }

    /// <summary>«Сохранить как…» и «Управление»: карточка профилей на странице настроек.</summary>
    private void ManageProfiles_Click(object sender, RoutedEventArgs e)
    {
        if (!_settingsStore.Current.ShowProfiles) return;
        NavSettings.IsChecked = true;
        SwitchPane(PaneSettings);
        _activeSectionCard = "ProfileManager";
        if (SettingsSearch.Text.Length == 0) ApplySearchFilter();
        else SettingsSearch.Clear();
        _selectedProfile = _settingsStore.Current.Profile;
        BuildProfilesPanel();
    }

    /// <summary>Выбор профиля в панели внизу окна: меню со списком встроенных и своих.</summary>
    private void ProfilePicker_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        foreach (var name in s.AvailableProfileNames())
        {
            var item = new MenuItem { Header = Loc.T(name), Tag = name };
            if (string.Equals(s.Profile, name, StringComparison.OrdinalIgnoreCase))
                item.Icon = new Path { Data = (Geometry)FindResource("IconActivity"), Fill = (Brush)FindResource("Amber"), Stretch = Stretch.Uniform, Width = 12, Height = 12 };
            item.Click += (_, _) =>
            {
                s.ApplyProfile(name);
                _settingsStore.NotifyChanged();
                ReloadFromSettings();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
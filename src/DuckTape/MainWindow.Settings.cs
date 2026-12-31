// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;
using Path = System.Windows.Shapes.Path;

namespace DuckTape;

/// <summary>
/// Страница «Настройки»: разделы-карточки без сворачивания, ряды «подпись, подсказка, регулятор, сброс»,
/// устройства, профили, исключения и параметры интерфейса. Строится из модели <see cref="AppSettings"/>.
/// </summary>
public partial class MainWindow
{
    private bool _buildingSettings;
    /// <summary>Ряды страницы «Настройки» в том же слое привязки, что и <see cref="_mirror"/>; пересобираются вместе со страницей.</summary>
    private readonly SettingsMirror _settingsSync = new();
    private string? _selectedProfile;

    /// <summary>Оглавление настроек: показывает только карточку выбранного раздела, как в макете.</summary>
    private void SettingsToc_Click(object sender, RoutedEventArgs e)
    {
        var source = e.OriginalSource is FrameworkElement fe ? fe : sender as FrameworkElement;
        string? name = null;
        if (source is System.Windows.Controls.MenuItem { Tag: string menuCard }) name = menuCard;
        else if (sender is FrameworkElement { Tag: string tag }) name = tag;
        if (name == null) return;
        _activeSectionCard = name;
        if (SettingsSearch.Text.Length == 0) ApplySearchFilter();
        else SettingsSearch.Clear(); // выход из поиска вернёт режим разделов
    }

    // ─── элементы ряда ───

    private sealed class IntRow
    {
        public string Id = "";
        public Slider Slider = null!;
        public TextBlock Out = null!;
        public Func<AppSettings, int> Get = _ => 0;
        public Action<AppSettings, int> Set = (_, _) => { };
        public Func<int, string> Format = v => v.ToString(CultureInfo.InvariantCulture);
        public int Default;
        public TextBlock? Hint;
        public Func<string>? HintFor;
    }

    private readonly List<IntRow> _intRows = new();

    // ─── построение рядов ───

    private IntRow AddIntRow(Panel host, string label, string hint, int min, int max, int step, int def,
        Func<AppSettings, int> get, Action<AppSettings, int> set, Func<int, string>? format = null, Func<string>? hintFor = null, string id = "", bool nested = false)
    {
        var indent = nested ? 16 : 0;
        var grid = new Grid { Margin = new Thickness(indent, 3, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200 - indent) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock { Text = Loc.T(label), Foreground = (Brush)FindResource("TextSoft"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });

        // Без жёсткой привязки к шагу: любое целое доступно перетаскиванием,
        // а кратные шагу притягиваются (SliderMath.SnapValue).
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step > 0 ? step : 1, LargeChange = step > 0 ? step * 4 : 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), TickFrequency = step, IsSnapToTickEnabled = false, IsMoveToPointEnabled = true };
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        var outText = new TextBlock { Foreground = (Brush)FindResource("Amber"), FontSize = 12, FontWeight = FontWeights.SemiBold, MinWidth = 84, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(outText, 2);
        grid.Children.Add(outText);

        var reset = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 26, Height = 24, Padding = new Thickness(5),
            Margin = new Thickness(2, 0, 0, 0),
            Content = new Path { Data = (Geometry)FindResource("IconRefresh"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform, Width = 12, Height = 12 },
            ToolTip = Loc.T("Сбросить к умолчанию")
        };
        Grid.SetColumn(reset, 3);
        grid.Children.Add(reset);

        var row = new IntRow { Id = id, Slider = slider, Out = outText, Get = get, Set = set, Default = def, Format = format ?? (v => v.ToString(CultureInfo.InvariantCulture)), HintFor = hintFor };
        reset.Click += (_, _) =>
        {
            var s = _settingsStore.Current;
            set(s, def);
            _settingsStore.NotifyChanged();
            SyncSettingsRows();
        };
        var syncing = false;
        slider.ValueChanged += (_, e) =>
        {
            if (_buildingSettings || syncing) return;
            var dragging = Mouse.LeftButton == MouseButtonState.Pressed;
            var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || !dragging;
            var value = SliderMath.SnapValue(e.NewValue, step, fine, min, max);
            var s = _settingsStore.Current;
            set(s, value);
            outText.Text = row.Format(value);
            if (row.Hint != null && hintFor != null) row.Hint.Text = hintFor();
            _settingsStore.NotifyChanged();
            UpdateFirstReaction();
        };
        void SnapThumb()
        {
            var target = (double)Math.Clamp(get(_settingsStore.Current), min, max);
            if (Math.Abs(slider.Value - target) <= 0.001) return;
            syncing = true;
            try { slider.Value = target; }
            finally { syncing = false; }
        }
        slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) => SnapThumb()));
        slider.PreviewMouseLeftButtonUp += (_, _) => SnapThumb();

        host.Children.Add(grid);
        if (!string.IsNullOrEmpty(hint))
        {
            row.Hint = new TextBlock { Text = Loc.T(hint), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(200, 0, 0, 4) };
            host.Children.Add(row.Hint);
        }
        _intRows.Add(row);
        return row;
    }

    private CheckBox AddToggleRow(Panel host, string label, string hint, Func<AppSettings, bool> get, Action<AppSettings, bool> set, bool def)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(hint))
            text.Children.Add(new TextBlock { Text = Loc.T(hint), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap });
        grid.Children.Add(text);

        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(_settingsStore.Current), VerticalAlignment = VerticalAlignment.Center, Tag = def };
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        box.Checked += (_, _) =>
        {
            if (_buildingSettings) return;
            set(_settingsStore.Current, true);
            _settingsStore.NotifyChanged();
            SyncSettingsRows();
        };
        box.Unchecked += (_, _) =>
        {
            if (_buildingSettings) return;
            set(_settingsStore.Current, false);
            _settingsStore.NotifyChanged();
            SyncSettingsRows();
        };

        host.Children.Add(grid);
        _settingsSync.Add(() => box.IsChecked = get(_settingsStore.Current));
        return box;
    }

    private void AddPickerRow(Panel host, string label, string hint, IReadOnlyList<string> options,
        Func<AppSettings, int> getIndex, Action<AppSettings, int> setIndex)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new TextBlock { Text = Loc.T(label), Foreground = (Brush)FindResource("TextSoft"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });

        var button = new Button { Style = (Style)FindResource("GhostButton"), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(11, 6, 11, 6), HorizontalAlignment = HorizontalAlignment.Stretch };
        var labelText = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(labelText);
        var chevron = new Path { Data = (Geometry)FindResource("IconChevronDown"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform, Width = 10, Height = 10, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chevron, 1);
        content.Children.Add(chevron);
        button.Content = content;
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);

        void RefreshLabel()
        {
            var i = Math.Clamp(getIndex(_settingsStore.Current), 0, options.Count - 1);
            labelText.Text = options.Count > 0 ? Loc.T(options[i]) : "";
        }

        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            var current = getIndex(_settingsStore.Current);
            for (var i = 0; i < options.Count; i++)
            {
                var index = i;
                var item = new MenuItem { Header = Loc.T(options[i]) };
                if (index == current) item.Icon = new Path { Data = (Geometry)FindResource("IconActivity"), Fill = (Brush)FindResource("Amber"), Stretch = Stretch.Uniform, Width = 12, Height = 12 };
                item.Click += (_, _) =>
                {
                    setIndex(_settingsStore.Current, index);
                    _settingsStore.NotifyChanged();
                    RefreshLabel();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };

        host.Children.Add(grid);
        RefreshLabel();
        _settingsSync.Add(RefreshLabel);
        if (!string.IsNullOrEmpty(hint))
            host.Children.Add(new TextBlock { Text = Loc.T(hint), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(200, 0, 0, 6) });
    }

    private void BuildSettingsRows()
    {
        _buildingSettings = true;
        try
        {
            _intRows.Clear();
            _settingsSync.Clear();
            MuteRows.Children.Clear();
            MuteSpeedRows.Children.Clear();
            VoiceRows.Children.Clear();
            AdvancedVoiceRows.Children.Clear();
            ReturnRows.Children.Clear();
            AdvancedReturnRows.Children.Clear();
            InterfaceRows.Children.Clear();
            DeviceRows.Children.Clear();
            UpdateRows.Children.Clear();

            // Приглушение
            AddPickerRow(MuteRows, "Показывать", "Как подписывать уровень приглушения в интерфейсе.",
                new[] { "до 20%", "на 80% тише" }, s => (int)s.DuckLevelDisplay, (s, v) => s.DuckLevelDisplay = (DuckLevelDisplay)v);
            var limitToggle = AddToggleRow(MuteRows, "Предел громкости", "Не давать музыке играть громче заданного уровня.",
                s => s.VolumeLimitEnabled, (s, v) => s.VolumeLimitEnabled = v, false);
            var limitRow = AddIntRow(MuteRows, "Общий предел громкости", "Максимальная громкость целей. Свой предел цели важнее общего.",
                10, 100, 5, 80, s => s.VolumeLimitPercent, (s, v) => s.VolumeLimitPercent = v, v => v + "%");
            _settingsSync.Add(() => limitRow.Slider.IsEnabled = limitToggle.IsChecked == true);
            AddIntRow(MuteRows, "Приглушить по кнопке на", "Сколько секунд держится принудительное приглушение из трея, меню и горячей клавиши. 0 означает работу до ручного возврата громкости.",
                0, 600, 5, 0, s => s.ManualDuckSeconds, (s, v) =>
                {
                    if (s.ManualDuckSeconds == v) return;
                    s.ManualDuckSeconds = v;
                    RenderHotkeys(); // подпись действия «Приглушить» в карточках клавиш
                }, v => v <= 0 ? Loc.T("до отмены") : v + Loc.T(" с"));
            AddIntRow(MuteSpeedRows, "Как быстро музыка затихает", "Время плавного опускания громкости. Меньшие значения звучат резче, но быстрее.",
                10, 2000, 10, 120, s => s.AttackMs, (s, v) => s.AttackMs = v, v => v + Loc.T(" мс"),
                () => _settingsStore.Current.AttackMs <= 80 ? Loc.T("мгновенно") : _settingsStore.Current.AttackMs <= 180 ? Loc.T("быстро") : Loc.T("плавно"));
            AddIntRow(MuteSpeedRows, "Как плавно музыка возвращается", "Время плавного возврата громкости после разговора.",
                20, 5000, 10, 450, s => s.ReleaseMs, (s, v) => s.ReleaseMs = v, v => v + Loc.T(" мс"),
                () => _settingsStore.Current.ReleaseMs <= 250 ? Loc.T("почти сразу") : _settingsStore.Current.ReleaseMs <= 800 ? Loc.T("плавно") : Loc.T("очень мягко"));

            // Распознавание голоса
            var sens = AddIntRow(VoiceRows, "Чувствительность к голосу", "Порог задаётся пунктиром на графике голоса в «Ленте», его можно тянуть мышью. Чем ниже порог, тем на более тихую речь реагирует DuckTape; тихий голос часто не доходит до 20%.",
                1, 50, 1, 4, s => s.ThresholdPercent, (s, v) => s.ThresholdPercent = v,
                v => v + "% · " + (v <= 5 ? Loc.T("очень чувствительно") : v <= 15 ? Loc.T("обычная") : v <= 30 ? Loc.T("спокойная") : Loc.T("только громкий голос")));
            var calibrate = new Button
            {
                Content = Loc.T("Подобрать порог автоматически"),
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 0, 10),
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = Loc.T("5 с тишины и 5 с голоса на «Ленте»: порог подберётся сам.")
            };
            calibrate.Click += (_, _) => StartCalibrationFromSettings();
            VoiceRows.Children.Add(calibrate);
            var echoToggle = AddToggleRow(VoiceRows, "Фильтр эха", "Любое голосовое приложение может возвращать приглушённую музыку в свою сессию, и она может приниматься за голос. Фильтр не даёт музыке приглушаться самой от себя, независимо от выбранного источника.",
                s => s.EchoGuardEnabled, (s, v) => s.EchoGuardEnabled = v, true);
            var echoStrength = AddIntRow(VoiceRows, "Поправка на эхо", "Сколько пика музыки может просачиваться в голосовое приложение. Чем больше значение, тем строже фильтр, но тихая речь может не пройти. 0 означает, что функция выключена.",
                0, 100, 5, 40, s => s.EchoLeakPercent, (s, v) => s.EchoLeakPercent = v,
                v => v <= 0 ? Loc.T("выкл") : v + "% · " + (v <= 20 ? Loc.T("мягкий") : v <= 50 ? Loc.T("обычный") : Loc.T("строгий")));
            _settingsSync.Add(() => echoStrength.Slider.IsEnabled = echoToggle.IsChecked == true);
            AddIntRow(AdvancedVoiceRows, "Игнорировать звуки короче", "Фильтр щелчков: звуки короче этого времени не считаются голосом.",
                0, 1000, 10, 60, s => s.MinSignalMs, (s, v) => s.MinSignalMs = v, v => v + Loc.T(" мс"));
            AddIntRow(AdvancedVoiceRows, "Фильтр щелчков и уведомлений", "Доля времени со звуком за 0,7 с: отсекает редкие всплески Discord в пустом войсе. 0 означает, что функция выключена.",
                0, 90, 5, 35, s => s.VoiceDutyPercent, (s, v) => s.VoiceDutyPercent = v,
                v => v <= 0 ? Loc.T("выкл") : v + "% · " + (v <= 20 ? Loc.T("мягкий") : v <= 50 ? Loc.T("обычный") : Loc.T("строгий")));
            AddIntRow(AdvancedVoiceRows, "Задержка первой фразы после тишины", "Отсекает одиночные звуки входа/выхода Discord. При 0 музыка затихает сразу по первой фразе.",
                0, 3000, 100, 0, s => s.FirstPhraseDelayMs, (s, v) => s.FirstPhraseDelayMs = v,
                v => v <= 0 ? Loc.T("без задержки") : v + Loc.T(" мс"), null, "first-phrase");

            // Возврат музыки
            AddIntRow(ReturnRows, "Сколько ждать тишины перед возвратом", "Базовая пауза после последней реплики, прежде чем вернуть музыку.",
                0, 5000, 100, 900, s => s.HoldMs, (s, v) => s.HoldMs = v, v => v <= 0 ? Loc.T("сразу") : (v / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + Loc.T(" с"));
            AddToggleRow(AdvancedReturnRows, "Не возвращать музыку в паузах разговора", "Пока разговор продолжается, короткие паузы между фразами не поднимают громкость.",
                s => s.TalkHoldEnabled, (s, v) => s.TalkHoldEnabled = v, true);
            AddIntRow(AdvancedReturnRows, "Максимальная добавка к паузе", "Насколько дольше ждать тишины в разгар разговора, сверх базовой паузы.",
                0, 5000, 100, 1800, s => s.TalkHoldMaxMs, (s, v) => s.TalkHoldMaxMs = v, v => v + Loc.T(" мс"), nested: true);
            AddToggleRow(AdvancedReturnRows, "Мягкий возврат после долгого разговора", "После длинного разговора музыка возвращается медленнее, чтобы не было скачка.",
                s => s.SoftReleaseEnabled, (s, v) => s.SoftReleaseEnabled = v, true);
            AddIntRow(AdvancedReturnRows, "Во сколько раз дольше возвращать", "Во сколько раз медленнее возврат после полноценного разговора.",
                100, 500, 10, 250, s => s.SoftReleaseMaxPercent, (s, v) => s.SoftReleaseMaxPercent = v, v => (v / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "×", nested: true);
            AddToggleRow(AdvancedReturnRows, "Не трогать громкость, если я поменял её сам", "Если во время приглушения вы подвинули ползунок приложения, DuckTape не будет его перезаписывать.",
                s => s.RespectManualVolume, (s, v) => s.RespectManualVolume = v, true);
            AddIntRow(AdvancedReturnRows, "Порог ручного изменения", "На сколько процентных пунктов надо сдвинуть громкость, чтобы считаться ручным изменением.",
                1, 50, 1, 3, s => s.ManualChangePercent, (s, v) => s.ManualChangePercent = v, v => v + Loc.T(" п.п."), nested: true);

            // Устройства
            BuildDeviceRows();

            // Профили и исключения
            BuildNeverDuckPanel();
            BuildProfilesPanel();

            // Интерфейс
            AddToggleRow(InterfaceRows, "Уменьшить анимации", "Меньше движения: без покачивания утки, каскадов списков и слайдов вкладок.",
                s => s.ReduceMotion, (s, v) => s.ReduceMotion = v, false);
            AddIntRow(InterfaceRows, "Сила пульса DUCK", "Насколько круг DUCK увеличивается в такт голосу. 0 отключает пульс.",
                0, 100, 5, 100, s => s.DuckPulsePercent, (s, v) => s.DuckPulsePercent = v, v => v + "%");
            AddPickerRow(InterfaceRows, "Одиночный клик по иконке в трее", "Что делает один клик по утке в трее.",
                TrayActionNames, s => (int)s.TrayClick, (s, v) => s.TrayClick = (TrayClickAction)v);
            AddPickerRow(InterfaceRows, "Двойной клик по иконке в трее", "Что делает двойной клик по утке в трее.",
                TrayActionNames, s => (int)s.TrayDoubleClick, (s, v) => s.TrayDoubleClick = (TrayClickAction)v);
            AddToggleRow(InterfaceRows, "Уведомление при ошибке", "Показывать системное уведомление, если пропало устройство или движок не смог приглушить.",
                s => s.NotifyOnError, (s, v) => s.NotifyOnError = v, true);
            AddToggleRow(InterfaceRows, "Уведомление при выключении", "Показывать уведомление, когда DuckTape выключают или ставят на паузу, например горячей клавишей.",
                s => s.NotifyOnDisable, (s, v) => s.NotifyOnDisable = v, false);

            // Обновления
            BuildUpdateRows();
        }
        finally
        {
            _buildingSettings = false;
        }
        SyncSettingsRows();
        UpdateFirstReaction();
    }

    /// <summary>Переключатели карточки «Обновления»: автопроверка и установка сразу после загрузки.</summary>
    private void BuildUpdateRows()
    {
        AddToggleRow(UpdateRows, "Проверять обновления автоматически", "DuckTape сам проверяет GitHub Releases в фоне, не чаще раза в сутки. Ошибки сети пишутся только в лог.",
            s => s.AutoUpdateCheck, (s, v) => s.AutoUpdateCheck = v, false);
        UpdateRows.Children.Add(new Border
        {
            Height = 1,
            Background = (Brush)FindResource("Line"),
            Opacity = 0.65,
            Margin = new Thickness(0, 2, 0, 2)
        });
        _autoInstallToggle = AddToggleRow(UpdateRows, "Сразу устанавливать после загрузки", "После загрузки установщик проверит размер и SHA-256 и установит обновление, если окно DuckTape скрыто. Когда окно открыто, утка предложит установить обновление.",
            s => s.AutoInstallUpdate, (s, v) => s.AutoInstallUpdate = v, false);
    }

    /// <summary>Окрашивает значок состояния в карточке «Обновления» под текущий результат.</summary>
    private void SetUpdateState(string iconKey, string fillKey, string badgeKey, string borderKey)
    {
        if (UpdateStateIcon == null || UpdateStateBadge == null || UpdateStatusCard == null) return;
        if (FindResource(iconKey) is Geometry icon) UpdateStateIcon.Data = icon;
        if (FindResource(fillKey) is Brush fill) UpdateStateIcon.Fill = fill;
        if (FindResource(badgeKey) is Brush badge) UpdateStateBadge.Background = badge;
        if (FindResource(borderKey) is Brush border) UpdateStatusCard.BorderBrush = border;
    }

    /// <summary>Карточка «Обновления»: текущая версия, статус последней проверки и кнопка открытия обновления.</summary>
    private void RefreshUpdatesCard()
    {
        if (UpdateCurrentVersionText == null || UpdateStatusText == null) return;
        UpdateCurrentVersionText.Text = Loc.F("Версия {0}", App.AppVersion);

        var service = App.Updates;
        var available = service?.Available;
        var managed = service?.IsManagedCopy == true;
        var portable = service != null && !service.IsInstalledCopy;
        UpdatePortableNote.Visibility = portable || managed ? Visibility.Visible : Visibility.Collapsed;
        UpdatePortableNoteText.Text = managed
            ? UpdateInstaller.ManagedUpdateText(service!.ManagedBy)
            : Loc.T("Portable-сборку нужно скачать вручную: автоматическая замена работающего файла не выполняется.");
        UpdateOpenButton.Visibility = available != null && !managed ? Visibility.Visible : Visibility.Collapsed;
        if (_autoInstallToggle != null) _autoInstallToggle.IsEnabled = !managed;
        if (available != null) UpdateOpenButtonText.Text = Loc.F("Обновить до {0}", available.Version);
        UpdateCheckButton.IsEnabled = !_updateChecking && service != null;

        if (_updateChecking)
        {
            SetUpdateState("IconRefresh", "Amber", "AmberSoft", "Line");
            LogLink.SetText(UpdateStatusText, Loc.T("Проверяем обновления…"));
            return;
        }
        if (_lastUpdateResult is { } result)
        {
            var upToDate = result.Status == UpdateCheckStatus.UpToDate;
            var skippedVersion = result.Status == UpdateCheckStatus.Skipped && result.Manifest != null;
            var hasUpdate = result.Status == UpdateCheckStatus.Available && result.Manifest != null;
            SetUpdateState(
                upToDate ? "IconCheck" : hasUpdate || skippedVersion ? "IconDownload" : "IconClose",
                upToDate ? "Good" : skippedVersion ? "Amber" : hasUpdate ? "AmberBright" : "Danger",
                upToDate ? "GoodSoft" : skippedVersion || hasUpdate ? "AmberSoft" : "DangerSoft",
                hasUpdate ? "AmberDark" : "Line");
            LogLink.SetText(UpdateStatusText, result.Status switch
            {
                UpdateCheckStatus.Available when result.Manifest != null => Loc.F("Доступно обновление {0}.", result.Manifest.Version),
                UpdateCheckStatus.UpToDate => Loc.F("Обновлений нет: версия {0} — последняя.", App.AppVersion),
                UpdateCheckStatus.Skipped when result.Manifest != null => Loc.F("Версия {0} пропущена.", result.Manifest.Version),
                _ => Loc.T("Не удалось проверить обновления. Подробности записаны в duck.log.")
            });
            return;
        }
        if (available != null)
        {
            SetUpdateState("IconDownload", "AmberBright", "AmberSoft", "AmberDark");
            LogLink.SetText(UpdateStatusText, Loc.F("Доступно обновление {0}.", available.Version));
            return;
        }
        var settings = _settingsStore.Current;
        var skipped = (settings.SkippedUpdateVersion ?? "").Trim();
        if (skipped.Length > 0)
        {
            SetUpdateState("IconCheck", "Amber", "AmberSoft", "Line");
            LogLink.SetText(UpdateStatusText, Loc.F("Версия {0} пропущена.", skipped));
            return;
        }
        var last = (settings.LastUpdateCheckUtc ?? "").Trim();
        if (last.Length > 0 && DateTimeOffset.TryParse(last, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var when))
        {
            SetUpdateState("IconCheck", "Good", "GoodSoft", "Line");
            LogLink.SetText(UpdateStatusText, Loc.F("Последняя проверка: {0}",
                when.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        }
        else
        {
            SetUpdateState("IconDownload", "Amber", "AmberSoft", "Line");
            LogLink.SetText(UpdateStatusText, Loc.T("Проверка ещё не выполнялась."));
        }
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_updateChecking) return;
        if (App.Updates == null)
        {
            _lastUpdateResult = new UpdateCheckResult(UpdateCheckStatus.Error, Error: "unavailable");
            RefreshUpdatesCard();
            return;
        }
        _updateChecking = true;
        _lastUpdateResult = null;
        RefreshUpdatesCard();
        UpdateCheckResult result;
        try
        {
            result = await App.CheckForUpdatesAsync(manual: true);
        }
        catch (Exception ex)
        {
            Log.Warn("update.manual", ex);
            result = new UpdateCheckResult(UpdateCheckStatus.Error, Error: "ui");
        }
        _updateChecking = false;
        _lastUpdateResult = result;
        RefreshUpdatesCard();
    }

    private void UpdateOpen_Click(object sender, RoutedEventArgs e) => App.ShowUpdateWindow();
    private void UpdateChangelog_Click(object sender, RoutedEventArgs e) => OpenExternalChangelog();

    private static readonly string[] TrayActionNames =
    {
        "Открыть или спрятать окно", "Пауза / продолжить", "Включить / выключить",
        "Приглушить сейчас", "Вернуть громкость", "Ничего не делать"
    };

    private void SyncSettingsRows()
    {
        _buildingSettings = true;
        try
        {
            foreach (var row in _intRows)
            {
                var value = Math.Clamp(row.Get(_settingsStore.Current), (int)row.Slider.Minimum, (int)row.Slider.Maximum);
                if (Math.Abs(row.Slider.Value - value) > 0.01) row.Slider.Value = value;
                row.Out.Text = row.Format(value);
                if (row.Hint != null && row.HintFor != null) row.Hint.Text = row.HintFor();
            }
            _settingsSync.Refresh(_settingsStore.Current);
        }
        finally
        {
            _buildingSettings = false;
        }
    }

    private void UpdateFirstReaction()
    {
        if (FirstReactionText == null) return;
        var s = _settingsStore.Current;
        var ms = (int)Math.Round(VoiceGate.FirstReactionMs(s.MinSignalMs, s.VoiceDutyPercent, s.FirstPhraseDelayMs));
        FirstReactionText.Text = Loc.T("Первая реакция на голос: примерно ") + ms + Loc.T(" мс.");
    }

    // ─── устройства ───

    private void BuildDeviceRows()
    {
        var outputs = AudioDuckingEngine.ListDevices(capture: false).ToList();
        var inputs = AudioDuckingEngine.ListDevices(capture: true).ToList();
        var outNames = new List<string> { "Устройство Windows по умолчанию" };
        outNames.AddRange(outputs.Select(d => d.Name));
        var inNames = new List<string> { "Микрофон Windows по умолчанию" };
        inNames.AddRange(inputs.Select(d => d.Name));

        AddPickerRow(DeviceRows, "Устройство вывода", "Чьи аудиосессии приглушать. По умолчанию используется устройство Windows.",
            outNames,
            s => Math.Max(0, outputs.FindIndex(d => d.Id == s.OutputDeviceId) + 1),
            (s, v) => s.OutputDeviceId = v <= 0 || v > outputs.Count ? "" : outputs[v - 1].Id);
        AddPickerRow(DeviceRows, "Микрофон", "С какого микрофона брать сигнал, когда микрофон учитывается.",
            inNames,
            s => Math.Max(0, inputs.FindIndex(d => d.Id == s.MicrophoneDeviceId) + 1),
            (s, v) => s.MicrophoneDeviceId = v <= 0 || v > inputs.Count ? "" : inputs[v - 1].Id);

        var refresh = new Button { Style = (Style)FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        refresh.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Path { Data = (Geometry)FindResource("IconRefresh"), Fill = (Brush)FindResource("TextSoft"), Stretch = Stretch.Uniform, Width = 12, Height = 12, Margin = new Thickness(0, 0, 7, 0) },
                new TextBlock { Text = Loc.T("Обновить список устройств") }
            }
        };
        refresh.Click += (_, _) =>
        {
            DeviceRows.Children.Clear();
            BuildDeviceRows();
            SyncSettingsRows();
        };
        DeviceRows.Children.Add(refresh);
    }

    // ─── свои профили ───

    private void BuildProfilesPanel()
    {
        ProfilesPanel.Children.Clear();
        var s = _settingsStore.Current;
        var names = s.AvailableProfileNames();
        if (string.IsNullOrEmpty(_selectedProfile) || !s.HasProfile(_selectedProfile))
            _selectedProfile = s.Profile;

        var modified = s.IsProfileModified();

        void Chip(string name)
        {
            var builtIn = AppSettings.IsBuiltInProfile(name);
            var selected = string.Equals(_selectedProfile, name, StringComparison.OrdinalIgnoreCase);
            var active = string.Equals(s.Profile, name, StringComparison.OrdinalIgnoreCase);
            var preset = s.FindProfile(name);
            var text = new StackPanel { Orientation = Orientation.Horizontal };
            text.Children.Add(new TextBlock { Text = Loc.T(name), VerticalAlignment = VerticalAlignment.Center });
            if (active)
                text.Children.Add(new TextBlock { Text = " •", Foreground = (Brush)FindResource("Good"), FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            if (active && modified)
                text.Children.Add(new TextBlock { Text = " " + Loc.T("изменён"), Foreground = (Brush)FindResource("TextDim"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            if (preset != null && !string.IsNullOrWhiteSpace(preset.AutoProcess))
                text.Children.Add(new Path { Data = (Geometry)FindResource("IconRefresh"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform, Width = 10, Height = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });

            var tip = builtIn ? Loc.T("Встроенный профиль") : preset?.HasSources == true ? Loc.T("Сценарий: параметры, источники и цели")
                : preset?.HasTargets == true ? Loc.T("Профиль: параметры и приложения") : Loc.T("Свой профиль");
            if (preset != null && !string.IsNullOrWhiteSpace(preset.AutoProcess))
                tip += "\n" + string.Format(Loc.T("Включается сам, пока запущено {0}"), AppVisuals.DisplayName(preset.AutoProcess));
            if (active && modified)
                tip += "\n" + Loc.T("Параметры изменены после выбора. Нажмите на профиль, чтобы вернуть его значения, или сохраните изменения кнопкой «Сохранить».");
            var chip = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = text,
                Tag = name,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(11, 6, 11, 6),
                BorderBrush = (Brush)FindResource(selected ? "Amber" : "Line"),
                Background = (Brush)FindResource(selected ? "AmberSoft" : "PanelSoft"),
                ToolTip = tip
            };
            chip.Click += (_, _) =>
            {
                _selectedProfile = name;
                s.ApplyProfile(name);
                _settingsStore.NotifyChanged();
                ReloadFromSettings();
            };
            ProfilesPanel.Children.Add(chip);
        }

        foreach (var name in names) Chip(name);

        var selectedBuiltIn = AppSettings.IsBuiltInProfile(_selectedProfile);
        var selectedPreset = s.FindProfile(_selectedProfile);
        RenameProfileButton.IsEnabled = !selectedBuiltIn && selectedPreset != null;
        DeleteProfileButton.IsEnabled = names.Count > 1 && (selectedBuiltIn || selectedPreset != null);
        RestoreProfilesButton.IsEnabled = s.HasBuiltInOverrides;

        // Автопереключение доступно у сохранённых профилей; нетронутый встроенный его не имеет.
        ProfileAutoBlock.Visibility = selectedPreset != null ? Visibility.Visible : Visibility.Collapsed;
        if (selectedPreset != null)
        {
            var auto = !string.IsNullOrWhiteSpace(selectedPreset.AutoProcess);
            ProfileAutoText.Text = auto
                ? string.Format(Loc.T("«{0}» включается сам, пока запущено {1}, а когда его закроют, возвращает прежние настройки."), selectedPreset.Name, AppVisuals.DisplayName(selectedPreset.AutoProcess))
                : string.Format(Loc.T("«{0}» включается только вручную. Можно выбрать приложение, пока запущено которое он будет включаться сам."), selectedPreset.Name);
            ProfileAutoClearButton.Visibility = auto ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ProfileAutoPick_Click(object sender, RoutedEventArgs e)
    {
        var preset = _settingsStore.Current.FindProfile(_selectedProfile);
        if (preset == null) return;
        var picker = new SourcePickerWindow(_settingsStore, _lastSnapshot, SourcePickerWindow.PickerMode.Trigger) { Owner = this };
        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedProcess)) return;
        preset.AutoProcess = picker.SelectedProcess.Trim();
        _settingsStore.Current.Normalize();
        _settingsStore.NotifyChanged();
        Log.Info("ui.profile-auto", preset.Name + " → " + preset.AutoProcess);
        SetProfileStatus(string.Format(Loc.T("«{0}» будет включаться, пока запущено {1}."), preset.Name, AppVisuals.DisplayName(preset.AutoProcess)));
        ReloadFromSettings();
    }

    private void ProfileAutoClear_Click(object sender, RoutedEventArgs e)
    {
        var preset = _settingsStore.Current.FindProfile(_selectedProfile);
        if (preset == null) return;
        preset.AutoProcess = "";
        _settingsStore.NotifyChanged();
        SetProfileStatus(string.Format(Loc.T("«{0}» теперь включается только вручную."), preset.Name));
        ReloadFromSettings();
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e) => SaveProfileFromBox();
    private void ProfileNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { SaveProfileFromBox(); e.Handled = true; }
    }

    private void SaveProfileFromBox()
    {
        var name = ProfileNameBox.Text.Trim();
        if (name.Length == 0) { SetProfileStatus(Loc.T("Введите имя профиля.")); return; }
        if (AppSettings.IsBuiltInProfile(name)) { SetProfileStatus(Loc.T("Это имя встроенного профиля, выберите другое.")); return; }

        var s = _settingsStore.Current;
        var existing = s.FindProfile(name);
        // Приложения с уровнями сохраняются всегда; переключатель добавляет источники голоса.
        // Перезапись сценария оставляет его сценарием и сохраняет правило автопереключения.
        var includeSources = ProfileIncludeApps.IsChecked == true || existing?.HasSources == true;
        var preset = s.CaptureProfile(name, includeApps: true, includeSources);
        if (existing != null) preset.AutoProcess = existing.AutoProcess;
        s.SaveProfilePreset(preset);
        s.Profile = preset.Name;
        _selectedProfile = name;
        _settingsStore.NotifyChanged();
        SetProfileStatus((includeSources ? Loc.T("Сценарий сохранён: ") : Loc.T("Профиль сохранён: ")) + name);
        ProfileNameBox.Clear();
        ProfileIncludeApps.IsChecked = false;
        ReloadFromSettings();
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var preset = s.FindProfile(_selectedProfile);
        if (preset == null || AppSettings.IsBuiltInProfile(preset.Name)) return;
        var name = ProfileNameBox.Text.Trim();
        if (name.Length == 0 || AppSettings.IsBuiltInProfile(name)) { SetProfileStatus(Loc.T("Введите новое имя профиля.")); return; }
        if (s.FindProfile(name) != null)
        { SetProfileStatus(Loc.T("Такой профиль уже есть.")); return; }

        var wasActive = string.Equals(s.Profile, preset.Name, StringComparison.OrdinalIgnoreCase);
        preset.Name = name;
        if (wasActive) s.Profile = name;
        _selectedProfile = name;
        _settingsStore.NotifyChanged();
        SetProfileStatus(Loc.T("Профиль переименован: ") + name);
        ProfileNameBox.Clear();
        ReloadFromSettings();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var name = _selectedProfile;
        if (AppSettings.IsBuiltInProfile(name) || s.FindProfile(name) != null)
        {
            var answer = MessageBox.Show(Loc.T("Удалить профиль «") + Loc.T(name) + Loc.T("»?"), "DuckTape", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            if (!s.DeleteProfile(name))
            {
                SetProfileStatus(Loc.T("Нельзя удалить единственный профиль."));
                return;
            }
            _selectedProfile = s.Profile;
            _settingsStore.NotifyChanged();
            SetProfileStatus(Loc.T("Профиль удалён."));
            ReloadFromSettings();
            return;
        }
        _selectedProfile = s.Profile;
        ReloadFromSettings();
    }

    private void RestoreProfiles_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        if (!s.HasBuiltInOverrides) return;
        var answer = MessageBox.Show(Loc.T("Вернуть встроенные профили «Игры», «Работа», «Ночь» к значениям по умолчанию? Их изменения и удаление будут сброшены."),
            "DuckTape", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        s.RestoreBuiltInProfiles();
        _selectedProfile = s.Profile;
        _settingsStore.NotifyChanged();
        SetProfileStatus(Loc.T("Встроенные профили возвращены к значениям по умолчанию."));
        ReloadFromSettings();
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsStore.Current;
        var preset = s.FindProfile(_selectedProfile) ?? s.CaptureProfile(s.Profile);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = preset.Name + ".duckprofile.json",
            Filter = Loc.T("Профиль DuckTape (*.json)|*.json|Все файлы (*.*)|*.*")
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            System.IO.File.WriteAllText(dialog.FileName,
                System.Text.Json.JsonSerializer.Serialize(preset, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }),
                new System.Text.UTF8Encoding(false));
            SetProfileStatus(Loc.T("Профиль сохранён в файл: ") + dialog.FileName);
        }
        catch (Exception ex)
        {
            Log.Warn("ui.profile-export", ex);
            SetProfileStatus(Loc.T("Не удалось сохранить файл профиля."));
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Профиль DuckTape (*.json)|*.json|Все файлы (*.*)|*.*") };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var preset = System.Text.Json.JsonSerializer.Deserialize<ProfilePreset>(System.IO.File.ReadAllText(dialog.FileName));
            if (preset == null || string.IsNullOrWhiteSpace(preset.Name)) { SetProfileStatus(Loc.T("Это не файл профиля DuckTape.")); return; }
            if (AppSettings.IsBuiltInProfile(preset.Name)) preset.Name = preset.Name + " (мой)";
            var s = _settingsStore.Current;
            s.SaveProfilePreset(preset);
            s.Normalize();
            _selectedProfile = preset.Name;
            _settingsStore.NotifyChanged();
            SetProfileStatus(Loc.T("Профиль импортирован: ") + preset.Name);
            ReloadFromSettings();
        }
        catch (Exception ex)
        {
            Log.Warn("ui.profile-import", ex);
            SetProfileStatus(Loc.T("Не удалось прочитать файл профиля."));
        }
    }

    private void SetProfileStatus(string text)
    {
        if (ProfileStatusText != null) ProfileStatusText.Text = text;
    }

    // ─── исключения ───

    private void BuildNeverDuckPanel()
    {
        NeverDuckPanel.Children.Clear();
        var s = _settingsStore.Current;
        foreach (var process in (s.NeverDuck ?? new List<string>()).ToList())
        {
            var name = process;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new ContentControl { Content = AppVisuals.CreateIcon(name, 16, 4), Width = 16, Height = 16, Focusable = false });
            row.Children.Add(new TextBlock { Text = AppVisuals.DisplayName(name), FontSize = 12, Margin = new Thickness(7, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            var remove = new Button
            {
                Style = (Style)FindResource("DangerIconButton"),
                Width = 22, Height = 22, Padding = new Thickness(5),
                Content = new Path { Data = (Geometry)FindResource("IconClose"), Fill = (Brush)FindResource("TextDim"), Stretch = Stretch.Uniform }
            };
            remove.MouseEnter += (_, _) => { if (remove.Content is Path p) p.Fill = (Brush)FindResource("Danger"); };
            remove.MouseLeave += (_, _) => { if (remove.Content is Path p) p.Fill = (Brush)FindResource("TextDim"); };
            remove.Click += (_, _) =>
            {
                s.NeverDuck?.Remove(name);
                _settingsStore.NotifyChanged();
                ReloadFromSettings();
            };
            row.Children.Add(remove);
            NeverDuckPanel.Children.Add(new Border
            {
                Background = (Brush)FindResource("PanelSoft"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 3, 3, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Child = row
            });
        }
    }

    private void AddNeverDuck_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SourcePickerWindow(_settingsStore, _lastSnapshot, SourcePickerWindow.PickerMode.Target) { Owner = this };
        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedProcess)) return;
        var s = _settingsStore.Current;
        s.NeverDuck ??= new List<string>();
        if (!s.NeverDuck.Any(n => AudioDuckingEngine.IsProcessMatch(picker.SelectedProcess, n)))
            s.NeverDuck.Add(picker.SelectedProcess);
        _settingsStore.NotifyChanged();
        ReloadFromSettings();
    }

    /// <summary>Вызывается из ReloadFromSettings после загрузки настроек.</summary>
    private void ReloadSettingsPage()
    {
        if (HotkeysPanel == null) return;
        SyncSettingsRows();
        BuildProfilesPanel();
        BuildNeverDuckPanel();
        UpdateFirstReaction();
        RefreshUpdatesCard();
    }
}

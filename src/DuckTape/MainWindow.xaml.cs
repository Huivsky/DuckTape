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
using System.Windows.Documents;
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
    private DateTime _musicSubFlashUntil = DateTime.MinValue;
    private bool _echoSuggestionDismissed;
    private bool _helpOpen;
    private bool _whatsNewOpen;
    private bool _disabledBannerWanted;
    private bool _echoBannerWanted;
    private bool _autoAddBannerWanted;
    private bool? _profileColumnShown;
    private int _profileColumnVersion;
    private const double ProfileColumnWidth = 194;
    private readonly SettingsMirror _mirror = new();

    public MainWindow()
    {
        _settingsStore = App.Store;
        _engine = App.Engine ?? throw new InvalidOperationException("Audio engine is not started");
        InitializeComponent();
        // Ползунки уровня: после отпускания бегунок доводится до целого/круглого значения.
        foreach (var slider in new[] { DuckFaderSlider, StLevel, PanelLevel })
        {
            slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
                new System.Windows.Controls.Primitives.DragCompletedEventHandler(LevelSlider_DragCompleted));
            slider.PreviewMouseLeftButtonUp += LevelSlider_PreviewMouseLeftButtonUp;
        }
        _loading = false;
        WindowIcons.Attach(this);
        BindMirrors();
        BuildSettingsRows(); // строки всех разделов настроек, включая «Расширенные»
        BuildSectionsToc();
        ApplySearchFilter(); // стартовый режим разделов: видна только первая карточка
        SourceWave.ThresholdDraggable = true;
        SourceWave.ThresholdDragged += SourceWave_ThresholdDragged;
        // Окно ушло в фон или в трей посреди записи сочетания, поэтому запись отменяется, а клавиши возвращаются.
        Deactivated += (_, _) => StopHotkeyRecording(save: false);

        Loc.TranslateTree(this);
        Loc.LanguageChanged += OnLanguageChanged;

        _engine.SnapshotChanged += OnSnapshot;

        // Загружаем данные сразу, до создания HWND и расчёта фиксированного размера:
        // при старте в трей окно ещё не показывается, но размер уже должен быть известен.
        ReloadFromSettings();
        ApplyFixedWindowSize();

        Loaded += (_, _) => StartMascotIdle();
        Closed += (_, _) => StopMascot();
        Closing += MainWindow_Closing;
        IsVisibleChanged += MainWindow_IsVisibleChanged;
        StateChanged += MainWindow_StateChanged;
        SourceInitialized += MainWindow_SourceInitialized;
    }

    // ──────────────────── settings <-> ui ────────────────────

    public void ReloadFromSettings()
    {
        _loading = true;
        try
        {
            var s = _settingsStore.Current;

            // Регуляторы, продублированные на «Ленте», в Quick setup и в «Настройках», привязываются одним вызовом (BindMirrors).
            _mirror.Refresh(s);
            UpdateEchoBanner(_lastSnapshot);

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

            RenderHotkeys();

            BuildFooter();
            SyncHints();

            // Колонка профилей в «Настройках»: включается переключателем «Использовать профили».
            // Появление и исчезновение анимируется внутри страницы, размер окна не меняется.
            if (ProfileLabel != null) ProfileLabel.Text = Loc.T(s.Profile);
            if (ProfileDirty != null)
            {
                var profileModified = s.IsProfileModified();
                ProfileDirty.Text = profileModified ? Loc.T("изменён") : "";
                ProfileDirty.Visibility = profileModified ? Visibility.Visible : Visibility.Collapsed;
            }
            SetProfileColumnVisible(s.ShowProfiles);
            if (UseProfiles != null) UseProfiles.IsChecked = s.ShowProfiles;

            RenderTargets();
            RenderTapeTargets();
            RenderNowPlaying();
            ReloadSettingsPage();
            OnMascotSettingsChanged();
        }
        finally
        {
            _loading = false;
        }
    }

    private const string ChangelogUrl = "https://github.com/Huivsky/DuckTape/blob/main/CHANGELOG.md";

    /// <summary>
    /// Футер «Настроек»: отдельная область со «Что нового» и «Как это работает»,
    /// а нижней строкой — версия, «История на GitHub» и кликабельный путь к файлу настроек.
    /// </summary>
    private void BuildFooter()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.4.0";

        FooterLinksText.Inlines.Clear();
        var whatsNew = new Hyperlink(new Run(Loc.T("Что нового")))
        {
            Foreground = (Brush)FindResource("Amber"),
            TextDecorations = TextDecorations.Underline
        };
        whatsNew.Click += OpenWhatsNewLink_Click;
        FooterLinksText.Inlines.Add(whatsNew);
        if (ReleaseNotes.HasUnseen(_settingsStore.Current.SeenVersion, App.AppVersion))
        {
            FooterLinksText.Inlines.Add(new Run(" ●")
            {
                Foreground = (Brush)FindResource("Amber"),
                FontSize = 9
            });
        }
        FooterLinksText.Inlines.Add(new Run("   ·   "));
        var help = new Hyperlink(new Run(Loc.T("Как это работает")))
        {
            Foreground = (Brush)FindResource("Amber"),
            TextDecorations = TextDecorations.Underline
        };
        help.Click += HelpLink_Click;
        FooterLinksText.Inlines.Add(help);

        FooterText.Inlines.Clear();
        FooterText.Inlines.Add(new Run("DuckTape " + version + " · "));
        var github = new Hyperlink(new Run(Loc.T("История на GitHub")))
        {
            Foreground = (Brush)FindResource("TextSoft"),
            TextDecorations = TextDecorations.Underline
        };
        github.Click += (_, _) => OpenExternalChangelog();
        FooterText.Inlines.Add(github);
        FooterText.Inlines.Add(new Run(" · "));

        var settingsPath = new Hyperlink(new Run(SettingsStore.SettingsPath))
        {
            Foreground = (Brush)FindResource("TextSoft"),
            TextDecorations = TextDecorations.Underline
        };
        settingsPath.Click += OpenSettingsFolder_Click;
        FooterText.Inlines.Add(settingsPath);
    }

    /// <summary>Плавно показывает или скрывает колонку профилей в «Настройках», не меняя размер окна.</summary>
    private void SetProfileColumnVisible(bool visible)
    {
        if (ProfileColumn == null || _profileColumnShown == visible) return;
        _profileColumnShown = visible;
        var version = ++_profileColumnVersion;
        ProfileColumn.BeginAnimation(WidthProperty, null);
        ProfileColumn.BeginAnimation(OpacityProperty, null);

        if (!ProfileColumn.IsLoaded || _settingsStore.Current.ReduceMotion)
        {
            FinishProfileColumn(version, visible);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(200);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (visible)
        {
            ProfileColumn.Visibility = Visibility.Visible;
            ProfileColumn.Width = 0;
            ProfileColumn.Opacity = 0;
            var grow = new DoubleAnimation(0, ProfileColumnWidth, duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            };
            grow.Completed += (_, _) => FinishProfileColumn(version, true);
            ProfileColumn.BeginAnimation(WidthProperty, grow);
            ProfileColumn.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            return;
        }

        var fromWidth = ProfileColumn.ActualWidth > 0 ? ProfileColumn.ActualWidth : ProfileColumnWidth;
        var fromOpacity = ProfileColumn.Opacity;
        var shrink = new DoubleAnimation(fromWidth, 0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        shrink.Completed += (_, _) => FinishProfileColumn(version, false);
        ProfileColumn.BeginAnimation(WidthProperty, shrink);
        ProfileColumn.BeginAnimation(OpacityProperty,
            new DoubleAnimation(fromOpacity, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void FinishProfileColumn(int version, bool visible)
    {
        if (version != _profileColumnVersion || ProfileColumn == null) return;
        ProfileColumn.BeginAnimation(WidthProperty, null);
        ProfileColumn.BeginAnimation(OpacityProperty, null);
        ProfileColumn.Width = visible ? ProfileColumnWidth : 0;
        ProfileColumn.Opacity = visible ? 1 : 0;
        ProfileColumn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Общий слой привязки (<see cref="SettingsMirror"/>): параметр, который виден на «Ленте», в Quick setup
    /// и в «Настройках», регистрируется один раз со всеми элементами. Новый дубль регулятора
    /// добавляется сюда, а не в <see cref="ReloadFromSettings"/>.
    /// </summary>
    private void BindMirrors()
    {
        _mirror.Toggles(s => s.Enabled, MasterSwitch);
        _mirror.Add(s => SetMasterText(s.Enabled));

        _mirror.Sliders(s => s.DuckLevelPercent, DuckFaderSlider, StLevel, PanelLevel);
        _mirror.Add(s =>
        {
            DuckFaderLabel.Text = s.DuckLevelPercent + "%";
            StLevelOut.Text = DuckLevelCaption(s.DuckLevelPercent);
            MusicTargetText.Text = DuckLevelCaption(s.DuckLevelPercent);
            PanelLevelOut.Text = DuckLevelCaption(s.DuckLevelPercent);
        });

        _mirror.Sliders(s => s.ThresholdPercent, PanelSens);
        _mirror.Add(s =>
        {
            SourceThresholdText.Text = Loc.T("порог ") + s.ThresholdPercent + "%";
            SetSensLabels(s.ThresholdPercent);
        });

        _mirror.Option(s => SpeedKey(s) == "fast", StSpeedFast, PanelSpeedFast);
        _mirror.Option(s => SpeedKey(s) == "soft", StSpeedSoft, PanelSpeedSoft);
        _mirror.Option(s => SpeedKey(s) == "normal", StSpeedNormal, PanelSpeedNormal);
        _mirror.Add(s =>
        {
            SpeedHint.Text = SpeedKey(s) switch
            {
                "fast" => Loc.T("Быстро: музыка уходит за 70 мс, возвращается за 220 мс."),
                "soft" => Loc.T("Мягко: музыка уходит за 220 мс, возвращается за 1100 мс."),
                _ => Loc.T("Обычно: музыка уходит за 120 мс, возвращается за 450 мс.")
            };
            PanelSpeedHint.Text = SpeedHint.Text;
            PanelHoldHint.Text = HoldKey(s) switch
            {
                "0" => Loc.T("Музыка возвращается сразу после тишины."),
                "05" => Loc.T("Музыка возвращается через полсекунды тишины."),
                "1" => Loc.T("Музыка возвращается через секунду тишины."),
                _ => Loc.T("Музыка возвращается через две секунды тишины.")
            };
            LevelInput.Text = s.DuckLevelPercent.ToString(CultureInfo.InvariantCulture);
        });

        _mirror.Option(s => HoldKey(s) == "0", StReturn0, PanelReturn0);
        _mirror.Option(s => HoldKey(s) == "05", StReturn05, PanelReturn05);
        _mirror.Option(s => HoldKey(s) == "1", StReturn1, PanelReturn1);
        _mirror.Option(s => HoldKey(s) == "2", StReturn2, PanelReturn2);

        _mirror.Toggles(s => s.AutoStart, StAutostart);
        _mirror.Toggles(s => s.CloseToTray, StTray);
        _mirror.Toggles(s => s.AutoAddNewTargets, AppsAutoAdd, RulesAutoAdd);
        _mirror.Toggles(s => s.StartMinimized, StStartMin);
        _mirror.Toggles(s => s.TriggerMode == TriggerMode.Microphone || s.MicrophoneWithSources, StMicrophoneMode);
        _mirror.Toggles(s => s.TriggerMode == TriggerMode.Microphone, StMicrophoneOnly);
        _mirror.Add(s => MicOnlyRow.Visibility =
            s.TriggerMode == TriggerMode.Microphone || s.MicrophoneWithSources
                ? Visibility.Visible
                : Visibility.Collapsed);

        _mirror.Option(s => LanguageKey(s) != Loc.Russian && LanguageKey(s) != Loc.English, LangAuto);
        _mirror.Option(s => LanguageKey(s) == Loc.Russian, LangRu);
        _mirror.Option(s => LanguageKey(s) == Loc.English, LangEn);
    }

    /// <summary>Скорость приглушения как пресет: fast, soft или normal.</summary>
    private static string SpeedKey(AppSettings s) => s.AttackMs <= 80 ? "fast" : (s.AttackMs >= 180 || s.ReleaseMs >= 900 ? "soft" : "normal");

    /// <summary>Задержка возврата музыки как пресет: 0, 05, 1 или 2 секунды.</summary>
    private static string HoldKey(AppSettings s) => s.HoldMs <= 100 ? "0" : s.HoldMs <= 700 ? "05" : s.HoldMs <= 1400 ? "1" : "2";

    private static string LanguageKey(AppSettings s) => (s.Language ?? "auto").ToLowerInvariant();

    private void SetSensLabels(int threshold)
    {
        var text = threshold.ToString(CultureInfo.InvariantCulture) + "% · " +
                   (threshold <= 5 ? Loc.T("Очень чувствительно") : threshold <= 15 ? Loc.T("Обычная") : threshold <= 30 ? Loc.T("Спокойная") : Loc.T("Только громкий голос"));
        if (PanelSensOut != null) PanelSensOut.Text = text;
    }

    /// <summary>Вариант «до 20%» или «на 80% тише» зависит от выбора пользователя в настройках.</summary>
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

    public void OpenTapeTab()
    {
        NavTape.IsChecked = true;
        SwitchPane(PaneTape);
    }

    public void OpenAppsTab()
    {
        NavApps.IsChecked = true;
        SwitchPane(PaneApps);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (App.IsExiting) return;
        if (_settingsStore.Current.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }
    }
}

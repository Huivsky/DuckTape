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

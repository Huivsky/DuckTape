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
/// Лента: снимок движка, утка-талисман, узел приглушения, источники и выезжающая панель Quick setup.
/// </summary>
public partial class MainWindow
{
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

        // На главной показываем реальную верхнюю громкость целей: предел задаёт не только
        // приглушение, поэтому без duck при включённом пределе уже не 100%, а предел.
        var tapeSettings = _settingsStore.Current;
        var idlePercent = (double)AudioDuckingEngine.EffectiveIdleVolumePercent(tapeSettings);
        var musicVol = AudioDuckingEngine.DisplayMusicVolume(tapeSettings, snapshot.DuckAmount, snapshot.TargetLevelPercent);
        MusicVolumeText.Text = musicVol.ToString("0", CultureInfo.InvariantCulture) + "%";

        // Осциллограммы показывают реальные пики: для источника это голос (пунктир обозначает порог), для целей берётся самая громкая из целей;
        // пока идёт приглушение или действует предел, пунктир у целей показывает их потолок громкости.
        SourceWave.Threshold = WaveformView.Scale(_settingsStore.Current.ThresholdPercent / 100.0);
        SourceWave.Push(peak01);
        CollectCalibrationSample(peak01);
        var targetPeak = snapshot.Sessions.Where(s => s.IsTarget).Select(s => (double)s.Peak).DefaultIfEmpty(0).Max();
        TargetWave.Ceiling = ducking || idlePercent < 99.5 ? WaveformView.Scale(musicVol / 100.0) : double.NaN;
        TargetWave.Push(targetPeak);

        UpdateDuckNode(snapshot.Speaking || ducking, peak01, ducking);

        SetMascot(snapshot);
        UpdateEchoBanner(snapshot);

        // Подпись под именем цели сделана как у источников: сколько целей выбрано.
        // Не перезаписывать подпись, если показываем флэш от восстановления.
        if (DateTime.UtcNow >= _musicSubFlashUntil)
        {
            var liveTargets = snapshot.Sessions.Where(s => s.IsTarget)
                .Select(s => AppVisuals.DisplayName(s.Process)).Distinct().ToList();
            MusicSubText.Text = TargetsCaption(_settingsStore.Current.Targets.Count);
            MusicSubText.ToolTip = liveTargets.Count > 0 ? string.Join(", ", liveTargets) : null;
        }

        DeviceLabel.Text = string.IsNullOrWhiteSpace(snapshot.DeviceName)
            ? Loc.T("Устройство: не выбрано")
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
        MascotSub.ToolTip = sub;

        TrackMascotPhrases(snapshot, ducked);
        OnMascotSnapshot(snapshot, ducked);
    }

    private EngineStatus? _lastPhraseStatus;
    private bool _lastPhrasePaused;
    private bool _lastPhraseDucked;
    private DateTime _phraseDuckStartedUtc = DateTime.MinValue;
    private bool _phraseTransitionsReady;

    /// <summary>Короткие событийные реплики: возврат из паузы, конец долгого приглушения, пропавший источник или устройство.</summary>
    private void TrackMascotPhrases(EngineSnapshot snapshot, bool ducked)
    {
        if (!_phraseTransitionsReady)
        {
            _phraseTransitionsReady = true;
            _lastPhraseStatus = snapshot.Status;
            _lastPhrasePaused = snapshot.Paused;
            _lastPhraseDucked = ducked;
            if (ducked) _phraseDuckStartedUtc = DateTime.UtcNow;
            return;
        }

        if (_lastPhrasePaused && !snapshot.Paused)
            ShowDuckEvent(Loc.T("Я снова слушаю."));

        if (ducked && !_lastPhraseDucked)
            _phraseDuckStartedUtc = DateTime.UtcNow;
        else if (!ducked && _lastPhraseDucked && _phraseDuckStartedUtc != DateTime.MinValue &&
                 (DateTime.UtcNow - _phraseDuckStartedUtc).TotalSeconds >= 8 &&
                 !snapshot.Paused && snapshot.Status != EngineStatus.Off)
            ShowDuckEvent(Loc.T("Можно слушать дальше."));

        if (snapshot.Status != _lastPhraseStatus)
        {
            if (snapshot.Status == EngineStatus.SourceMissing)
            {
                ShowDuckSlot("event", DuckPhrasePriority.Event,
                    Loc.T("Не слышу голос. Проверь, выбрано ли приложение."), TimeSpan.FromSeconds(10),
                    new DuckPhraseButton(Loc.T("Открыть приложения"), "open-apps", true));
            }
            else if (snapshot.Status == EngineStatus.DeviceMissing)
            {
                ShowDuckEvent(Loc.T("Не вижу устройство вывода. Проверь звук в Windows."), TimeSpan.FromSeconds(8));
            }
        }

        _lastPhraseStatus = snapshot.Status;
        _lastPhrasePaused = snapshot.Paused;
        _lastPhraseDucked = ducked;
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

    // Узел и лента в состоянии «приглушено»: янтарная заливка узла,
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
        if (MasterSub != null) MasterSub.Text = on ? Loc.T("Выключить") : Loc.T("Включить");
        if (DisabledBanner == null) return;
        if (on) { _disabledBannerWanted = false; SyncTapeBanners(); return; }
        // Баннер различает «выключен» и «выключен и настраивать нечего»: без активных целей включать нечего.
        var hasTargets = _settingsStore.Current.Targets.Any(t => t.Enabled);
        if (BannerSubtitle != null) BannerSubtitle.Text = hasTargets
            ? Loc.T("Музыка не приглушается, пока его не включить.")
            : Loc.T("Сначала добавьте приложения со звуком: без них приглушать нечего.");
        _disabledBannerWanted = true;
        SyncTapeBanners();
    }

    /// <summary>
    /// В верхнем блоке «Ленты» остаётся только постоянная плашка «DuckTape выключен»:
    /// предложения про эхо, автодобавление, отзыв и подсказка переехали в пузырь утки.
    /// </summary>
    private void SyncTapeBanners()
    {
        if (DisabledBanner == null) return;
        HintReveal.SetVisible(DisabledBanner, _disabledBannerWanted);
    }

    private void EnableFromBanner_Click(object sender, RoutedEventArgs e) => MasterSwitch.IsChecked = true;

    /// <summary>
    /// Реплика «музыка приглушает сама себя»: движок заметил петлю эха, а фильтр выключен.
    /// Показываем один раз за запуск; «Не сейчас» больше не возвращает её до перезапуска.
    /// </summary>
    private void UpdateEchoBanner(EngineSnapshot? snapshot)
    {
        if (DuckBubbleRoot == null) return;
        var show = snapshot?.EchoSuspected == true &&
                   _settingsStore.Current.Enabled &&
                   !_settingsStore.Current.EchoGuardEnabled &&
                   !_echoSuggestionDismissed;
        if (!show)
        {
            RemoveDuckSlot("echo");
            return;
        }
        ShowDuckSlot("echo", DuckPhrasePriority.Echo,
            Loc.T("Музыка будто глушит сама себя. Включить фильтр эха?"), null,
            new DuckPhraseButton(Loc.T("Не сейчас"), "echo-decline"),
            new DuckPhraseButton(Loc.T("Включить"), "echo-enable", true));
    }

    private void EnableEchoGuardFromPrompt()
    {
        SaveSetting(s =>
        {
            s.EchoGuardEnabled = true;
            if (s.EchoLeakPercent <= 0) s.EchoLeakPercent = 40;
        });
        _echoSuggestionDismissed = true;
        RemoveDuckSlot("echo");
        ReloadFromSettings();
        FlashMusicSub(Loc.T("фильтр эха включён"));
    }

    private void DismissEchoPrompt()
    {
        _echoSuggestionDismissed = true;
        RemoveDuckSlot("echo");
    }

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
        AppsQuickChevronRotate?.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 90 : -90, d) { EasingFunction = ease });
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
}

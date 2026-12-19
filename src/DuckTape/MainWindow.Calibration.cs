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
using System.Windows;
using System.Windows.Threading;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;

namespace DuckTape;

// Калибровка порога: 5 с тишины, 5 с голоса, затем порог ставится сам (ThresholdCalibration).
// Замеры берутся из пиков источника в снимках движка (ApplySnapshot), так что аудио-поток не трогаем.
public partial class MainWindow
{
    private enum CalibrationPhase { None, Silence, Voice }

    private const double CalibrationStepSeconds = 5;
    private readonly List<double> _calibrationSilence = new();
    private readonly List<double> _calibrationVoice = new();
    private CalibrationPhase _calibrationPhase;
    private DateTime _calibrationStepStart;
    private DispatcherTimer? _calibrationTimer;

    private void Calibrate_Click(object sender, RoutedEventArgs e) => StartCalibration();

    private void StartCalibration()
    {
        _calibrationSilence.Clear();
        _calibrationVoice.Clear();
        _calibrationPhase = CalibrationPhase.Silence;
        _calibrationStepStart = DateTime.UtcNow;
        HintReveal.SetVisible(CalibrationBox, true);
        CalibrateButton.IsEnabled = false;
        CalibrationClose.Content = Loc.T("Отмена");
        if (_calibrationTimer == null)
        {
            _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _calibrationTimer.Tick += CalibrationTick;
        }
        _calibrationTimer.Start();
        CalibrationTick(null, EventArgs.Empty);
        Log.Info("calibration", "start");
    }

    private void CollectCalibrationSample(double peak01)
    {
        if (_calibrationPhase == CalibrationPhase.Silence) _calibrationSilence.Add(peak01);
        else if (_calibrationPhase == CalibrationPhase.Voice) _calibrationVoice.Add(peak01);
    }

    private void CalibrationTick(object? sender, EventArgs e)
    {
        if (_calibrationPhase == CalibrationPhase.None)
        {
            _calibrationTimer?.Stop();
            return;
        }

        var elapsed = (DateTime.UtcNow - _calibrationStepStart).TotalSeconds;
        if (elapsed >= CalibrationStepSeconds)
        {
            if (_calibrationPhase == CalibrationPhase.Silence)
            {
                _calibrationPhase = CalibrationPhase.Voice;
                _calibrationStepStart = DateTime.UtcNow;
                elapsed = 0;
            }
            else
            {
                FinishCalibration();
                return;
            }
        }

        var left = Math.Max(1, (int)Math.Ceiling(CalibrationStepSeconds - elapsed));
        var silence = _calibrationPhase == CalibrationPhase.Silence;
        CalibrationTitle.Text = silence ? Loc.T("Шаг 1 из 2: тишина") : Loc.T("Шаг 2 из 2: голос");
        CalibrationText.Text = string.Format(CultureInfo.InvariantCulture,
            silence ? Loc.T("Пусть никто не говорит ещё {0} с.") : Loc.T("Говори сам или дождись собеседника ещё {0} с."), left);
        CalibrationFillScale.ScaleX = ((silence ? 0 : CalibrationStepSeconds) + elapsed) / (2 * CalibrationStepSeconds);
    }

    private void FinishCalibration()
    {
        _calibrationPhase = CalibrationPhase.None;
        _calibrationTimer?.Stop();
        CalibrateButton.IsEnabled = true;
        CalibrationClose.Content = Loc.T("Закрыть");
        CalibrationFillScale.ScaleX = 1;

        var result = ThresholdCalibration.Suggest(_calibrationSilence, _calibrationVoice);
        Log.Info("calibration", string.Format(CultureInfo.InvariantCulture,
            "samples {0}/{1}, noise {2:0.0}%, voice {3:0.0}%, ok {4}, threshold {5}%",
            _calibrationSilence.Count, _calibrationVoice.Count, result.NoisePercent, result.VoicePercent, result.Ok, result.ThresholdPercent));
        if (!result.Ok)
        {
            CalibrationTitle.Text = Loc.T("Не получилось подобрать порог");
            CalibrationText.Text = result.EnoughSamples
                ? string.Format(CultureInfo.InvariantCulture,
                    Loc.T("Голос почти не громче тишины (тишина {0:0.#}%, голос {1:0.#}%). Говори громче или проверь источник."),
                    result.NoisePercent, result.VoicePercent)
                : Loc.T("Нет сигнала от источника. Проверь, что выбран нужный источник, и не сворачивай окно во время замера.");
            return;
        }

        if ((int)Math.Round(PanelSens.Value) != result.ThresholdPercent)
            PanelSens.Value = result.ThresholdPercent; // → Sens_ValueChanged: подписи и сохранение
        SyncSettingsRows();
        CalibrationTitle.Text = string.Format(CultureInfo.InvariantCulture, Loc.T("Порог {0}% установлен"), result.ThresholdPercent);
        CalibrationText.Text = string.Format(CultureInfo.InvariantCulture,
            Loc.T("Тишина до {0:0.#}%, голос около {1:0.#}%. Пунктир на графике показывает новый порог."),
            result.NoisePercent, result.VoicePercent);
    }

    private void CalibrationClose_Click(object sender, RoutedEventArgs e)
    {
        if (_calibrationPhase != CalibrationPhase.None) Log.Info("calibration", "cancelled");
        _calibrationPhase = CalibrationPhase.None;
        _calibrationTimer?.Stop();
        HintReveal.SetVisible(CalibrationBox, false);
        CalibrateButton.IsEnabled = true;
    }

    // Из настроек: калибровка идёт на «Ленте», чтобы было видно график голоса и пунктир порога.
    private void StartCalibrationFromSettings()
    {
        NavTape.IsChecked = true;
        SetQuickPanel(true);
        StartCalibration();
    }
}

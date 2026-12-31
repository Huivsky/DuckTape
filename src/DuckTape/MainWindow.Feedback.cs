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
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using DuckTape.Diagnostics;
using DuckTape.Ui;

namespace DuckTape;

public partial class MainWindow
{
    private static readonly TimeSpan FeedbackSnoozeDuration = TimeSpan.FromDays(7);
    private DispatcherTimer? _feedbackTimer;
    private int _feedbackVisibleSeconds;
    private int _feedbackSaveTicks;

    /// <summary>
    /// Счётчик работы и приглашение оставить отзыв в пузыре утки. Время работы считается,
    /// даже когда окно скрыто в трей, а для показа нужно, чтобы окно провело открытым
    /// несколько секунд: предложение не появляется в момент открытия окна.
    /// </summary>
    private void StartFeedbackTimer()
    {
        if (!Feedback.IsAvailable) return;
        _feedbackTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _feedbackTimer.Tick += FeedbackTimer_Tick;
        _feedbackTimer.Start();
        Closed += (_, _) =>
        {
            _feedbackTimer?.Stop();
            _feedbackTimer = null;
        };
    }

    private void FeedbackTimer_Tick(object? sender, EventArgs e)
    {
        var s = _settingsStore.Current;
        if (s.FeedbackPromptDismissed)
        {
            UpdateFeedbackBanner();
            _feedbackTimer?.Stop();
            return;
        }

        if (s.FeedbackUsageSeconds < int.MaxValue) s.FeedbackUsageSeconds++;

        var windowShown = IsVisible && WindowState != WindowState.Minimized;
        if (windowShown) _feedbackVisibleSeconds++;
        else _feedbackVisibleSeconds = 0;

        UpdateFeedbackBanner();

        // Счётчик сохраняется раз в минуту и при выходе, чтобы не писать файл каждую секунду.
        if (++_feedbackSaveTicks >= 60)
        {
            _feedbackSaveTicks = 0;
            _settingsStore.Save();
        }
    }

    private void UpdateFeedbackBanner()
    {
        if (DuckBubbleRoot == null) return;
        var s = _settingsStore.Current;
        var snoozed = DateTimeOffset.TryParse((s.FeedbackPromptSnoozedUntilUtc ?? "").Trim(),
            CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until) &&
            until > DateTimeOffset.UtcNow;
        var show = Feedback.IsAvailable
                   && !s.FeedbackPromptDismissed
                   && !snoozed
                   && s.FeedbackUsageSeconds >= Feedback.UsageBeforePrompt.TotalSeconds
                   && _feedbackVisibleSeconds >= Feedback.VisibleBeforePrompt.TotalSeconds;
        if (!show)
        {
            RemoveDuckSlot("feedback");
            return;
        }
        ShowDuckSlot("feedback", DuckPhrasePriority.Feedback,
            Loc.T("Нравится DuckTape? Короткий отзыв очень поможет."), null,
            new DuckPhraseButton(Loc.T("Позже"), "feedback-later"),
            new DuckPhraseButton(Loc.T("Оставить отзыв"), "feedback-open", true));
    }

    /// <summary>Окно скрыли или свернули: отсчёт открытого окна начинается заново.</summary>
    private void ResetFeedbackVisibility()
    {
        if (_feedbackVisibleSeconds == 0) return;
        _feedbackVisibleSeconds = 0;
        UpdateFeedbackBanner();
    }

    /// <summary>«Позже» откладывает приглашение на неделю, не закрывая его навсегда.</summary>
    private void SnoozeFeedbackPrompt()
    {
        var s = _settingsStore.Current;
        s.FeedbackPromptSnoozedUntilUtc = DateTimeOffset.UtcNow.Add(FeedbackSnoozeDuration)
            .ToString("O", CultureInfo.InvariantCulture);
        _settingsStore.Save();
        UpdateFeedbackBanner();
    }

    private void DismissFeedbackPrompt()
    {
        if (_settingsStore.Current.FeedbackPromptDismissed) return;
        _settingsStore.Current.FeedbackPromptDismissed = true;
        _settingsStore.Save();
        UpdateFeedbackBanner();
    }

    internal void RefreshFeedbackBanner() => UpdateFeedbackBanner();

    /// <summary>Открывает форму отзыва в браузере и больше не показывает приглашение.</summary>
    internal static void OpenFeedbackForm()
    {
        if (!Feedback.IsAvailable) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Feedback.FormUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn("ui.open-feedback", ex);
            MessageBox.Show(Loc.T("Не удалось открыть форму отзыва. Подробности записаны в duck.log."),
                "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!App.Store.Current.FeedbackPromptDismissed)
        {
            App.Store.Current.FeedbackPromptDismissed = true;
            App.Store.Save();
        }
        if (Application.Current?.MainWindow is MainWindow window)
            window.RefreshFeedbackBanner();
    }
}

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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckTape.Diagnostics;
using DuckTape.Ui;

namespace DuckTape;

/// <summary>
/// Пузырь реплик утки в сайдбаре. Очередь хранит предложения по слотам, показывает самое
/// приоритетное и не даёт коротким событиям перекрывать важные действия.
/// </summary>
public partial class MainWindow
{
    private static readonly string[] DuckClickPhrases =
    {
        "Йоу?",
        "Я на посту.",
        "Тише, я слушаю.",
        "Клюв на замок, я работаю.",
        "Музыка под контролем."
    };

    private readonly DuckPhraseQueue _duckPhrases = new();
    private DispatcherTimer? _duckPhraseTimer;
    private DuckPhrase? _renderedDuckPhrase;
    private string _autoAddProcess = "";
    private string _updatePromptSnoozedVersion = "";
    private string _lastPhraseProfile = "";
    private int _lastClickPhraseIndex = -1;

    private void InitializeDuckPhrases()
    {
        _duckPhraseTimer = new DispatcherTimer(DispatcherPriority.Background);
        _duckPhraseTimer.Tick += (_, _) =>
        {
            if (_duckPhrases.Prune(DateTime.UtcNow)) RefreshDuckBubble();
            else UpdateDuckPhraseTimer();
        };
        Closed += (_, _) =>
        {
            _duckPhraseTimer?.Stop();
            _duckPhraseTimer = null;
        };
    }

    private void ShowDuckSlot(string id, DuckPhrasePriority priority, string text,
        TimeSpan? lifetime = null, params DuckPhraseButton[] buttons)
    {
        var phrase = new DuckPhrase(id, priority, text, buttons.Length == 0 ? null : buttons, lifetime);
        _duckPhrases.Set(phrase, DateTime.UtcNow);
        RefreshDuckBubble();
    }

    private void RemoveDuckSlot(string id)
    {
        if (_duckPhrases.Remove(id)) RefreshDuckBubble();
    }

    private void ShowDuckEvent(string text, TimeSpan? lifetime = null)
    {
        ShowDuckSlot("event", DuckPhrasePriority.Event, text, lifetime ?? TimeSpan.FromSeconds(5));
    }

    private void ShowDuckClickPhrase()
    {
        var index = DuckClickPhrases.Length <= 1
            ? 0
            : NextClickPhraseIndex();
        var text = Loc.T(DuckClickPhrases[index]);
        ShowDuckSlot("click", DuckPhrasePriority.Click, text, TimeSpan.FromSeconds(4));
    }

    private int NextClickPhraseIndex()
    {
        if (_lastClickPhraseIndex < 0)
        {
            _lastClickPhraseIndex = 0;
            return 0;
        }
        var next = (_lastClickPhraseIndex + 1) % DuckClickPhrases.Length;
        _lastClickPhraseIndex = next;
        return next;
    }

    private void RefreshDuckBubble()
    {
        if (DuckBubbleRoot == null || DuckBubbleText == null || DuckBubbleActions == null) return;
        var phrase = _duckPhrases.Current;
        var suppressed = _tourOpen || _helpOpen;
        if (phrase == null || suppressed)
        {
            if (DuckBubbleRoot.Visibility != Visibility.Collapsed)
                DuckBubbleRoot.Visibility = Visibility.Collapsed;
            _renderedDuckPhrase = null;
            UpdateDuckPhraseTimer();
            return;
        }

        var becomingVisible = DuckBubbleRoot.Visibility != Visibility.Visible;
        if (!ReferenceEquals(_renderedDuckPhrase, phrase))
        {
            _renderedDuckPhrase = phrase;
            DuckBubbleText.Text = phrase.Text;
            DuckBubbleActions.Children.Clear();
            if (phrase.Buttons != null)
            {
                foreach (var item in phrase.Buttons)
                {
                    var button = new Button
                    {
                        Content = item.Label,
                        Style = (Style)FindResource(item.Primary ? "PrimaryButton" : "GhostButton"),
                        Padding = new Thickness(10, 5, 10, 5),
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 6, 4),
                        Tag = item.ActionId
                    };
                    button.Click += DuckBubbleAction_Click;
                    DuckBubbleActions.Children.Add(button);
                }
            }
            if (phrase.Buttons == null || phrase.Buttons.Count == 0)
                DuckBubbleActions.Visibility = Visibility.Collapsed;
            else
                DuckBubbleActions.Visibility = Visibility.Visible;
        }

        if (becomingVisible)
        {
            DuckBubbleRoot.Visibility = Visibility.Visible;
            if (_settingsStore.Current.ReduceMotion)
            {
                DuckBubbleRoot.BeginAnimation(OpacityProperty, null);
                DuckBubbleRoot.Opacity = 1;
            }
            else
            {
                DuckBubbleRoot.Opacity = 0;
                DuckBubbleRoot.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                        FillBehavior = FillBehavior.Stop
                    });
                DuckBubbleRoot.Opacity = 1;
            }
        }
        UpdateDuckPhraseTimer();
    }

    private void UpdateDuckPhraseTimer()
    {
        if (_duckPhraseTimer == null) return;
        var next = _duckPhrases.NextExpiryUtc;
        if (next == null)
        {
            _duckPhraseTimer.Stop();
            return;
        }
        var remaining = (next.Value - DateTime.UtcNow).TotalMilliseconds;
        _duckPhraseTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(remaining + 20, 50, 1000));
        if (!_duckPhraseTimer.IsEnabled) _duckPhraseTimer.Start();
    }

    private void DuckBubbleAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string action) return;
        try
        {
            HandleDuckAction(action);
        }
        catch (Exception ex)
        {
            Log.Warn("ui.duck-action", ex);
        }
    }

    private void HandleDuckAction(string action)
    {
        switch (action)
        {
            case "update-now":
                if (App.CurrentUpdateOffer is { } offer)
                {
                    if (offer.Ready)
                    {
                        if (!App.InstallReadyUpdate()) App.ShowUpdateWindow(offer.Manifest);
                    }
                    else App.ShowUpdateWindow(offer.Manifest);
                }
                break;
            case "update-retry":
                App.RetryUpdateOffer();
                break;
            case "update-later":
                if (App.CurrentUpdateOffer is { } laterOffer)
                    _updatePromptSnoozedVersion = laterOffer.Version;
                RemoveDuckSlot("update");
                break;
            case "autoadd-decline":
                DeclineAutoAdd();
                break;
            case "autoadd-accept":
                AcceptAutoAdd();
                break;
            case "echo-decline":
                DismissEchoPrompt();
                break;
            case "echo-enable":
                EnableEchoGuardFromPrompt();
                break;
            case "feedback-later":
                SnoozeFeedbackPrompt();
                break;
            case "feedback-open":
                OpenFeedbackForm();
                break;
            case "hint-tape-ok":
                DismissHint("tape");
                break;
            case "open-apps":
                RemoveDuckSlot("event");
                OpenAppsTab();
                break;
        }
    }

    /// <summary>
    /// Доступное обновление в футере и в пузыре утки: при включённой автоустановке
    /// «Позже» скрывает предложение до перезапуска, пока окно открыто; при скрытии окна
    /// приложение может тихо установить обновление само.
    /// </summary>
    internal void RefreshDuckUpdateOffer()
    {
        if (DuckBubbleRoot == null) return;
        var offer = App.CurrentUpdateOffer;
        if (offer == null)
        {
            RemoveDuckSlot("update");
            return;
        }
        if (string.Equals(_updatePromptSnoozedVersion, offer.Version, StringComparison.OrdinalIgnoreCase))
        {
            RemoveDuckSlot("update");
            return;
        }
        if (App.IsAutoInstalling)
        {
            ShowDuckSlot("update", DuckPhrasePriority.Update,
                Loc.F("Скачиваем обновление {0}…", offer.Version), null);
            return;
        }
        if (offer.Failed)
        {
            ShowDuckSlot("update", DuckPhrasePriority.Update,
                Loc.F("Не удалось скачать {0}. Повторить?", offer.Version), null,
                new DuckPhraseButton(Loc.T("Позже"), "update-later"),
                new DuckPhraseButton(Loc.T("Повторить"), "update-retry", true));
            return;
        }
        if (offer.Ready)
        {
            ShowDuckSlot("update", DuckPhrasePriority.Update,
                Loc.F("Обновление {0} готово. Установить?", offer.Version), null,
                new DuckPhraseButton(Loc.T("Позже"), "update-later"),
                new DuckPhraseButton(Loc.T("Установить"), "update-now", true));
        }
        else
        {
            ShowDuckSlot("update", DuckPhrasePriority.Update,
                Loc.F("Вышла версия {0}. Обновить сейчас?", offer.Version), null,
                new DuckPhraseButton(Loc.T("Позже"), "update-later"),
                new DuckPhraseButton(Loc.T("Обновить"), "update-now", true));
        }
    }

    /// <summary>Язык сменился: перерисовываем активную реплику и кнопки на новом языке.</summary>
    private void RefreshDuckPhraseLanguage()
    {
        if (DuckBubbleRoot == null) return;
        _renderedDuckPhrase = null;
        RefreshDuckUpdateOffer();
        UpdateFeedbackBanner();
        UpdateEchoBanner(_lastSnapshot);
        ShowNextAutoAdd();
        RefreshDuckBubble();
    }

    private void NotifyProfilePhrase(string profile)
    {
        var name = string.IsNullOrWhiteSpace(profile) ? "" : profile;
        if (string.Equals(_lastPhraseProfile, name, StringComparison.OrdinalIgnoreCase)) return;
        var hadPrevious = !string.IsNullOrEmpty(_lastPhraseProfile);
        _lastPhraseProfile = name;
        if (!hadPrevious || name.Length == 0) return;
        ShowDuckEvent(Loc.F("Включила профиль «{0}».", Loc.T(name)));
    }
}

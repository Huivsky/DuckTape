// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuckTape.Audio;
using DuckTape.Settings;
using DuckTape.Tray;
using DuckTape.Ui;

namespace DuckTape.LayoutTest;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1 || args[0] is not ("ru" or "en")) return 3;
        var folder = Directory.CreateTempSubdirectory("ducktape-layout-");
        Environment.SetEnvironmentVariable(SettingsStore.DataDirVariable, folder.FullName);
        try { return Check(args[0]); }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 3; }
        finally { folder.Delete(true); }
    }

    private static int Check(string lang)
    {
        SelfTest();
        // Не вызываем Run/OnStartup/Show: нет трея, регистрации клавиш и аудиоопроса.
        var app = new App();
        app.InitializeComponent();
        App.Store.Load();
        App.Store.Current.Language = lang;
        Loc.SetLanguage(lang);
        if (Loc.Language != lang) throw new InvalidOperationException("Unexpected language: " + Loc.Language);
        using var engine = new AudioDuckingEngine(App.Store);
        typeof(App).GetProperty(nameof(App.Engine))!.SetValue(null, engine);
        var window = new MainWindow();
        var root = (FrameworkElement)window.Content;
        if (!CheckFixedWindow(window, "startup")) return 4;
        var baseWidth = window.Width;
        var baseHeight = window.Height;
        if (!CheckNoTapeScroll(window, root, "startup")) return 4;
        if (!CheckButtonTemplate()) return 4;
        if (!CheckTrayMenu(lang)) return 4;

        // Профили: панель внизу добавляет окну ровно свою высоту, а без неё внизу «Ленты»
        // не остаётся пустого места; при включении и выключении окно пересчитывает размер.
        App.Store.Current.ShowProfiles = true;
        window.ReloadFromSettings();
        if (!CheckFixedWindow(window, "profiles") || !CheckNoTapeScroll(window, root, "profiles")) return 4;
        if (Math.Abs(window.Width - baseWidth) > 0.01 || window.Height <= baseHeight + 10)
        {
            Console.WriteLine($"WINDOW FAIL [profiles] expected height > {baseHeight}, got {window.Width}x{window.Height}");
            return 4;
        }
        var profilesHeight = window.Height;
        if (!CheckProfiles(window, true, "profiles")) return 4;
        App.Store.Current.ShowProfiles = false;
        window.ReloadFromSettings();
        if (!CheckFixedWindow(window, "no-profiles") || !CheckNoTapeScroll(window, root, "no-profiles")) return 4;
        if (Math.Abs(window.Width - baseWidth) > 0.01 || Math.Abs(window.Height - baseHeight) > 0.01)
        {
            Console.WriteLine($"WINDOW FAIL [no-profiles] expected {baseWidth}x{baseHeight}, " +
                              $"got {window.Width}x{window.Height} (with profiles was {profilesHeight})");
            return 4;
        }
        if (!CheckProfiles(window, false, "no-profiles")) return 4;

        // Смена языка не меняет зафиксированный размер окна; подписи обоих языков помещаются.
        var other = lang == "ru" ? "en" : "ru";
        Loc.SetLanguage(other);
        if (!CheckFixedWindow(window, "lang " + other) || !CheckNoTapeScroll(window, root, "lang " + other)) return 4;
        Loc.SetLanguage(lang);
        if (!CheckFixedWindow(window, "lang " + lang) || !CheckNoTapeScroll(window, root, "lang " + lang)) return 4;
        if (Math.Abs(window.Width - baseWidth) > 0.01 || Math.Abs(window.Height - baseHeight) > 0.01)
        {
            Console.WriteLine($"WINDOW FAIL [lang] size changed {baseWidth}x{baseHeight} -> {window.Width}x{window.Height}");
            return 4;
        }

        if (!CheckMirror(window))
        {
            Console.WriteLine("MIRROR FAIL: Quick setup level/sensitivity are not synchronized");
            return 4;
        }
        // Включаем предел громкости, чтобы проверить и вторую строку ползунка у целей.
        App.Store.Current.VolumeLimitEnabled = true;
        window.ReloadFromSettings();
        if (!CheckNoTapeScroll(window, root, "reload")) return 4;

        // Заголовок остаётся всегда, плашка встаёт под ним и может добавить вертикальную прокрутку.
        App.Store.Current.Enabled = false;
        window.ReloadFromSettings();
        if (!CheckBannerUnderHeader(window, root, "banner-disabled")) return 4;
        App.Store.Current.Enabled = true;
        window.ReloadFromSettings();
        if (!CheckNoTapeScroll(window, root, "banner-enabled")) return 4;
        if (!CheckDuckBubble(window, root, lang)) return 4;
        if (!CheckFeedbackBubble(window, root, lang)) return 4;

        var size = new Size(window.Width, window.Height);
        var issues = 0;
        var formattedSize = $"{size.Width}x{size.Height}";
        FrameworkElement Find(string id) => (FrameworkElement)window.FindName(id)
            ?? throw new InvalidOperationException(id);
        foreach (var id in new[] { "PaneTape", "PaneApps", "PaneSettings", "QuickPanel" })
        {
            var pane = Find(id);
            pane.Visibility = Visibility.Visible;
            if (id == "QuickPanel") { pane.IsEnabled = true; pane.RenderTransform = Transform.Identity; }
            var count = 0;
            var paneCount = 0;
            foreach (var enabled in id == "PaneTape" ? new[] { true, false } : new[] { true })
            {
                App.Store.Current.Enabled = enabled;
                window.ReloadFromSettings();
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                void Visit(DependencyObject node)
                {
                    if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                    if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                    {
                        count++;
                        if (pane.IsAncestorOf(t)) paneCount++;
                        var problem = Clipped(t);
                        if (problem != null)
                        {
                            issues++;
                            Console.WriteLine($"CLIP-TEXT [{id} enabled={enabled}] {t.Name} {problem}: {t.Text}");
                        }
                    }
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                        Visit(VisualTreeHelper.GetChild(node, i));
                }
                Visit(id == "PaneTape" ? root : pane);
            }
            Console.WriteLine($"TEXT {lang} {formattedSize} {id} checked={count}");
            if (paneCount == 0) throw new InvalidOperationException("Empty pane: " + id);
            pane.Visibility = Visibility.Collapsed;
        }
        if (!CheckHeaders(window, root, size)) issues++;
        if (!CheckSearch(window, root, size)) issues++;
        if (!CheckFooter(window, lang)) issues++;
        if (!CheckTour(window, root, size, lang)) issues++;
        if (!CheckHelp(lang)) issues++;
        if (!CheckWhatsNew(lang)) issues++;
        if (!CheckUpdatesCard(window, root, size, lang)) issues++;
        if (!CheckUpdateWindow(lang)) issues++;
        Console.WriteLine($"TEXT TOTAL problems={issues}");
        return issues == 0 ? 0 : 4;
    }

    /// <summary>
    /// Справка «Как это работает» для конкретной страницы: без прокрутки и лишних кнопок,
    /// схемы и подписи помещаются в окно; внизу только «Показать обучение» и «Понятно».
    /// </summary>
    private static bool CheckHelp(string lang)
    {
        var ok = true;
        var pages = new[]
        {
            (HelpPage.Tape, "TapeHelpPanel"),
            (HelpPage.Apps, "AppsHelpPanel"),
            (HelpPage.Settings, "SettingsHelpPanel")
        };
        foreach (var (page, panelName) in pages)
        {
            var window = new HelpWindow(page);
            var root = (FrameworkElement)window.Content;
            // Окно подстраивает высоту под выбранную страницу: пустых полос сверху и снизу нет.
            var width = window.Width;
            root.Measure(new Size(width, double.PositiveInfinity));
            var height = Math.Ceiling(root.DesiredSize.Height);
            var size = new Size(width, height);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var count = 0;
            var scrolls = 0;
            var buttons = new List<Button>();
            void Visit(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is ScrollViewer) scrolls++;
                if (node is Button button) buttons.Add(button);
                if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                {
                    count++;
                    var problem = Clipped(t);
                    if (problem != null)
                    {
                        ok = false;
                        Console.WriteLine($"CLIP-TEXT [help {lang} {page}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(root);

            var panel = (FrameworkElement)window.FindName(panelName);
            var host = (FrameworkElement)VisualTreeHelper.GetParent(panel);
            var band = host.ActualHeight - panel.DesiredSize.Height;
            var fits = panel.DesiredSize.Height <= host.ActualHeight + 0.5 &&
                       panel.DesiredSize.Width <= host.ActualWidth + 0.5 &&
                       Math.Abs(band) <= 1.0 &&
                       height <= SystemParameters.WorkArea.Height + 0.5;
            var autoHeight = window.SizeToContent == SizeToContent.Height;
            var othersVisible = pages.Where(p => p.Item1 != page)
                .Any(p => ((FrameworkElement)window.FindName(p.Item2)).Visibility == Visibility.Visible);
            var labels = buttons.Select(ButtonLabel).Where(l => l.Length > 0).ToList();
            var buttonsOk = buttons.Count == 3 && labels.Count == 2 &&
                            labels.Any(l => l.Contains(Loc.T("Понятно"), StringComparison.Ordinal)) &&
                            labels.Any(l => l.Contains(Loc.T("Показать обучение"), StringComparison.Ordinal));
            if (scrolls != 0 || !fits || !autoHeight || panel.Visibility != Visibility.Visible ||
                othersVisible || !buttonsOk || count < 10)
            {
                ok = false;
                Console.WriteLine($"HELP FAIL [{lang} {page}] scrolls={scrolls} fits={fits} auto={autoHeight} " +
                                  $"panel={panel.DesiredSize.Height:F0}/{host.ActualHeight:F0} band={band:F1} " +
                                  $"buttons='{string.Join(" | ", labels)}' checked={count}");
            }
            Console.WriteLine($"HELP {lang} {page} {size.Width}x{size.Height} checked={count} " +
                              $"panel={panel.DesiredSize.Height:F0}/{host.ActualHeight:F0} band={band:F1} buttons={labels.Count}+close");
            window.Close();
        }
        return ok;
    }

    private static string ButtonLabel(Button button)
    {
        if (button.Content is string text) return text;
        var parts = new List<string>();
        void Walk(DependencyObject node)
        {
            if (node is TextBlock block) parts.Add(block.Text);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }
        if (button.Content is DependencyObject content) Walk(content);
        return string.Join(" ", parts);
    }

    /// <summary>Встроенное «Что нового»: карточки версий и подписи помещаются в окно.</summary>
    private static bool CheckWhatsNew(string lang)
    {
        var ok = true;
        foreach (var update in new[] { false, true })
        {
            var notes = update ? ReleaseNotes.UpdatesSince("0.4.0", "0.5.0") : ReleaseNotes.All;
            var window = new WhatsNewWindow(notes, "0.5.0", update ? "0.4.0" : null);
            var root = (FrameworkElement)window.Content;
            var size = new Size(window.Width, window.Height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var count = 0;
            var buttons = new List<Button>();
            void Visit(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is Button button) buttons.Add(button);
                if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                {
                    count++;
                    var problem = Clipped(t);
                    if (problem != null)
                    {
                        ok = false;
                        Console.WriteLine($"CLIP-TEXT [whatsnew {lang} update={update}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(root);
            var labels = buttons.Select(ButtonLabel).ToList();
            var icon = window.FindName("WhatsNewIcon") as System.Windows.Shapes.Path;
            var iconOk = icon?.Data != null &&
                         ReferenceEquals(icon.Data, Application.Current.FindResource("IconSparkles"));
            var changeLog = buttons.FirstOrDefault(b => ButtonLabel(b).Contains("Change Log", StringComparison.Ordinal));
            var gotIt = buttons.FirstOrDefault(b => ButtonLabel(b).Contains(Loc.T("Понятно"), StringComparison.Ordinal));
            var gap = changeLog != null && gotIt != null
                ? gotIt.TranslatePoint(new Point(0, 0), root).X -
                  (changeLog.TranslatePoint(new Point(0, 0), root).X + changeLog.ActualWidth)
                : -1;
            var expectedButtons = Feedback.IsAvailable ? 4 : 3;
            var feedbackOk = !Feedback.IsAvailable ||
                             buttons.Any(b => ButtonLabel(b).Contains(Loc.T("Оставить отзыв"), StringComparison.Ordinal));
            var buttonsOk = changeLog != null && gotIt != null && buttons.Count == expectedButtons && gap >= 8 &&
                            feedbackOk &&
                            !labels.Any(l => l.Contains("История на GitHub", StringComparison.Ordinal)) &&
                            !labels.Any(l => l.Contains("GitHub", StringComparison.Ordinal));
            if (!iconOk || !buttonsOk)
            {
                ok = false;
                Console.WriteLine($"WHATSNEW FAIL [{lang} update={update}] icon={iconOk} buttons='{string.Join(" | ", labels)}' gap={gap:F1}");
            }
            Console.WriteLine($"WHATSNEW {lang} update={update} {size.Width}x{size.Height} checked={count} " +
                              $"icon=sparkles change-log-gap={gap:F0} buttons={expectedButtons - 1}");
            if (count < 8)
            {
                Console.WriteLine($"WHATSNEW FAIL [{lang} update={update}] empty content");
                ok = false;
            }
            window.Close();
        }
        return ok;
    }

    /// <summary>Карточка «Обновления» в настройках: оглавление, переключатели, статус и кнопки без обрезки.</summary>
    private static bool CheckUpdatesCard(MainWindow window, FrameworkElement root, Size size, string lang)
    {
        foreach (var id in new[] { "PaneTape", "PaneApps", "QuickPanel" })
            ((FrameworkElement)window.FindName(id)).Visibility = Visibility.Collapsed;
        var settings = (FrameworkElement)window.FindName("PaneSettings");
        settings.Visibility = Visibility.Visible;
        var list = window.FindName("SectionList") as Panel;
        var buttons = list?.Children.OfType<Button>().ToList() ?? new List<Button>();
        var updatesButton = buttons.FirstOrDefault(b => b.Tag as string == "SettingsCardUpdates");
        var card = window.FindName("SettingsCardUpdates") as FrameworkElement;
        var order = buttons.Select(b => b.Tag as string).ToList();
        var uiIndex = order.IndexOf("SettingsCardUi");
        var updatesIndex = order.IndexOf("SettingsCardUpdates");
        var diagnosticsIndex = order.IndexOf("SettingsCardDiagnostics");
        var ok = updatesButton != null && card != null && updatesIndex > uiIndex && updatesIndex < diagnosticsIndex;
        var checkedCount = 0;
        if (ok)
        {
            updatesButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            ok = card!.Visibility == Visibility.Visible;
            var status = window.FindName("UpdateStatusText") as TextBlock;
            var check = window.FindName("UpdateCheckButton") as Button;
            var open = window.FindName("UpdateOpenButton") as Button;
            if (status == null || string.IsNullOrWhiteSpace(status.Text) || check == null || open == null)
            {
                ok = false;
                Console.WriteLine($"UPDATES FAIL [{lang}] missing status/check/open controls");
            }
            if (window.FindName("UpdatesMascot") is DuckMascot)
            {
                ok = false;
                Console.WriteLine($"UPDATES FAIL [{lang}] duck mascot should be removed from the updates card");
            }
            void Visit(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                {
                    checkedCount++;
                    var problem = Clipped(t);
                    if (problem != null)
                    {
                        ok = false;
                        Console.WriteLine($"CLIP-TEXT [updates {lang}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(card);

            // Строка действий: тихая ссылка слева, компактная кнопка проверки справа, без растянутых пилюль.
            Rect InCard(FrameworkElement element)
            {
                var p = element.TranslatePoint(new Point(0, 0), card!);
                return new Rect(p.X, p.Y, element.ActualWidth, element.ActualHeight);
            }
            var changelog = window.FindName("UpdateChangelogButton") as Button;
            var actions = window.FindName("UpdateActionsPanel") as FrameworkElement;
            if (changelog == null || actions == null)
            {
                ok = false;
                Console.WriteLine($"UPDATES FAIL [{lang}] missing changelog/actions controls");
            }
            if (check != null && open != null && changelog != null && actions != null && open.Visibility != Visibility.Visible)
            {
                var checkRect = InCard(check);
                var changelogRect = InCard(changelog);
                var actionsRect = InCard(actions);
                if (actionsRect.Width < card!.ActualWidth - 60 ||
                    checkRect.Width < 100 || checkRect.Width > card.ActualWidth / 2 ||
                    changelogRect.Width < 80 ||
                    checkRect.Height < 28 || checkRect.Height > 48 || changelogRect.Height > 48 ||
                    checkRect.IntersectsWith(changelogRect) ||
                    checkRect.Right > actionsRect.Right + 0.5 || changelogRect.Left < actionsRect.Left - 0.5 ||
                    !actionsRect.Contains(checkRect) || !actionsRect.Contains(changelogRect))
                {
                    ok = false;
                    Console.WriteLine($"UPDATES FAIL [{lang}] action buttons size " +
                                      $"actions={actionsRect.Width:F0} check={checkRect.Width:F0}x{checkRect.Height:F0} " +
                                      $"changelog={changelogRect.Width:F0}x{changelogRect.Height:F0} card={card.ActualWidth:F0}");
                }
            }

            // Состояние доступного обновления: две компактные кнопки в одной строке, без наложений.
            if (open != null && check != null && window.FindName("UpdateOpenButtonText") is TextBlock openText)
            {
                openText.Text = Loc.F("Обновить до {0}", "0.7.0");
                open.Visibility = Visibility.Visible;
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                Visit(card);
                var openRect = InCard(open);
                var checkRect = InCard(check);
                var inside = openRect.Left >= -0.5 && openRect.Top >= -0.5 &&
                             openRect.Right <= card!.ActualWidth + 0.5 && openRect.Bottom <= card.ActualHeight + 0.5 &&
                             checkRect.Left >= -0.5 && checkRect.Top >= -0.5 &&
                             checkRect.Right <= card.ActualWidth + 0.5 && checkRect.Bottom <= card.ActualHeight + 0.5;
                if (!inside || openRect.IntersectsWith(checkRect) || openRect.Width < 100 || checkRect.Width < 100 ||
                    openRect.Height < 28 || openRect.Height > 48 || checkRect.Height > 48 ||
                    openRect.Left < checkRect.Right - 0.5 ||
                    openRect.Width > card.ActualWidth - 120 || checkRect.Width > card.ActualWidth - 120)
                {
                    ok = false;
                    Console.WriteLine($"UPDATES FAIL [{lang}] action buttons inside={inside} " +
                                      $"open={openRect.Width:F0}x{openRect.Height:F0} check={checkRect.Width:F0}x{checkRect.Height:F0}");
                }
            }
            // Узкое окно (как на экране 1366x768 с масштабом 125%): правая колонка не должна
            // выдавливать статус в нулевую ширину и растягивать карточку на всю высоту.
            if (open != null) open.Visibility = Visibility.Collapsed;
            var narrow = new Size(Math.Min(size.Width, 1092), Math.Min(size.Height, 614));
            root.Measure(narrow);
            root.Arrange(new Rect(narrow));
            root.UpdateLayout();
            var scroll = (ScrollViewer)window.FindName("SettingsScroll");
            var rows = (FrameworkElement)window.FindName("UpdateRows");
            var versionText = (TextBlock)window.FindName("UpdateCurrentVersionText");
            var rowsRect = InCard(rows);
            var versionRect = InCard(versionText);
            var statusRect = InCard(status!);
            var switchesInside = true;
            void CheckSwitches(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is CheckBox box)
                {
                    var rect = InCard(box);
                    if (rect.Left < 0 || rect.Right > card!.ActualWidth + 0.5 ||
                        rect.Top < 0 || rect.Bottom > card.ActualHeight + 0.5)
                        switchesInside = false;
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    CheckSwitches(VisualTreeHelper.GetChild(node, i));
            }
            CheckSwitches(rows);
            var contentHeight = card!.DesiredSize.Height - card.Margin.Top - card.Margin.Bottom;
            var narrowOk = card.Visibility == Visibility.Visible &&
                           Math.Abs(card.ActualHeight - contentHeight) <= 1.5 &&
                           card.ActualHeight < scroll.ViewportHeight &&
                           card.ActualHeight < 400 &&
                           versionRect.Width > 40 && statusRect.Width > 40 && statusRect.Height < 100 &&
                           rowsRect.Right <= card.ActualWidth - 8 && switchesInside;
            if (!narrowOk)
            {
                ok = false;
                Console.WriteLine($"UPDATES FAIL [{lang}] narrow card={card.ActualWidth:F0}x{card.ActualHeight:F0} " +
                                  $"content={contentHeight:F0} viewport={scroll.ViewportHeight:F0} " +
                                  $"version={versionRect.Width:F0}x{versionRect.Height:F0} " +
                                  $"status={statusRect.Width:F0}x{statusRect.Height:F0} " +
                                  $"rowsRight={rowsRect.Right:F0}/{card.ActualWidth:F0} switchesInside={switchesInside}");
            }
            if (buttons.FirstOrDefault(b => b.Tag as string == "SettingsCardDuck") is Button first)
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
        if (checkedCount < 5) ok = false;
        var linkBlock = new TextBlock();
        LogLink.SetText(linkBlock, Loc.T("Не удалось проверить обновления. Подробности записаны в duck.log."));
        var logLinks = linkBlock.Inlines.OfType<Hyperlink>()
            .Where(h => h.Inlines.OfType<Run>().Any(r => r.Text == "duck.log")).Count();
        if (logLinks != 1)
        {
            ok = false;
            Console.WriteLine($"UPDATES FAIL [{lang}] duck.log link={logLinks}");
        }
        Console.WriteLine(ok
            ? $"UPDATES [{lang}] card=ok order={updatesIndex} checked={checkedCount}"
            : $"UPDATES FAIL [{lang}] order={uiIndex}/{updatesIndex}/{diagnosticsIndex} checked={checkedCount}");
        return ok;
    }

    /// <summary>Окно обновления: заметки, размер и кнопки помещаются в окно в установленном и portable-режимах.</summary>
    private static bool CheckUpdateWindow(string lang)
    {
        var ok = true;
        var temp = Directory.CreateTempSubdirectory("ducktape-update-layout-");
        try
        {
            var installedDir = Path.Combine(temp.FullName, "installed");
            var portableDir = Path.Combine(temp.FullName, "portable");
            var managedDir = Path.Combine(temp.FullName, "managed");
            Directory.CreateDirectory(installedDir);
            Directory.CreateDirectory(portableDir);
            Directory.CreateDirectory(managedDir);
            var installedExe = Path.Combine(installedDir, "DuckTape.exe");
            var portableExe = Path.Combine(portableDir, "DuckTape.exe");
            var managedExe = Path.Combine(managedDir, "DuckTape.exe");
            File.WriteAllBytes(installedExe, Array.Empty<byte>());
            File.WriteAllBytes(portableExe, Array.Empty<byte>());
            File.WriteAllBytes(managedExe, Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(installedDir, UpdateInstaller.UninstallerName), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(managedDir, UpdateInstaller.UninstallerName), Array.Empty<byte>());
            File.WriteAllText(Path.Combine(managedDir, UpdateInstaller.ManagedMarkerName), "scoop");

            var payload = new byte[12345];
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
            var note = ReleaseNotes.All.First(n => n.Version == "0.7.0");
            var notes = note.Points.Select(Loc.T).ToList();
            var manifest = new UpdateManifest
            {
                Schema = UpdateFeed.CurrentSchema,
                Version = "0.6.0",
                PublishedAt = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero),
                Channel = UpdateFeed.Channel,
                Notes = new UpdateNotes { Ru = notes, En = notes },
                Setup = new UpdateSetup
                {
                    Url = "https://github.com/Huivsky/DuckTape/releases/download/v0.6.0/DuckTape-Setup.exe",
                    Size = payload.Length,
                    Sha256 = sha
                }
            };

            foreach (var mode in new[] { "installed", "portable", "managed" })
            {
                using var service = new UpdateService("0.5.0",
                    mode == "installed" ? installedExe : mode == "portable" ? portableExe : managedExe,
                    "https://updates.test/update.json", Path.Combine(temp.FullName, "updates"));
                var window = new UpdateWindow(manifest, service);
                var root = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var count = 0;
                var buttons = new List<Button>();
                void Visit(DependencyObject node)
                {
                    if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                    if (node is Button button) buttons.Add(button);
                    if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                    {
                        count++;
                        var problem = Clipped(t);
                        if (problem != null)
                        {
                            ok = false;
                            Console.WriteLine($"CLIP-TEXT [updatewindow {lang} {mode}] {t.Name} {problem}: {t.Text}");
                        }
                    }
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                        Visit(VisualTreeHelper.GetChild(node, i));
                }
                Visit(root);

                var portableNote = window.FindName("PortableNote") as FrameworkElement;
                var autoRow = window.FindName("AutoInstallRow") as FrameworkElement;
                var actionButton = window.FindName("ActionButton") as FrameworkElement;
                var noteText = window.FindName("PortableNoteText") as TextBlock;
                var mascot = window.FindName("UpdateMascot") as DuckMascot;
                var mascotOk = mascot != null && mascot.Visibility == Visibility.Visible;
                // В установленном режиме заметки текущей версии видны целиком, без прокрутки.
                var notesScroll = window.FindName("NotesScroll") as ScrollViewer;
                var notesFit = mode != "installed" || notesScroll == null ||
                               notesScroll.ExtentHeight <= notesScroll.ViewportHeight + 0.5;
                var modeOk = mode == "installed"
                    ? portableNote?.Visibility == Visibility.Collapsed && autoRow?.Visibility == Visibility.Visible &&
                      actionButton?.Visibility == Visibility.Visible
                    : mode == "portable"
                        ? portableNote?.Visibility == Visibility.Visible && autoRow?.Visibility == Visibility.Collapsed &&
                          actionButton?.Visibility == Visibility.Visible
                        : portableNote?.Visibility == Visibility.Visible && autoRow?.Visibility == Visibility.Collapsed &&
                          actionButton?.Visibility == Visibility.Collapsed &&
                          noteText != null && noteText.Text.Contains("scoop update ducktape");
                var outOfBounds = buttons.Any(b =>
                {
                    var p = b.TranslatePoint(new Point(0, 0), root);
                    return p.X < -0.5 || p.Y < -0.5 ||
                           p.X + b.ActualWidth > root.ActualWidth + 0.5 ||
                           p.Y + b.ActualHeight > root.ActualHeight + 0.5;
                });
                var overlap = false;
                for (var i = 0; i < buttons.Count && !overlap; i++)
                {
                    var a = buttons[i].TranslatePoint(new Point(0, 0), root);
                    var rectA = new Rect(a.X, a.Y, buttons[i].ActualWidth, buttons[i].ActualHeight);
                    for (var j = i + 1; j < buttons.Count; j++)
                    {
                        var b = buttons[j].TranslatePoint(new Point(0, 0), root);
                        var rectB = new Rect(b.X, b.Y, buttons[j].ActualWidth, buttons[j].ActualHeight);
                        if (rectA.IntersectsWith(rectB))
                        {
                            overlap = true;
                            break;
                        }
                    }
                }
                if (!modeOk || !mascotOk || !notesFit || outOfBounds || overlap || count < 8)
                {
                    ok = false;
                    Console.WriteLine($"UPDATEWINDOW FAIL [{lang} {mode}] mode={modeOk} mascot={mascotOk} notes-fit={notesFit} " +
                                      $"bounds={outOfBounds} overlap={overlap} checked={count} buttons=" +
                                      string.Join(" | ", buttons.Select(ButtonLabel)));
                }
                Console.WriteLine($"UPDATEWINDOW {lang} {mode} {size.Width}x{size.Height} checked={count} " +
                                  $"buttons={buttons.Count} mode-ok={modeOk} mascot={mascotOk} notes-fit={notesFit}");
                window.Close();
            }
        }
        finally
        {
            try { temp.Delete(true); } catch { }
        }
        return ok;
    }

    /// <summary>
    /// Интерактивное обучение: приветствие с двумя ровными кнопками без выбора языка, шаги разделов
    /// появляются только после открытия вкладки, действие продвигает только совпавший шаг,
    /// «Пропустить» снимает один шаг, после раздела утка просит открыть следующую вкладку и не даёт
    /// пропустить этот переход, «Я уже проходил обучение» есть только в начале, а вне выреза и карточки ввод заблокирован.
    /// </summary>
    private static bool CheckTour(MainWindow window, FrameworkElement root, Size size, string lang)
    {
        var ok = true;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var start = typeof(MainWindow).GetMethod("StartTour", flags)
            ?? throw new InvalidOperationException("StartTour not found");
        var replay = typeof(MainWindow).GetMethod("StartTourFromHelp", flags)
            ?? throw new InvalidOperationException("StartTourFromHelp not found");
        var end = typeof(MainWindow).GetMethod("EndTour", flags)
            ?? throw new InvalidOperationException("EndTour not found");
        var layout = typeof(MainWindow).GetMethod("LayoutTour", flags)
            ?? throw new InvalidOperationException("LayoutTour not found");
        var action = typeof(MainWindow).GetMethod("TourActionPerformed", flags)
            ?? throw new InvalidOperationException("TourActionPerformed not found");
        var runPicker = typeof(MainWindow).GetMethod("RunTourPickerAction", flags)
            ?? throw new InvalidOperationException("RunTourPickerAction not found");
        var finishCheck = typeof(MainWindow).GetMethod("FinishTourCheck", flags)
            ?? throw new InvalidOperationException("FinishTourCheck not found");
        var allowed = typeof(MainWindow).GetMethod("IsTourAllowedElement", flags)
            ?? throw new InvalidOperationException("IsTourAllowedElement not found");
        var focusGuard = typeof(MainWindow).GetMethod("Tour_PreviewGotKeyboardFocus", flags)
            ?? throw new InvalidOperationException("Tour_PreviewGotKeyboardFocus not found");
        var mouseDown = typeof(MainWindow).GetMethod("Tour_PreviewMouseDown", flags)
            ?? throw new InvalidOperationException("Tour_PreviewMouseDown not found");

        var layer = (FrameworkElement)window.FindName("TourLayer");
        var callout = (FrameworkElement)window.FindName("TourCallout");
        var calloutHost = (FrameworkElement)window.FindName("TourCalloutHost");
        var shadow = window.FindName("TourCalloutShadow") as Border;
        var frame = (FrameworkElement)window.FindName("TourFrame");
        var dim = (System.Windows.Shapes.Path)window.FindName("TourDim");
        var title = (TextBlock)window.FindName("TourTitle");
        var body = (TextBlock)window.FindName("TourBody");
        var next = (Button)window.FindName("TourNext");
        var skip = (Button)window.FindName("TourSkip");
        var allDone = (Button)window.FindName("TourAllDone");
        var checkRow = (FrameworkElement)window.FindName("TourCheckRow");
        var footer = window.FindName("TourFooter") as FrameworkElement;
        var navTape = window.FindName("NavTape") as FrameworkElement;
        var navApps = window.FindName("NavApps") as FrameworkElement;
        var navSettings = window.FindName("NavSettings") as FrameworkElement;
        var masterSwitch = window.FindName("MasterSwitch") as FrameworkElement;
        var mascotCard = window.FindName("MascotCard") as Border;
        var mascotScene = window.FindName("MascotScene") as Grid;
        var mascotCanvas = window.FindName("MascotCanvas") as Canvas;
        var mascotOverlay = window.FindName("MascotOverlay") as Canvas;
        var mascotInfo = window.FindName("MascotInfoCard") as Border;
        var mascotHost = window.FindName("TourMascotHost") as Grid;
        var waterClip = window.FindName("WaterClip") as Canvas;
        var water1 = window.FindName("WaterPath1") as System.Windows.Shapes.Path;
        var water2 = window.FindName("WaterPath2") as System.Windows.Shapes.Path;
        var tail = window.FindName("TourCalloutTail") as FrameworkElement;
        var tailLayer = window.FindName("TourCalloutTailLayer") as Canvas;
        var gaze = window.FindName("MascotGaze") as TranslateTransform;
        var eyeBlink = window.FindName("MascotEyeBlink") as ScaleTransform;
        var beakOpen = window.FindName("MascotBeakOpen") as RotateTransform;
        var wingRotate = window.FindName("MascotWingRotate") as RotateTransform;
        var crestRotate = window.FindName("MascotCrestRotate") as RotateTransform;
        var waterShift = window.FindName("WaterShift") as TranslateTransform;
        var waterShift2 = window.FindName("WaterShift2") as TranslateTransform;
        if (window.FindName("TourMascotFrame") != null || window.FindName("TourMascotDuck") != null ||
            window.FindName("TourMascotWater") != null)
            Fail("tour still draws a separate mascot copy instead of the real one");

        bool IsAllowed(DependencyObject? node) => allowed.Invoke(window, new object?[] { node }) is true;

        Run? FindRun(DependencyObject node)
        {
            if (node is Run run) return run;
            if (node is TextBlock block && block.Inlines.FirstInline is Run first) return first;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var found = FindRun(VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            return null;
        }

        bool CheckTextClick(string label, FrameworkElement container, bool expectedAllowed)
        {
            var run = FindRun(container);
            if (run == null)
            {
                Fail($"{label} has no text Run to test a real click source");
                return false;
            }
            try
            {
                if (IsAllowed(run) != expectedAllowed)
                    Fail($"{label} text Run allowed={!expectedAllowed}");
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseDownEvent
                };
                typeof(RoutedEventArgs).GetField("_originalSource", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(args, run);
                mouseDown.Invoke(window, new object[] { window, args });
                if (args.Handled == expectedAllowed) Fail($"{label} text Run click blocked={expectedAllowed}");
            }
            catch (Exception ex)
            {
                Fail($"{label} text Run click throws {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            return true;
        }

        void CheckFocusDenied(string label, DependencyObject denied, DependencyObject? permitted)
        {
            var blocked = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, null, (IInputElement)denied)
            {
                RoutedEvent = Keyboard.PreviewGotKeyboardFocusEvent
            };
            focusGuard.Invoke(window, new object[] { window, blocked });
            if (!blocked.Handled) Fail(label + " focus outside the frame is not blocked");
            if (permitted != null)
            {
                var accepted = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, null, (IInputElement)permitted)
                {
                    RoutedEvent = Keyboard.PreviewGotKeyboardFocusEvent
                };
                focusGuard.Invoke(window, new object[] { window, accepted });
                if (accepted.Handled) Fail(label + " focus on the allowed element is blocked");
            }
        }

        void Arrange()
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            // Повторная укладка после прокрутки выбранного раздела, как в реальном окне.
            layout.Invoke(window, null);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }

        void Fail(string message)
        {
            ok = false;
            Console.WriteLine($"TOUR FAIL [{lang} {message}]");
        }

        void CheckCard(string label, int minTexts)
        {
            if (layer.Visibility != Visibility.Visible)
            {
                Fail(label + " layer hidden");
                return;
            }
            var pos = callout.TranslatePoint(new Point(0, 0), root);
            if (pos.X < -0.5 || pos.Y < -0.5 ||
                pos.X + callout.ActualWidth > size.Width + 0.5 ||
                pos.Y + callout.ActualHeight > size.Height + 0.5)
            {
                Fail($"{label} callout outside window at {pos.X:F1},{pos.Y:F1} " +
                     $"size {callout.ActualWidth:F1}x{callout.ActualHeight:F1}");
            }

            var count = 0;
            void Visit(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                {
                    count++;
                    var problem = Clipped(t);
                    if (problem != null) Fail($"clip {label} {t.Name} {problem}: {t.Text}");
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(layer);
            Console.WriteLine($"TOUR {lang} {size.Width}x{size.Height} {label} checked={count} " +
                              $"callout={callout.ActualWidth:F0}x{callout.ActualHeight:F0}");
            if (count < minTexts) Fail(label + " empty card");
            if (mascotCard == null || mascotScene == null || mascotCanvas == null || mascotOverlay == null ||
                mascotHost == null || waterClip == null || water1 == null || water2 == null ||
                tail == null || tailLayer == null || gaze == null || eyeBlink == null || beakOpen == null ||
                wingRotate == null || crestRotate == null || waterShift == null || waterShift2 == null)
            {
                Fail(label + " real mascot parts missing");
                return;
            }
            var largeMode = label is "welcome" or "replay-welcome";
            var inCard = callout.IsAncestorOf(mascotCard);
            if (largeMode)
            {
                if (!inCard || !mascotHost.IsAncestorOf(mascotCard) || mascotHost.Visibility != Visibility.Visible)
                    Fail(label + " real mascot is not in the welcome card");
                if (mascotInfo != null && mascotInfo.Visibility != Visibility.Collapsed)
                    Fail(label + " status plate covers the water on the welcome card");
            }
            else
            {
                if (inCard || !ReferenceEquals(mascotCard.Parent, layer))
                    Fail(label + " real mascot is not in its corner above the dim");
                if (mascotInfo == null || mascotInfo.Visibility != Visibility.Visible)
                    Fail(label + " corner mascot lost its status plate");
                if (mascotCard.IsHitTestVisible)
                    Fail(label + " corner mascot intercepts clicks during a step");
                var mascotPos = mascotCard.TranslatePoint(new Point(0, 0), layer);
                var mascotRect = new Rect(mascotPos.X, mascotPos.Y, mascotCard.ActualWidth, mascotCard.ActualHeight);
                if (mascotRect.Left > 40 || mascotRect.Bottom < layer.ActualHeight - 80)
                    Fail($"{label} mascot is not in the bottom-left corner: {mascotRect}");
                var cardPos = calloutHost!.TranslatePoint(new Point(0, 0), layer);
                var cardRect = new Rect(cardPos.X, cardPos.Y, calloutHost.ActualWidth, calloutHost.ActualHeight);
                if (!Rect.Intersect(mascotRect, cardRect).IsEmpty)
                    Fail($"{label} callout covers the corner mascot: mascot={mascotRect} card={cardRect}");
            }
            if (mascotScene.Height != 152)
                Fail($"{label} real mascot scene height={mascotScene.Height:F1}");
            if (mascotScene.Clip is not RectangleGeometry { RadiusX: 12 })
                Fail(label + " real mascot scene is not clipped to the rounded frame");
            if (mascotCanvas.Parent != mascotScene)
                Fail(label + " duck canvas is not the real one from the corner");
            var duckIndex = mascotScene.Children.IndexOf(mascotCanvas);
            var waterIndex = mascotScene.Children.IndexOf(waterClip);
            if (duckIndex < 0 || waterIndex < 0 || duckIndex > waterIndex)
                Fail(label + " water is not drawn in front of the duck");
            if (water1.Parent != waterClip || water2.Parent != waterClip)
                Fail(label + " water waves are not in the clipped water layer");
            if (Math.Abs(mascotCanvas.Margin.Left - 16) > 0.5 || Math.Abs(mascotCanvas.Margin.Top - 30) > 0.5)
                Fail($"{label} duck canvas moved: {mascotCanvas.Margin}");
            // Утка утоплена по пояс: тело (низ 66 в Canvas на 30) уходит ниже линии воды (81).
            var waterLine = water1.Margin.Top + 6;
            if (Math.Abs(waterLine - 81) > 1.0 || Math.Abs(water2.Margin.Top - 82) > 1.0)
                Fail($"{label} water surface changed: {waterLine:F1} / {water2.Margin.Top:F1}");
            if (30 + 66 <= waterLine + 4)
                Fail($"{label} duck is not submerged as deep as the corner mascot");
            if (water1.Height < 70 || water2.Height < 22)
                Fail($"{label} water lacks depth: {water1.Height:F1} / {water2.Height:F1}");
            if (water1.Width < mascotScene.ActualWidth || water2.Width < mascotScene.ActualWidth)
                Fail($"{label} waves do not span the scene width");
            if (!mascotOverlay.IsDescendantOf(mascotScene) || mascotOverlay.ActualWidth <= 0)
                Fail(label + " bubbles and ripples are missing from the real scene");
            if (waterShift.X > 0.01 || waterShift2.X > 0.01)
                Fail($"{label} water shifted the wrong way: {waterShift.X:F1},{waterShift2.X:F1}");
            if (largeMode && !IsAllowed(mascotCanvas))
                Fail(label + " welcome mascot is not part of the allowed card");
            if (largeMode && tail.Visibility != Visibility.Collapsed)
                Fail(label + " speech tail visible on a centered card");
        }

        void CheckTarget(string label, string? targetName)
        {
            if (!dim.IsHitTestVisible) Fail(label + " dim does not intercept input");
            if (dim.Data == null) Fail(label + " dim geometry missing");
            if (targetName == null)
            {
                if (frame.Opacity > 0.01) Fail(label + " frame visible on a centered card");
                if (dim.Data is not RectangleGeometry rectangle || !rectangle.FillContains(new Point(5, 5)))
                    Fail(label + " dim is not a full-window blocker on a centered card");
                if (IsAllowed(navTape) || IsAllowed(navApps) || (navSettings != null && IsAllowed(navSettings)) ||
                    !IsAllowed(callout) || !IsAllowed(next))
                    Fail(label + " centered card allows only the card");
                CheckFocusDenied(label, navTape!, next);
                return;
            }

            if (window.FindName(targetName) is not FrameworkElement target ||
                target.Visibility != Visibility.Visible || target.ActualWidth <= 0 || target.ActualHeight <= 0)
            {
                Fail($"{label} target {targetName} is not visible");
                return;
            }
            var origin = target.TranslatePoint(new Point(0, 0), layer);
            var framePos = frame.TranslatePoint(new Point(0, 0), layer);
            var layerSize = new Size(layer.ActualWidth, layer.ActualHeight);
            var layerRect = new Rect(0, 0, layerSize.Width, layerSize.Height);
            var targetRect = new Rect(origin.X, origin.Y, target.ActualWidth, target.ActualHeight);
            var visible = Rect.Intersect(targetRect, layerRect);

            // Видимая область прокрутки: рамка не должна заходить на заголовок и футер.
            Rect? viewport = null;
            for (DependencyObject? node = VisualTreeHelper.GetParent(target);
                 node != null && !ReferenceEquals(node, layer);
                 node = VisualTreeHelper.GetParent(node))
            {
                if (node is ScrollViewer scroll && scroll.ActualWidth > 0 && scroll.ActualHeight > 0)
                {
                    var p = scroll.TranslatePoint(new Point(0, 0), layer);
                    viewport = new Rect(p.X, p.Y, scroll.ActualWidth, scroll.ActualHeight);
                    break;
                }
            }
            if (viewport is Rect clip)
            {
                visible.Intersect(clip);
                var frameRectClip = new Rect(framePos.X, framePos.Y, frame.ActualWidth, frame.ActualHeight);
                if (frameRectClip.Left < layerRect.Left - 0.6 || frameRectClip.Right > layerRect.Right + 0.6 ||
                    frameRectClip.Top < clip.Top - 0.6 || frameRectClip.Bottom > clip.Bottom + 0.6)
                {
                    Fail($"{label} frame leaves the scroll viewport vertically or the window horizontally: frame={frameRectClip} viewport={clip}");
                }
            }

            var inside = framePos.X <= visible.Left + 0.5 && framePos.Y <= visible.Top + 0.5 &&
                         framePos.X + frame.ActualWidth >= visible.Right - 0.5 &&
                         framePos.Y + frame.ActualHeight >= visible.Bottom - 0.5;
            if (frame.Opacity < 0.5 || !inside)
            {
                Fail($"{label} frame {framePos.X:F1},{framePos.Y:F1} " +
                     $"{frame.ActualWidth:F1}x{frame.ActualHeight:F1} does not cover {targetName} " +
                     $"at {origin.X:F1},{origin.Y:F1} {target.ActualWidth:F1}x{target.ActualHeight:F1}");
            }
            var frameRectAll = new Rect(framePos.X, framePos.Y, frame.ActualWidth, frame.ActualHeight);
            // Зазор у рамки одинаковый со всех сторон, где её не режет прокрутка.
            const double pad = 6;
            if (Math.Abs(visible.Left - targetRect.Left) < 0.5 && frameRectAll.Left > targetRect.Left - pad + 0.6)
                Fail($"{label} frame has no left padding: frame={frameRectAll.Left:F1} target={targetRect.Left:F1}");
            if (Math.Abs(visible.Right - targetRect.Right) < 0.5 && frameRectAll.Right < targetRect.Right + pad - 0.6)
                Fail($"{label} frame has no right padding: frame={frameRectAll.Right:F1} target={targetRect.Right:F1}");
            if (targetName == "SettingsCardDuck" && window.FindName("FooterText") is FrameworkElement footer)
            {
                var footerPos = footer.TranslatePoint(new Point(0, 0), layer);
                var footerRect = new Rect(footerPos.X, footerPos.Y, footer.ActualWidth, footer.ActualHeight);
                var frameRect = new Rect(framePos.X, framePos.Y, frame.ActualWidth, frame.ActualHeight);
                if (Rect.Intersect(frameRect, footerRect) is { IsEmpty: false })
                    Fail($"{label} settings frame overlaps footer: frame={frameRect} footer={footerRect}");
                if (frameRect.Bottom > footerRect.Top + 0.5)
                    Fail($"{label} settings frame goes below the scrolling area: frame={frameRect} footer={footerRect}");
            }
            if (dim.Data is not CombinedGeometry)
            {
                Fail($"{label} dim has no hole for {targetName}");
                return;
            }
            var holePoint = visible.IsEmpty ? new Point(-1, -1) : new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2);
            if (visible.IsEmpty || dim.Data.FillContains(holePoint))
                Fail($"{label} hole does not pass input to {targetName} point={holePoint} visible={visible} " +
                     $"target={targetRect} viewport={viewport} fills={dim.Data.FillContains(holePoint)}");
            if (!dim.Data.FillContains(new Point(3, layerSize.Height - 3)))
                Fail($"{label} dim does not block outside the hole");
            if (!IsAllowed(target) || !IsAllowed(callout) ||
                (masterSwitch != null && !ReferenceEquals(masterSwitch, target) && IsAllowed(masterSwitch)) ||
                (navTape != null && !ReferenceEquals(navTape, target) && IsAllowed(navTape)) ||
                (navApps != null && !ReferenceEquals(navApps, target) && IsAllowed(navApps)) ||
                (navSettings != null && !ReferenceEquals(navSettings, target) && IsAllowed(navSettings)))
                Fail(label + " interaction is not limited to the target and card");
            var deniedNav = ReferenceEquals(target, navApps) ? navTape : navApps;
            if (deniedNav != null) CheckFocusDenied(label, deniedNav, target);

            // Карточка обучения не перекрывает кликабельные элементы текущего шага в рамке.
            var cardPos = calloutHost!.TranslatePoint(new Point(0, 0), layer);
            var cardRect = new Rect(cardPos.X, cardPos.Y, calloutHost.ActualWidth, calloutHost.ActualHeight);
            var holeRect = new Rect(framePos.X, framePos.Y, frame.ActualWidth, frame.ActualHeight);
            var cardOverFrame = !Rect.Intersect(cardRect, holeRect).IsEmpty;
            if (tail != null)
            {
                if (cardOverFrame && tail.Visibility != Visibility.Collapsed)
                    Fail(label + " speech tail visible on a fallback card over the frame");
                if (!cardOverFrame)
                {
                    if (tail.Visibility != Visibility.Visible)
                        Fail(label + " speech tail hidden while the card is outside the frame");
                    else
                    {
                        var tailCenter = tail.TranslatePoint(new Point(tail.ActualWidth / 2, tail.ActualHeight / 2), layer);
                        var cardCenter = new Point(cardRect.X + cardRect.Width / 2, cardRect.Y + cardRect.Height / 2);
                        var holeCenter = new Point(holeRect.X + holeRect.Width / 2, holeRect.Y + holeRect.Height / 2);
                        var dx = holeCenter.X - cardCenter.X;
                        var dy = holeCenter.Y - cardCenter.Y;
                        var tx = tailCenter.X - cardCenter.X;
                        var ty = tailCenter.Y - cardCenter.Y;
                        var len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy) * Math.Sqrt(tx * tx + ty * ty));
                        if ((dx * tx + dy * ty) / len < 0.2)
                        {
                            Fail($"{label} speech tail does not point toward the frame: card={cardRect} " +
                                 $"frame={holeRect} tail={tailCenter.X:F1},{tailCenter.Y:F1}");
                        }
                    }
                }
            }
            if (gaze != null && mascotCard != null)
            {
                // Взгляд настоящей утки из угла идёт к рамке относительно её собственного положения.
                var duckPos = mascotCard.TranslatePoint(new Point(0, 0), layer);
                var duckCx = duckPos.X + mascotCard.ActualWidth / 2;
                var duckCy = duckPos.Y + mascotCard.ActualHeight / 2;
                var dx = (holeRect.X + holeRect.Width / 2) - duckCx;
                var dy = (holeRect.Y + holeRect.Height / 2) - duckCy;
                if (dx > 120 && gaze.X <= 0.05) Fail($"{label} duck does not look right: {gaze.X:F2}");
                if (dx < -120 && gaze.X >= -0.05) Fail($"{label} duck does not look left: {gaze.X:F2}");
                if (dy > 120 && gaze.Y <= 0.05) Fail($"{label} duck does not look down: {gaze.Y:F2}");
                if (dy < -120 && gaze.Y >= -0.05) Fail($"{label} duck does not look up: {gaze.Y:F2}");
            }
            void CheckObstacles(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                var clickable = node is UIElement c && c.IsEnabled && c.IsHitTestVisible &&
                    (node is System.Windows.Controls.Primitives.ButtonBase or Slider or ComboBox or
                     System.Windows.Controls.Primitives.TextBoxBase ||
                     node is WaveformView { ThresholdDraggable: true });
                if (clickable)
                {
                    if (node is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
                    {
                        var p = fe.TranslatePoint(new Point(0, 0), layer);
                        var r = new Rect(p.X, p.Y, fe.ActualWidth, fe.ActualHeight);
                        if (!Rect.Intersect(r, visible).IsEmpty && !Rect.Intersect(r, cardRect).IsEmpty)
                            Fail($"{label} callout covers clickable {fe.GetType().Name} '{fe.Name}' at {r}");
                    }
                    return;
                }
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    CheckObstacles(VisualTreeHelper.GetChild(node, i));
            }
            CheckObstacles(target);
        }

        void CheckTitle(string label, string expected)
        {
            if (title.Text != Loc.T(expected)) Fail($"{label} title '{title.Text}' != '{Loc.T(expected)}'");
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Язык обучения берётся из установщика и системы: переключателя в карточке нет,
        // а тень вынесена на отдельный слой, чтобы не мылить текст.
        if (window.FindName("TourLangRow") != null || window.FindName("TourLangRu") != null ||
            window.FindName("TourLangEn") != null)
            Fail("tour language selector is still present");
        if (calloutHost == null || shadow == null) Fail("callout shadow layer missing");
        if (callout.Effect != null) Fail("callout has a rasterizing effect over the text");
        if (shadow?.Effect is not System.Windows.Media.Effects.DropShadowEffect)
            Fail("callout shadow is not a separate shadow layer");

        // Стартовая карточка: две ровные кнопки друг под другом, без выбора языка и раздела.
        window.OpenTapeTab();
        Arrange();
        App.Store.Current.OnboardingCompleted = false;
        App.Store.Current.OnboardingStep = 0;
        start.Invoke(window, new object[] { false });
        Arrange();
        CheckTitle("welcome", OnboardingTour.Welcome.Title);
        CheckCard("welcome", 3);
        CheckTarget("welcome", null);
        // Клик по самой надписи кнопки приходит как Run (ContentElement), а не Visual:
        // внутри карточки он должен проходить, а вне неё — блокироваться, но не падать.
        CheckTextClick("welcome button text", next, expectedAllowed: true);
        if (navSettings != null) CheckTextClick("welcome sidebar label", navSettings, expectedAllowed: false);
        if (allDone.Visibility != Visibility.Visible) Fail("welcome all-done button hidden");
        if (next.Visibility != Visibility.Visible || (next.Content as string) != Loc.T("Начать обучение"))
            Fail("welcome start button missing");
        if (skip.Visibility != Visibility.Collapsed || checkRow.Visibility != Visibility.Collapsed)
            Fail("welcome shows step buttons");
        var nextPos = next.TranslatePoint(new Point(0, 0), root);
        var allPos = allDone.TranslatePoint(new Point(0, 0), root);
        if (Math.Abs(next.ActualWidth - allDone.ActualWidth) > 0.6 ||
            Math.Abs(nextPos.X - allPos.X) > 0.6 ||
            nextPos.Y + next.ActualHeight > allPos.Y + 0.6)
        {
            Fail($"welcome buttons are not an even stack: next={nextPos.X:F1},{nextPos.Y:F1} {next.ActualWidth:F1} " +
                 $"all={allPos.X:F1},{allPos.Y:F1} {allDone.ActualWidth:F1}");
        }

        // «Начать обучение» сразу открывает шаги текущей вкладки («Лента»).
        Click(next);
        Arrange();
        var tape = OnboardingTour.CategoryForPane(OnboardingTour.PaneTape)
            ?? throw new InvalidOperationException("Tape category not found");
        CheckTitle("tape-0", tape.Steps[0].Title);
        CheckCard("tape-0", 3);
        CheckTarget("tape-0", tape.Steps[0].Target);
        if (skip.Visibility != Visibility.Visible || next.Visibility != Visibility.Collapsed ||
            allDone.Visibility != Visibility.Collapsed)
            Fail("tape step shows wrong buttons");

        action.Invoke(window, new object[] { TourAction.OpenHelp });
        Arrange();
        CheckTitle("tape-0 wrong-action", tape.Steps[0].Title);

        var master = (CheckBox)window.FindName("MasterSwitch");
        master.IsChecked = !(master.IsChecked == true);
        Arrange();
        CheckTitle("tape-1", tape.Steps[1].Title);
        CheckCard("tape-1", 3);
        CheckTarget("tape-1", tape.Steps[1].Target);

        action.Invoke(window, new object[] { TourAction.OpenSources });
        Arrange();
        CheckTitle("tape-1 wrong-action", tape.Steps[1].Title);

        var fader = (Slider)window.FindName("DuckFaderSlider");
        fader.Value = Math.Abs(fader.Value - 37) > 0.5 ? 37 : 63;
        Arrange();
        // Раздел пройден: утка просит перейти на следующую вкладку, остальное заблокировано, «Пропустить» нет.
        var apps = OnboardingTour.CategoryForPane(OnboardingTour.PaneApps)
            ?? throw new InvalidOperationException("Apps category not found");
        if (layer.Visibility != Visibility.Visible) Fail("next-section prompt hidden after finishing tape");
        CheckTitle("tape-next", "Продолжим обучение");
        CheckCard("tape-next", 3);
        CheckTarget("tape-next", "NavApps");
        if (body.Text != Loc.F("На этой вкладке мы всё разобрали. Нажмите «{0}» в меню слева, чтобы продолжить обучение: там нас ждут новые шаги.", Loc.T(apps.Title)))
            Fail($"next-section body '{body.Text}'");
        if (skip.Visibility != Visibility.Collapsed || next.Visibility != Visibility.Collapsed ||
            allDone.Visibility != Visibility.Collapsed || checkRow.Visibility != Visibility.Collapsed ||
            footer?.Visibility != Visibility.Collapsed)
            Fail("next-section prompt shows skip or action buttons");
        if (App.Store.Current.OnboardingCompleted) Fail("tour completed too early");
        Click(skip);
        Arrange();
        if (title.Text != Loc.T("Продолжим обучение") || layer.Visibility != Visibility.Visible)
            Fail("skip bypassed the next-section prompt");
        window.OpenTapeTab();
        Arrange();
        if (layer.Visibility != Visibility.Visible || title.Text != Loc.T("Продолжим обучение"))
            Fail("finished section opens again on its own tab");

        // «Приложения»: переходим по просьбе утки и выполняем действия шагов.
        window.OpenAppsTab();
        Arrange();
        CheckTitle("apps-0", apps.Steps[0].Title);
        CheckCard("apps-0", 3);
        CheckTarget("apps-0", apps.Steps[0].Target);
        action.Invoke(window, new object[] { TourAction.TogglePower });
        Arrange();
        CheckTitle("apps-0 wrong-action", apps.Steps[0].Title);
        // Шаг с выбором источника не засчитывается, пока открыто окно выбора; закрыли — переходим дальше.
        var advancedDuringSources = false;
        runPicker.Invoke(window, new object[]
        {
            TourAction.OpenSources,
            new Action(() =>
            {
                advancedDuringSources = title.Text != Loc.T(apps.Steps[0].Title) ||
                                        layer.Visibility != Visibility.Visible;
            })
        });
        Arrange();
        if (advancedDuringSources) Fail("tour advanced while the source picker was open");
        CheckTitle("apps-1", apps.Steps[1].Title);
        CheckCard("apps-1", 3);
        CheckTarget("apps-1", apps.Steps[1].Target);
        action.Invoke(window, new object[] { TourAction.AdjustLevel });
        Arrange();
        CheckTitle("apps-1 wrong-action", apps.Steps[1].Title);
        var advancedDuringTargets = false;
        runPicker.Invoke(window, new object[]
        {
            TourAction.OpenTargets,
            new Action(() =>
            {
                advancedDuringTargets = layer.Visibility != Visibility.Visible ||
                                        title.Text != Loc.T(apps.Steps[1].Title);
            })
        });
        Arrange();
        if (advancedDuringTargets) Fail("tour advanced while the target picker was open");
        var settings = OnboardingTour.CategoryForPane(OnboardingTour.PaneSettings)
            ?? throw new InvalidOperationException("Settings category not found");
        if (layer.Visibility != Visibility.Visible) Fail("next-section prompt hidden after finishing apps");
        CheckTitle("apps-next", "Продолжим обучение");
        CheckCard("apps-next", 3);
        CheckTarget("apps-next", "NavSettings");
        if (body.Text != Loc.F("На этой вкладке мы всё разобрали. Нажмите «{0}» в меню слева, чтобы продолжить обучение: там нас ждут новые шаги.", Loc.T(settings.Title)))
            Fail($"apps next-section body '{body.Text}'");
        if (skip.Visibility != Visibility.Collapsed || next.Visibility != Visibility.Collapsed ||
            allDone.Visibility != Visibility.Collapsed)
            Fail("apps next-section prompt shows skip or action buttons");
        Click(skip);
        Arrange();
        if (title.Text != Loc.T("Продолжим обучение")) Fail("skip bypassed the apps next-section prompt");

        // «Настройки»: карточка приглушения открыта сама, рамка обрезана видимой областью прокрутки,
        // проверка — кнопкой в карточке обучения, справка — кнопкой «?» в заголовке.
        window.OpenSettingsTab();
        Arrange();
        CheckTitle("settings-0", settings.Steps[0].Title);
        CheckCard("settings-0", 3);
        CheckTarget("settings-0", settings.Steps[0].Target);

        // Высокая карточка настроек прокручивается: рамка обрезается видимой областью и не заходит на футер.
        if ((window.FindName("SettingsCardDuck") as Border)?.Child is Panel settingsCardPanel)
        {
            var spacer = new Border { Height = 2000 };
            settingsCardPanel.Children.Add(spacer);
            Arrange();
            CheckTarget("settings-clipped", "SettingsCardDuck");
            settingsCardPanel.Children.Remove(spacer);
            Arrange();
        }
        else
        {
            Fail("settings card content not found");
        }

        var level = (Slider)window.FindName("StLevel");
        level.Value = Math.Abs(level.Value - 43) > 0.5 ? 43 : 57;
        Arrange();
        CheckTitle("settings-1", settings.Steps[1].Title);
        CheckCard("settings-1", 3);
        CheckTarget("settings-1", settings.Steps[1].Target);
        if (checkRow.Visibility != Visibility.Visible) Fail("test row hidden on the test step");

        // Проверка: кнопка мгновенно заливается жёлтым, заливка уходит справа налево, затем следующий шаг.
        var check = (Button)window.FindName("TourCheck");
        var checkFill = window.FindName("TourCheckFill") as Border;
        var checkScale = window.FindName("TourCheckFillScale") as ScaleTransform;
        if (check == null || checkFill == null || checkScale == null)
        {
            Fail("test progress fill not found");
            action.Invoke(window, new object[] { TourAction.TestDuck });
        }
        else
        {
            if (checkFill.Opacity > 0.01) Fail("test fill visible before the check");
            if (Math.Abs(checkFill.RenderTransformOrigin.X) > 0.001 ||
                Math.Abs(checkFill.RenderTransformOrigin.Y - 0.5) > 0.001)
                Fail("test fill is not anchored on the left");
            Click(check);
            Arrange();
            if (checkFill.Opacity < 0.9) Fail($"test fill did not appear instantly: {checkFill.Opacity:F2}");
            if (!checkScale.HasAnimatedProperties) Fail("test fill is not animating");
            if (title.Text != Loc.T(settings.Steps[1].Title) || layer.Visibility != Visibility.Visible)
                Fail("test step advanced before the check finished");
            var checkTimer = typeof(MainWindow).GetField("_tourCheckTimer", flags)?.GetValue(window) as DispatcherTimer;
            if (checkTimer == null) Fail("test timer not started");
            else if (Math.Abs((checkTimer.Interval - TimeSpan.FromSeconds(2.2)).TotalMilliseconds) > 1)
                Fail($"test timer has wrong interval: {checkTimer.Interval}");
            if (title.Text != Loc.T(settings.Steps[1].Title))
                Fail("test step advanced in the middle of the check");
            var checkCategory = typeof(MainWindow).GetField("_tourCategory", flags)?.GetValue(window);
            var checkStep = typeof(MainWindow).GetField("_tourCategoryStep", flags)?.GetValue(window);
            if (checkTimer != null && checkCategory != null && checkStep is int step)
                finishCheck.Invoke(window, new object[] { checkTimer, checkCategory, step });
            else
                Fail("test state missing");
            Arrange();
            if (title.Text != Loc.T(settings.Steps[2].Title))
                Fail($"test step did not advance after the check: '{title.Text}'");
            if (checkFill.Opacity > 0.01 || Math.Abs(checkScale.ScaleX - 1) > 0.001)
                Fail("test fill did not reset on the next step");
        }
        Arrange();
        CheckTitle("settings-2", settings.Steps[2].Title);
        CheckCard("settings-2", 3);
        CheckTarget("settings-2", settings.Steps[2].Target);
        if (checkRow.Visibility != Visibility.Collapsed) Fail("test row stays on the help step");

        action.Invoke(window, new object[] { TourAction.OpenHelp });
        Arrange();
        CheckTitle("done", OnboardingTour.Done.Title);
        CheckCard("done", 2);
        CheckTarget("done", null);
        if (next.Visibility != Visibility.Visible || (next.Content as string) != Loc.T("Завершить") ||
            skip.Visibility != Visibility.Collapsed || allDone.Visibility != Visibility.Collapsed)
            Fail("done card shows wrong buttons");

        // После закрытия слой скрыт, а обучение считается пройденным.
        Click(next);
        if (layer.Visibility != Visibility.Collapsed || !App.Store.Current.OnboardingCompleted ||
            App.Store.Current.OnboardingStep != 0)
        {
            Fail($"not closed cleanly: layer={layer.Visibility} " +
                 $"completed={App.Store.Current.OnboardingCompleted} step={App.Store.Current.OnboardingStep}");
        }

        // Обычный StartTour после пройденного обучения ничего не делает.
        start.Invoke(window, new object[] { false });
        if (layer.Visibility != Visibility.Collapsed) Fail("completed tour started again without help");

        // Повтор из справки: снова приветствие, настройки и приложения не сбрасываются.
        App.Store.Current.OnboardingStep = 4;
        App.Store.Current.DuckLevelPercent = 37;
        var sourcesBefore = string.Join(",", App.Store.Current.Sources);
        replay.Invoke(window, null);
        Arrange();
        CheckTitle("replay-welcome", OnboardingTour.Welcome.Title);
        CheckCard("replay-welcome", 3);
        if (layer.Visibility != Visibility.Visible || allDone.Visibility != Visibility.Visible ||
            App.Store.Current.DuckLevelPercent != 37 ||
            string.Join(",", App.Store.Current.Sources) != sourcesBefore)
        {
            Fail($"replay layer={layer.Visibility} level={App.Store.Current.DuckLevelPercent}");
        }
        else
        {
            Console.WriteLine($"TOUR {lang} replay=ok step={OnboardingTour.Welcome.Title} level=kept");
        }

        // Повтор из справки открыт на «Настройках»: после приветствия утка просит сначала открыть «Ленту»,
        // всё лишнее заблокировано, пропустить просьбу нельзя; затем шаги идут с «Ленты».
        Click(next);
        Arrange();
        CheckTitle("replay-ask-tape", "Начнём с «Ленты»");
        CheckCard("replay-ask-tape", 3);
        CheckTarget("replay-ask-tape", "NavTape");
        if (body.Text != Loc.T("Обучение начинается с главной вкладки: нажмите «Лента» в меню слева, там нас ждут первые шаги."))
            Fail($"replay ask-tape body '{body.Text}'");
        if (skip.Visibility != Visibility.Collapsed || allDone.Visibility != Visibility.Collapsed ||
            next.Visibility != Visibility.Collapsed || checkRow.Visibility != Visibility.Collapsed ||
            footer?.Visibility != Visibility.Collapsed)
            Fail("ask-tape prompt shows skip or action buttons");
        var askTapeTitle = title.Text;
        Click(skip);
        Click(next);
        Click(allDone);
        Arrange();
        if (layer.Visibility != Visibility.Visible || title.Text != askTapeTitle)
            Fail("buttons bypassed the ask-tape prompt");
        window.OpenAppsTab();
        Arrange();
        if (layer.Visibility != Visibility.Visible || title.Text != askTapeTitle)
            Fail("opening another tab bypassed the ask-tape prompt");
        CheckTextClick("ask-tape card text", callout, expectedAllowed: true);
        CheckTextClick("ask-tape target label", navTape!, expectedAllowed: true);
        if (navSettings != null) CheckTextClick("ask-tape settings label", navSettings, expectedAllowed: false);
        window.OpenTapeTab();
        Arrange();
        CheckTitle("replay-tape-0", tape.Steps[0].Title);
        CheckCard("replay-tape-0", 3);
        CheckTarget("replay-tape-0", tape.Steps[0].Target);
        if (skip.Visibility != Visibility.Visible || allDone.Visibility != Visibility.Collapsed)
            Fail("replay step shows wrong buttons");
        Click(allDone);
        Arrange();
        if (layer.Visibility != Visibility.Visible || title.Text != Loc.T(tape.Steps[0].Title))
            Fail("all-done worked on a section step");
        // «Пропустить» снимает ровно один шаг, а после раздела просит следующую вкладку.
        Click(skip);
        Arrange();
        CheckTitle("replay-skip-1", tape.Steps[1].Title);
        if (layer.Visibility != Visibility.Visible) Fail("skip closed the whole tour");
        Click(skip);
        Arrange();
        CheckTitle("replay-next", "Продолжим обучение");
        CheckCard("replay-next", 3);
        CheckTarget("replay-next", "NavApps");
        if (body.Text != Loc.F("На этой вкладке мы всё разобрали. Нажмите «{0}» в меню слева, чтобы продолжить обучение: там нас ждут новые шаги.", Loc.T(apps.Title)))
            Fail($"replay next-section body '{body.Text}'");
        if (skip.Visibility != Visibility.Collapsed || allDone.Visibility != Visibility.Collapsed ||
            next.Visibility != Visibility.Collapsed || footer?.Visibility != Visibility.Collapsed)
            Fail("replay next-section prompt shows skip or action buttons");
        var replayNextTitle = title.Text;
        Click(allDone);
        Click(skip);
        Click(next);
        window.OpenTapeTab();
        Arrange();
        if (layer.Visibility != Visibility.Visible || title.Text != replayNextTitle)
            Fail("buttons or wrong tab bypassed the replay next-section prompt");
        window.OpenAppsTab();
        Arrange();
        CheckTitle("replay-apps-0", apps.Steps[0].Title);
        if (allDone.Visibility != Visibility.Collapsed) Fail("all-done visible on a replay section step");
        end.Invoke(window, new object[] { false });
        if (layer.Visibility != Visibility.Collapsed) Fail("replay did not close cleanly");

        // «Я уже проходил обучение» на стартовой карточке пропускает всё обучение и не трогает настройки.
        var levelBefore = App.Store.Current.DuckLevelPercent;
        var sourcesAfter = string.Join(",", App.Store.Current.Sources);
        replay.Invoke(window, null);
        Arrange();
        CheckTitle("all-done-welcome", OnboardingTour.Welcome.Title);
        if (allDone.Visibility != Visibility.Visible) Fail("all-done button missing on the start card");
        Click(allDone);
        if (layer.Visibility != Visibility.Collapsed || !App.Store.Current.OnboardingCompleted ||
            App.Store.Current.OnboardingStep != 0 ||
            App.Store.Current.DuckLevelPercent != levelBefore ||
            string.Join(",", App.Store.Current.Sources) != sourcesAfter)
        {
            Fail($"all-done layer={layer.Visibility} completed={App.Store.Current.OnboardingCompleted} " +
                 $"level={App.Store.Current.DuckLevelPercent}");
        }

        return ok;
    }

    /// <summary>Размер окна зафиксирован по вычисленному порогу и не превышает рабочую область.</summary>
    private static bool CheckFixedWindow(MainWindow window, string label)
    {
        var work = SystemParameters.WorkArea;
        var ok = window.ResizeMode == ResizeMode.NoResize &&
                 window.WindowState == WindowState.Normal &&
                 window.Width > 0 && window.Height > 0 &&
                 Math.Abs(window.MinWidth - window.Width) < 0.01 &&
                 Math.Abs(window.MaxWidth - window.Width) < 0.01 &&
                 Math.Abs(window.MinHeight - window.Height) < 0.01 &&
                 Math.Abs(window.MaxHeight - window.Height) < 0.01 &&
                 window.Width <= work.Width + 0.5 && window.Height <= work.Height + 0.5;
        if (!ok)
            Console.WriteLine($"WINDOW FAIL [{label}] {window.Width}x{window.Height} " +
                              $"min={window.MinWidth}x{window.MinHeight} max={window.MaxWidth}x{window.MaxHeight} " +
                              $"mode={window.ResizeMode} work={work.Width}x{work.Height}");
        else
            Console.WriteLine($"WINDOW [{label}] {window.Width}x{window.Height} mode={window.ResizeMode}");
        return ok;
    }

    /// <summary>Главная страница при фиксированном размере помещается целиком, без полос прокрутки.</summary>
    private static bool CheckNoTapeScroll(MainWindow window, FrameworkElement root, string label)
    {
        var size = new Size(window.Width, window.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var tape = (ScrollViewer)window.FindName("PaneTape");
        var ok = tape.ScrollableWidth <= 0.5 && tape.ScrollableHeight <= 0.5 &&
                 tape.ComputedVerticalScrollBarVisibility != Visibility.Visible &&
                 tape.ComputedHorizontalScrollBarVisibility != Visibility.Visible;
        if (tape.Visibility == Visibility.Visible)
        {
            foreach (var name in new[] { "SourceNameText", "SourceSubText", "TargetNameText", "MusicSubText" })
                if (!HeaderTextFits(window, name, label)) ok = false;
        }
        if (!ok)
            Console.WriteLine($"SCROLL FAIL [{label}] scrollable={tape.ScrollableWidth:F1}x{tape.ScrollableHeight:F1} " +
                              $"viewport={tape.ViewportWidth:F1}x{tape.ViewportHeight:F1} " +
                              $"extent={tape.ExtentWidth:F1}x{tape.ExtentHeight:F1}");
        else
            Console.WriteLine($"TAPE [{label}] no-scroll extent={tape.ExtentWidth:F1}x{tape.ExtentHeight:F1}");
        return ok;
    }

    /// <summary>Заголовки карточек «Ленты» помещаются целиком, без многоточия.</summary>
    private static bool HeaderTextFits(MainWindow window, string name, string label)
    {
        if (window.FindName(name) is not TextBlock text) return true;
        var probe = new TextBlock
        {
            Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize,
            FontStyle = text.FontStyle, FontWeight = text.FontWeight, FontStretch = text.FontStretch,
            Padding = text.Padding, Language = text.Language
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var need = probe.DesiredSize.Width;
        if (text.ActualWidth + 0.5 >= need) return true;
        Console.WriteLine($"HEADER TRIM FAIL [{label}] {name}: need={need:F1} width={text.ActualWidth:F1} text='{text.Text}'");
        return false;
    }

    /// <summary>Заголовок «Ленты» остаётся видимым, плашка встаёт под ним, по ширине прокрутки нет.</summary>
    private static bool CheckBannerUnderHeader(MainWindow window, FrameworkElement root, string label)
    {
        var size = new Size(window.Width, window.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var tape = (ScrollViewer)window.FindName("PaneTape");
        var header = (FrameworkElement)window.FindName("TapeHeader");
        FrameworkElement? banner = null;
        if (window.FindName("DisabledBanner") is FrameworkElement candidate && candidate.Visibility == Visibility.Visible)
            banner = candidate;
        var ok = true;
        if (header.Visibility != Visibility.Visible || header.ActualHeight <= 0)
        {
            Console.WriteLine($"BANNER FAIL [{label}] header hidden or empty");
            ok = false;
        }
        if (banner == null || banner.ActualHeight <= 0)
        {
            Console.WriteLine($"BANNER FAIL [{label}] banner hidden or empty");
            ok = false;
        }
        else if (ok)
        {
            var headerBottom = header.TranslatePoint(new Point(0, header.ActualHeight), root).Y;
            var bannerTop = banner.TranslatePoint(new Point(0, 0), root).Y;
            if (headerBottom > bannerTop + 0.5)
            {
                Console.WriteLine($"BANNER FAIL [{label}] headerBottom={headerBottom:F1} bannerTop={bannerTop:F1}");
                ok = false;
            }
        }
        if (tape.ScrollableWidth > 0.5 || tape.ComputedHorizontalScrollBarVisibility == Visibility.Visible)
        {
            Console.WriteLine($"BANNER FAIL [{label}] horizontal scroll width={tape.ScrollableWidth:F1}");
            ok = false;
        }
        if (ok) Console.WriteLine($"TAPE [{label}] header+banner scrollY={tape.ScrollableHeight:F1}");
        return ok;
    }

    /// <summary>
    /// Пузырь реплик в сайдбаре: над карточкой утки, с хвостиком вниз, текст и кнопки
    /// помещаются в ширину сайдбара, не перекрывают верхнее меню и не сдвигают карточку.
    /// Клик по утке показывает короткую реплику, Reduce Motion не мешает.
    /// </summary>
    private static bool CheckDuckBubble(MainWindow window, FrameworkElement root, string lang)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var bubbleRoot = window.FindName("DuckBubbleRoot") as FrameworkElement;
        var bubble = window.FindName("DuckBubble") as FrameworkElement;
        var text = window.FindName("DuckBubbleText") as TextBlock;
        var actions = window.FindName("DuckBubbleActions") as Panel;
        var tail = window.FindName("DuckBubbleTail") as FrameworkElement;
        var card = window.FindName("MascotCard") as FrameworkElement;
        var info = window.FindName("MascotInfoCard") as FrameworkElement;
        var master = window.FindName("MasterSwitch") as FrameworkElement;
        var queueField = typeof(MainWindow).GetField("_duckPhrases", flags);
        var refresh = typeof(MainWindow).GetMethod("RefreshDuckBubble", flags);
        var showSlot = typeof(MainWindow).GetMethod("ShowDuckSlot", flags);
        var showClick = typeof(MainWindow).GetMethod("ShowDuckClickPhrase", flags);
        if (bubbleRoot == null || bubble == null || text == null || actions == null || tail == null ||
            card == null || info == null || master == null || queueField == null || refresh == null ||
            showSlot == null || showClick == null)
        {
            Console.WriteLine("BUBBLE FAIL: controls or internals not found");
            return false;
        }

        var size = new Size(window.Width, window.Height);
        void Layout()
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
        void Clear()
        {
            if (queueField.GetValue(window) is DuckPhraseQueue queue) queue.Clear();
            refresh.Invoke(window, null);
        }
        bool ButtonsFit(string label)
        {
            if (bubbleRoot.Visibility != Visibility.Visible || bubbleRoot.ActualHeight <= 0 ||
                bubble.ActualHeight <= 0 || text.ActualHeight <= 0)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] bubble hidden or empty");
                return false;
            }
            if (Clipped(text) is { } clip)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] text clipped: {clip}");
                return false;
            }
            var bubbleRect = new Rect(bubble.TranslatePoint(new Point(0, 0), root), new Size(bubble.ActualWidth, bubble.ActualHeight));
            var bubbleRootBottom = bubbleRoot.TranslatePoint(new Point(0, bubbleRoot.ActualHeight), root).Y;
            var cardTop = card.TranslatePoint(new Point(0, 0), root).Y;
            var masterBottom = master.TranslatePoint(new Point(0, master.ActualHeight), root).Y;
            var bubbleTop = bubbleRoot.TranslatePoint(new Point(0, 0), root).Y;
            var ok = true;
            if (bubbleRootBottom > cardTop + 0.5 || bubbleRect.Bottom > cardTop + 0.5)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] overlaps mascot card: bottom={bubbleRootBottom:F1} cardTop={cardTop:F1}");
                ok = false;
            }
            if (bubbleTop < masterBottom - 0.5)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] overlaps top sidebar menu: top={bubbleTop:F1} menuBottom={masterBottom:F1}");
                ok = false;
            }
            if (bubbleRect.Left < 8 || bubbleRect.Right > root.ActualWidth - 8)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] outside sidebar: left={bubbleRect.Left:F1} right={bubbleRect.Right:F1}");
                ok = false;
            }
            if (info.Visibility != Visibility.Visible || info.ActualHeight <= 0 ||
                card.ActualHeight <= 0 || card.TranslatePoint(new Point(0, card.ActualHeight), root).Y > root.ActualHeight + 0.5)
            {
                Console.WriteLine($"BUBBLE FAIL [{label}] mascot card or status strip displaced");
                ok = false;
            }
            var buttons = actions.Children.OfType<Button>().ToList();
            var rects = new List<Rect>();
            foreach (var button in buttons)
            {
                var rect = new Rect(button.TranslatePoint(new Point(0, 0), bubble), new Size(button.ActualWidth, button.ActualHeight));
                if (button.ActualWidth < 24 || button.ActualHeight < 20 ||
                    rect.Left < -0.5 || rect.Top < -0.5 ||
                    rect.Right > bubble.ActualWidth + 0.5 || rect.Bottom > bubble.ActualHeight + 0.5)
                {
                    Console.WriteLine($"BUBBLE FAIL [{label}] button out of bubble: {button.Content} {rect}");
                    ok = false;
                }
                if (rects.Any(other => other.IntersectsWith(rect)))
                {
                    Console.WriteLine($"BUBBLE FAIL [{label}] buttons overlap: {button.Content}");
                    ok = false;
                }
                rects.Add(rect);
            }
            return ok;
        }

        var ok = true;
        Clear();
        showClick.Invoke(window, null);
        Layout();
        if (bubbleRoot.Visibility != Visibility.Visible || text.Text != Loc.T("Йоу?") || actions.Children.Count != 0)
        {
            Console.WriteLine($"BUBBLE FAIL [{lang}] click phrase: visible={bubbleRoot.Visibility} text='{text.Text}'");
            ok = false;
        }
        else if (!ButtonsFit("click-" + lang))
        {
            ok = false;
        }

        Clear();
        var message = Loc.F("Не удалось скачать {0}. Повторить?", "0.7.6");
        showSlot.Invoke(window, new object?[]
        {
            "update", DuckPhrasePriority.Update, message, null,
            new[]
            {
                new DuckPhraseButton(Loc.T("Позже"), "update-later"),
                new DuckPhraseButton(Loc.T("Повторить"), "update-retry", true)
            }
        });
        Layout();
        if (actions.Children.OfType<Button>().Count() != 2 || text.Text != message || !ButtonsFit("two-buttons-" + lang))
            ok = false;

        // Reduce Motion: пузырь появляется сразу без анимации, текст и кнопки на месте.
        Clear();
        App.Store.Current.ReduceMotion = true;
        showSlot.Invoke(window, new object?[]
        {
            "feedback", DuckPhrasePriority.Feedback, Loc.T("Нравится DuckTape? Короткий отзыв очень поможет."), null,
            new[]
            {
                new DuckPhraseButton(Loc.T("Позже"), "feedback-later"),
                new DuckPhraseButton(Loc.T("Оставить отзыв"), "feedback-open", true)
            }
        });
        Layout();
        if (bubbleRoot.Opacity < 0.999 || !ButtonsFit("reduce-motion-" + lang))
            ok = false;
        App.Store.Current.ReduceMotion = false;

        // При открытой справке и обучении пузырь скрыт, после закрытия возвращается.
        var helpField = typeof(MainWindow).GetField("_helpOpen", flags);
        if (helpField != null)
        {
            helpField.SetValue(window, true);
            refresh.Invoke(window, null);
            Layout();
            if (bubbleRoot.Visibility == Visibility.Visible)
            {
                Console.WriteLine("BUBBLE FAIL: visible while help is open");
                ok = false;
            }
            helpField.SetValue(window, false);
            refresh.Invoke(window, null);
            Layout();
            if (bubbleRoot.Visibility != Visibility.Visible)
            {
                Console.WriteLine("BUBBLE FAIL: not restored after help");
                ok = false;
            }
        }
        Clear();
        Layout();
        if (ok) Console.WriteLine($"BUBBLE [{lang}] click=ok two-buttons=ok reduce-motion=ok help=suppressed");
        return ok;
    }

    /// <summary>
    /// Приглашение оставить отзыв теперь реплика утки: показывается после порогов,
    /// «Позже» откладывает на неделю, а не удаляет навсегда, и не ломает постоянную плашку выключения.
    /// </summary>
    private static bool CheckFeedbackBubble(MainWindow window, FrameworkElement root, string lang)
    {
        var bubbleRoot = window.FindName("DuckBubbleRoot") as FrameworkElement;
        var text = window.FindName("DuckBubbleText") as TextBlock;
        var actions = window.FindName("DuckBubbleActions") as Panel;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var timer = typeof(MainWindow).GetField("_feedbackVisibleSeconds", flags);
        var update = typeof(MainWindow).GetMethod("UpdateFeedbackBanner", flags);
        if (bubbleRoot == null || text == null || actions == null || timer == null || update == null)
        {
            Console.WriteLine("FEEDBACK FAIL: bubble controls or internals not found");
            return false;
        }
        if (!Feedback.IsAvailable)
        {
            Console.WriteLine("FEEDBACK bubble=skipped (form url not set)");
            return true;
        }
        var ok = true;
        var size = new Size(window.Width, window.Height);
        void Layout()
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
        App.Store.Current.FeedbackPromptDismissed = false;
        App.Store.Current.FeedbackPromptSnoozedUntilUtc = "";

        // Одного времени работы мало: без открытого окна реплика не появляется.
        App.Store.Current.FeedbackUsageSeconds = (int)Feedback.UsageBeforePrompt.TotalSeconds + 5;
        timer.SetValue(window, 0);
        update.Invoke(window, null);
        Layout();
        if (bubbleRoot.Visibility == Visibility.Visible)
        {
            Console.WriteLine("FEEDBACK FAIL: bubble visible without visible-window time");
            ok = false;
        }

        timer.SetValue(window, (int)Feedback.VisibleBeforePrompt.TotalSeconds + 1);
        update.Invoke(window, null);
        Layout();
        var later = actions.Children.OfType<Button>().FirstOrDefault(b => Equals(b.Tag, "feedback-later"));
        if (bubbleRoot.Visibility != Visibility.Visible || text.Text != Loc.T("Нравится DuckTape? Короткий отзыв очень поможет.") ||
            later == null || actions.Children.Count != 2)
        {
            Console.WriteLine($"FEEDBACK FAIL: bubble not shown after thresholds: visible={bubbleRoot.Visibility} text='{text.Text}'");
            ok = false;
        }
        else
        {
            later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            var snoozedUntil = DateTimeOffset.TryParse(App.Store.Current.FeedbackPromptSnoozedUntilUtc,
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var until)
                ? until : DateTimeOffset.MinValue;
            var days = (snoozedUntil - DateTimeOffset.UtcNow).TotalDays;
            if (bubbleRoot.Visibility == Visibility.Visible || !App.Store.Current.FeedbackPromptSnoozedUntilUtc.StartsWith("20", StringComparison.Ordinal) ||
                days < 6.9 || days > 7.1 || App.Store.Current.FeedbackPromptDismissed)
            {
                Console.WriteLine($"FEEDBACK FAIL: snooze visible={bubbleRoot.Visibility} days={days:F1} dismissed={App.Store.Current.FeedbackPromptDismissed}");
                ok = false;
            }
        }

        // Выключенный DuckTape: постоянная плашка остаётся, реплика не мешает ей.
        App.Store.Current.Enabled = false;
        window.ReloadFromSettings();
        Layout();
        var disabled = (FrameworkElement)window.FindName("DisabledBanner");
        if (disabled.Visibility != Visibility.Visible)
        {
            Console.WriteLine("FEEDBACK FAIL: disabled state notice hidden");
            ok = false;
        }

        // Сброс, чтобы не влиять на остальные проверки.
        App.Store.Current.Enabled = true;
        App.Store.Current.FeedbackUsageSeconds = 0;
        App.Store.Current.FeedbackPromptSnoozedUntilUtc = "";
        App.Store.Current.FeedbackPromptDismissed = false;
        timer.SetValue(window, 0);
        window.ReloadFromSettings();
        update.Invoke(window, null);
        if (typeof(MainWindow).GetField("_duckPhrases", flags)?.GetValue(window) is DuckPhraseQueue queue) queue.Clear();
        typeof(MainWindow).GetMethod("RefreshDuckBubble", flags)?.Invoke(window, null);
        Layout();
        if (bubbleRoot.Visibility == Visibility.Visible)
        {
            Console.WriteLine("FEEDBACK FAIL: bubble not hidden after reset");
            ok = false;
        }
        if (ok) Console.WriteLine($"FEEDBACK [{lang}] bubble=ok snooze=7d permanent-dismiss=false");
        return ok;
    }

    /// <summary>Меню трея: состав, подписи, состояния и размеры не зависят от языка и не обрезаются.</summary>
    private static bool CheckTrayMenu(string lang)
    {
        var ok = true;
        var failures = new List<string>();
        var settings = new AppSettings();
        settings.ApplyProfile("Работа");
        settings.ManualDuckSeconds = 30;
        var paused = false;
        var status = EngineStatus.Listening;
        var forceDucked = false;
        var hasUpdate = true;
        TrayMenuModel Model() => TrayMenuModelFactory.Build(settings, paused, status, forceDucked, hasUpdate ? "0.7.3" : null);

        var menu = new TrayMenuWindow(
            Model,
            () => { }, () => { }, _ => { }, () => { }, () => { }, () => { }, () => { },
            dismissOnDeactivate: false);
        var root = (FrameworkElement)menu.Content;
        void Layout()
        {
            root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            root.Arrange(new Rect(root.DesiredSize));
            root.UpdateLayout();
        }
        T Find<T>(string name) where T : FrameworkElement =>
            (T)menu.FindName(name) ?? throw new InvalidOperationException(name);
        void Expect(string name, string expected)
        {
            var actual = Find<TextBlock>(name).Text;
            if (actual == expected) return;
            ok = false;
            failures.Add($"{name}=[{actual}] expected [{expected}]");
        }
        void ExpectBrush(string name, string resourceKey)
        {
            var actual = name == "StatusDot"
                ? (Find<System.Windows.Shapes.Ellipse>(name).Fill as SolidColorBrush)?.Color
                : (Find<TextBlock>(name).Foreground as SolidColorBrush)?.Color;
            var expected = (Application.Current.FindResource(resourceKey) as SolidColorBrush)?.Color;
            if (actual == expected) return;
            ok = false;
            failures.Add($"{name} color {actual} expected {resourceKey} {expected}");
        }

        Layout();
        var profileLine = Loc.F("Профиль: {0}", Loc.T("Работа"));
        Expect("PowerText", Loc.T("Выключить"));
        Expect("ForceText", Loc.F("Приглушить сейчас ({0} с)", 30));
        Expect("ProfileText", profileLine);
        Expect("StatusLine", Loc.T("Слушает") + " · " + profileLine);
        Expect("OpenText", Loc.T("Открыть DuckTape"));
        Expect("SettingsText", Loc.T("Настройки"));
        Expect("ExitText", Loc.T("Выход"));
        Expect("UpdateText", Loc.F("Доступно обновление {0}", "0.7.3"));
        ExpectBrush("StatusDot", "Good");
        ExpectBrush("StatusLine", "Text");

        var shell = Find<Border>("Shell");
        var mainButtons = new[] { "PowerButton", "ForceButton", "ProfileButton", "OpenButton", "SettingsButton", "UpdateButton", "ExitButton" };
        foreach (var name in mainButtons)
        {
            var button = Find<Control>(name);
            if (button.Visibility != Visibility.Visible) continue;
            if (button.ActualWidth < 200 || button.ActualHeight < 28)
            {
                ok = false;
                failures.Add($"{name} {button.ActualWidth:F0}x{button.ActualHeight:F0} too small");
                continue;
            }
            var origin = button.TransformToAncestor(shell).Transform(new Point(0, 0));
            if (origin.X < -0.5 || origin.Y < -0.5 ||
                origin.X + button.ActualWidth > shell.ActualWidth + 0.5 ||
                origin.Y + button.ActualHeight > shell.ActualHeight + 0.5)
            {
                ok = false;
                failures.Add($"{name} outside shell");
            }
        }
        foreach (var name in new[] { "PowerText", "ForceText", "ProfileText", "OpenText", "SettingsText", "UpdateText", "ExitText", "StatusLine" })
        {
            var text = Find<TextBlock>(name);
            if (text.ActualWidth <= 0 || text.ActualHeight <= 0)
            {
                ok = false;
                failures.Add($"{name} not rendered {text.ActualWidth:F1}x{text.ActualHeight:F1}");
            }
        }
        var heightWithUpdate = shell.ActualHeight;

        forceDucked = true;
        status = EngineStatus.Ducking;
        menu.Refresh();
        Layout();
        Expect("ForceText", Loc.T("Вернуть громкость"));
        if (!Find<TextBlock>("StatusLine").Text.StartsWith(Loc.T("Приглушает"), StringComparison.Ordinal))
        {
            ok = false;
            failures.Add("ducking status missing");
        }
        ExpectBrush("StatusDot", "Amber");
        ExpectBrush("StatusLine", "Amber");

        forceDucked = false;
        paused = true;
        status = EngineStatus.Listening;
        menu.Refresh();
        Layout();
        Expect("PowerText", Loc.T("Включить"));
        if (!Find<TextBlock>("StatusLine").Text.StartsWith(Loc.T("Пауза"), StringComparison.Ordinal))
        {
            ok = false;
            failures.Add("paused status missing");
        }
        ExpectBrush("StatusDot", "TextDim");
        ExpectBrush("StatusLine", "TextSoft");

        paused = false;
        settings.Enabled = false;
        menu.Refresh();
        Layout();
        Expect("PowerText", Loc.T("Включить"));
        if (!Find<TextBlock>("StatusLine").Text.StartsWith(Loc.T("Выключен"), StringComparison.Ordinal))
        {
            ok = false;
            failures.Add("off status missing");
        }

        settings.Enabled = true;
        status = EngineStatus.DeviceMissing;
        menu.Refresh();
        Layout();
        Expect("StatusLine", Loc.T("Нет устройства") + " · " + profileLine);
        ExpectBrush("StatusDot", "Danger");
        status = EngineStatus.SourceMissing;
        menu.Refresh();
        Layout();
        Expect("StatusLine", Loc.T("Нет источника") + " · " + profileLine);

        status = EngineStatus.Listening;
        hasUpdate = false;
        menu.Refresh();
        Layout();
        if (Find<Control>("UpdateButton").Visibility != Visibility.Collapsed)
        {
            ok = false;
            failures.Add("update item should be collapsed");
        }
        if (shell.ActualHeight >= heightWithUpdate - 10)
        {
            ok = false;
            failures.Add($"menu height without update {shell.ActualHeight:F0} vs {heightWithUpdate:F0}");
        }
        hasUpdate = true;
        forceDucked = true;
        status = EngineStatus.Ducking;
        menu.Refresh();
        Layout();
        if (Find<Control>("UpdateButton").Visibility != Visibility.Visible)
        {
            ok = false;
            failures.Add("update item should be visible");
        }

        Console.WriteLine(ok
            ? $"TRAY MENU [{lang}] items=7 header=status+profile states=ok"
            : $"TRAY MENU FAIL [{lang}]: " + string.Join("; ", failures));
        return ok;
    }

    /// <summary>Кнопки не увеличиваются при наведении и не наезжают на соседние.</summary>
    private static bool CheckButtonTemplate()
    {
        var style = (Style)Application.Current.FindResource(typeof(Button));
        var button = new Button { Style = style, Content = "OK" };
        button.ApplyTemplate();
        var template = button.Template;
        var animated = template?.Triggers.OfType<TriggerBase>()
            .Any(t => t.EnterActions.Count > 0 || t.ExitActions.Count > 0) ?? false;
        var border = template?.FindName("B", button) as Border;
        var scaled = border?.RenderTransform is ScaleTransform;
        var ok = template != null && !animated && !scaled;
        Console.WriteLine(ok ? "BUTTON hover-scale=absent" : "BUTTON FAIL: hover scale is still present");
        return ok;
    }

    /// <summary>Поле поиска: подсказка не перекрывает каретку и прячется при фокусе.</summary>
    private static bool CheckSearch(MainWindow window, FrameworkElement root, Size size)
    {
        foreach (var id in new[] { "PaneTape", "PaneApps", "QuickPanel" })
            ((FrameworkElement)window.FindName(id)).Visibility = Visibility.Collapsed;
        var settings = (FrameworkElement)window.FindName("PaneSettings");
        settings.Visibility = Visibility.Visible;
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();

        var search = (TextBox)window.FindName("SettingsSearch");
        var placeholder = (TextBlock)window.FindName("SearchPlaceholder");
        search.Text = string.Empty;
        root.UpdateLayout();
        var ok = placeholder.Visibility == Visibility.Visible;
        var caret = search.GetRectFromCharacterIndex(0);
        var placeholderLeft = placeholder.Margin.Left;
        if (caret.IsEmpty || Math.Abs(caret.X - placeholderLeft) > 3)
        {
            Console.WriteLine($"SEARCH FAIL caret X={caret.X:F1} placeholder left={placeholderLeft:F1}");
            ok = false;
        }
        search.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, null, search)
        {
            RoutedEvent = Keyboard.GotKeyboardFocusEvent
        });
        if (placeholder.Visibility != Visibility.Collapsed)
        {
            Console.WriteLine("SEARCH FAIL placeholder stays visible while focused");
            ok = false;
        }
        search.Text = "abc";
        search.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, search, null)
        {
            RoutedEvent = Keyboard.LostKeyboardFocusEvent
        });
        if (placeholder.Visibility != Visibility.Collapsed)
        {
            Console.WriteLine("SEARCH FAIL placeholder visible over non-empty search");
            ok = false;
        }
        search.Text = string.Empty;
        if (placeholder.Visibility != Visibility.Visible)
        {
            Console.WriteLine("SEARCH FAIL placeholder hidden in empty unfocused search");
            ok = false;
        }
        Console.WriteLine(ok ? $"SEARCH caret={caret.X:F1} placeholder={placeholderLeft:F1} focus-hide=ok" : "SEARCH FAIL");
        return ok;
    }

    /// <summary>
    /// Панель профилей внизу окна появляется и скрывается без изменения размера окна,
    /// а раздел «Профили» в оглавлении настроек виден только при включённых профилях и стоит над «Диагностикой».
    /// </summary>
    private static bool CheckProfiles(MainWindow window, bool visible, string label)
    {
        var bar = window.FindName("ProfileBar") as FrameworkElement;
        var removed = window.FindName("ProfileColumn") == null;
        var list = window.FindName("SectionList") as Panel;
        var buttons = list?.Children.OfType<Button>().ToList() ?? new List<Button>();
        var toc = buttons.FirstOrDefault(b => b.Tag as string == "ProfileManager");
        var order = buttons.Select(b => b.Tag as string).ToList();
        var profilesIndex = order.IndexOf("ProfileManager");
        var diagnosticsIndex = order.IndexOf("SettingsCardDiagnostics");
        var tocOk = visible
            ? toc != null && profilesIndex >= 0 && diagnosticsIndex >= 0 && profilesIndex < diagnosticsIndex
            : toc == null;
        var manager = window.FindName("ProfileManager") as FrameworkElement;
        var ok = bar != null && removed && tocOk && (visible
            ? bar.Visibility == Visibility.Visible
            : bar.Visibility == Visibility.Collapsed && manager?.Visibility != Visibility.Visible);
        if (ok && visible)
        {
            toc!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var duck = window.FindName("SettingsCardDuck") as FrameworkElement;
            ok = manager?.Visibility == Visibility.Visible && duck?.Visibility == Visibility.Collapsed;
            if (list!.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "SettingsCardDuck") is Button first)
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Console.WriteLine(ok
            ? $"PROFILES [{label}] bar={bar!.Visibility} section={(toc != null ? "shown-above-diagnostics" : "hidden")} column=absent"
            : $"PROFILES FAIL [{label}] bar={bar?.Visibility} section={(toc != null)} order={profilesIndex}/{diagnosticsIndex} column-removed={removed}");
        return ok;
    }

    /// <summary>
    /// Кнопка «?» есть в заголовках «Ленты», «Приложений» и «Настроек», а на «Ленте» вместе с Quick Setup
    /// обе кнопки выровнены по центру блока «заголовок + подзаголовок».
    /// </summary>
    private static bool CheckHeaders(MainWindow window, FrameworkElement root, Size size)
    {
        if (window.FindName("HelpBtn") != null)
        {
            Console.WriteLine("HEADER FAIL: old titlebar HelpBtn is still present");
            return false;
        }
        var specs = new[]
        {
            ("PaneTape", "TapeHeader", "TapeHelpBtn", "QuickToggleButton"),
            ("PaneApps", "AppsHeader", "AppsHelpBtn", "AppsQuickToggleButton"),
            ("PaneSettings", "SettingsHeader", "SettingsHelpBtn", (string?)null)
        };
        var ok = true;
        foreach (var (paneName, headerName, helpName, quickName) in specs)
        {
            var pane = (FrameworkElement)window.FindName(paneName);
            var header = (FrameworkElement)window.FindName(headerName);
            var help = (FrameworkElement)window.FindName(helpName);
            pane.Visibility = Visibility.Visible;
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var headerCenter = header.TranslatePoint(new Point(0, header.ActualHeight / 2), root).Y;
            var helpCenter = help.TranslatePoint(new Point(0, help.ActualHeight / 2), root).Y;
            var centered = Math.Abs(helpCenter - headerCenter) < 2.0;
            if (!centered)
                Console.WriteLine($"HEADER FAIL [{paneName}] helpCenter={helpCenter:F1} headerCenter={headerCenter:F1}");
            if (quickName != null)
            {
                var quick = (FrameworkElement)window.FindName(quickName);
                var quickCenter = quick.TranslatePoint(new Point(0, quick.ActualHeight / 2), root).Y;
                if (Math.Abs(quickCenter - headerCenter) >= 2.0)
                {
                    Console.WriteLine($"HEADER FAIL [{paneName}] quickCenter={quickCenter:F1} headerCenter={headerCenter:F1}");
                    centered = false;
                }
                var helpRight = help.TranslatePoint(new Point(help.ActualWidth, 0), root).X;
                var quickRight = quick.TranslatePoint(new Point(quick.ActualWidth, 0), root).X;
                if (helpRight <= quickRight)
                {
                    Console.WriteLine($"HEADER FAIL [{paneName}] help overlaps Quick Setup");
                    centered = false;
                }
            }
            ok &= centered;
            pane.Visibility = Visibility.Collapsed;
        }
        Console.WriteLine(ok ? "HEADERS help=3 centered=ok quick-setup=centered" : "HEADERS FAIL");
        return ok;
    }

    /// <summary>
    /// Футер «Настроек» — одна короткая строка: версия, ссылка «Что нового» и путь к файлу настроек.
    /// </summary>
    private static bool CheckFooter(MainWindow window, string lang)
    {
        var bottom = window.FindName("FooterText") as TextBlock;
        if (bottom == null || window.FindName("FooterLinksText") != null)
        {
            Console.WriteLine($"FOOTER FAIL [{lang}] missing FooterText or old FooterLinks present");
            return false;
        }
        static string Flatten(TextBlock block)
        {
            var text = new System.Text.StringBuilder();
            void Walk(InlineCollection inlines)
            {
                foreach (var inline in inlines)
                {
                    if (inline is Run run) text.Append(run.Text);
                    else if (inline is Hyperlink link) Walk(link.Inlines);
                }
            }
            Walk(block.Inlines);
            return text.ToString();
        }
        var bottomText = Flatten(bottom);
        var links = bottom.Inlines.OfType<Hyperlink>().Count();
        var expectedLinks = Feedback.IsAvailable ? 3 : 2;
        var feedbackOk = !Feedback.IsAvailable ||
                         bottomText.Contains(Loc.T("Оставить отзыв"), StringComparison.Ordinal);
        var ok = links == expectedLinks && feedbackOk &&
                 bottomText.Contains("DuckTape", StringComparison.Ordinal) &&
                 bottomText.Contains(Loc.T("Что нового"), StringComparison.Ordinal) &&
                 !bottomText.Contains("changelog", StringComparison.OrdinalIgnoreCase) &&
                 bottomText.Contains(SettingsStore.SettingsPath, StringComparison.Ordinal) &&
                 !bottomText.Contains(Loc.T("Как это работает"), StringComparison.Ordinal) &&
                 !bottomText.Contains(Loc.T("История на GitHub"), StringComparison.Ordinal);
        Console.WriteLine(ok ? $"FOOTER [{lang}] links={expectedLinks} whats-new=ok" : $"FOOTER FAIL [{lang}] links={links} bottom='{bottomText}'");
        return ok;
    }

    private static string? Clipped(TextBlock text)
    {
        // Размер строки без ограничений Height/MaxWidth самого контрола. В Wrap сохраняем ширину.
        var probe = new TextBlock {
            Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize,
            FontStyle = text.FontStyle, FontWeight = text.FontWeight, FontStretch = text.FontStretch,
            TextWrapping = text.TextWrapping, Padding = text.Padding, Language = text.Language,
            LineHeight = text.LineHeight, LineStackingStrategy = text.LineStackingStrategy,
            FlowDirection = text.FlowDirection
        };
        TextOptions.SetTextFormattingMode(probe, TextOptions.GetTextFormattingMode(text));
        var bounds = new Rect(text.RenderSize);
        probe.Measure(new Size(text.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : bounds.Width,
            double.PositiveInfinity));
        // Учитываем отсечение родительской карточкой, но не прокручиваемую область просмотра.
        for (Visual? v = text; v != null && v is not ScrollContentPresenter; v = VisualTreeHelper.GetParent(v) as Visual)
        {
            if (VisualTreeHelper.GetClip(v) is not Geometry clip) continue;
            var rect = v == text ? clip.Bounds : v.TransformToDescendant(text).TransformBounds(clip.Bounds);
            bounds.Intersect(rect);
        }
        var need = probe.DesiredSize;
        const double tolerance = 1.5;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 || need.Height > bounds.Height + tolerance ||
            (text.TextTrimming == TextTrimming.None && need.Width > bounds.Width + tolerance))
            return $"need={need.Width:F1}x{need.Height:F1} available={bounds.Width:F1}x{bounds.Height:F1}";
        return null;
    }

    /// <summary>
    /// Quick setup показывает те же настройки, что «Лента» и «Настройки»: уровень приглушения
    /// и порог чувствительности обязаны совпадать во всех трёх ползунках и подписях.
    /// </summary>
    private static bool CheckMirror(MainWindow window)
    {
        var level = window.FindName("PanelLevel") as Slider;
        var fader = window.FindName("DuckFaderSlider") as Slider;
        var stLevel = window.FindName("StLevel") as Slider;
        var levelOut = window.FindName("PanelLevelOut") as TextBlock;
        var sens = window.FindName("PanelSens") as Slider;
        var sensOut = window.FindName("PanelSensOut") as TextBlock;
        if (level == null || fader == null || stLevel == null || levelOut == null || sens == null || sensOut == null)
            return false;

        App.Store.Current.DuckLevelDisplay = DuckLevelDisplay.LevelTo;
        App.Store.Current.DuckLevelPercent = 35;
        App.Store.Current.ThresholdPercent = 8;
        window.ReloadFromSettings();
        var ok = level.Value == 35 && fader.Value == 35 && stLevel.Value == 35 &&
                 levelOut.Text.Contains("35", StringComparison.Ordinal) &&
                 sens.Value == 8 && sensOut.Text.Contains("8", StringComparison.Ordinal);

        // Программная установка (загрузка сохранённого «37 %») не притягивается к 5 %.
        level.Value = 37;
        ok &= Math.Abs(level.Value - 37) < 0.001 &&
              Math.Abs(fader.Value - 37) < 0.001 &&
              Math.Abs(stLevel.Value - 37) < 0.001 &&
              levelOut.Text.Contains("37", StringComparison.Ordinal);

        // Перетаскивание мышью даёт любое целое, а круглые 5 % притягивают к себе; Shift отключает притяжение.
        ok &= SliderMath.SnapLevel(37, fine: false) == 37 &&
              SliderMath.SnapLevel(37, fine: true) == 37 &&
              SliderMath.SnapLevel(24.6, fine: false) == 25 &&
              SliderMath.SnapLevel(34.6, fine: false) == 35 &&
              SliderMath.SnapLevel(22.4, fine: false) == 22 &&
              SliderMath.SnapValue(1010, 100, fine: false, 0, 3000) == 1000 &&
              SliderMath.SnapValue(1040, 100, fine: false, 0, 3000) == 1040;

        // Возвращаем нейтральный уровень для проверок вёрстки.
        App.Store.Current.DuckLevelPercent = 20;
        window.ReloadFromSettings();
        return ok;
    }

    private static void SelfTest()
    {
        static bool Detect(double width, double height, TextWrapping wrap, TextTrimming trim)
        {
            var t = new TextBlock { Text = "A long label inside a card", TextWrapping = wrap, TextTrimming = trim };
            var card = new Border { Child = t, ClipToBounds = true };
            var size = new Size(width, height);
            card.Measure(size);
            card.Arrange(new Rect(size));
            return Clipped(t) != null;
        }
        if (!Detect(48, 40, TextWrapping.NoWrap, TextTrimming.None) ||
            !Detect(48, 18, TextWrapping.Wrap, TextTrimming.None) ||
            Detect(48, 40, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis) ||
            Detect(48, 200, TextWrapping.Wrap, TextTrimming.None))
            throw new InvalidOperationException("Text clipping self-test failed");
    }
}

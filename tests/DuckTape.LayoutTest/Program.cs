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
using DuckTape.Audio;
using DuckTape.Settings;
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
        if (!CheckBannerSlot(window, root)) return 4;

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
            var size = new Size(window.Width, window.Height);
            root.Measure(size);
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
            var fits = panel.DesiredSize.Height <= host.ActualHeight + 0.5 &&
                       panel.DesiredSize.Width <= host.ActualWidth + 0.5;
            var othersVisible = pages.Where(p => p.Item1 != page)
                .Any(p => ((FrameworkElement)window.FindName(p.Item2)).Visibility == Visibility.Visible);
            var labels = buttons.Select(ButtonLabel).Where(l => l.Length > 0).ToList();
            var buttonsOk = buttons.Count == 3 && labels.Count == 2 &&
                            labels.Any(l => l.Contains(Loc.T("Понятно"), StringComparison.Ordinal)) &&
                            labels.Any(l => l.Contains(Loc.T("Показать обучение"), StringComparison.Ordinal));
            if (scrolls != 0 || !fits || panel.Visibility != Visibility.Visible || othersVisible || !buttonsOk || count < 10)
            {
                ok = false;
                Console.WriteLine($"HELP FAIL [{lang} {page}] scrolls={scrolls} fits={fits} " +
                                  $"panel={panel.DesiredSize.Height:F0}/{host.ActualHeight:F0} " +
                                  $"buttons='{string.Join(" | ", labels)}' checked={count}");
            }
            Console.WriteLine($"HELP {lang} {page} {size.Width}x{size.Height} checked={count} " +
                              $"panel={panel.DesiredSize.Height:F0}/{host.ActualHeight:F0} buttons={labels.Count}+close");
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
            var notes = update ? ReleaseNotes.UpdatesSince("0.3.0", "0.4.0") : ReleaseNotes.All;
            var window = new WhatsNewWindow(notes, "0.4.0", update ? "0.3.0" : null);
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
            var changelog = buttons.FirstOrDefault(b => ButtonLabel(b).Contains("changelog", StringComparison.Ordinal));
            var gotIt = buttons.FirstOrDefault(b => ButtonLabel(b).Contains(Loc.T("Понятно"), StringComparison.Ordinal));
            var gap = changelog != null && gotIt != null
                ? gotIt.TranslatePoint(new Point(0, 0), root).X -
                  (changelog.TranslatePoint(new Point(0, 0), root).X + changelog.ActualWidth)
                : -1;
            var buttonsOk = changelog != null && gotIt != null && buttons.Count == 3 && gap >= 8 &&
                            !labels.Any(l => l.Contains("История на GitHub", StringComparison.Ordinal)) &&
                            !labels.Any(l => l.Contains("GitHub", StringComparison.Ordinal));
            if (!iconOk || !buttonsOk)
            {
                ok = false;
                Console.WriteLine($"WHATSNEW FAIL [{lang} update={update}] icon={iconOk} buttons='{string.Join(" | ", labels)}' gap={gap:F1}");
            }
            Console.WriteLine($"WHATSNEW {lang} update={update} {size.Width}x{size.Height} checked={count} " +
                              $"icon=sparkles changelog-gap={gap:F0} buttons=2");
            if (count < 8)
            {
                Console.WriteLine($"WHATSNEW FAIL [{lang} update={update}] empty content");
                ok = false;
            }
            window.Close();
        }
        return ok;
    }

    /// <summary>
    /// Обучение первого запуска: затемнение с вырезом, рамка вокруг целевого элемента,
    /// карточка с пояснением целиком помещается в окно, подписи не обрезаны.
    /// </summary>
    private static bool CheckTour(MainWindow window, FrameworkElement root, Size size, string lang)
    {
        var ok = true;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var select = typeof(MainWindow).GetMethod("SelectTourStep", flags)
            ?? throw new InvalidOperationException("SelectTourStep not found");
        var end = typeof(MainWindow).GetMethod("EndTour", flags)
            ?? throw new InvalidOperationException("EndTour not found");
        var start = typeof(MainWindow).GetMethod("StartTour", flags)
            ?? throw new InvalidOperationException("StartTour not found");
        var layout = typeof(MainWindow).GetMethod("LayoutTour", flags)
            ?? throw new InvalidOperationException("LayoutTour not found");

        start.Invoke(window, new object[] { false });
        var layer = (FrameworkElement)window.FindName("TourLayer");
        var callout = (FrameworkElement)window.FindName("TourCallout");
        var frame = (FrameworkElement)window.FindName("TourFrame");
        var dim = (System.Windows.Shapes.Path)window.FindName("TourDim");

        for (var step = 0; step < OnboardingTour.Count; step++)
        {
            select.Invoke(window, new object[] { step });
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            // Повторная укладка после прокрутки выбранного раздела, как в реальном окне.
            layout.Invoke(window, null);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();

            if (layer.Visibility != Visibility.Visible)
            {
                Console.WriteLine($"TOUR FAIL [{lang} step={step}] layer hidden");
                ok = false;
                continue;
            }

            var pos = callout.TranslatePoint(new Point(0, 0), root);
            if (pos.X < -0.5 || pos.Y < -0.5 ||
                pos.X + callout.ActualWidth > size.Width + 0.5 ||
                pos.Y + callout.ActualHeight > size.Height + 0.5)
            {
                Console.WriteLine($"TOUR FAIL [{lang} step={step}] callout outside window " +
                                  $"at {pos.X:F1},{pos.Y:F1} size {callout.ActualWidth:F1}x{callout.ActualHeight:F1} window {size.Width:F1}x{size.Height:F1}");
                ok = false;
            }

            var targetName = OnboardingTour.Steps[step].Target;
            if (targetName == null)
            {
                if (frame.Opacity > 0.01)
                {
                    Console.WriteLine($"TOUR FAIL [{lang} step={step}] frame visible on a centered step");
                    ok = false;
                }
            }
            else if (window.FindName(targetName) is FrameworkElement target &&
                     target.Visibility == Visibility.Visible && target.ActualWidth > 0 && target.ActualHeight > 0)
            {
                var origin = target.TranslatePoint(new Point(0, 0), layer);
                var framePos = frame.TranslatePoint(new Point(0, 0), layer);
                // Высокая карточка может уходить под нижний край окна: рамка обводит видимую часть.
                var layerSize = new Size(layer.ActualWidth, layer.ActualHeight);
                var left = Math.Max(0, origin.X);
                var top = Math.Max(0, origin.Y);
                var right = Math.Min(layerSize.Width, origin.X + target.ActualWidth);
                var bottomEdge = Math.Min(layerSize.Height, origin.Y + target.ActualHeight);
                var inside = framePos.X <= left + 0.5 && framePos.Y <= top + 0.5 &&
                             framePos.X + frame.ActualWidth >= right - 0.5 &&
                             framePos.Y + frame.ActualHeight >= bottomEdge - 0.5;
                if (frame.Opacity < 0.5 || !inside)
                {
                    Console.WriteLine($"TOUR FAIL [{lang} step={step}] frame {framePos.X:F1},{framePos.Y:F1} " +
                                      $"{frame.ActualWidth:F1}x{frame.ActualHeight:F1} does not cover {targetName} " +
                                      $"at {origin.X:F1},{origin.Y:F1} {target.ActualWidth:F1}x{target.ActualHeight:F1}");
                    ok = false;
                }
                if (dim.Data is not CombinedGeometry)
                {
                    Console.WriteLine($"TOUR FAIL [{lang} step={step}] dim has no hole for {targetName}");
                    ok = false;
                }
            }
            else
            {
                Console.WriteLine($"TOUR FAIL [{lang} step={step}] target {targetName} is not visible");
                ok = false;
            }

            var count = 0;
            void Visit(DependencyObject node)
            {
                if (node is UIElement el && el.Visibility != Visibility.Visible) return;
                if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text))
                {
                    count++;
                    var problem = Clipped(t);
                    if (problem != null)
                    {
                        ok = false;
                        Console.WriteLine($"CLIP-TEXT [tour {lang} step={step}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(layer);
            Console.WriteLine($"TOUR {lang} {size.Width}x{size.Height} step={step} checked={count} " +
                              $"callout={callout.ActualWidth:F0}x{callout.ActualHeight:F0} target={targetName ?? "center"}");
            if (count < 3)
            {
                Console.WriteLine($"TOUR FAIL [{lang} step={step}] empty card");
                ok = false;
            }
        }

        // После закрытия слой скрыт, а обучение считается пройденным.
        end.Invoke(window, new object[] { false });
        if (layer.Visibility != Visibility.Collapsed || !App.Store.Current.OnboardingCompleted ||
            App.Store.Current.OnboardingStep != 0)
        {
            Console.WriteLine($"TOUR FAIL [{lang}] not closed cleanly: layer={layer.Visibility} " +
                              $"completed={App.Store.Current.OnboardingCompleted} step={App.Store.Current.OnboardingStep}");
            ok = false;
        }

        // Повторный запуск из справки: снова с первого шага, настройки и приложения не сбрасываются,
        // а обычный StartTour после пройденного обучения по-прежнему ничего не делает.
        start.Invoke(window, new object[] { false });
        if (layer.Visibility != Visibility.Collapsed)
        {
            Console.WriteLine($"TOUR FAIL [{lang}] completed tour started again without help");
            ok = false;
        }
        var replay = typeof(MainWindow).GetMethod("StartTourFromHelp", flags)
            ?? throw new InvalidOperationException("StartTourFromHelp not found");
        App.Store.Current.OnboardingStep = 4;
        App.Store.Current.DuckLevelPercent = 37;
        var sourcesBefore = string.Join(",", App.Store.Current.Sources);
        replay.Invoke(window, null);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var title = (TextBlock)window.FindName("TourTitle");
        if (layer.Visibility != Visibility.Visible ||
            title.Text != Loc.T(OnboardingTour.Steps[0].Title) ||
            App.Store.Current.DuckLevelPercent != 37 ||
            string.Join(",", App.Store.Current.Sources) != sourcesBefore)
        {
            Console.WriteLine($"TOUR FAIL [{lang}] replay layer={layer.Visibility} title='{title.Text}' " +
                              $"level={App.Store.Current.DuckLevelPercent}");
            ok = false;
        }
        else
        {
            Console.WriteLine($"TOUR {lang} replay=ok step={OnboardingTour.Steps[0].Title} level=kept");
        }
        end.Invoke(window, new object[] { false });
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
        foreach (var name in new[] { "DisabledBanner", "EchoBanner", "AutoAddBanner" })
            if (window.FindName(name) is FrameworkElement candidate && candidate.Visibility == Visibility.Visible)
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

    /// <summary>Плашки «эхо» и «добавить приложение» показываются по одной под заголовком.</summary>
    private static bool CheckBannerSlot(MainWindow window, FrameworkElement root)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var echo = typeof(MainWindow).GetField("_echoBannerWanted", flags);
        var auto = typeof(MainWindow).GetField("_autoAddBannerWanted", flags);
        var sync = typeof(MainWindow).GetMethod("SyncTapeBanners", flags);
        if (echo == null || auto == null || sync == null)
        {
            Console.WriteLine("BANNER FAIL: SyncTapeBanners internals not found");
            return false;
        }
        echo.SetValue(window, true);
        auto.SetValue(window, true);
        sync.Invoke(window, null);
        var ok = CheckBannerUnderHeader(window, root, "banner-echo+auto");
        var echoBanner = (FrameworkElement)window.FindName("EchoBanner");
        var autoBanner = (FrameworkElement)window.FindName("AutoAddBanner");
        if (echoBanner.Visibility != Visibility.Visible || autoBanner.Visibility == Visibility.Visible)
        {
            Console.WriteLine($"BANNER FAIL: priority echo={echoBanner.Visibility} auto={autoBanner.Visibility}");
            ok = false;
        }
        echo.SetValue(window, false);
        auto.SetValue(window, false);
        sync.Invoke(window, null);
        var header = (FrameworkElement)window.FindName("TapeHeader");
        if (header.Visibility != Visibility.Visible)
        {
            Console.WriteLine("BANNER FAIL: header not restored");
            ok = false;
        }
        if (ok) Console.WriteLine("BANNERS under-header=ok priority=echo");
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
    /// а управление профилями открывается из списка разделов настроек.
    /// </summary>
    private static bool CheckProfiles(MainWindow window, bool visible, string label)
    {
        var bar = window.FindName("ProfileBar") as FrameworkElement;
        var removed = window.FindName("ProfileColumn") == null;
        var list = window.FindName("SectionList") as Panel;
        var toc = list?.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "ProfileManager");
        var ok = bar != null && removed && toc != null && (visible
            ? bar.Visibility == Visibility.Visible
            : bar.Visibility == Visibility.Collapsed);
        if (ok && visible)
        {
            toc!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var manager = window.FindName("ProfileManager") as FrameworkElement;
            var duck = window.FindName("SettingsCardDuck") as FrameworkElement;
            ok = manager?.Visibility == Visibility.Visible && duck?.Visibility == Visibility.Collapsed;
            if (list!.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "SettingsCardDuck") is Button first)
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Console.WriteLine(ok
            ? $"PROFILES [{label}] bar={bar!.Visibility} section=toc-ok column=absent"
            : $"PROFILES FAIL [{label}] bar={bar?.Visibility} section={(toc != null)} column-removed={removed}");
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
    /// Футер «Настроек» — одна короткая строка: версия, ссылка changelog и путь к файлу настроек.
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
        var ok = links == 2 &&
                 bottomText.Contains("DuckTape", StringComparison.Ordinal) &&
                 bottomText.Contains("changelog", StringComparison.Ordinal) &&
                 bottomText.Contains(SettingsStore.SettingsPath, StringComparison.Ordinal) &&
                 !bottomText.Contains(Loc.T("Что нового"), StringComparison.Ordinal) &&
                 !bottomText.Contains(Loc.T("Как это работает"), StringComparison.Ordinal) &&
                 !bottomText.Contains(Loc.T("История на GitHub"), StringComparison.Ordinal);
        Console.WriteLine(ok ? $"FOOTER [{lang}] links=2 changelog=ok" : $"FOOTER FAIL [{lang}] links={links} bottom='{bottomText}'");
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

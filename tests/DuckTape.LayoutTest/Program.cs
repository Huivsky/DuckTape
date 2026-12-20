// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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
        var baseHeight = window.Height;
        if (!CheckNoTapeScroll(window, root, "startup")) return 4;
        if (!CheckButtonTemplate()) return 4;

        var applyFixed = typeof(MainWindow).GetMethod("ApplyFixedWindowSize",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ApplyFixedWindowSize not found");

        // Панель профилей меняет высоту окна; размер по-прежнему фиксируется и лента не прокручивается.
        App.Store.Current.ShowProfiles = true;
        window.ReloadFromSettings();
        applyFixed.Invoke(window, null);
        if (!CheckFixedWindow(window, "profiles") || !CheckNoTapeScroll(window, root, "profiles")) return 4;
        if (window.Height <= baseHeight + 0.5)
        {
            Console.WriteLine($"PROFILES FAIL: height {baseHeight} -> {window.Height}");
            return 4;
        }

        // Смена языка пересчитывает фиксированный размер под новые подписи.
        var other = lang == "ru" ? "en" : "ru";
        Loc.SetLanguage(other);
        if (!CheckFixedWindow(window, "lang " + other) || !CheckNoTapeScroll(window, root, "lang " + other)) return 4;
        Loc.SetLanguage(lang);
        if (!CheckFixedWindow(window, "lang " + lang) || !CheckNoTapeScroll(window, root, "lang " + lang)) return 4;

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
        if (!CheckSearch(window, root, size)) issues++;
        if (!CheckOnboarding(lang, engine)) issues++;
        if (!CheckHelp(lang)) issues++;
        if (!CheckWhatsNew(lang)) issues++;
        Console.WriteLine($"TEXT TOTAL problems={issues}");
        return issues == 0 ? 0 : 4;
    }

    /// <summary>Справка «Как это работает»: схемы и подписи помещаются в окно.</summary>
    private static bool CheckHelp(string lang)
    {
        var ok = true;
        var window = new HelpWindow();
        var root = (FrameworkElement)window.Content;
        var size = new Size(window.Width, window.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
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
                    Console.WriteLine($"CLIP-TEXT [help {lang}] {t.Name} {problem}: {t.Text}");
                }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Visit(VisualTreeHelper.GetChild(node, i));
        }
        Visit(root);
        Console.WriteLine($"HELP {lang} {size.Width}x{size.Height} checked={count}");
        if (count < 10)
        {
            Console.WriteLine($"HELP FAIL [{lang}] empty content");
            ok = false;
        }
        window.Close();
        return ok;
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
                        Console.WriteLine($"CLIP-TEXT [whatsnew {lang} update={update}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(root);
            Console.WriteLine($"WHATSNEW {lang} update={update} {size.Width}x{size.Height} checked={count}");
            if (count < 8)
            {
                Console.WriteLine($"WHATSNEW FAIL [{lang} update={update}] empty content");
                ok = false;
            }
            window.Close();
        }
        return ok;
    }

    /// <summary>Мастер первого запуска: каждый шаг помещается в окно, без обрезанных подписей.</summary>
    private static bool CheckOnboarding(string lang, AudioDuckingEngine engine)
    {
        var ok = true;
        var window = new OnboardingWindow(App.Store, engine, () => null, () => { }, false);
        var root = (FrameworkElement)window.Content;
        var size = new Size(window.Width, window.Height);
        var go = typeof(OnboardingWindow).GetMethod("GoToStep", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("GoToStep not found");
        for (var step = 0; step <= 3; step++)
        {
            go.Invoke(window, new object[] { step });
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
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
                        Console.WriteLine($"CLIP-TEXT [onboarding {lang} step={step}] {t.Name} {problem}: {t.Text}");
                    }
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(VisualTreeHelper.GetChild(node, i));
            }
            Visit(root);
            Console.WriteLine($"ONBOARDING {lang} {size.Width}x{size.Height} step={step} checked={count}");
            if (count < 3)
            {
                Console.WriteLine($"ONBOARDING FAIL [{lang} step={step}] empty step");
                ok = false;
            }
        }
        window.Close();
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

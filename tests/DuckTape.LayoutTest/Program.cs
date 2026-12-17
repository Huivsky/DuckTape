// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        if (args.Length != 3 || args[0] is not ("ru" or "en") ||
            !int.TryParse(args[1], out var width) || !int.TryParse(args[2], out var height)) return 3;
        var folder = Directory.CreateTempSubdirectory("ducktape-layout-");
        Environment.SetEnvironmentVariable(SettingsStore.DataDirVariable, folder.FullName);
        try { return Check(args[0], new Size(width, height)); }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 3; }
        finally { folder.Delete(true); }
    }

    private static int Check(string lang, Size size)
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
        if (size.Width < window.MinWidth || size.Height < window.MinHeight) return 3;
        window.ReloadFromSettings();
        if (!CheckMirror(window))
        {
            Console.WriteLine("MIRROR FAIL: Quick setup level/sensitivity are not synchronized");
            return 4;
        }
        // Включаем предел громкости, чтобы проверить и вторую строку ползунка у целей.
        App.Store.Current.VolumeLimitEnabled = true;
        window.ReloadFromSettings();
        var root = (FrameworkElement)window.Content;
        var issues = 0;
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
            Console.WriteLine($"TEXT {lang} {size.Width}x{size.Height} {id} checked={count}");
            if (paneCount == 0) throw new InvalidOperationException("Empty pane: " + id);
            pane.Visibility = Visibility.Collapsed;
        }
        Console.WriteLine($"TEXT TOTAL problems={issues}");
        return issues == 0 ? 0 : 4;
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

        // Перетаскивание мышью даёт любое целое, а круглые 5 % притягивают к себе; Shift — без притяжения.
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

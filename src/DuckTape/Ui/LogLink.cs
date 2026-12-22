// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DuckTape.Diagnostics;

namespace DuckTape.Ui;

/// <summary>Текст статуса, в котором имя duck.log становится ссылкой для открытия журнала.</summary>
public static class LogLink
{
    private const string FileName = "duck.log";

    public static void SetText(TextBlock target, string text)
    {
        var index = text.IndexOf(FileName, StringComparison.Ordinal);
        if (index < 0)
        {
            target.Inlines.Clear();
            target.Text = text;
            return;
        }

        target.Inlines.Clear();
        if (index > 0) target.Inlines.Add(new Run(text[..index]));
        var link = new Hyperlink(new Run(FileName))
        {
            TextDecorations = TextDecorations.Underline
        };
        if (target.TryFindResource("Amber") is Brush amber) link.Foreground = amber;
        link.Click += (_, _) => Open(Window.GetWindow(target));
        target.Inlines.Add(link);
        var rest = text[(index + FileName.Length)..];
        if (rest.Length > 0) target.Inlines.Add(new Run(rest));
    }

    private static void Open(Window? owner)
    {
        if (Log.TryOpen(out var error)) return;
        var message = Loc.T("Не удалось открыть duck.log: ") + error;
        if (owner != null)
            MessageBox.Show(owner, message, "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(message, "DuckTape", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

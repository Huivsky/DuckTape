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
using System.IO;
using DuckTape.Settings;

namespace DuckTape.Diagnostics;

/// <summary>
/// Тихий дневник проблем. Пишет в <c>%APPDATA%\DuckTape\duck.log</c>, одной строкой на событие,
/// не чаще, чем раз в <see cref="ThrottleWindow"/> для одного и того же этапа, чтобы одна
/// сломанная сессия Core Audio не превращала лог в мегабайтный спам.
/// Ротация: когда файл переваливает за <see cref="MaxBytes"/>, старый переименовывается в <c>duck.log.old</c>.
/// </summary>
public static class Log
{
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, DateTime> LastWriteByStage = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan ThrottleWindow = TimeSpan.FromSeconds(10);
    private const long MaxBytes = 512 * 1024;

    public static Action<string, string>? Observer; // для UI/тестов: (stage, message)

    public static string FilePath => Path.Combine(SettingsStore.Folder, "duck.log");

    public static void Warn(string stage, Exception ex) => Write("WARN", stage, Describe(ex));

    public static void Warn(string stage, string message) => Write("WARN", stage, message);

    public static void Info(string stage, string message) => Write("INFO", stage, message);

    private static void Write(string level, string stage, string message)
    {
        try
        {
            var now = DateTime.UtcNow;
            lock (Gate)
            {
                if (LastWriteByStage.TryGetValue(stage, out var last) && now - last < ThrottleWindow)
                    return;
                LastWriteByStage[stage] = now;

                try { Directory.CreateDirectory(SettingsStore.Folder); } catch { }
                try
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        var old = FilePath + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                }
                catch { }

                var line = DateTime.Now.ToString("s") + " [" + level + "] " + stage + ": " + message + Environment.NewLine;
                try { File.AppendAllText(FilePath, line); } catch { }
            }

            try { Observer?.Invoke(stage, message); } catch { }
        }
        catch
        {
            // Диагностика не должна ронять приложение.
        }
    }

    /// <summary>
    /// Открывает duck.log в программе по умолчанию для .log/.txt. Если файла ещё нет
    /// (ошибок не было), создаёт его с одной строкой, чтобы пользователь не увидел «файл не найден».
    /// </summary>
    public static bool TryOpen(out string error)
    {
        error = "";
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            if (!File.Exists(FilePath))
            {
                File.AppendAllText(FilePath, DateTime.Now.ToString("s") + " [INFO] log: журнал создан, ошибок пока не было" + Environment.NewLine);
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = FilePath,
                    UseShellExecute = true
                });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // У .log нет ассоциации, поэтому открываем Блокнотом.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    Arguments = "\"" + FilePath + "\"",
                    UseShellExecute = true
                });
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Warn("log.open", ex);
            return false;
        }
    }

    private static string Describe(Exception ex)
    {
        var inner = ex.InnerException == null ? "" : " | inner: " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message;
        return ex.GetType().Name + ": " + ex.Message + inner;
    }
}

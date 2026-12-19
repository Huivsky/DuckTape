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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using DuckTape.Audio;
using Microsoft.Win32;

namespace DuckTape.Ui;

/// <summary>Откуда взята иконка приложения. Порядок перечисления задаёт порядок приоритета.</summary>
public enum IconOrigin
{
    RunningProcess,
    Installed,
    Embedded,
    Letter
}

/// <summary>
/// Поиск .exe приложения для иконки: сначала запущенный процесс, затем установленное на ПК
/// (App Paths, Uninstall, ярлыки меню «Пуск», известные пути). Сеть не используется.
/// Чистая логика (нормализация имени, шаблоны путей, приоритет) не трогает систему и проверяется smoke-тестом.
/// </summary>
public static class AppIconLocator
{
    // ─────────── чистая логика ───────────

    /// <summary>Ключ приложения: без пробелов по краям, без <c>.exe</c> и <c>*</c>, в нижнем регистре.</summary>
    public static string NormalizeName(string? process)
    {
        var v = (process ?? "").Trim().Trim('*').Trim();
        if (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) v = v[..^4];
        return v.Trim('*').Trim().ToLowerInvariant();
    }

    /// <summary>Приоритет: иконка запущенного exe → установленный exe → вшитая → плитка с буквой.</summary>
    public static IconOrigin ChooseOrigin(bool hasRunning, bool hasInstalled, bool hasEmbedded)
    {
        if (hasRunning) return IconOrigin.RunningProcess;
        if (hasInstalled) return IconOrigin.Installed;
        return hasEmbedded ? IconOrigin.Embedded : IconOrigin.Letter;
    }

    /// <summary>Имена exe (без расширения), под которыми приложение может лежать на диске.</summary>
    public static IReadOnlyList<string> ExeCandidates(string key)
    {
        key = NormalizeName(key);
        return key switch
        {
            "yandexmusic" or "яндекс музыка" => new[] { "Яндекс Музыка", "YandexMusic" },
            "ts3client_win64" or "teamspeak" => new[] { "ts3client_win64", "TeamSpeak" },
            "ms-teams" or "teams" => new[] { "ms-teams", "Teams" },
            _ => key.Length == 0 ? Array.Empty<string>() : new[] { key }
        };
    }

    private static readonly Dictionary<string, string[]> KnownTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = new[] { @"%LOCALAPPDATA%\Discord\app-*\Discord.exe" },
        ["telegram"] = new[] { @"%APPDATA%\Telegram Desktop\Telegram.exe" },
        ["spotify"] = new[] { @"%APPDATA%\Spotify\Spotify.exe" },
        ["yandexmusic"] = new[] { @"%LOCALAPPDATA%\Programs\YandexMusic\Яндекс Музыка.exe", @"%LOCALAPPDATA%\Programs\YandexMusic\YandexMusic.exe" },
        ["яндекс музыка"] = new[] { @"%LOCALAPPDATA%\Programs\YandexMusic\Яндекс Музыка.exe" },
        ["browser"] = new[] { @"%LOCALAPPDATA%\Yandex\YandexBrowser\Application\browser.exe" },
        ["firefox"] = new[] { @"%ProgramFiles%\Mozilla Firefox\firefox.exe", @"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe" },
        ["chrome"] = new[] { @"%ProgramFiles%\Google\Chrome\Application\chrome.exe", @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe", @"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe" },
        ["msedge"] = new[] { @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe" },
        ["opera"] = new[] { @"%LOCALAPPDATA%\Programs\Opera\opera.exe", @"%LOCALAPPDATA%\Programs\Opera GX\opera.exe", @"%ProgramFiles%\Opera\opera.exe" },
        ["vlc"] = new[] { @"%ProgramFiles%\VideoLAN\VLC\vlc.exe", @"%ProgramFiles(x86)%\VideoLAN\VLC\vlc.exe" },
        ["aimp"] = new[] { @"%ProgramFiles%\AIMP\AIMP.exe", @"%ProgramFiles(x86)%\AIMP\AIMP.exe" },
        ["foobar2000"] = new[] { @"%ProgramFiles%\foobar2000\foobar2000.exe", @"%ProgramFiles(x86)%\foobar2000\foobar2000.exe" },
        ["ts3client_win64"] = new[] { @"%ProgramFiles%\TeamSpeak 3 Client\ts3client_win64.exe", @"%LOCALAPPDATA%\TeamSpeak 3 Client\ts3client_win64.exe" },
        ["teamspeak"] = new[] { @"%LOCALAPPDATA%\Programs\TeamSpeak\TeamSpeak.exe", @"%ProgramFiles%\TeamSpeak\TeamSpeak.exe" },
        ["zoom"] = new[] { @"%APPDATA%\Zoom\bin\Zoom.exe", @"%ProgramFiles%\Zoom\bin\Zoom.exe" },
        ["skype"] = new[] { @"%ProgramFiles(x86)%\Microsoft\Skype for Desktop\Skype.exe", @"%ProgramFiles%\Microsoft\Skype for Desktop\Skype.exe" },
        ["steam"] = new[] { @"%ProgramFiles(x86)%\Steam\steam.exe", @"%ProgramFiles%\Steam\steam.exe" },
    };

    public static IReadOnlyList<string> KnownPathTemplates(string key) =>
        KnownTemplates.TryGetValue(NormalizeName(key), out var t) ? t : Array.Empty<string>();

    /// <summary>
    /// Разворачивает шаблон вида <c>%LOCALAPPDATA%\Discord\app-*\Discord.exe</c> в существующий путь.
    /// <c>*</c> допускается в именах папок и файла; из нескольких совпадений берётся последнее по имени
    /// (для <c>app-1.0.9xxx</c> это самая новая версия). Файловая система передаётся снаружи, чтобы тест
    /// мог подставить фейковую.
    /// </summary>
    public static string? ResolveTemplate(
        string template,
        Func<string, string?> getEnv,
        Func<string, string, IEnumerable<string>> listChildren,
        Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        var segments = template.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = new List<string> { "" };

        for (var i = 0; i < segments.Length; i++)
        {
            var seg = ExpandEnv(segments[i], getEnv);
            if (seg == null) return null;
            var last = i == segments.Length - 1;
            var next = new List<string>();
            foreach (var basePath in current)
            {
                if (seg.IndexOf('*') >= 0)
                {
                    IEnumerable<string> children;
                    try { children = listChildren(basePath, seg); }
                    catch { continue; }
                    next.AddRange(children
                        .Where(c => AudioDuckingEngine.IsProcessMatch(Path.GetFileName(c), seg))
                        .OrderByDescending(c => c, StringComparer.OrdinalIgnoreCase));
                }
                else
                {
                    next.Add(basePath.Length == 0 ? seg : basePath.TrimEnd('\\') + "\\" + seg);
                }
            }
            if (next.Count == 0) return null;
            current = next;
            if (last) return current.FirstOrDefault(fileExists);
        }
        return null;
    }

    private static string? ExpandEnv(string segment, Func<string, string?> getEnv)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < segment.Length)
        {
            var start = segment.IndexOf('%', i);
            if (start < 0) { sb.Append(segment, i, segment.Length - i); break; }
            var end = segment.IndexOf('%', start + 1);
            if (end < 0) { sb.Append(segment, i, segment.Length - i); break; }
            sb.Append(segment, i, start - i);
            var value = getEnv(segment.Substring(start + 1, end - start - 1));
            if (string.IsNullOrEmpty(value)) return null;
            sb.Append(value.TrimEnd('\\'));
            i = end + 1;
        }
        return sb.ToString();
    }

    /// <summary>Путь из значения реестра вроде <c>"C:\App\app.exe",0</c>.</summary>
    public static string CleanIconPath(string? raw)
    {
        var v = (raw ?? "").Trim();
        if (v.Length == 0) return "";
        if (v.StartsWith("\"", StringComparison.Ordinal))
        {
            var close = v.IndexOf('"', 1);
            return close > 0 ? v.Substring(1, close - 1) : v.Trim('"');
        }
        var comma = v.LastIndexOf(',');
        if (comma > 0 && int.TryParse(v[(comma + 1)..].Trim(), out _)) v = v[..comma];
        return v.Trim().Trim('"');
    }

    // ─────────── запущенные процессы ───────────

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

    /// <summary>
    /// Путь exe процесса через <c>QueryFullProcessImageName</c>: работает и для процессов с повышенными
    /// правами, и для другой разрядности, в отличие от <c>Process.MainModule</c>.
    /// </summary>
    public static string? ImagePathOf(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var size = 1024u;
            var sb = new StringBuilder((int)size);
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>exe первого запущенного процесса с этим именем или подходящего под шаблон с <c>*</c>.</summary>
    public static string? FindRunningExe(string nameOrPattern)
    {
        if (string.IsNullOrWhiteSpace(nameOrPattern)) return null;
        var isPattern = nameOrPattern.IndexOf('*') >= 0;
        Process[] processes;
        try
        {
            processes = isPattern
                ? Process.GetProcesses()
                : ExeCandidates(nameOrPattern).SelectMany(Process.GetProcessesByName).ToArray();
        }
        catch { return null; }

        string? found = null;
        foreach (var p in processes)
        {
            try
            {
                if (found == null && (!isPattern || AudioDuckingEngine.IsProcessMatch(p.ProcessName, nameOrPattern)))
                {
                    var path = ImagePathOf(p.Id);
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) found = path;
                }
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }
        return found;
    }

    // ─────────── установленные приложения ───────────

    private static readonly object IndexGate = new();
    private static List<(string Icon, string Location)>? _uninstall;
    private static Dictionary<string, string>? _startMenu;

    /// <summary>Установленный exe приложения или <c>null</c>. Медленно при первом вызове, поэтому только фоновый поток.</summary>
    public static string? FindInstalledExe(string process)
    {
        var key = NormalizeName(process);
        if (key.Length == 0) return null;
        var names = ExeCandidates(key);

        foreach (var name in names)
        {
            var viaAppPaths = FromAppPaths(name);
            if (viaAppPaths != null) return viaAppPaths;
        }

        foreach (var name in names)
        {
            var viaUninstall = FromUninstall(name);
            if (viaUninstall != null) return viaUninstall;
        }

        var menu = StartMenuIndex();
        foreach (var name in names)
            if (menu.TryGetValue(name.ToLowerInvariant(), out var lnkTarget) && File.Exists(lnkTarget)) return lnkTarget;

        foreach (var template in KnownPathTemplates(key))
        {
            var path = ResolveTemplate(template, Environment.GetEnvironmentVariable, ListChildren, File.Exists);
            if (path != null) return path;
        }
        return null;
    }

    private static IEnumerable<string> ListChildren(string dir, string pattern)
    {
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        return Directory.EnumerateFileSystemEntries(dir, pattern);
    }

    private static string? FromAppPaths(string name)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name + ".exe");
                var path = CleanIconPath(key?.GetValue(null) as string);
                if (path.Length > 0 && File.Exists(path)) return path;
            }
            catch { }
        }
        return null;
    }

    private static string? FromUninstall(string name)
    {
        var exeName = name + ".exe";
        foreach (var (icon, location) in UninstallIndex())
        {
            try
            {
                if (icon.Length > 0 && string.Equals(Path.GetFileName(icon), exeName, StringComparison.OrdinalIgnoreCase) && File.Exists(icon))
                    return icon;
                if (location.Length > 0)
                {
                    var candidate = Path.Combine(location, exeName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
        }
        return null;
    }

    private static List<(string Icon, string Location)> UninstallIndex()
    {
        lock (IndexGate)
        {
            if (_uninstall != null) return _uninstall;
            var list = new List<(string, string)>();
            var roots = new[]
            {
                (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            };
            foreach (var (hive, path) in roots)
            {
                try
                {
                    using var root = hive.OpenSubKey(path);
                    if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var app = root.OpenSubKey(sub);
                            if (app == null) continue;
                            var icon = CleanIconPath(app.GetValue("DisplayIcon") as string);
                            var location = CleanIconPath(app.GetValue("InstallLocation") as string);
                            if (icon.Length > 0 || location.Length > 0) list.Add((icon, location));
                        }
                        catch { }
                    }
                }
                catch { }
            }
            _uninstall = list;
            return list;
        }
    }

    private static Dictionary<string, string> StartMenuIndex()
    {
        lock (IndexGate)
        {
            if (_startMenu != null) return _startMenu;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            };
            foreach (var root in roots)
            {
                IEnumerable<string> links;
                try { links = Directory.Exists(root) ? Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).ToList() : Enumerable.Empty<string>(); }
                catch { continue; }
                foreach (var lnk in links)
                {
                    var target = ResolveShortcut(lnk);
                    if (string.IsNullOrEmpty(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = Path.GetFileNameWithoutExtension(target).ToLowerInvariant();
                    if (!map.ContainsKey(name)) map[name] = target;
                }
            }
            _startMenu = map;
            return map;
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    private static string? ResolveShortcut(string lnkPath)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var sb = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            var raw = Environment.ExpandEnvironmentVariables(sb.ToString());
            return raw.Length > 0 ? raw : null;
        }
        catch { return null; }
        finally { if (link != null) Marshal.FinalReleaseComObject(link); }
    }
}

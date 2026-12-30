// DuckTape: установщик для Windows.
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

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace DuckTape.Setup;

public sealed class InstallOptions
{
    public string InstallDir { get; set; } = InstallerEngine.DefaultInstallDir;
    public bool DesktopShortcut { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;
    public bool AutoStart { get; set; }
    public bool LaunchAfterInstall { get; set; } = true;
    public bool Register { get; set; } = true;
    public bool CreateShortcuts { get; set; } = true;
    public bool CloseRunning { get; set; }
    /// <summary>Пакетный менеджер (scoop, winget, chocolatey) или null для обычной установки.</summary>
    public string? ManagedBy { get; set; }
}

public sealed record InstallProgress(double Percent, string Status, string Detail, int Step);

public sealed class SetupException : Exception
{
    public SetupException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

public static class InstallerEngine
{
    public const string ProductName = "DuckTape";
    public const string AppExe = "DuckTape.exe";
    public const string UninstallExe = "DuckTapeUninstall.exe";
    public const string ManagedMarker = "DuckTape.managed";
    public const string InstalledManifest = "DuckTape.installed";
    private const string PayloadResource = "DuckTape.Setup.payload.zip";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "DuckTape";
    private const string SoftKey = @"Software\DuckTape";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DuckTape";
    private const string AppPathKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\DuckTape.exe";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName);

    public static string Version =>
        typeof(InstallerEngine).Assembly.GetName().Version?.ToString(3) ?? "0.7.0";

    public static string? GetInstalledDir()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SoftKey, false);
            var dir = key?.GetValue("InstallDir") as string;
            if (IsValidInstallDir(dir)) return Path.GetFullPath(dir!);
            using var uninstall = Registry.CurrentUser.OpenSubKey(UninstallKey, false);
            dir = uninstall?.GetValue("InstallLocation") as string;
            if (IsValidInstallDir(dir)) return Path.GetFullPath(dir!);
        }
        catch (Exception ex)
        {
            SetupLog.Write("read installed dir: " + ex);
        }
        return null;
    }

    public static string? GetInstalledVersion()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SoftKey, false);
            var version = key?.GetValue("Version") as string;
            if (!string.IsNullOrWhiteSpace(version)) return version;
            using var uninstall = Registry.CurrentUser.OpenSubKey(UninstallKey, false);
            return uninstall?.GetValue("DisplayVersion") as string;
        }
        catch
        {
            return null;
        }
    }

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DuckTape.lnk");

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DuckTape.lnk");

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
            return key?.GetValue(RunValue) != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsShortcutFor(string linkPath, string installDir)
    {
        var target = ShellLink.TryGetTargetPath(linkPath);
        return target != null && IsSamePath(Path.GetDirectoryName(target), installDir);
    }

    public static long GetPayloadUncompressedBytes()
    {
        try
        {
            using var stream = OpenPayload();
            if (stream == null) return 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, false);
            return zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).Sum(e => e.Length);
        }
        catch
        {
            return 0;
        }
    }

    public static string FormatMegabytes(long bytes) =>
        Math.Max(1, (long)Math.Ceiling(bytes / (1024.0 * 1024.0))).ToString(CultureInfo.InvariantCulture);

    public static string? ValidateInstallDir(string? rawPath, long requiredBytes)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return Loc.T("Укажите папку установки.");
        string full;
        try
        {
            full = Path.GetFullPath(rawPath.Trim().Trim('"'));
        }
        catch
        {
            return Loc.T("Некорректный путь установки.");
        }
        if (full.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return Loc.T("Некорректный путь установки.");
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && IsSamePath(
                full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            return Loc.T("Нельзя установить приложение в корень диска.");
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windows) && IsUnder(full, windows))
            return Loc.T("Выберите папку вне системных каталогов Windows.");
        try
        {
            if (File.Exists(full)) return Loc.T("Папка уже существует и не пуста. Выберите другую папку.");
            if (Directory.Exists(full))
            {
                if (Directory.EnumerateFileSystemEntries(full).Any() && !IsOwnedInstallDir(full))
                    return Loc.T("Папка уже существует и не пуста. Выберите другую папку.");
            }
            if (requiredBytes > 0)
            {
                var driveRoot = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(driveRoot))
                {
                    var drive = new DriveInfo(driveRoot);
                    if (drive.IsReady && drive.AvailableFreeSpace < requiredBytes + 16L * 1024 * 1024)
                        return Loc.T("Недостаточно свободного места на диске.");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Loc.T("Некорректный путь установки.");
        }
        return null;
    }

    public static bool IsAnyRunning()
    {
        var processes = Process.GetProcessesByName(ProductName);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    public static List<string> RunningExecutablePaths()
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcessesByName(ProductName))
        {
            try
            {
                if (process.HasExited) continue;
                var file = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(file)) paths.Add(Path.GetFullPath(file));
            }
            catch (Exception ex)
            {
                SetupLog.Write($"read running path pid={process.Id}: {ex.Message}");
            }
            finally
            {
                process.Dispose();
            }
        }
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        var unique = new List<string>();
        foreach (var path in paths)
            if (unique.Count == 0 || !IsSamePath(unique[^1], path)) unique.Add(path);
        return unique;
    }

    public static List<string> RunningPathsFrom(string installDir)
    {
        var result = new List<string>();
        foreach (var path in RunningExecutablePaths())
            if (IsSamePath(Path.GetDirectoryName(path), installDir)) result.Add(path);
        return result;
    }

    /// <summary>
    /// Штатно закрывает работающие копии DuckTape через их собственную команду --exit:
    /// движок успевает вернуть громкость и сохранить настройки. Если копия не отвечает,
    /// установка останавливается с просьбой выйти через трей, а не убивает процесс.
    /// </summary>
    public static async Task CloseRunningAsync(CancellationToken cancellationToken)
    {
        if (!IsAnyRunning()) return;
        foreach (var path in RunningExecutablePaths())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RequestExitAsync(path, cancellationToken).ConfigureAwait(false);
        }

        // На медленном ПК и при проверке антивирусом закрытие и возврат громкости
        // могут занять заметно больше времени, чем несколько секунд.
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (IsAnyRunning())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DateTime.UtcNow >= deadline)
                throw new SetupException(Loc.T("Не удалось закрыть запущенный DuckTape. Выйдите через меню в трее и повторите установку."));
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RequestExitAsync(string executablePath, CancellationToken cancellationToken)
    {
        Process? request = null;
        try
        {
            SetupLog.Write("request graceful exit: " + executablePath);
            var info = new ProcessStartInfo(executablePath, "--exit")
            {
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            request = Process.Start(info);
            if (request == null) return;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Вспомогательному процессу --exit нужно время на запуск и проверку файла
            // антивирусом; 1,5 с на медленном ПК недостаточно.
            timeout.CancelAfter(8000);
            try
            {
                await request.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                SetupLog.Write("exit helper timed out: " + executablePath);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetupLog.Write("exit request failed: " + ex.Message);
        }
        finally
        {
            if (request != null)
            {
                try { if (!request.HasExited) request.Kill(true); } catch { }
                request.Dispose();
            }
        }
    }

    public static async Task InstallAsync(
        InstallOptions options,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.InstallDir))
            throw new SetupException(Loc.T("Укажите папку установки."));

        var target = Path.GetFullPath(options.InstallDir.Trim().Trim('"'));
        SetupLog.Write($"install start dir='{target}' desktop={options.DesktopShortcut} autostart={options.AutoStart} launch={options.LaunchAfterInstall} close={options.CloseRunning}");

        var validation = ValidateInstallDir(target, GetPayloadUncompressedBytes());
        if (validation != null) throw new SetupException(validation);

        if (options.CloseRunning)
        {
            if (IsAnyRunning())
            {
                progress?.Report(new InstallProgress(1, Loc.T("Завершаем…"), Loc.T("Закрываем запущенный DuckTape…"), 0));
                await CloseRunningAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        else if (RunningPathsFrom(target).Count > 0)
        {
            throw new SetupException(Loc.T("DuckTape запущен из папки установки. Закройте его и повторите установку."));
        }

        progress?.Report(new InstallProgress(1, Loc.T("Подготовка…"), target, 0));
        var createdTarget = !Directory.Exists(target);
        string? staging = null;
        try
        {
            try
            {
                Directory.CreateDirectory(target);
            }
            catch (Exception ex)
            {
                throw new SetupException(Loc.F("Не удалось создать папку установки: {0}", ex.Message), ex);
            }

            staging = Path.Combine(target, ".install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

            List<string> installedRelativePaths;
            using (var stream = OpenPayload() ?? throw new SetupException(Loc.T("В установщике повреждены данные приложения.")))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, false))
            {
                var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                installedRelativePaths = entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                var hasApp = entries.Any(e => string.Equals(e.Name, AppExe, StringComparison.OrdinalIgnoreCase));
                var hasUninstaller = entries.Any(e => string.Equals(e.Name, UninstallExe, StringComparison.OrdinalIgnoreCase));
                if (entries.Count == 0 || !hasApp || !hasUninstaller)
                    throw new SetupException(Loc.T("В установщике повреждены данные приложения."));
                var total = Math.Max(1L, entries.Sum(e => e.Length));
                long done = 0;
                var lastPercent = -1;
                var stagingRoot = staging + Path.DirectorySeparatorChar;
                for (var i = 0; i < entries.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = entries[i];
                    var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    var destination = Path.GetFullPath(Path.Combine(staging, relative));
                    if (!destination.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                        throw new SetupException(Loc.T("В установщике повреждены данные приложения."));
                    var folder = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

                    using (var input = entry.Open())
                    using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
                    {
                        var buffer = new byte[128 * 1024];
                        int read;
                        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                            done += read;
                            var percent = 2 + (int)(78.0 * done / total);
                            if (percent != lastPercent)
                            {
                                lastPercent = percent;
                                var status = Loc.T("Распаковка файлов…");
                                var detail = Loc.F("Файл {0} из {1} · {2}",
                                    i + 1, entries.Count, Path.GetFileName(entry.Name));
                                progress?.Report(new InstallProgress(percent, status, detail, 0));
                            }
                        }
                    }
                    SetupLog.Write($"extracted {entry.FullName} ({entry.Length} bytes)");
                }

                // Move fully extracted files into place; the 150 MB executable moves instantly within the same folder.
                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    var source = Path.GetFullPath(Path.Combine(staging, relative));
                    var destination = Path.GetFullPath(Path.Combine(target, relative));
                    var targetRoot = target + Path.DirectorySeparatorChar;
                    if (!destination.StartsWith(targetRoot, StringComparison.OrdinalIgnoreCase))
                        throw new SetupException(Loc.T("В установщике повреждены данные приложения."));
                    var folder = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                    File.Move(source, destination, overwrite: true);
                }
            }

            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch (Exception ex)
            {
                SetupLog.Write("cleanup staging: " + ex.Message);
            }
            staging = null;

            try
            {
                File.WriteAllLines(Path.Combine(target, InstalledManifest), installedRelativePaths);
            }
            catch (Exception ex)
            {
                throw new SetupException(Loc.F("Не удалось записать параметры установки: {0}", ex.Message), ex);
            }
            WriteManagedMarker(target, options.ManagedBy);
            SetupLog.Write("managed marker: " + (options.ManagedBy ?? "none"));

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new InstallProgress(82, Loc.T("Создание ярлыков…"), StartMenuShortcutPath, 1));
            var targetExe = Path.Combine(target, AppExe);
            if (options.CreateShortcuts)
            {
                try
                {
                    if (options.StartMenuShortcut)
                        ShellLink.Create(StartMenuShortcutPath, targetExe, target,
                            "DuckTape: музыка тише, голос слышен", targetExe);
                    else if (IsShortcutFor(StartMenuShortcutPath, target))
                        File.Delete(StartMenuShortcutPath);
                    if (options.DesktopShortcut)
                        ShellLink.Create(DesktopShortcutPath, targetExe, target,
                            "DuckTape: музыка тише, голос слышен", targetExe);
                    else if (IsShortcutFor(DesktopShortcutPath, target))
                        File.Delete(DesktopShortcutPath);
                }
                catch (Exception ex)
                {
                    throw new SetupException(Loc.F("Не удалось создать ярлык: {0}", ex.Message), ex);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new InstallProgress(90, Loc.T("Регистрация в Windows…"), UninstallKey, 2));
            if (options.Register)
            {
                try
                {
                    WriteRegistration(options, target, targetExe);
                }
                catch (Exception ex)
                {
                    throw new SetupException(Loc.F("Не удалось записать параметры установки: {0}", ex.Message), ex);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new InstallProgress(99, Loc.T("Завершаем…"), target, 2));
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
            progress?.Report(new InstallProgress(100, Loc.T("Готово!"), target, 2));
            SetupLog.Write("install complete");
        }
        catch (OperationCanceledException)
        {
            CleanupStaging(staging);
            CleanupEmptyTarget(target, createdTarget);
            SetupLog.Write("install canceled");
            throw;
        }
        catch (SetupException ex)
        {
            CleanupStaging(staging);
            CleanupEmptyTarget(target, createdTarget);
            SetupLog.Write("install error: " + ex);
            throw;
        }
        catch (Exception ex)
        {
            CleanupStaging(staging);
            CleanupEmptyTarget(target, createdTarget);
            SetupLog.Write("install unexpected: " + ex);
            throw new SetupException(Loc.F("Не удалось распаковать файлы: {0}", ex.Message), ex);
        }
    }

    public static Process? LaunchInstalled(string installDir, bool trayMode = false,
        string? language = null, string? previousVersion = null, bool autoUpdate = false)
    {
        var target = Path.GetFullPath(installDir.Trim().Trim('"'));
        var exe = Path.Combine(target, AppExe);
        if (!File.Exists(exe)) throw new SetupException(Loc.T("В установщике повреждены данные приложения."));
        try
        {
            var arguments = LaunchArgs.Build(trayMode, language, previousVersion, autoUpdate);
            var info = new ProcessStartInfo(exe)
            {
                WorkingDirectory = target,
                UseShellExecute = true
            };
            if (arguments.Length > 0) info.Arguments = arguments;
            SetupLog.Write("launch " + exe + (arguments.Length > 0 ? " " + arguments : string.Empty));
            return Process.Start(info);
        }
        catch (Exception ex)
        {
            throw new SetupException(Loc.F("Приложение установлено, но не удалось запустить DuckTape: {0}", ex.Message), ex);
        }
    }

    private static void WriteManagedMarker(string target, string? managedBy)
    {
        var marker = Path.Combine(target, ManagedMarker);
        try
        {
            if (string.IsNullOrWhiteSpace(managedBy))
            {
                // Обычная установка поверх копии от пакетного менеджера снова делает копию самообновляемой.
                if (File.Exists(marker)) File.Delete(marker);
                return;
            }
            File.WriteAllText(marker, managedBy.Trim().ToLowerInvariant());
        }
        catch (Exception ex)
        {
            throw new SetupException(Loc.F("Не удалось записать параметры установки: {0}", ex.Message), ex);
        }
    }

    private static void WriteRegistration(InstallOptions options, string target, string targetExe)
    {
        var version = Version;
        using (var key = Registry.CurrentUser.CreateSubKey(SoftKey, true))
        {
            key.SetValue("InstallDir", target, RegistryValueKind.String);
            key.SetValue("Version", version, RegistryValueKind.String);
            key.SetValue("InstalledAt", DateTime.Now.ToString("s", CultureInfo.InvariantCulture), RegistryValueKind.String);
        }

        long installedBytes = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
            {
                try { installedBytes += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }

        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey, true))
        {
            key.SetValue("DisplayName", ProductName, RegistryValueKind.String);
            key.SetValue("DisplayVersion", version, RegistryValueKind.String);
            key.SetValue("Publisher", "Hoovsky", RegistryValueKind.String);
            key.SetValue("DisplayIcon", targetExe + ",0", RegistryValueKind.String);
            key.SetValue("InstallLocation", target + Path.DirectorySeparatorChar, RegistryValueKind.String);
            key.SetValue("UninstallString", "\"" + Path.Combine(target, UninstallExe) + "\"", RegistryValueKind.String);
            key.SetValue("QuietUninstallString", "\"" + Path.Combine(target, UninstallExe) + "\" /quiet", RegistryValueKind.String);
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), RegistryValueKind.String);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", Math.Max(1, (int)(installedBytes / 1024)), RegistryValueKind.DWord);
            key.SetValue("URLInfoAbout", "https://github.com/Huivsky/DuckTape", RegistryValueKind.String);
        }

        using (var key = Registry.CurrentUser.CreateSubKey(AppPathKey, true))
        {
            key.SetValue(null, targetExe, RegistryValueKind.String);
            key.SetValue("Path", target, RegistryValueKind.String);
        }

        using (var key = Registry.CurrentUser.CreateSubKey(RunKey, true))
        {
            if (options.AutoStart)
            {
                key.SetValue(RunValue, "\"" + targetExe + "\" --tray", RegistryValueKind.String);
            }
            else
            {
                // Значение Run с именем DuckTape одно на пользователя: выключенный автозапуск
                // не должен оставлять старую команду, иначе приложение снова включит его при старте.
                if (key.GetValue(RunValue) != null) key.DeleteValue(RunValue, false);
            }
        }
    }

    private static void CleanupStaging(string? staging)
    {
        if (string.IsNullOrEmpty(staging)) return;
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
        catch (Exception ex)
        {
            SetupLog.Write("cleanup staging failed: " + ex.Message);
        }
    }

    private static void CleanupEmptyTarget(string target, bool createdTarget)
    {
        if (!createdTarget) return;
        try
        {
            if (Directory.Exists(target) && !Directory.EnumerateFileSystemEntries(target).Any())
                Directory.Delete(target);
        }
        catch (Exception ex)
        {
            SetupLog.Write("cleanup empty target failed: " + ex.Message);
        }
    }

    private static Stream? OpenPayload() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource);

    private static bool IsValidInstallDir(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && IsOwnedInstallDir(dir.Trim());

    /// <summary>
    /// Непустую папку можно занять только распознанной прошлой установкой DuckTape:
    /// в ней есть и приложение, и удалятор, а также манифест установки либо запись в реестре.
    /// Portable-копия в Downloads без удалятора и реестра сюда не подходит.
    /// </summary>
    private static bool IsOwnedInstallDir(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir);
            if (!File.Exists(Path.Combine(full, AppExe)) ||
                !File.Exists(Path.Combine(full, UninstallExe)))
                return false;
            if (File.Exists(Path.Combine(full, InstalledManifest)) &&
                DuckTape.Install.InstallFiles.ManifestListsApp(File.ReadAllLines(Path.Combine(full, InstalledManifest))))
                return true;
            using var soft = Registry.CurrentUser.OpenSubKey(SoftKey, false);
            if (IsSamePath(soft?.GetValue("InstallDir") as string, full)) return true;
            using var uninstall = Registry.CurrentUser.OpenSubKey(UninstallKey, false);
            return IsSamePath(uninstall?.GetValue("InstallLocation") as string, full);
        }
        catch (Exception ex)
        {
            SetupLog.Write("validate existing dir: " + ex.Message);
            return false;
        }
    }

    internal static bool IsSamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            var fa = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(fa, fb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsUnder(string path, string parent)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.Equals(root, StringComparison.OrdinalIgnoreCase) ||
               full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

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
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using DuckTape.Diagnostics;

namespace DuckTape.Ui;

public enum UpdateCheckStatus
{
    Available,
    UpToDate,
    Skipped,
    Error
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateManifest? Manifest = null, string? Error = null);

public sealed record UpdateDownloadResult(bool Ok, string? Path = null, string? Error = null);

/// <summary>
/// Проверка update.json и загрузка установщика. Сеть отделена от интерфейса:
/// фоновая проверка не показывает окон, а ручная получает готовый результат для карточки.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly string _manifestUrl;
    private readonly string _updatePublicKey;
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultReadIdleTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultDownloadTotalTimeout = TimeSpan.FromMinutes(15);
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _readIdleTimeout;
    private readonly TimeSpan _downloadTotalTimeout;

    public UpdateService(string currentVersion, string executablePath,
        string? manifestUrl = null, string? updatesRoot = null, HttpMessageHandler? handler = null,
        string? updatePublicKey = null, TimeSpan? requestTimeout = null,
        TimeSpan? readIdleTimeout = null, TimeSpan? downloadTotalTimeout = null)
    {
        CurrentVersion = (currentVersion ?? "").Trim();
        ExecutablePath = Path.GetFullPath(executablePath);
        _manifestUrl = string.IsNullOrWhiteSpace(manifestUrl) ? UpdateFeed.ManifestUrl : manifestUrl.Trim();
        _updatePublicKey = string.IsNullOrWhiteSpace(updatePublicKey) ? UpdateFeed.PublicKeyBase64 : updatePublicKey;
        UpdatesRoot = Path.GetFullPath(updatesRoot ?? DefaultUpdatesRoot);
        ManifestCachePath = Path.Combine(
            Path.GetDirectoryName(UpdatesRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? UpdatesRoot,
            "update.json");
        _requestTimeout = requestTimeout is { } rt && rt > TimeSpan.Zero ? rt : DefaultRequestTimeout;
        _readIdleTimeout = readIdleTimeout is { } idle && idle > TimeSpan.Zero ? idle : DefaultReadIdleTimeout;
        _downloadTotalTimeout = downloadTotalTimeout is { } total && total > TimeSpan.Zero ? total : DefaultDownloadTotalTimeout;
        _client = handler == null ? new HttpClient() : new HttpClient(handler, false);
        _ownsClient = true;
        _client.Timeout = _requestTimeout;
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("DuckTape/" + CurrentVersion);
    }

    public string CurrentVersion { get; }
    public string ExecutablePath { get; }
    public string UpdatesRoot { get; }
    /// <summary>Локальная копия манифеста в папке данных DuckTape: создаётся сама, если файла нет.</summary>
    public string ManifestCachePath { get; }
    public UpdateManifest? Available { get; private set; }

    /// <summary>Доступная версия появилась, пропала или сменилась.</summary>
    public event Action? AvailableChanged;

    public static string DefaultUpdatesRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuckTape", "updates");

    public bool IsInstalledCopy => UpdateInstaller.IsInstalledCopy(ExecutablePath);
    public string? ManagedBy => UpdateInstaller.GetManagedBy(ExecutablePath);
    public bool IsManagedCopy => ManagedBy != null;
    public bool CanSelfUpdate => IsInstalledCopy && !IsManagedCopy;

    public async Task<UpdateCheckResult> CheckAsync(bool manual, string? skippedVersion, CancellationToken cancellationToken)
    {
        string? json = null;
        string? fetchError = null;
        var fromNetwork = false;
        try
        {
            using var response = await _client.GetAsync(_manifestUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                // HttpClient.Timeout не действует на чтение тела после ResponseHeadersRead,
                // поэтому ограничиваем его отдельно.
                using var bodyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                bodyTimeout.CancelAfter(_requestTimeout);
                json = await response.Content.ReadAsStringAsync(bodyTimeout.Token).ConfigureAwait(false);
                fromNetwork = true;
            }
            else
            {
                fetchError = "http-" + (int)response.StatusCode;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "canceled");
        }
        catch (OperationCanceledException)
        {
            fetchError = "timeout";
        }
        catch (HttpRequestException)
        {
            fetchError = "network";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            fetchError = "io";
        }
        catch (Exception)
        {
            fetchError = "unexpected";
        }

        // update.json не обязан лежать рядом с программой: если его нет или сеть недоступна,
        // используем скачанную ранее копию из папки данных, а после успешной загрузки обновляем её.
        if (json == null)
        {
            json = ReadCachedManifest();
            if (json == null)
                return new UpdateCheckResult(UpdateCheckStatus.Error, Error: fetchError ?? "network");
        }

        try
        {
            if (!UpdateFeed.TryParse(json, _updatePublicKey, out var manifest, out var parseError) || manifest == null)
                return new UpdateCheckResult(UpdateCheckStatus.Error, Error: parseError ?? "json");

            if (fromNetwork) SaveCachedManifest(json);

            if (!string.Equals(manifest.Channel, UpdateFeed.Channel, StringComparison.OrdinalIgnoreCase))
                return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "channel");

            if (!UpdateFeed.IsNewer(manifest, CurrentVersion))
            {
                SetAvailable(null);
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate);
            }

            if (!manual && string.Equals(manifest.Version, (skippedVersion ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            {
                SetAvailable(null);
                return new UpdateCheckResult(UpdateCheckStatus.Skipped, manifest);
            }

            SetAvailable(manifest);
            return new UpdateCheckResult(UpdateCheckStatus.Available, manifest);
        }
        catch (Exception)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, Error: "unexpected");
        }
    }

    /// <summary>
    /// Восстанавливает доступное обновление из локальной копии update.json после перезапуска,
    /// чтобы найденная версия не терялась до следующей суточной проверки.
    /// </summary>
    public bool RestoreAvailable(string? skippedVersion)
    {
        try
        {
            var json = ReadCachedManifest();
            if (json == null || !UpdateFeed.TryParse(json, _updatePublicKey, out var manifest, out _) || manifest == null)
            {
                SetAvailable(null);
                return false;
            }
            if (!string.Equals(manifest.Channel, UpdateFeed.Channel, StringComparison.OrdinalIgnoreCase) ||
                !UpdateFeed.IsNewer(manifest, CurrentVersion) ||
                string.Equals(manifest.Version, (skippedVersion ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            {
                SetAvailable(null);
                return false;
            }
            SetAvailable(manifest);
            return true;
        }
        catch (Exception)
        {
            SetAvailable(null);
            return false;
        }
    }

    private string? ReadCachedManifest()
    {
        try
        {
            return File.Exists(ManifestCachePath) ? File.ReadAllText(ManifestCachePath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveCachedManifest(string json)
    {
        try
        {
            var dir = Path.GetDirectoryName(ManifestCachePath);
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var temp = ManifestCachePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, ManifestCachePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Кэш необязателен: ошибка записи не должна ломать проверку обновлений.
        }
    }

    public string SetupPath(UpdateManifest manifest) =>
        Path.Combine(UpdatesRoot, manifest.Version, UpdateFeed.SetupFileName);

    public async Task<UpdateDownloadResult> DownloadAsync(UpdateManifest manifest,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!UpdateFeed.IsAllowedSetupUrl(manifest))
            return new UpdateDownloadResult(false, Error: "setup-url");
        var target = SetupPath(manifest);
        if (UpdateFeed.VerifyFile(target, manifest.Setup.Size, manifest.Setup.Sha256, out _))
        {
            progress?.Report(1);
            return new UpdateDownloadResult(true, target);
        }

        var part = target + ".part";
        using var totalTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalTimeout.CancelAfter(_downloadTotalTimeout);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            TryDelete(part);

            using var response = await _client.GetAsync(manifest.Setup.Url, HttpCompletionOption.ResponseHeadersRead, totalTimeout.Token)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return new UpdateDownloadResult(false, Error: "http-" + (int)response.StatusCode);

            await using var source = await response.Content.ReadAsStreamAsync(totalTimeout.Token).ConfigureAwait(false);
            using var sha = SHA256.Create();

            var buffer = new byte[81920];
            long total = 0;
            using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                while (true)
                {
                    // Каждое ожидание данных ограничено отдельно: поток, который замолчал,
                    // не должен держать автообновление до перезапуска.
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(totalTimeout.Token);
                    idle.CancelAfter(_readIdleTimeout);
                    int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), idle.Token).ConfigureAwait(false);
                    if (read <= 0) break;
                    await file.WriteAsync(buffer.AsMemory(0, read), totalTimeout.Token).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    total += read;
                    if (manifest.Setup.Size > 0)
                        progress?.Report(Math.Min(0.99, total / (double)manifest.Setup.Size));
                }
                await file.FlushAsync(totalTimeout.Token).ConfigureAwait(false);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

            if (total != manifest.Setup.Size)
            {
                TryDelete(part);
                return new UpdateDownloadResult(false, Error: "size");
            }
            var hash = Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
            if (!string.Equals(hash, manifest.Setup.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(part);
                return new UpdateDownloadResult(false, Error: "sha256");
            }

            File.Move(part, target, true);
            progress?.Report(1);
            return new UpdateDownloadResult(true, target);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(part);
            return new UpdateDownloadResult(false, Error: "canceled");
        }
        catch (OperationCanceledException)
        {
            TryDelete(part);
            return new UpdateDownloadResult(false, Error: "timeout");
        }
        catch (HttpRequestException)
        {
            TryDelete(part);
            return new UpdateDownloadResult(false, Error: "network");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            TryDelete(part);
            return new UpdateDownloadResult(false, Error: "io");
        }
        catch (Exception)
        {
            TryDelete(part);
            return new UpdateDownloadResult(false, Error: "unexpected");
        }
    }

    /// <summary>
    /// Удаляет установщики прошлых версий из папки обновлений, оставляя только
    /// версию <paramref name="keepVersion"/> (если она ещё может понадобиться).
    /// </summary>
    public int CleanupOldDownloads(string? keepVersion = null)
    {
        var keep = (keepVersion ?? "").Trim().TrimStart('v', 'V');
        var removed = 0;
        try
        {
            if (!Directory.Exists(UpdatesRoot)) return 0;
            foreach (var dir in Directory.EnumerateDirectories(UpdatesRoot))
            {
                var name = Path.GetFileName(dir);
                if (keep.Length > 0 && string.Equals(name, keep, StringComparison.OrdinalIgnoreCase)) continue;
                if (!ReleaseNotes.TryParse(name, out _)) continue;
                try
                {
                    Directory.Delete(dir, true);
                    removed++;
                }
                catch (Exception ex)
                {
                    Log.Warn("update.cleanup", name + ": " + ex.Message);
                }
            }
            foreach (var part in Directory.EnumerateFiles(UpdatesRoot, "*.part", SearchOption.AllDirectories))
            {
                // Незавершённая загрузка актуальной версии может идти прямо сейчас.
                var parent = Path.GetFileName(Path.GetDirectoryName(part) ?? "");
                if (keep.Length > 0 && string.Equals(parent, keep, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(part); removed++; }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("update.cleanup", ex);
        }
        return removed;
    }

    public void SkipAvailable()
    {
        if (Available != null) SetAvailable(null);
    }

    private void SetAvailable(UpdateManifest? manifest)
    {
        if (ReferenceEquals(Available, manifest)) return;
        Available = manifest;
        AvailableChanged?.Invoke();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public void Dispose()
    {
        if (_ownsClient) _client.Dispose();
    }
}

/// <summary>
/// Запуск скачанного установщика в тихом режиме. Portable-копия не заменяет себя сама:
/// у неё нет установщика и прав на запись рядом с запущенным exe.
/// </summary>
public static class UpdateInstaller
{
    public const string UninstallerName = "DuckTapeUninstall.exe";
    public const string ManagedMarkerName = "DuckTape.managed";

    public static bool IsInstalledCopy(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(executablePath));
            return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, UninstallerName));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Пакетный менеджер, установивший копию (scoop, winget, chocolatey), или null для обычной установки.
    /// Маркер пишет установщик по ключу /managed; такие копии обновляются только средствами менеджера.
    /// </summary>
    public static string? GetManagedBy(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return null;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(executablePath));
            if (string.IsNullOrEmpty(dir)) return null;
            var marker = Path.Combine(dir, ManagedMarkerName);
            return File.Exists(marker) ? NormalizeManager(File.ReadAllText(marker)) : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsManagedCopy(string? executablePath) => GetManagedBy(executablePath) != null;

    public static string? NormalizeManager(string? value)
    {
        var id = (value ?? "").Trim().ToLowerInvariant();
        if (id == "choco") return "chocolatey";
        if (id.Length is 0 or > 32) return null;
        foreach (var c in id)
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
                return null;
        return id;
    }

    public static string ManagerName(string? manager) => NormalizeManager(manager) switch
    {
        "scoop" => "Scoop",
        "winget" => "WinGet",
        "chocolatey" => "Chocolatey",
        _ => (manager ?? "").Trim()
    };

    public static string? ManagedUpdateCommand(string? manager) => NormalizeManager(manager) switch
    {
        "scoop" => "scoop update ducktape",
        "winget" => "winget upgrade Hoovsky.DuckTape",
        "chocolatey" => "choco upgrade ducktape",
        _ => null
    };

    public static string ManagedUpdateText(string? manager)
    {
        var id = NormalizeManager(manager);
        var command = ManagedUpdateCommand(id);
        if (id != null && command != null)
            return Loc.F("DuckTape установлен через {0}. Обновляйте его командой {1} в терминале.",
                ManagerName(id), command);
        return Loc.T("DuckTape установлен через менеджер пакетов. Обновляйте его средствами этого менеджера.");
    }

    public static bool HasDesktopShortcut()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return !string.IsNullOrEmpty(desktop) && File.Exists(Path.Combine(desktop, "DuckTape.lnk"));
        }
        catch
        {
            return true;
        }
    }

    public static IReadOnlyList<string> BuildArguments(string installDir, string language,
        string previousVersion, bool autoStart, bool desktopShortcut, bool autoUpdate = false)
    {
        var args = new List<string> { "/silent", "/relaunch" };
        if (autoUpdate) args.Add("/auto-update");
        args.Add("/dir");
        args.Add(Path.GetFullPath(installDir));
        var lang = (language ?? "").Trim().ToLowerInvariant();
        if (lang is "ru" or "en")
        {
            args.Add("/lang");
            args.Add(lang);
        }
        var previous = (previousVersion ?? "").Trim();
        if (ReleaseNotes.TryParse(previous, out _))
        {
            args.Add("/previous-version");
            args.Add(previous);
        }
        if (!autoStart) args.Add("/noautostart");
        if (!desktopShortcut) args.Add("/nodesktop");
        return args;
    }

    public static System.Diagnostics.Process? Launch(string setupPath, string installDir,
        string language, string previousVersion, bool autoStart, bool desktopShortcut, bool autoUpdate = false)
    {
        if (!File.Exists(setupPath))
            throw new FileNotFoundException("update setup not found", setupPath);

        var info = new System.Diagnostics.ProcessStartInfo(setupPath)
        {
            WorkingDirectory = Path.GetDirectoryName(setupPath) ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(installDir, language, previousVersion, autoStart, desktopShortcut, autoUpdate))
            info.ArgumentList.Add(arg);
        return System.Diagnostics.Process.Start(info);
    }
}

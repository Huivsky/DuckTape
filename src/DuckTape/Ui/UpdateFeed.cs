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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DuckTape.Ui;

/// <summary>Ссылка на установщик новой версии и его контрольные данные.</summary>
public sealed class UpdateSetup
{
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

/// <summary>Заметки к версии на двух языках. Текст приходит из манифеста, а не из словаря приложения.</summary>
public sealed class UpdateNotes
{
    public List<string> Ru { get; set; } = new List<string>();
    public List<string> En { get; set; } = new List<string>();
}

/// <summary>Манифест обновления, который публикуется рядом с установщиком.</summary>
public sealed class UpdateManifest
{
    public int Schema { get; set; }
    public string Version { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
    public string Channel { get; set; } = "";
    public UpdateNotes Notes { get; set; } = new UpdateNotes();
    public UpdateSetup Setup { get; set; } = new UpdateSetup();

    public IReadOnlyList<string> NotesFor(bool english) => english ? Notes.En : Notes.Ru;
}

/// <summary>
/// Разбор и проверка update.json. Чистые функции без сети: smoke-тест проверяет схему,
/// канал, сравнение версий, пропуск версии и контрольные данные загруженного файла.
/// </summary>
public static class UpdateFeed
{
    public const string ManifestUrl = "https://github.com/Huivsky/DuckTape/releases/latest/download/update.json";
    public const string Channel = "stable";
    public const string SetupFileName = "DuckTape-Setup.exe";
    public const int CurrentSchema = 1;
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    /// <summary>Повтор фоновой проверки или автозагрузки после временной ошибки сети.</summary>
    public static readonly TimeSpan ErrorRetryInterval = TimeSpan.FromMinutes(15);

    private const string RepositoryUrl = "https://github.com/Huivsky/DuckTape";
    private static readonly Regex Sha256Pattern = new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static string ReleasePageUrl(string version) =>
        RepositoryUrl + "/releases/tag/v" + Uri.EscapeDataString((version ?? "").Trim().TrimStart('v', 'V'));

    public static UpdateManifest Parse(string json)
    {
        if (TryParse(json, out var manifest, out var error)) return manifest!;
        throw new FormatException("update manifest: " + error);
    }

    public static bool TryParse(string? json, out UpdateManifest? manifest, out string? error)
    {
        manifest = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "empty";
            return false;
        }

        UpdateManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions);
        }
        catch (JsonException)
        {
            error = "json";
            return false;
        }

        if (parsed == null)
        {
            error = "json";
            return false;
        }
        if (parsed.Schema != CurrentSchema)
        {
            error = "schema";
            return false;
        }

        var version = (parsed.Version ?? "").Trim().TrimStart('v', 'V');
        if (!ReleaseNotes.TryParse(version, out _))
        {
            error = "version";
            return false;
        }
        parsed.Version = version;

        if (parsed.PublishedAt == default)
        {
            error = "published";
            return false;
        }

        parsed.Channel = (parsed.Channel ?? "").Trim().ToLowerInvariant();
        if (parsed.Channel.Length == 0)
        {
            error = "channel";
            return false;
        }

        if (!NormalizeNotes(parsed.Notes?.Ru, out var ru) || !NormalizeNotes(parsed.Notes?.En, out var en))
        {
            error = "notes";
            return false;
        }
        parsed.Notes = new UpdateNotes { Ru = ru, En = en };

        if (parsed.Setup == null)
        {
            error = "setup";
            return false;
        }
        var setupUrl = (parsed.Setup.Url ?? "").Trim();
        if (!Uri.TryCreate(setupUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "setup-url";
            return false;
        }
        if (parsed.Setup.Size <= 0 || parsed.Setup.Size > int.MaxValue * 8L)
        {
            error = "setup-size";
            return false;
        }
        var sha = (parsed.Setup.Sha256 ?? "").Trim().ToLowerInvariant();
        if (!Sha256Pattern.IsMatch(sha))
        {
            error = "setup-sha256";
            return false;
        }
        parsed.Setup.Url = setupUrl;
        parsed.Setup.Sha256 = sha;

        manifest = parsed;
        return true;
    }

    private static bool NormalizeNotes(List<string>? source, out List<string> notes)
    {
        notes = (source ?? new List<string>())
            .Select(n => (n ?? "").Trim())
            .Where(n => n.Length > 0)
            .Take(8)
            .ToList();
        return notes.Count > 0;
    }

    /// <summary>
    /// Пора ли фоновой проверке обращаться к сети: не чаще раза в сутки; пустое или
    /// нераспознанное время считается отсутствием проверок.
    /// </summary>
    public static bool IsCheckDue(string? lastUtc, DateTimeOffset now)
    {
        var text = (lastUtc ?? "").Trim();
        if (text.Length == 0) return true;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var last)) return true;
        return now - last >= CheckInterval;
    }

    /// <summary>Версия в манифесте новее установленной.</summary>
    public static bool IsNewer(UpdateManifest manifest, string? currentVersion) =>
        ReleaseNotes.TryParse(manifest.Version, out _) &&
        ReleaseNotes.TryParse(currentVersion, out _) &&
        ReleaseNotes.CompareVersions(manifest.Version, currentVersion) > 0;

    /// <summary>
    /// Стоит ли предлагать версию. Фоновая проверка уважает пропуск, ручная — показывает пропущенную снова.
    /// </summary>
    public static bool ShouldOffer(UpdateManifest manifest, string? currentVersion, string? skippedVersion, bool manual)
    {
        if (!string.Equals(manifest.Channel, Channel, StringComparison.OrdinalIgnoreCase)) return false;
        if (!IsNewer(manifest, currentVersion)) return false;
        if (manual) return true;
        return !string.Equals(manifest.Version, (skippedVersion ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Проверяет размер и SHA-256 уже скачанного установщика.</summary>
    public static bool VerifyFile(string path, long expectedSize, string expectedSha256, out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(path))
            {
                error = "missing";
                return false;
            }
            var info = new FileInfo(path);
            if (info.Length != expectedSize)
            {
                error = "size";
                return false;
            }
            using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.Equals(hash, (expectedSha256 ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            {
                error = "sha256";
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            error = "io";
            return false;
        }
    }
}

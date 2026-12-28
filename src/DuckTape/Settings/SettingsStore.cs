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
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using DuckTape.Diagnostics;

namespace DuckTape.Settings;

public sealed class SettingsStore
{
    private static readonly object SaveGate = new object();
    private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Переменная окружения для тестов: другая папка данных, чтобы smoke не трогал настоящие duck.log и pending-restore.json.</summary>
    public const string DataDirVariable = "DUCKTAPE_DATA_DIR";

    public static string Folder { get; } = ResolveFolder();

    private static string ResolveFolder()
    {
        var custom = Environment.GetEnvironmentVariable(DataDirVariable);
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DuckTape")
            : Path.GetFullPath(custom);
    }

    public static string SettingsPath { get; } = Path.Combine(Folder, "settings.json");
    public static string RestorePath { get; } = Path.Combine(Folder, "pending-restore.json");

    public AppSettings Current { get; private set; } = new AppSettings();

    public event Action<AppSettings>? Changed;

    // Только для чтения прежней схемы. Новые настройки не сериализуют эти поля.
    private sealed class LegacyLists
    {
        public bool InverseMode { get; set; }
        public List<TargetRule>? GameTargets { get; set; }
    }

    private bool _backupBeforeSave;
    private bool _saveBlocked;

    private static void MigrateLists(AppSettings settings, string json)
    {
        var legacy = JsonSerializer.Deserialize<LegacyLists>(json, JsonOpts)!;
        var games = legacy.GameTargets ?? new List<TargetRule>();
        games.RemoveAll(t => t == null || string.IsNullOrWhiteSpace(t.Process));
        if (settings.SettingsVersion < 2) AppSettings.UpgradeLegacyTargets(games);
        var inactive = legacy.InverseMode ? settings.Targets : games;
        if (legacy.InverseMode) settings.Targets = games;
        if (inactive.Count == 0) return;

        // Не объединять списки и не активировать сохранённый сценарий автоматически.
        var label = legacy.InverseMode ? "Обычные цели" : "Игровые цели";
        var name = label;
        settings.CustomProfiles ??= new List<ProfilePreset>();
        for (var i = 2; string.Equals(name, settings.Profile, StringComparison.OrdinalIgnoreCase) ||
             settings.CustomProfiles.Any(p => string.Equals(name, p?.Name?.Trim(), StringComparison.OrdinalIgnoreCase)); i++)
            name = label + " (" + i + ")";
        var profile = settings.CaptureProfile(name);
        profile.Targets = inactive.Select(t => t.Clone()).ToList();
        settings.CustomProfiles.Add(profile);
    }

    public void Load()
    {
        _saveBlocked = true;
        _backupBeforeSave = false;
        try
        {
            Directory.CreateDirectory(Folder);
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (loaded == null || loaded.SettingsVersion > AppSettings.CurrentVersion)
                    throw new InvalidDataException("Неизвестная версия настроек. Файл не изменён.");
                // Явно очищенный список должен оставаться пустым после перезапуска.
                loaded.Targets ??= new List<TargetRule>();
                loaded.Targets.RemoveAll(t => t == null || string.IsNullOrWhiteSpace(t.Process));

                // Миграция settings.json до multi-source: переносим старое поле в список.
                if (loaded.Sources == null || loaded.Sources.Count == 0)
                    loaded.SetSources(new[] { loaded.SourceProcess });
                else
                    loaded.SetSources(loaded.Sources);

                // Миграция правил целей: точное совпадение вместо двустороннего Contains (версия < 2).
                if (loaded.SettingsVersion < 2)
                {
                    AppSettings.UpgradeLegacyTargets(loaded.Targets);
                    Log.Info("settings.migrate", "Правила целей обновлены до версии 2");
                }

                // Горячая клавиша с одним действием → список действий (версия < 3). Поле Action
                // переносится при любой версии: файл мог быть отредактирован руками.
                loaded.Hotkeys ??= new List<HotkeyBinding>();
                var hotkeysMigrated = AppSettings.MigrateHotkeys(loaded.Hotkeys);
                if (hotkeysMigrated > 0)
                    Log.Info("settings.migrate", "Горячие клавиши переведены на список действий: " + hotkeysMigrated);

                // Версия < 4: новых полей нет в файле, действуют значения по умолчанию.
                // FirstPhraseDelayMs = 0 убирает прежнюю зашитую задержку 1,2 с перед первым приглушением.
                if (loaded.SettingsVersion < 4)
                    Log.Info("settings.migrate", "Добавлены настройки версии 4; задержка первой фразы = " + loaded.FirstPhraseDelayMs + " мс");

                if (loaded.SettingsVersion < 5)
                {
                    MigrateLists(loaded, json);
                    _backupBeforeSave = true;
                }

                // Версия < 6: панель профилей стала опцией «Использовать профили». У кого настройки
                // уже переведены на схему 5 (панель была видна всегда), она остаётся включённой.
                if (loaded.SettingsVersion < 6)
                    loaded.ShowProfiles = loaded.SettingsVersion >= 5;

                // Версия < 8: обучение первого запуска, подсказки и «Что нового» появились позже.
                // У кого настройки уже есть, обучение не показываем: оно предназначено для чистой установки.
                if (loaded.SettingsVersion < 8)
                    loaded.OnboardingCompleted = true;

                // Версия < 9: автообновление. Старые файлы получают выключенные проверку и установку по умолчанию.
                if (loaded.SettingsVersion < 9)
                    Log.Info("settings.migrate", "Добавлены настройки обновлений версии 9");

                // Версия < 10: счётчик работы и приглашение оставить отзыв. Старые файлы получают нули и false.
                if (loaded.SettingsVersion < 10)
                    Log.Info("settings.migrate", "Добавлены настройки отзыва версии 10");

                var fixes = loaded.Normalize();
                if (fixes > 0) Log.Info("settings.validate", "Исправлено значений вне диапазона: " + fixes);

                loaded.SettingsVersion = AppSettings.CurrentVersion;

                Current = loaded;
            }
            else
            {
                // Первый запуск: стандартные горячие клавиши (пауза и «тише на 10 с»). В существующие
                // настройки они не добавляются, только кнопкой «Добавить стандартные».
                Current = new AppSettings { SettingsVersion = AppSettings.CurrentVersion, Hotkeys = AppSettings.DefaultHotkeys() };
                Log.Info("settings.defaults", "Первый запуск: стандартные горячие клавиши Ctrl+Alt+P и Ctrl+Alt+D");
            }
            _saveBlocked = false;
        }
        catch (Exception ex)
        {
            Log.Warn("settings.load", ex);
            throw;
        }
    }

    public void Save()
    {
        lock (SaveGate)
        {
            if (_saveBlocked) return;
            try
            {
                Directory.CreateDirectory(Folder);
                Current.SettingsVersion = AppSettings.CurrentVersion;
                var tmp = SettingsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
                if (_backupBeforeSave)
                {
                    var backup = SettingsPath + ".pre-v5.bak";
                    if (File.Exists(backup)) backup = SettingsPath + ".pre-v5-" + Guid.NewGuid().ToString("N") + ".bak";
                    File.Replace(tmp, SettingsPath, backup);
                    _backupBeforeSave = false;
                    Log.Info("settings.migrate", "Версия 5: один список целей; сохранена резервная копия");
                }
                else File.Move(tmp, SettingsPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Warn("settings.save", ex);
            }
        }
    }

    public void NotifyChanged()
    {
        Save();
        Changed?.Invoke(Current);
    }

    public static void WriteRestorePoint(Dictionary<string, float> volumes)
    {
        lock (SaveGate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                if (volumes.Count == 0)
                {
                    if (File.Exists(RestorePath)) File.Delete(RestorePath);
                    return;
                }
                File.WriteAllText(RestorePath, JsonSerializer.Serialize(volumes, JsonOpts));
            }
            catch (Exception ex) { Log.Warn("settings.restore-write", ex); }
        }
    }

    public static Dictionary<string, float> ReadRestorePoint()
    {
        try
        {
            if (!File.Exists(RestorePath)) return new Dictionary<string, float>();
            var json = File.ReadAllText(RestorePath);
            return JsonSerializer.Deserialize<Dictionary<string, float>>(json, JsonOpts) ?? new Dictionary<string, float>();
        }
        catch (Exception ex)
        {
            Log.Warn("settings.restore-read", ex);
            return new Dictionary<string, float>();
        }
    }

    public static void ClearRestorePoint()
    {
        try { if (File.Exists(RestorePath)) File.Delete(RestorePath); }
        catch (Exception ex) { Log.Warn("settings.restore-clear", ex); }
    }
}

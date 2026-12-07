using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DuckTape.Settings;

public sealed class SettingsStore
{
    private static readonly object SaveGate = new object();
    private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DuckTape");

    public static string SettingsPath { get; } = Path.Combine(Folder, "settings.json");
    public static string RestorePath { get; } = Path.Combine(Folder, "pending-restore.json");

    public AppSettings Current { get; private set; } = new AppSettings();

    public event Action<AppSettings>? Changed;

    public void Load()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (loaded != null)
                {
                    if (loaded.Targets == null || loaded.Targets.Count == 0)
                        loaded.Targets = AppSettings.DefaultTargets();

                    // Миграция settings.json до multi-source: переносим старое поле в список.
                    if (loaded.Sources == null || loaded.Sources.Count == 0)
                        loaded.SetSources(new[] { loaded.SourceProcess });
                    else
                        loaded.SetSources(loaded.Sources);

                    Current = loaded;
                }
            }
        }
        catch
        {
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        lock (SaveGate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = SettingsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
                File.Copy(tmp, SettingsPath, true);
                File.Delete(tmp);
            }
            catch
            {
                // настройки не критичны: молча продолжаем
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
            catch { }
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
        catch { return new Dictionary<string, float>(); }
    }

    public static void ClearRestorePoint()
    {
        try { if (File.Exists(RestorePath)) File.Delete(RestorePath); } catch { }
    }
}

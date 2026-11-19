using System.Text.Json;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class SettingsService
{
    private readonly string _settingsFilePath;
    private readonly string _historyFilePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SettingsService()
    {
        var localDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU");
        Directory.CreateDirectory(localDir);
        _settingsFilePath = Path.Combine(localDir, "settings.json");
        _historyFilePath = Path.Combine(localDir, "history.json");
    }

    public AppSettings LoadSettings()
    {
        if (!File.Exists(_settingsFilePath))
        {
            var def = new AppSettings();
            SaveSettings(def);
            return def;
        }

        try
        {
            var json = File.ReadAllText(_settingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json);
            if (settings == null)
            {
                return new AppSettings();
            }

            // Safe migration: version 1 to 2
            if (settings.ConfigVersion < 2)
            {
                try
                {
                    // Create backup copy of legacy settings before migration
                    var backupPath = _settingsFilePath + ".bak";
                    File.Copy(_settingsFilePath, backupPath, overwrite: true);
                }
                catch { }

                if (!string.IsNullOrEmpty(settings.LastInstallationPath))
                {
                    var instanceId = HashHelper.GenerateInstanceId(settings.LastInstallationPath);
                    if (!settings.Instances.ContainsKey(instanceId))
                    {
                        settings.Instances[instanceId] = new ZapretInstanceConfig
                        {
                            InstallationPath = settings.LastInstallationPath,
                            PreferredStrategy = settings.LastSelectedStrategy,
                            PreferredMode = settings.LastExecutionMode,
                            LastUpdated = DateTime.UtcNow
                        };
                    }
                }

                settings.ConfigVersion = 2;
                SaveSettings(settings);
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public ZapretInstanceConfig GetOrCreateInstanceConfig(AppSettings settings, string folderPath)
    {
        var instanceId = HashHelper.GenerateInstanceId(folderPath);
        if (!settings.Instances.TryGetValue(instanceId, out var instanceConfig))
        {
            instanceConfig = new ZapretInstanceConfig
            {
                InstallationPath = Path.GetFullPath(folderPath),
                PreferredStrategy = settings.LastSelectedStrategy,
                PreferredMode = settings.LastExecutionMode,
                LastUpdated = DateTime.UtcNow
            };
            settings.Instances[instanceId] = instanceConfig;
        }
        return instanceConfig;
    }

    public void SaveInstanceConfig(string folderPath, string? preferredStrategy, string? preferredMode, string? lastKnownVersion = null)
    {
        var settings = LoadSettings();
        var cfg = GetOrCreateInstanceConfig(settings, folderPath);
        if (!string.IsNullOrEmpty(preferredStrategy)) cfg.PreferredStrategy = preferredStrategy;
        if (!string.IsNullOrEmpty(preferredMode)) cfg.PreferredMode = preferredMode;
        if (!string.IsNullOrEmpty(lastKnownVersion)) cfg.LastKnownVersion = lastKnownVersion;
        cfg.LastUpdated = DateTime.UtcNow;

        // Also keep legacy global fields in sync for full compatibility
        settings.LastInstallationPath = folderPath;
        if (!string.IsNullOrEmpty(preferredStrategy)) settings.LastSelectedStrategy = preferredStrategy;
        if (!string.IsNullOrEmpty(preferredMode)) settings.LastExecutionMode = preferredMode;

        SaveSettings(settings);
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_settingsFilePath, json);
        }
        catch
        {
        }
    }

    public List<OperationLogEntry> LoadHistory()
    {
        if (!File.Exists(_historyFilePath)) return new List<OperationLogEntry>();

        try
        {
            var json = File.ReadAllText(_historyFilePath);
            return JsonSerializer.Deserialize<List<OperationLogEntry>>(json) ?? new List<OperationLogEntry>();
        }
        catch
        {
            return new List<OperationLogEntry>();
        }
    }

    public void AddHistoryEntry(string category, string message, bool isError = false)
    {
        try
        {
            var list = LoadHistory();
            list.Insert(0, new OperationLogEntry
            {
                Timestamp = DateTime.Now,
                Category = category,
                Message = message,
                IsError = isError
            });

            // Keep last 100 entries
            if (list.Count > 100)
            {
                list = list.Take(100).ToList();
            }

            var json = JsonSerializer.Serialize(list, JsonOptions);
            File.WriteAllText(_historyFilePath, json);
        }
        catch
        {
        }
    }
}

using System.Text.Json;
using ZapretAU.Core.Models;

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
            return settings ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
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

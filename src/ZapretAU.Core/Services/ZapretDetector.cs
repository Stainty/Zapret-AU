using System.Text.RegularExpressions;
using ZapretAU.Core.Models;

namespace ZapretAU.Core.Services;

public class ZapretDetector
{
    private static readonly Regex LocalVersionRegex = new(
        @"set\s+""?LOCAL_VERSION=([^""\r\n]+)""?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly string[] WinwsExecutableNames = { "winws2.exe", "winws.exe" };

    public static string? FindWinwsExecutablePath(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return null;

        var binPath = Path.Combine(folderPath, "bin");
        foreach (var exeName in WinwsExecutableNames)
        {
            var candidate = Path.Combine(binPath, exeName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public ZapretInstallation InspectInstallation(string folderPath)
    {
        var installation = new ZapretInstallation
        {
            FolderPath = Path.GetFullPath(folderPath)
        };

        if (!Directory.Exists(folderPath))
        {
            return installation;
        }

        var winwsPath = FindWinwsExecutablePath(folderPath);
        var serviceBatPath = Path.Combine(folderPath, "service.bat");
        var listsPath = Path.Combine(folderPath, "lists");
        var utilsPath = Path.Combine(folderPath, "utils");

        installation.HasWinws = winwsPath != null;
        installation.HasServiceBat = File.Exists(serviceBatPath);
        installation.HasListsFolder = Directory.Exists(listsPath);
        installation.HasUtilsFolder = Directory.Exists(utilsPath);

        if (installation.HasServiceBat)
        {
            installation.Version = ExtractVersion(serviceBatPath);
        }

        if (installation.IsValidStructure)
        {
            installation.AvailableStrategies = FindAvailableStrategies(folderPath);
            installation.SelectedStrategy = installation.AvailableStrategies.FirstOrDefault();

            var (mode, count, desc) = DetectIpSetMode(listsPath);
            installation.IpSetMode = mode;
            installation.IpSetEffectiveCount = count;
            installation.IpSetDescription = desc;

            installation.GameFilter = DetectGameFilter(utilsPath);
            installation.CheckUpdatesEnabled = File.Exists(Path.Combine(utilsPath, "check_updates.enabled"));
        }

        return installation;
    }

    public static bool QuickValidateFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return false;

        return FindWinwsExecutablePath(folderPath) != null
            && File.Exists(Path.Combine(folderPath, "service.bat"))
            && Directory.Exists(Path.Combine(folderPath, "lists"));
    }

    private static string ExtractVersion(string serviceBatPath)
    {
        try
        {
            foreach (var line in File.ReadLines(serviceBatPath))
            {
                var match = LocalVersionRegex.Match(line);
                if (match.Success)
                {
                    var ver = match.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(ver))
                        return ver;
                }
            }
        }
        catch
        {
            // Fallback if file read fails
        }

        return "Не удалось определить";
    }

    private static List<string> FindAvailableStrategies(string folderPath)
    {
        var list = new List<string>();
        try
        {
            var batFiles = Directory.GetFiles(folderPath, "*.bat", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(f => !string.IsNullOrEmpty(f) && !f.Equals("service.bat", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Sort: general.bat first, then general (*).bat, then others
            return batFiles
                .OrderBy(f => f!.Equals("general.bat", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f)
                .Select(f => f!)
                .ToList();
        }
        catch
        {
            return list;
        }
    }

    private static (IpSetMode Mode, int Count, string Description) DetectIpSetMode(string listsPath)
    {
        var ipsetPath = Path.Combine(listsPath, "ipset-all.txt");
        var backupPath = Path.Combine(listsPath, "ipset-all.txt.backup");

        if (!File.Exists(ipsetPath))
        {
            return (IpSetMode.Unknown, 0, "Файл ipset-all.txt не найден");
        }

        try
        {
            var content = File.ReadAllText(ipsetPath).Trim();

            if (content.Equals("203.0.113.113/32", StringComparison.OrdinalIgnoreCase))
            {
                var backupCount = CountValidRecords(backupPath);
                return (IpSetMode.None, backupCount, $"none (маркер 203.0.113.113/32, в резерве: {backupCount} записей)");
            }

            if (string.IsNullOrEmpty(content))
            {
                var backupCount = CountValidRecords(backupPath);
                return (IpSetMode.Any, backupCount, $"any (пустой файл, в резерве: {backupCount} записей)");
            }

            var loadedCount = CountValidRecords(ipsetPath);
            return (IpSetMode.Loaded, loadedCount, $"loaded (активный список: {loadedCount} записей)");
        }
        catch (Exception ex)
        {
            return (IpSetMode.Unknown, 0, $"Ошибка чтения IPSet: {ex.Message}");
        }
    }

    private static int CountValidRecords(string filePath)
    {
        if (!File.Exists(filePath)) return 0;
        try
        {
            return File.ReadLines(filePath)
                .Count(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'));
        }
        catch
        {
            return 0;
        }
    }

    private static GameFilterInfo DetectGameFilter(string utilsPath)
    {
        var gfFile = Path.Combine(utilsPath, "game_filter.enabled");
        if (!File.Exists(gfFile))
        {
            return new GameFilterInfo
            {
                IsEnabled = false,
                RawContent = string.Empty,
                Summary = "Выключен"
            };
        }

        try
        {
            var text = File.ReadAllText(gfFile).Trim();
            var summary = "Включен";
            if (!string.IsNullOrEmpty(text))
            {
                summary = $"Включен ({text.Replace("\r", "").Replace("\n", "; ")})";
            }

            return new GameFilterInfo
            {
                IsEnabled = true,
                RawContent = text,
                Summary = summary
            };
        }
        catch
        {
            return new GameFilterInfo
            {
                IsEnabled = true,
                Summary = "Включен (ошибка чтения конфигурации)"
            };
        }
    }
}

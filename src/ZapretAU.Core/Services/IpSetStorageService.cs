using System.Text.Json;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class IpSetStorageService
{
    private const string MarkerNone = "203.0.113.113/32";

    public string GetInstanceStorageDirectory(string installationPath)
    {
        var instanceId = HashHelper.GenerateInstanceId(installationPath);
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ZapretAU", "Instances", instanceId, "IPSet");

        try
        {
            Directory.CreateDirectory(baseDir);
            var testFile = Path.Combine(baseDir, ".probe");
            File.WriteAllText(testFile, "test");
            File.Delete(testFile);
            return baseDir;
        }
        catch
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Instances", instanceId, "IPSet");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    public IpSetStatusReport GetStatusReport(string installationPath)
    {
        var storageDir = GetInstanceStorageDirectory(installationPath);
        var metaFile = Path.Combine(storageDir, "metadata.json");

        var listsDir = Path.Combine(installationPath, "lists");
        var (mode, effectiveCount, modeDesc) = DetectActiveMode(listsDir);

        var report = new IpSetStatusReport
        {
            StorageDirectory = storageDir,
            Mode = mode,
            ModeDescription = modeDesc,
            EffectiveCount = effectiveCount,
            IsInitialized = File.Exists(metaFile)
        };

        if (report.IsInitialized)
        {
            try
            {
                var json = File.ReadAllText(metaFile);
                var meta = JsonSerializer.Deserialize<IpSetMetadata>(json);
                if (meta != null)
                {
                    report.UpstreamCount = meta.UpstreamRecordsCount;
                    report.UserAdditionsCount = meta.UserAdditionsCount;
                    report.UserRemovalsCount = meta.UserRemovalsCount;
                    report.UnknownOriginCount = meta.UnknownOriginCount;
                    report.LastSyncDate = meta.LastSyncDate ?? meta.InitialMigrationDate;
                }
            }
            catch
            {
            }
        }

        return report;
    }

    public IpSetStatusReport InitializeOrMigrate(string installationPath, string? upstreamContent = null)
    {
        var storageDir = GetInstanceStorageDirectory(installationPath);
        var metaFile = Path.Combine(storageDir, "metadata.json");

        if (File.Exists(metaFile))
        {
            return GetStatusReport(installationPath);
        }

        var listsDir = Path.Combine(installationPath, "lists");
        var (mode, _, modeDesc) = DetectActiveMode(listsDir);

        // Find file containing active list of IP records
        var oldRecordsFile = mode switch
        {
            IpSetMode.Loaded => Path.Combine(listsDir, "ipset-all.txt"),
            _ => Path.Combine(listsDir, "ipset-all.txt.backup")
        };

        var oldRecords = ParseIpList(oldRecordsFile);

        var upstreamFile = Path.Combine(storageDir, "upstream-last-success.txt");
        var effectiveFile = Path.Combine(storageDir, "effective-last-written.txt");
        var additionsFile = Path.Combine(storageDir, "user-additions.txt");
        var removalsFile = Path.Combine(storageDir, "user-removals.txt");
        var unknownOriginFile = Path.Combine(storageDir, "unknown-origin.txt");

        List<string> upstreamRecords;
        List<string> unknownOriginRecords;

        if (!string.IsNullOrWhiteSpace(upstreamContent))
        {
            upstreamRecords = ParseIpListFromText(upstreamContent);
            var upstreamSet = new HashSet<string>(upstreamRecords, StringComparer.OrdinalIgnoreCase);

            // Any record in old file that is NOT in new upstream is marked as Unknown Origin
            unknownOriginRecords = oldRecords.Where(r => !upstreamSet.Contains(r)).ToList();
        }
        else
        {
            // Initial migration without network: existing list becomes the upstream baseline
            upstreamRecords = oldRecords.ToList();
            unknownOriginRecords = new List<string>();
        }

        File.WriteAllLines(upstreamFile, upstreamRecords);
        File.WriteAllLines(unknownOriginFile, unknownOriginRecords);
        File.WriteAllLines(additionsFile, Array.Empty<string>());
        File.WriteAllLines(removalsFile, Array.Empty<string>());
        File.WriteAllLines(effectiveFile, oldRecords);

        var meta = new IpSetMetadata
        {
            InstanceId = HashHelper.GenerateInstanceId(installationPath),
            InstallationPath = installationPath,
            InitialMigrationDate = DateTime.UtcNow,
            UpstreamRecordsCount = upstreamRecords.Count,
            UserAdditionsCount = 0,
            UserRemovalsCount = 0,
            UnknownOriginCount = unknownOriginRecords.Count,
            EffectiveRecordsCount = oldRecords.Count,
            EffectiveMode = mode,
            UpstreamSha256 = HashHelper.ComputeFileSha256(upstreamFile)
        };

        var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(metaFile, JsonSerializer.Serialize(meta, jsonOptions));

        return GetStatusReport(installationPath);
    }

    public static (IpSetMode Mode, int Count, string Description) DetectActiveMode(string listsDir)
    {
        var ipsetPath = Path.Combine(listsDir, "ipset-all.txt");
        var backupPath = Path.Combine(listsDir, "ipset-all.txt.backup");

        if (!File.Exists(ipsetPath))
        {
            return (IpSetMode.Unknown, 0, "Файл ipset-all.txt не найден");
        }

        try
        {
            var content = File.ReadAllText(ipsetPath).Trim();

            if (content.Equals(MarkerNone, StringComparison.OrdinalIgnoreCase))
            {
                var backupRecords = ParseIpList(backupPath);
                return (IpSetMode.None, backupRecords.Count, $"none (маркер {MarkerNone}, в резерве: {backupRecords.Count})");
            }

            if (string.IsNullOrEmpty(content))
            {
                var backupRecords = ParseIpList(backupPath);
                return (IpSetMode.Any, backupRecords.Count, $"any (пустой файл, в резерве: {backupRecords.Count})");
            }

            var loadedRecords = ParseIpList(ipsetPath);
            return (IpSetMode.Loaded, loadedRecords.Count, $"loaded (активный список: {loadedRecords.Count})");
        }
        catch (Exception ex)
        {
            return (IpSetMode.Unknown, 0, $"Ошибка определения режима: {ex.Message}");
        }
    }

    public static List<string> ParseIpList(string filePath)
    {
        if (!File.Exists(filePath)) return new List<string>();
        try
        {
            return File.ReadLines(filePath)
                .Select(line => line.Trim())
                .Where(line => !string.IsNullOrEmpty(line) && !line.StartsWith('#'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static List<string> ParseIpListFromText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();

        using var reader = new StringReader(text);
        var list = new List<string>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith('#'))
            {
                list.Add(trimmed);
            }
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

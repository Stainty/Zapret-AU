using System.Text.Json;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class BackupService
{
    private static readonly string[] ProtectedRelativeFiles =
    {
        Path.Combine("lists", "list-general-user.txt"),
        Path.Combine("lists", "list-exclude-user.txt"),
        Path.Combine("lists", "ipset-exclude-user.txt"),
        Path.Combine("utils", "game_filter.enabled"),
        Path.Combine("utils", "check_updates.enabled"),
        Path.Combine("utils", "youtube_ws.enabled"),
        Path.Combine("lists", "ipset-all.txt"),
        Path.Combine("lists", "ipset-all.txt.backup"),
        Path.Combine("bin", "ACTIVE_DISCORD_UDP.bin"),
        Path.Combine("bin", "ACTIVE_GAME_UDP.bin")
    };

    private static readonly HashSet<string> KnownStandardFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        // Root
        "service.bat", "readme.md", "license", "changelog.txt",
        // bin
        Path.Combine("bin", "winws.exe"),
        Path.Combine("bin", "winws2.exe"),
        Path.Combine("bin", "windivert.dll"),
        Path.Combine("bin", "windivert64.sys"),
        Path.Combine("bin", "cygwin1.dll"),
        Path.Combine("bin", "stun.bin"),
        Path.Combine("bin", "stun2.bin"),
        // lists
        Path.Combine("lists", "list-general.txt"),
        Path.Combine("lists", "list-google.txt"),
        Path.Combine("lists", "list-exclude.txt"),
        Path.Combine("lists", "ipset-exclude.txt"),
        // utils
        Path.Combine("utils", "targets.txt"),
        Path.Combine("utils", "test zapret.ps1")
    };

    public string GetBackupsDirectory(string installationPath)
    {
        var instanceId = HashHelper.GenerateInstanceId(installationPath);
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ZapretAU", "Backups", instanceId);

        try
        {
            Directory.CreateDirectory(baseDir);
            // Test write
            var testFile = Path.Combine(baseDir, ".probe");
            File.WriteAllText(testFile, "test");
            File.Delete(testFile);
            return baseDir;
        }
        catch
        {
            // Fallback to LocalApplicationData
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Backups", instanceId);
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    public BackupManifest CreateSnapshot(ZapretInstallation installation, ServiceSnapshotInfo serviceInfo)
    {
        var runtimeSnapshot = new RuntimeSnapshotInfo
        {
            ServiceConfig = serviceInfo,
            ActiveBatStrategy = installation.SelectedStrategy
        };
        return CreateSnapshot(installation, runtimeSnapshot);
    }

    public BackupManifest CreateSnapshot(ZapretInstallation installation, RuntimeSnapshotInfo runtimeSnapshot)
    {
        if (!Directory.Exists(installation.FolderPath))
        {
            throw new DirectoryNotFoundException($"Папка установки не найдена: {installation.FolderPath}");
        }

        var backupBase = GetBackupsDirectory(installation.FolderPath);
        var backupId = $"backup_{DateTime.Now:yyyyMMdd_HHmmss}";
        var backupFolder = Path.Combine(backupBase, backupId);
        var filesFolder = Path.Combine(backupFolder, "files");

        Directory.CreateDirectory(filesFolder);

        var manifest = new BackupManifest
        {
            BackupId = backupId,
            CreatedAt = DateTime.UtcNow,
            InstallationPath = installation.FolderPath,
            ZapretVersion = installation.Version,
            IpSetMode = installation.IpSetMode,
            ServiceConfig = runtimeSnapshot.ServiceConfig,
            RuntimeConfig = runtimeSnapshot
        };

        var filesToBackup = CollectFilesForBackup(installation.FolderPath);

        foreach (var (relPath, isProtected, isUnknown) in filesToBackup)
        {
            var sourcePath = Path.Combine(installation.FolderPath, relPath);
            var destPath = Path.Combine(filesFolder, relPath);

            var entry = new BackupFileEntry
            {
                RelativePath = relPath,
                IsProtectedStandard = isProtected,
                IsUnknownCustom = isUnknown,
                ExistedInInstallation = File.Exists(sourcePath)
            };

            if (entry.ExistedInInstallation)
            {
                var fi = new FileInfo(sourcePath);
                entry.FileSizeBytes = fi.Length;
                entry.Sha256 = HashHelper.ComputeFileSha256(sourcePath);

                var destDir = Path.GetDirectoryName(destPath);
                if (destDir != null) Directory.CreateDirectory(destDir);

                File.Copy(sourcePath, destPath, overwrite: true);

                // Verify copied file hash
                var copiedHash = HashHelper.ComputeFileSha256(destPath);
                if (!string.Equals(entry.Sha256, copiedHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException($"Контрольная сумма скопированного файла не совпадает: {relPath}");
                }
            }

            manifest.Files.Add(entry);
        }

        manifest.IsVerified = true;

        // Save manifest.json
        var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
        var manifestPath = Path.Combine(backupFolder, "manifest.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, jsonOptions));

        // Save service_config.json separately for clear audit
        var serviceConfigPath = Path.Combine(backupFolder, "service_config.json");
        File.WriteAllText(serviceConfigPath, JsonSerializer.Serialize(runtimeSnapshot.ServiceConfig, jsonOptions));

        return manifest;
    }

    public List<BackupManifest> GetSnapshots(string installationPath)
    {
        var list = new List<BackupManifest>();
        var baseDir = GetBackupsDirectory(installationPath);
        if (!Directory.Exists(baseDir)) return list;

        foreach (var dir in Directory.GetDirectories(baseDir))
        {
            var manifestFile = Path.Combine(dir, "manifest.json");
            if (File.Exists(manifestFile))
            {
                try
                {
                    var json = File.ReadAllText(manifestFile);
                    var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
                    if (manifest != null)
                    {
                        list.Add(manifest);
                    }
                }
                catch
                {
                    // Ignore damaged manifests
                }
            }
        }

        return list.OrderByDescending(m => m.CreatedAt).ToList();
    }

    public bool VerifySnapshot(string backupFolder)
    {
        var manifestFile = Path.Combine(backupFolder, "manifest.json");
        if (!File.Exists(manifestFile)) return false;

        try
        {
            var json = File.ReadAllText(manifestFile);
            var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
            if (manifest == null) return false;

            var filesFolder = Path.Combine(backupFolder, "files");

            foreach (var entry in manifest.Files)
            {
                if (!entry.ExistedInInstallation) continue;

                var backupFilePath = Path.Combine(filesFolder, entry.RelativePath);
                if (!File.Exists(backupFilePath)) return false;

                var actualHash = HashHelper.ComputeFileSha256(backupFilePath);
                if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool RestoreSnapshot(string backupFolder, string targetInstallationPath)
    {
        if (!VerifySnapshot(backupFolder))
        {
            throw new InvalidOperationException("Резервная копия повреждена или не прошла проверку контрольных сумм.");
        }

        var manifestFile = Path.Combine(backupFolder, "manifest.json");
        var json = File.ReadAllText(manifestFile);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(json)
            ?? throw new InvalidOperationException("Манифест резервной копии не прочитан.");

        var filesFolder = Path.Combine(backupFolder, "files");

        foreach (var entry in manifest.Files)
        {
            var targetFilePath = Path.Combine(targetInstallationPath, entry.RelativePath);

            if (entry.ExistedInInstallation)
            {
                var sourceFilePath = Path.Combine(filesFolder, entry.RelativePath);
                var targetDir = Path.GetDirectoryName(targetFilePath);
                if (targetDir != null) Directory.CreateDirectory(targetDir);

                if (File.Exists(targetFilePath))
                {
                    try
                    {
                        var existingFi = new FileInfo(targetFilePath);
                        if (existingFi.Length == entry.FileSizeBytes &&
                            string.Equals(HashHelper.ComputeFileSha256(targetFilePath), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }
                    catch { }
                }

                try
                {
                    File.Copy(sourceFilePath, targetFilePath, overwrite: true);
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException)
                    && Path.GetExtension(targetFilePath).Equals(".sys", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(targetFilePath))
                {
                    // Kernel driver file may be held open by Windows; keep existing file so rollback completes
                    continue;
                }

                // Verify restored hash
                var restoredHash = HashHelper.ComputeFileSha256(targetFilePath);
                if (!string.Equals(restoredHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException($"Ошибка восстановления: контрольная сумма не совпала для {entry.RelativePath}");
                }
            }
            else
            {
                // If it didn't exist when backed up, delete it if present
                if (File.Exists(targetFilePath))
                {
                    File.Delete(targetFilePath);
                }
            }
        }

        return true;
    }

    public static List<(string RelativePath, bool IsProtected, bool IsUnknown)> CollectFilesForBackup(string rootPath)
    {
        var result = new List<(string RelativePath, bool IsProtected, bool IsUnknown)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Protected standard files
        foreach (var p in ProtectedRelativeFiles)
        {
            seen.Add(p);
            result.Add((p, IsProtected: true, IsUnknown: false));
        }

        // 2. Discover unknown or custom files in folders
        void ScanSubdir(string subfolderName)
        {
            var fullSubdir = Path.Combine(rootPath, subfolderName);
            if (!Directory.Exists(fullSubdir)) return;

            foreach (var f in Directory.GetFiles(fullSubdir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(rootPath, f);
                if (seen.Contains(rel)) continue;

                // Check if known
                var isKnownStandard = KnownStandardFiles.Contains(rel)
                    || rel.StartsWith(Path.Combine("bin", "quic_initial_"), StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith(Path.Combine("bin", "tls_clienthello_"), StringComparison.OrdinalIgnoreCase);

                if (!isKnownStandard)
                {
                    seen.Add(rel);
                    result.Add((rel, IsProtected: false, IsUnknown: true));
                }
            }
        }

        ScanSubdir("lists");
        ScanSubdir("utils");
        ScanSubdir("bin");

        // 3. Custom .bat files in root (other than service.bat and general*.bat)
        foreach (var f in Directory.GetFiles(rootPath, "*.bat", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(f);
            if (string.Equals(fileName, "service.bat", StringComparison.OrdinalIgnoreCase)) continue;
            if (fileName.StartsWith("general", StringComparison.OrdinalIgnoreCase)) continue;

            if (!seen.Contains(fileName))
            {
                seen.Add(fileName);
                result.Add((fileName, IsProtected: false, IsUnknown: true));
            }
        }

        return result;
    }
}

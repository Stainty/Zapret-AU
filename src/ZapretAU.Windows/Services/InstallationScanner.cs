using System.Runtime.Versioning;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class InstallationScanner
{
    private readonly ZapretDetector _detector = new();
    private readonly WindowsServiceDetector _serviceDetector = new();
    private readonly ProcessDetector _processDetector = new();

    public List<ZapretInstallation> FindAllInstallations()
    {
        var foundPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. From running winws processes
        try
        {
            var processes = _processDetector.FindWinwsProcesses();
            foreach (var proc in processes)
            {
                if (!string.IsNullOrEmpty(proc.ExecutablePath))
                {
                    var folder = TryGetZapretRootFromBin(proc.ExecutablePath);
                    if (folder != null && ZapretDetector.QuickValidateFolder(folder))
                    {
                        foundPaths.Add(folder);
                    }
                }
            }
        }
        catch
        {
        }

        // 2. From zapret service ImagePath
        try
        {
            var (_, imagePath, _) = _serviceDetector.GetServiceDetails();
            if (!string.IsNullOrEmpty(imagePath))
            {
                var folder = TryGetZapretRootFromImagePath(imagePath);
                if (folder != null && ZapretDetector.QuickValidateFolder(folder))
                {
                    foundPaths.Add(folder);
                }
            }
        }
        catch
        {
        }

        // 3. From Desktop
        ScanFolderForZapret(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), foundPaths);

        // 4. From Downloads
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        ScanFolderForZapret(downloads, foundPaths);

        // 5. From User Profile root
        ScanFolderForZapret(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), foundPaths);

        // 6. From system drives root (e.g. C:\, D:\, etc.)
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable)
                {
                    ScanFolderForZapret(drive.RootDirectory.FullName, foundPaths);
                }
            }
        }
        catch
        {
        }

        // Now inspect all validated directories
        var results = new List<ZapretInstallation>();
        foreach (var path in foundPaths)
        {
            var inst = _detector.InspectInstallation(path);
            if (inst.IsValidStructure)
            {
                results.Add(inst);
            }
        }

        return results;
    }

    private static void ScanFolderForZapret(string parentFolder, HashSet<string> foundPaths)
    {
        if (string.IsNullOrWhiteSpace(parentFolder) || !Directory.Exists(parentFolder))
            return;

        try
        {
            // Direct check if parentFolder itself is a zapret installation
            if (ZapretDetector.QuickValidateFolder(parentFolder))
            {
                foundPaths.Add(Path.GetFullPath(parentFolder));
                return;
            }

            // Check immediate child directories matching zapret* or with zapret structure
            var dirs = Directory.GetDirectories(parentFolder, "*zapret*", SearchOption.TopDirectoryOnly);
            foreach (var dir in dirs)
            {
                if (ZapretDetector.QuickValidateFolder(dir))
                {
                    foundPaths.Add(Path.GetFullPath(dir));
                }
            }
        }
        catch
        {
            // Ignore access errors on some system directories
        }
    }

    private static string? TryGetZapretRootFromBin(string winwsExePath)
    {
        try
        {
            var binDir = Path.GetDirectoryName(winwsExePath);
            if (binDir != null)
            {
                return Path.GetDirectoryName(binDir);
            }
        }
        catch
        {
        }
        return null;
    }

    private static string? TryGetZapretRootFromImagePath(string imagePath)
    {
        try
        {
            var trimmed = imagePath.Trim();
            if (trimmed.StartsWith("\""))
            {
                var end = trimmed.IndexOf('"', 1);
                if (end > 1) trimmed = trimmed.Substring(1, end - 1);
            }
            else
            {
                var space = trimmed.IndexOf(' ');
                if (space > 0) trimmed = trimmed.Substring(0, space);
            }

            return TryGetZapretRootFromBin(trimmed);
        }
        catch
        {
            return null;
        }
    }
}

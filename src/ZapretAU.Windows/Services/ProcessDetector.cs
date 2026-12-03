using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;

namespace ZapretAU.Windows.Services;

public class WinwsProcessInfo
{
    public int ProcessId { get; set; }
    public string ExecutablePath { get; set; } = string.Empty;
    public string? CommandLine { get; set; }
    public bool BelongsToTargetInstallation { get; set; }
}

[SupportedOSPlatform("windows")]
public class ProcessDetector
{
    private static readonly string[] WinwsProcessNames = { "winws", "winws2" };

    public List<WinwsProcessInfo> FindWinwsProcesses(string? targetInstallationPath = null)
    {
        var results = new List<WinwsProcessInfo>();
        var targetBinPaths = new List<string>();
        if (!string.IsNullOrWhiteSpace(targetInstallationPath))
        {
            try
            {
                targetBinPaths.Add(Path.GetFullPath(Path.Combine(targetInstallationPath, "bin", "winws2.exe")));
                targetBinPaths.Add(Path.GetFullPath(Path.Combine(targetInstallationPath, "bin", "winws.exe")));
            }
            catch
            {
                // Ignored
            }
        }

        // Use WMI first because it reliably retrieves both CommandLine and ExecutablePath even without admin elevation
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name = 'winws.exe' OR Name = 'winws2.exe'");
            using var collection = searcher.Get();

            foreach (var item in collection)
            {
                var pid = Convert.ToInt32(item["ProcessId"]);
                var exePath = item["ExecutablePath"]?.ToString() ?? string.Empty;
                var cmdLine = item["CommandLine"]?.ToString();

                var info = new WinwsProcessInfo
                {
                    ProcessId = pid,
                    ExecutablePath = exePath,
                    CommandLine = cmdLine,
                    BelongsToTargetInstallation = MatchesTargetBinPaths(exePath, targetBinPaths)
                };

                results.Add(info);
            }

            return results;
        }
        catch
        {
            // Fallback to standard Process API if WMI fails
        }

        try
        {
            foreach (var procName in WinwsProcessNames)
            {
                var processes = Process.GetProcessesByName(procName);
                foreach (var p in processes)
                {
                    using (p)
                    {
                        string exePath = string.Empty;
                        try
                        {
                            exePath = p.MainModule?.FileName ?? string.Empty;
                        }
                        catch
                        {
                            // Access denied or 32/64 bit mismatch
                        }

                        var info = new WinwsProcessInfo
                        {
                            ProcessId = p.Id,
                            ExecutablePath = exePath,
                            BelongsToTargetInstallation = MatchesTargetBinPaths(exePath, targetBinPaths)
                        };

                        results.Add(info);
                    }
                }
            }
        }
        catch
        {
            // Ignore process list errors
        }

        return results;
    }

    private static bool MatchesTargetBinPaths(string exePath, IReadOnlyList<string> targetBinPaths)
    {
        if (targetBinPaths.Count == 0 || string.IsNullOrEmpty(exePath))
            return false;

        try
        {
            var fullExe = Path.GetFullPath(exePath);
            return targetBinPaths.Any(target => string.Equals(fullExe, target, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public bool StopProcessesForInstallation(string targetInstallationPath, int timeoutSeconds = 5)
    {
        var processes = FindWinwsProcesses(targetInstallationPath);
        var targetProcesses = processes.Where(p => p.BelongsToTargetInstallation).ToList();

        if (targetProcesses.Count == 0) return true;

        foreach (var p in targetProcesses)
        {
            try
            {
                using var proc = Process.GetProcessById(p.ProcessId);
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(timeoutSeconds * 1000);
            }
            catch
            {
                // Process might have already exited
            }
        }

        // Verify all target processes are gone
        var remaining = FindWinwsProcesses(targetInstallationPath)
            .Where(p => p.BelongsToTargetInstallation).ToList();

        return remaining.Count == 0;
    }
}

using System.Diagnostics;
using System.Runtime.Versioning;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class BatLauncherService
{
    private readonly ProcessDetector _processDetector = new();

    public bool LaunchBatStrategy(string installationPath, string batFileName)
    {
        var batPath = Path.Combine(installationPath, batFileName);
        if (!File.Exists(batPath)) return false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = batPath,
                WorkingDirectory = installationPath,
                UseShellExecute = true,
                Verb = "runas", // General bat strategies require elevation to open WinDivert
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool StopBatProcesses(string installationPath)
    {
        return _processDetector.StopProcessesForInstallation(installationPath);
    }
}

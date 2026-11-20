using System.Runtime.Versioning;
using ZapretAU.Core.Interfaces;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class WindowsRuntimeStateController : IRuntimeStateController
{
    private readonly WindowsServiceDetector _serviceDetector = new();
    private readonly ProcessDetector _processDetector = new();
    private readonly BatLauncherService _batLauncher = new();
    private readonly WindowsServiceManager _serviceManager = new();

    public bool StopService(int timeoutSeconds = 10)
    {
        return _serviceDetector.StopService(timeoutSeconds);
    }

    public bool StartService(int timeoutSeconds = 10)
    {
        return _serviceDetector.StartService(timeoutSeconds);
    }

    public bool StopProcesses(string installationPath, int timeoutSeconds = 5)
    {
        return _processDetector.StopProcessesForInstallation(installationPath, timeoutSeconds);
    }

    public bool StartBat(string installationPath, string batFileName)
    {
        return _batLauncher.LaunchBatStrategy(installationPath, batFileName);
    }

    public bool IsProcessRunning(string installationPath)
    {
        var procs = _processDetector.FindWinwsProcesses(installationPath);
        return procs.Any(p => p.BelongsToTargetInstallation);
    }

    public bool ReinstallService(string installationPath, string? strategyName, bool startNow, string startType = "auto")
    {
        var strat = string.IsNullOrWhiteSpace(strategyName) ? "general.bat" : strategyName;
        var res = _serviceManager.InstallService(installationPath, strat, startNow, startType);
        return res.Success;
    }
}

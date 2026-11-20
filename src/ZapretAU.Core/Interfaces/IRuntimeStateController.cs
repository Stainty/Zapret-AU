namespace ZapretAU.Core.Interfaces;

public interface IRuntimeStateController
{
    bool StopService(int timeoutSeconds = 10);
    bool StartService(int timeoutSeconds = 10);
    bool StopProcesses(string installationPath, int timeoutSeconds = 5);
    bool StartBat(string installationPath, string batFileName);
    bool IsProcessRunning(string installationPath);
    bool ReinstallService(string installationPath, string? strategyName, bool startNow, string startType = "auto");
}

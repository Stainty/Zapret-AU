using System.Runtime.Versioning;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class ZapretStatusService
{
    private readonly ZapretDetector _detector = new();
    private readonly WindowsServiceDetector _serviceDetector = new();
    private readonly ProcessDetector _processDetector = new();
    private readonly InstallationScanner _scanner = new();

    public InstallationScanner Scanner => _scanner;
    public ZapretDetector Detector => _detector;

    public ZapretRuntimeStatus GetRuntimeStatus(string installationFolderPath)
    {
        var status = new ZapretRuntimeStatus();
        if (string.IsNullOrWhiteSpace(installationFolderPath))
        {
            status.StatusSummary = "Папка установки не выбрана";
            return status;
        }

        var (serviceState, imagePath, strategyName) = _serviceDetector.GetServiceDetails();
        status.ServiceState = serviceState;
        status.ServiceImagePath = imagePath;
        status.ServiceStrategyName = strategyName;
        status.ServiceBelongsToInstallation = WindowsServiceDetector.DoesServiceBelongToInstallation(imagePath, installationFolderPath);

        var allProcesses = _processDetector.FindWinwsProcesses(installationFolderPath);
        var targetProcesses = allProcesses.Where(p => p.BelongsToTargetInstallation).ToList();
        var foreignProcesses = allProcesses.Where(p => !p.BelongsToTargetInstallation).ToList();

        status.RunningProcessIds = targetProcesses.Select(p => p.ProcessId).ToList();
        status.RunningProcessCommandLine = targetProcesses.FirstOrDefault()?.CommandLine;

        bool serviceIsForThis = status.ServiceBelongsToInstallation;
        bool serviceIsActive = serviceIsForThis && serviceState == ServiceState.Running;
        bool hasBatRunning = targetProcesses.Count > 0;

        if (serviceIsActive && hasBatRunning)
        {
            status.ExecutionMode = ZapretExecutionMode.Conflict;
            status.ExecutionModeDescription = "Конфликт режимов: одновременно запущены служба и BAT-процесс!";
            status.StatusSummary = $"Обнаружен конфликт! Служба zapret активна, и также работает процесс winws.exe (PID: {string.Join(", ", status.RunningProcessIds)}).";
        }
        else if (serviceIsActive)
        {
            status.ExecutionMode = ZapretExecutionMode.ServiceRunning;
            var stratDesc = !string.IsNullOrEmpty(strategyName) ? $" ({strategyName})" : "";
            status.ExecutionModeDescription = $"Служба Windows запущена{stratDesc}";
            status.StatusSummary = $"Служба zapret работает нормально{stratDesc}.";
        }
        else if (hasBatRunning)
        {
            status.ExecutionMode = ZapretExecutionMode.BatRunning;
            var pids = string.Join(", ", status.RunningProcessIds);
            status.ExecutionModeDescription = $"BAT-запуск активен (PID: {pids})";
            status.StatusSummary = $"Обнаружен активный BAT-запуск (winws.exe, PID: {pids}).";
        }
        else if (serviceIsForThis && serviceState == ServiceState.Stopped)
        {
            status.ExecutionMode = ZapretExecutionMode.ServiceStopped;
            status.ExecutionModeDescription = "Служба Windows остановлена";
            status.StatusSummary = "Служба zapret установлена для этой папки, но сейчас остановлена.";
        }
        else
        {
            status.ExecutionMode = ZapretExecutionMode.NotRunning;
            status.ExecutionModeDescription = "Zapret не запущен";
            status.StatusSummary = "Процессы winws.exe не обнаружены, служба не активна.";
        }

        if (foreignProcesses.Count > 0)
        {
            var foreignPids = string.Join(", ", foreignProcesses.Select(p => $"{p.ProcessId} ({p.ExecutablePath})"));
            status.StatusSummary += $" Внимание: обнаружены сторонние процессы winws из других папок: {foreignPids}.";
        }

        return status;
    }

    public RuntimeSnapshotInfo CreateRuntimeSnapshot(string installationFolderPath, string? preferredBatStrategy = null)
    {
        var runtimeStatus = GetRuntimeStatus(installationFolderPath);
        var (serviceState, imagePath, strategyName) = _serviceDetector.GetServiceDetails();
        var startType = _serviceDetector.GetServiceStartType();

        bool serviceBelongs = runtimeStatus.ServiceBelongsToInstallation;
        bool isServiceInstalled = serviceState != ServiceState.NotInstalled && serviceBelongs;
        bool isBatRunning = runtimeStatus.ExecutionMode == ZapretExecutionMode.BatRunning;

        var strat = !string.IsNullOrEmpty(preferredBatStrategy)
            ? preferredBatStrategy
            : (strategyName ?? "general.bat");

        return new RuntimeSnapshotInfo
        {
            ServiceConfig = new ServiceSnapshotInfo
            {
                WasInstalled = isServiceInstalled,
                ServiceName = "zapret",
                State = isServiceInstalled ? serviceState : ServiceState.NotInstalled,
                ImagePath = imagePath,
                StrategyName = strategyName,
                StartType = startType
            },
            WasBatRunning = isBatRunning,
            ActiveBatStrategy = strat,
            InitialMode = runtimeStatus.ExecutionMode
        };
    }
}

using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class WindowsServiceManager
{
    private const string ServiceName = "zapret";
    private readonly StrategyParser _strategyParser = new();
    private readonly WindowsServiceDetector _serviceDetector = new();

    public ServiceOperationResult InstallService(string installationPath, string batFileName, bool startNow = true, string startType = "auto")
    {
        var config = _strategyParser.ParseStrategy(installationPath, batFileName);
        if (!config.IsParsedSuccessfully)
        {
            return new ServiceOperationResult
            {
                Success = false,
                Message = $"Ошибка разбора стратегии: {config.ParseErrorMessage}"
            };
        }

        // 1. If service already exists, stop and delete it first
        var (existingState, _, _) = _serviceDetector.GetServiceDetails();
        if (existingState != ServiceState.NotInstalled)
        {
            StopService();
            RunElevatedProcess("sc.exe", $"delete {ServiceName}");
            Thread.Sleep(500);
        }

        // 2. Format sc create command
        var validStartType = startType is "demand" or "disabled" ? startType : "auto";
        var binPathArg = $"\"\\\"{config.WinwsExecutablePath}\\\" {config.Arguments}\"";
        var createArgs = $"create {ServiceName} binPath= {binPathArg} DisplayName= \"zapret\" start= {validStartType}";

        var createCode = RunElevatedProcess("sc.exe", createArgs);
        if (createCode != 0)
        {
            return new ServiceOperationResult
            {
                Success = false,
                Message = $"Ошибка создания службы (sc create вернул код {createCode}). Требуются права администратора."
            };
        }

        // 3. Set description
        RunElevatedProcess("sc.exe", $"description {ServiceName} \"Zapret DPI bypass software\"");

        // 4. Set registry value for strategy name
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret", writable: true);
            key?.SetValue("zapret-discord-youtube", config.StrategyName, RegistryValueKind.String);
        }
        catch
        {
            // Fallback via reg.exe
            RunElevatedProcess("reg.exe", $"add \"HKLM\\System\\CurrentControlSet\\Services\\zapret\" /v zapret-discord-youtube /t REG_SZ /d \"{config.StrategyName}\" /f");
        }

        // 5. Start service if requested
        if (startNow)
        {
            var startResult = StartService();
            return new ServiceOperationResult
            {
                Success = true,
                Message = $"Служба zapret успешно создана и запущена со стратегией {config.StrategyName}.",
                NewState = startResult ? ServiceState.Running : ServiceState.Stopped
            };
        }

        return new ServiceOperationResult
        {
            Success = true,
            Message = $"Служба zapret успешно создана со стратегией {config.StrategyName} (оставлена остановленной).",
            NewState = ServiceState.Stopped
        };
    }

    public ServiceOperationResult UninstallService()
    {
        var (state, _, _) = _serviceDetector.GetServiceDetails();
        if (state == ServiceState.NotInstalled)
        {
            return new ServiceOperationResult
            {
                Success = true,
                Message = "Служба zapret не была установлена.",
                NewState = ServiceState.NotInstalled
            };
        }

        // Stop service
        StopService();

        // Delete zapret service
        var deleteCode = RunElevatedProcess("sc.exe", $"delete {ServiceName}");
        if (deleteCode != 0)
        {
            return new ServiceOperationResult
            {
                Success = false,
                Message = $"Не удалось удалить службу zapret (код {deleteCode}). Требуются права администратора."
            };
        }

        // Also clean WinDivert if unused (same as Flowseal service.bat)
        RunElevatedProcess("net.exe", "stop WinDivert");
        RunElevatedProcess("sc.exe", "delete WinDivert");
        RunElevatedProcess("net.exe", "stop WinDivert14");
        RunElevatedProcess("sc.exe", "delete WinDivert14");

        return new ServiceOperationResult
        {
            Success = true,
            Message = "Служба zapret успешно удалена из системы.",
            NewState = ServiceState.NotInstalled
        };
    }

    public bool StartService(int timeoutSeconds = 10)
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            if (sc.Status == ServiceControllerStatus.Running) return true;

            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeoutSeconds));
            return sc.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            var code = RunElevatedProcess("net.exe", $"start {ServiceName}");
            return code == 0;
        }
    }

    public bool StopService(int timeoutSeconds = 10)
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            if (sc.Status == ServiceControllerStatus.Stopped) return true;

            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeoutSeconds));
            return sc.Status == ServiceControllerStatus.Stopped;
        }
        catch
        {
            var code = RunElevatedProcess("net.exe", $"stop {ServiceName}");
            return code == 0;
        }
    }

    public void UnloadWinDivertDrivers()
    {
        foreach (var driverName in new[] { "WinDivert", "WinDivert14" })
        {
            try
            {
                using var sc = new ServiceController(driverName);
                if (sc.Status == ServiceControllerStatus.Running || sc.Status == ServiceControllerStatus.StartPending)
                {
                    try
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                    }
                    catch
                    {
                        RunElevatedProcess("net.exe", $"stop {driverName}");
                    }
                }
            }
            catch
            {
                // Driver service does not exist
            }
        }
    }

    private static int RunElevatedProcess(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Verb = "runas"
            };

            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            proc.WaitForExit(10000);
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }
}

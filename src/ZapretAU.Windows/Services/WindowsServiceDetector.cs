using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;
using ZapretAU.Core.Models;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class WindowsServiceDetector
{
    private const string ServiceName = "zapret";
    private const string ServiceRegistryKey = @"SYSTEM\CurrentControlSet\Services\zapret";

    public (ServiceState State, string? ImagePath, string? StrategyName) GetServiceDetails()
    {
        ServiceState state = ServiceState.NotInstalled;
        string? imagePath = null;
        string? strategyName = null;

        try
        {
            using var sc = new ServiceController(ServiceName);
            // This will throw InvalidOperationException if service doesn't exist
            var status = sc.Status;
            state = status switch
            {
                System.ServiceProcess.ServiceControllerStatus.Running => ServiceState.Running,
                System.ServiceProcess.ServiceControllerStatus.Stopped => ServiceState.Stopped,
                System.ServiceProcess.ServiceControllerStatus.StartPending => ServiceState.StartPending,
                System.ServiceProcess.ServiceControllerStatus.StopPending => ServiceState.StopPending,
                System.ServiceProcess.ServiceControllerStatus.Paused => ServiceState.Paused,
                System.ServiceProcess.ServiceControllerStatus.PausePending => ServiceState.PausePending,
                System.ServiceProcess.ServiceControllerStatus.ContinuePending => ServiceState.ContinuePending,
                _ => ServiceState.Unknown
            };
        }
        catch (InvalidOperationException)
        {
            state = ServiceState.NotInstalled;
        }
        catch (Exception)
        {
            state = ServiceState.Unknown;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ServiceRegistryKey);
            if (key != null)
            {
                if (key.GetValue("ImagePath") is string rawImagePath)
                {
                    imagePath = Environment.ExpandEnvironmentVariables(rawImagePath);
                }

                if (key.GetValue("zapret-discord-youtube") is string strat)
                {
                    strategyName = strat;
                }
            }
        }
        catch
        {
            // Ignore registry read errors (e.g. permission issues)
        }

        return (state, imagePath, strategyName);
    }

    public string GetServiceStartType()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            return sc.StartType switch
            {
                ServiceStartMode.Automatic => "auto",
                ServiceStartMode.Manual => "demand",
                ServiceStartMode.Disabled => "disabled",
                _ => "auto"
            };
        }
        catch
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(ServiceRegistryKey);
                if (key?.GetValue("Start") is int startDword)
                {
                    return startDword switch
                    {
                        2 => "auto",
                        3 => "demand",
                        4 => "disabled",
                        _ => "auto"
                    };
                }
            }
            catch { }
        }
        return "auto";
    }

    public ServiceSnapshotInfo GetServiceSnapshot(string? targetInstallationPath = null)
    {
        var (state, imagePath, strategyName) = GetServiceDetails();
        var startType = GetServiceStartType();
        var belongs = targetInstallationPath == null || DoesServiceBelongToInstallation(imagePath, targetInstallationPath);

        return new ServiceSnapshotInfo
        {
            WasInstalled = state != ServiceState.NotInstalled && belongs,
            ServiceName = ServiceName,
            State = belongs ? state : ServiceState.NotInstalled,
            ImagePath = imagePath,
            StrategyName = strategyName,
            StartType = startType
        };
    }

    public static bool DoesServiceBelongToInstallation(string? imagePath, string installationFolderPath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || string.IsNullOrWhiteSpace(installationFolderPath))
            return false;

        var expectedWinws2 = Path.GetFullPath(Path.Combine(installationFolderPath, "bin", "winws2.exe"));
        var expectedWinws = Path.GetFullPath(Path.Combine(installationFolderPath, "bin", "winws.exe"));

        // imagePath may contain quotes and arguments: e.g. "C:\Path\bin\winws.exe" --wf-tcp=...
        var normalizedImagePath = imagePath.Trim();
        if (normalizedImagePath.StartsWith("\""))
        {
            var closingQuote = normalizedImagePath.IndexOf('"', 1);
            if (closingQuote > 1)
            {
                normalizedImagePath = normalizedImagePath.Substring(1, closingQuote - 1);
            }
        }
        else
        {
            var firstSpace = normalizedImagePath.IndexOf(' ');
            if (firstSpace > 0)
            {
                normalizedImagePath = normalizedImagePath.Substring(0, firstSpace);
            }
        }

        try
        {
            var fullActual = Path.GetFullPath(normalizedImagePath);
            return string.Equals(fullActual, expectedWinws2, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullActual, expectedWinws, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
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
            return false;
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
            return false;
        }
    }
}

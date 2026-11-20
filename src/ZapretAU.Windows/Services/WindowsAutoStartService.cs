using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class WindowsAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _appValueName;

    public WindowsAutoStartService(string appValueName = "ZapretAU")
    {
        _appValueName = string.IsNullOrWhiteSpace(appValueName) ? "ZapretAU" : appValueName;
    }

    public bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            var val = key?.GetValue(_appValueName) as string;
            return !string.IsNullOrEmpty(val);
        }
        catch
        {
            return false;
        }
    }

    public bool SetAutoStart(bool enable, bool minimized = true)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null) return false;

            if (enable)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(exePath)) return false;

                var command = minimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"";
                key.SetValue(_appValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(_appValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}

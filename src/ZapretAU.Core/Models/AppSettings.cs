namespace ZapretAU.Core.Models;

public enum UpdatePolicy
{
    Manual,
    AskBeforeInstall,
    Automatic
}

public enum IpSetSyncPolicy
{
    Automatic,
    AskBeforeApply,
    Manual
}

public class ZapretInstanceConfig
{
    public string InstallationPath { get; set; } = string.Empty;
    public string? PreferredStrategy { get; set; }
    public string? PreferredMode { get; set; } // "Service", "BAT", "Stopped"
    public string? LastKnownVersion { get; set; }
    public DateTime? LastUpdated { get; set; }
}

public class AppSettings
{
    public int ConfigVersion { get; set; } = 2;
    public UpdatePolicy UpdatePolicy { get; set; } = UpdatePolicy.AskBeforeInstall;
    public IpSetSyncPolicy IpSetSyncPolicy { get; set; } = IpSetSyncPolicy.Automatic;
    public int IpSetSyncIntervalHours { get; set; } = 24;
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoResumeBat { get; set; } = true;
    public bool AutoUpdateSelfInBackground { get; set; } = false;
    public bool IsDarkTheme { get; set; } = true;
    public string? LastExecutionMode { get; set; }
    public string? LastSelectedStrategy { get; set; }
    public string? LastInstallationPath { get; set; }
    public DateTime? LastUpdateCheck { get; set; }
    public DateTime? LastIpSetSync { get; set; }

    public Dictionary<string, ZapretInstanceConfig> Instances { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class IpSetSyncResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int UpstreamCount { get; set; }
    public int AddedFromUpstream { get; set; }
    public int RemovedFromUpstream { get; set; }
    public int UserAdditionsCount { get; set; }
    public int UserRemovalsCount { get; set; }
    public int TotalEffectiveCount { get; set; }
    public bool RestartedRuntime { get; set; }
}

public class OperationLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Category { get; set; } = "Общее";
    public string Message { get; set; } = string.Empty;
    public bool IsError { get; set; }
}

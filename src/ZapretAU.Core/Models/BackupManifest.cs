namespace ZapretAU.Core.Models;

public class BackupFileEntry
{
    public string RelativePath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public bool ExistedInInstallation { get; set; }
    public bool IsProtectedStandard { get; set; }
    public bool IsUnknownCustom { get; set; }
}

public class ServiceSnapshotInfo
{
    public bool WasInstalled { get; set; }
    public string ServiceName { get; set; } = "zapret";
    public ServiceState State { get; set; } = ServiceState.NotInstalled;
    public string? ImagePath { get; set; }
    public string? StrategyName { get; set; }
    public string StartType { get; set; } = "auto";
}

public class RuntimeSnapshotInfo
{
    public ServiceSnapshotInfo ServiceConfig { get; set; } = new();
    public bool WasBatRunning { get; set; }
    public string? ActiveBatStrategy { get; set; }
    public ZapretExecutionMode InitialMode { get; set; } = ZapretExecutionMode.NotRunning;
}

public class BackupManifest
{
    public string BackupId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string InstallationPath { get; set; } = string.Empty;
    public string ZapretVersion { get; set; } = string.Empty;
    public IpSetMode IpSetMode { get; set; } = IpSetMode.Unknown;
    public ServiceSnapshotInfo ServiceConfig { get; set; } = new();
    public RuntimeSnapshotInfo RuntimeConfig { get; set; } = new();
    public List<BackupFileEntry> Files { get; set; } = new();
    public bool IsVerified { get; set; }
}

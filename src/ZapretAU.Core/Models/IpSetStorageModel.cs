namespace ZapretAU.Core.Models;

public class IpSetMetadata
{
    public string InstanceId { get; set; } = string.Empty;
    public string InstallationPath { get; set; } = string.Empty;
    public DateTime? InitialMigrationDate { get; set; }
    public DateTime? LastSyncDate { get; set; }
    public string UpstreamUrl { get; set; } = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/ipset-service.txt";
    public string? UpstreamSha256 { get; set; }
    public string? UpstreamEtag { get; set; }
    public int UpstreamRecordsCount { get; set; }
    public int UserAdditionsCount { get; set; }
    public int UserRemovalsCount { get; set; }
    public int UnknownOriginCount { get; set; }
    public int EffectiveRecordsCount { get; set; }
    public IpSetMode EffectiveMode { get; set; } = IpSetMode.Unknown;
}

public class IpSetStatusReport
{
    public bool IsInitialized { get; set; }
    public IpSetMode Mode { get; set; } = IpSetMode.Unknown;
    public string ModeDescription { get; set; } = string.Empty;
    public int UpstreamCount { get; set; }
    public int UserAdditionsCount { get; set; }
    public int UserRemovalsCount { get; set; }
    public int UnknownOriginCount { get; set; }
    public int EffectiveCount { get; set; }
    public DateTime? LastSyncDate { get; set; }
    public string StorageDirectory { get; set; } = string.Empty;
}

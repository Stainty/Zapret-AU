namespace ZapretAU.Core.Models;

public class ZapretInstallation
{
    public string FolderPath { get; set; } = string.Empty;
    public string Version { get; set; } = "Не удалось определить";
    public bool HasWinws { get; set; }
    public bool HasServiceBat { get; set; }
    public bool HasListsFolder { get; set; }
    public bool HasUtilsFolder { get; set; }
    public bool IsValidStructure => HasWinws && HasServiceBat && HasListsFolder;

    public List<string> AvailableStrategies { get; set; } = new();
    public string? SelectedStrategy { get; set; }

    public IpSetMode IpSetMode { get; set; } = IpSetMode.Unknown;
    public int IpSetEffectiveCount { get; set; }
    public string IpSetDescription { get; set; } = string.Empty;

    public GameFilterInfo GameFilter { get; set; } = new();
    public bool CheckUpdatesEnabled { get; set; }

    public override string ToString()
    {
        return $"{FolderPath} (v{Version})";
    }
}

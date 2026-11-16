namespace ZapretAU.Core.Models;

public enum IpSetMode
{
    Unknown,
    Loaded,
    None,
    Any
}

public enum ZapretExecutionMode
{
    NotRunning,
    BatRunning,
    ServiceRunning,
    ServiceStopped,
    Conflict,
    Unknown
}

public enum ServiceState
{
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    ContinuePending,
    PausePending,
    Paused,
    Unknown
}

public class GameFilterInfo
{
    public bool IsEnabled { get; set; }
    public string RawContent { get; set; } = string.Empty;
    public string Summary { get; set; } = "Выключен";
}

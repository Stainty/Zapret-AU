namespace ZapretAU.Core.Models;

public class StrategyLaunchConfig
{
    public string StrategyName { get; set; } = string.Empty;
    public string BatFileName { get; set; } = string.Empty;
    public string WinwsExecutablePath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string FullServiceCommandLine { get; set; } = string.Empty;
    public bool IsParsedSuccessfully { get; set; }
    public string? ParseErrorMessage { get; set; }
}

public class ServiceOperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public ServiceState NewState { get; set; } = ServiceState.Unknown;
}

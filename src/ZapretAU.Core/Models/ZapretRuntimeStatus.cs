namespace ZapretAU.Core.Models;

public class ZapretRuntimeStatus
{
    public ZapretExecutionMode ExecutionMode { get; set; } = ZapretExecutionMode.NotRunning;
    public string ExecutionModeDescription { get; set; } = "Не запущен";
    public bool IsActive => ExecutionMode == ZapretExecutionMode.BatRunning || ExecutionMode == ZapretExecutionMode.ServiceRunning;

    // Service info
    public ServiceState ServiceState { get; set; } = ServiceState.NotInstalled;
    public string ServiceName { get; set; } = "zapret";
    public string? ServiceImagePath { get; set; }
    public string? ServiceStrategyName { get; set; }
    public bool ServiceBelongsToInstallation { get; set; }

    // Running process info
    public List<int> RunningProcessIds { get; set; } = new();
    public string? RunningProcessCommandLine { get; set; }

    public string StatusSummary { get; set; } = "Статус не проверен";
}

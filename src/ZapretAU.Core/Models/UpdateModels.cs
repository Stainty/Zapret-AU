namespace ZapretAU.Core.Models;

public enum UpdateStep
{
    Idle,
    CheckPrerequisites,
    CreateBackup,
    PrepareStaging,
    PreserveUserData,
    PrepareIpSet,
    StopRunningProcesses,
    ApplyFiles,
    VerifyInstallation,
    RestoreRuntimeState,
    Completed,
    RolledBack,
    Failed
}

public class UpdateProgressInfo
{
    public UpdateStep Step { get; set; } = UpdateStep.Idle;
    public string StepDescription { get; set; } = string.Empty;
    public double Percentage { get; set; }
}

public class UpdateResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public string PreviousVersion { get; set; } = string.Empty;
    public string NewVersion { get; set; } = string.Empty;
    public string? BackupId { get; set; }
    public bool WasRolledBack { get; set; }
    public bool RequiresFullReplacementPrompt { get; set; }
    public bool WasFullReplacement { get; set; }
    public List<string> OperationLog { get; set; } = new();
}

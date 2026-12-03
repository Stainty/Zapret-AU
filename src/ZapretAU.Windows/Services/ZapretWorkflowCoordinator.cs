using System.Runtime.Versioning;
using ZapretAU.Core.Interfaces;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;
using ZapretAU.Core.Utils;

namespace ZapretAU.Windows.Services;

public class UpdateCheckResult
{
    public bool IsUpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public GitHubReleaseInfo? ReleaseInfo { get; set; }
    public string? ErrorMessage { get; set; }
}

public class ArchiveDownloadResult
{
    public bool Success { get; set; }
    public string? ArchivePath { get; set; }
    public ArchiveVerificationResult? VerifyResult { get; set; }
    public string? ErrorMessage { get; set; }
}

[SupportedOSPlatform("windows")]
public class ZapretWorkflowCoordinator
{
    private readonly ZapretStatusService _statusService;
    private readonly BackupService _backupService;
    private readonly IpSetStorageService _ipSetStorageService;
    private readonly GitHubReleaseService _gitHubService;
    private readonly WindowsRuntimeStateController _runtimeController;
    private readonly UpdateService _updateService;
    private readonly WindowsServiceManager _serviceManager;
    private readonly WindowsServiceDetector _serviceDetector;
    private readonly BatLauncherService _batLauncher;
    private readonly SettingsService _settingsService;
    private readonly IpSetSyncService _ipSetSyncService;

    public ZapretStatusService StatusService => _statusService;
    public SettingsService SettingsService => _settingsService;
    public GitHubReleaseService GitHubService => _gitHubService;
    public UpdateService UpdateService => _updateService;
    public IpSetSyncService IpSetSyncService => _ipSetSyncService;

    public ZapretWorkflowCoordinator(
        ZapretStatusService? statusService = null,
        BackupService? backupService = null,
        IpSetStorageService? ipSetStorageService = null,
        GitHubReleaseService? gitHubService = null,
        WindowsRuntimeStateController? runtimeController = null,
        UpdateService? updateService = null,
        WindowsServiceManager? serviceManager = null,
        WindowsServiceDetector? serviceDetector = null,
        BatLauncherService? batLauncher = null,
        SettingsService? settingsService = null,
        IpSetSyncService? ipSetSyncService = null)
    {
        _statusService = statusService ?? new ZapretStatusService();
        _backupService = backupService ?? new BackupService();
        _ipSetStorageService = ipSetStorageService ?? new IpSetStorageService();
        _gitHubService = gitHubService ?? new GitHubReleaseService();
        _runtimeController = runtimeController ?? new WindowsRuntimeStateController();
        _serviceManager = serviceManager ?? new WindowsServiceManager();
        _serviceDetector = serviceDetector ?? new WindowsServiceDetector();
        _batLauncher = batLauncher ?? new BatLauncherService();
        _settingsService = settingsService ?? new SettingsService();
        _ipSetSyncService = ipSetSyncService ?? new IpSetSyncService(_ipSetStorageService, _runtimeController);
        _updateService = updateService ?? new UpdateService(_backupService, _ipSetStorageService, _gitHubService, _runtimeController);
    }

    public RuntimeSnapshotInfo CreateRuntimeSnapshot(string installationFolderPath, string? preferredBatStrategy = null)
    {
        var runtimeStatus = _statusService.GetRuntimeStatus(installationFolderPath);
        var (serviceState, imagePath, strategyName) = _serviceDetector.GetServiceDetails();
        var startType = _serviceDetector.GetServiceStartType();

        bool serviceBelongs = runtimeStatus.ServiceBelongsToInstallation;
        bool isServiceInstalled = serviceState != ServiceState.NotInstalled && serviceBelongs;
        bool isServiceRunning = isServiceInstalled && serviceState == ServiceState.Running;
        bool isBatRunning = runtimeStatus.ExecutionMode == ZapretExecutionMode.BatRunning;

        var strat = !string.IsNullOrEmpty(preferredBatStrategy)
            ? preferredBatStrategy
            : (strategyName ?? "general.bat");

        return new RuntimeSnapshotInfo
        {
            ServiceConfig = new ServiceSnapshotInfo
            {
                WasInstalled = isServiceInstalled,
                ServiceName = "zapret",
                State = isServiceInstalled ? serviceState : ServiceState.NotInstalled,
                ImagePath = imagePath,
                StrategyName = strategyName,
                StartType = startType
            },
            WasBatRunning = isBatRunning,
            ActiveBatStrategy = strat,
            InitialMode = runtimeStatus.ExecutionMode
        };
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        ZapretInstallation installation,
        CancellationToken cancellationToken = default)
    {
        var result = new UpdateCheckResult
        {
            CurrentVersion = installation.Version
        };

        try
        {
            var release = await _gitHubService.GetLatestReleaseAsync(cancellationToken: cancellationToken);
            result.ReleaseInfo = release;
            result.LatestVersion = release.NormalizedVersion;
            result.IsUpdateAvailable = VersionComparer.IsNewer(release.NormalizedVersion, installation.Version);
            release.IsUpdateAvailable = result.IsUpdateAvailable;

            var settings = _settingsService.LoadSettings();
            settings.LastUpdateCheck = DateTime.Now;
            _settingsService.SaveSettings(settings);

            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    public async Task<ArchiveDownloadResult> DownloadUpdateArchiveAsync(
        GitHubReleaseInfo release,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var result = new ArchiveDownloadResult();

        if (string.IsNullOrEmpty(release.ZipAssetUrl))
        {
            result.Success = false;
            result.ErrorMessage = "Релиз не содержит ссылки на .zip архив";
            return result;
        }

        var downloadsDir = Path.Combine(Path.GetTempPath(), "ZapretAU", "Downloads");
        Directory.CreateDirectory(downloadsDir);
        var targetZipPath = Path.Combine(downloadsDir, release.ZipAssetName ?? "release.zip");

        try
        {
            await _gitHubService.DownloadReleaseArchiveAsync(release.ZipAssetUrl, targetZipPath, progress, cancellationToken);
            var verifyResult = _gitHubService.VerifyReleaseArchive(targetZipPath, release.ExpectedSha256);

            result.ArchivePath = targetZipPath;
            result.VerifyResult = verifyResult;
            result.Success = verifyResult.IsValid;
            result.ErrorMessage = verifyResult.IsValid ? null : verifyResult.ErrorMessage;

            return result;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    public async Task<UpdateResult> ApplyUpdateSafelyAsync(
        ZapretInstallation installation,
        string zipArchiveFilePath,
        string? preferredBatStrategy = null,
        IProgress<UpdateProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        bool forceFullReplacement = false)
    {
        var runtimeSnapshot = CreateRuntimeSnapshot(installation.FolderPath, preferredBatStrategy);

        var result = await _updateService.ApplyUpdateAsync(
            installation,
            zipArchiveFilePath,
            runtimeSnapshot,
            progress,
            cancellationToken,
            forceFullReplacement);

        if (result.Success)
        {
            var mode = runtimeSnapshot.ServiceConfig.WasInstalled ? "Service" : (runtimeSnapshot.WasBatRunning ? "BAT" : null);
            _settingsService.SaveInstanceConfig(
                installation.FolderPath,
                preferredBatStrategy ?? runtimeSnapshot.ActiveBatStrategy,
                mode,
                result.NewVersion);
        }

        return result;
    }

    public async Task<IpSetSyncResult> SyncIpSetSafelyAsync(
        string installationPath,
        string? preferredBatStrategy = null,
        string? customUpstreamUrl = null,
        CancellationToken cancellationToken = default)
    {
        using var installLock = InstallationLock.TryAcquire(installationPath);
        if (installLock == null)
        {
            return new IpSetSyncResult
            {
                Success = false,
                Message = "Операция синхронизации отклонена: другая операция уже выполняется для этой папки."
            };
        }

        var snapshot = CreateRuntimeSnapshot(installationPath, preferredBatStrategy);
        bool wasServiceRunning = snapshot.ServiceConfig.WasInstalled && snapshot.ServiceConfig.State == ServiceState.Running;
        bool wasBatRunning = snapshot.WasBatRunning;

        try
        {
            // If active, safely stop before touching lists
            if (wasServiceRunning)
            {
                _serviceManager.StopService();
            }
            else if (wasBatRunning)
            {
                _batLauncher.StopBatProcesses(installationPath);
            }

            var syncResult = await _ipSetSyncService.SynchronizeAsync(
                installationPath,
                customUpstreamUrl,
                restartRuntimeIfActive: false,
                cancellationToken: cancellationToken);

            // Restore runtime state
            if (wasServiceRunning)
            {
                _serviceManager.StartService();
                syncResult.RestartedRuntime = true;
            }
            else if (wasBatRunning && !string.IsNullOrEmpty(snapshot.ActiveBatStrategy))
            {
                _batLauncher.LaunchBatStrategy(installationPath, snapshot.ActiveBatStrategy);
                syncResult.RestartedRuntime = true;
            }

            if (syncResult.Success)
            {
                var settings = _settingsService.LoadSettings();
                settings.LastIpSetSync = DateTime.Now;
                _settingsService.SaveSettings(settings);
            }

            return syncResult;
        }
        catch (Exception ex)
        {
            // Attempt emergency restore if runtime was running
            if (wasServiceRunning)
            {
                try { _serviceManager.StartService(); } catch { }
            }
            else if (wasBatRunning && !string.IsNullOrEmpty(snapshot.ActiveBatStrategy))
            {
                try { _batLauncher.LaunchBatStrategy(installationPath, snapshot.ActiveBatStrategy); } catch { }
            }

            return new IpSetSyncResult
            {
                Success = false,
                Message = $"Ошибка при синхронизации IPSet: {ex.Message}"
            };
        }
    }
}

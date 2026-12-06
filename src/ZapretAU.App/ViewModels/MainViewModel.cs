using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using ZapretAU.App.Common;
using ZapretAU.App.Services;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;
using ZapretAU.Core.Utils;
using ZapretAU.Windows.Services;

namespace ZapretAU.App.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly ZapretStatusService _statusService = new();
    private readonly BackupService _backupService = new();
    private readonly IpSetStorageService _ipSetStorageService = new();
    private readonly GitHubReleaseService _gitHubService = new();
    private readonly WindowsRuntimeStateController _runtimeController = new();
    private readonly UpdateService _updateService;
    private readonly WindowsServiceManager _serviceManager = new();
    private readonly WindowsServiceDetector _serviceDetector = new();
    private readonly BatLauncherService _batLauncher = new();
    private readonly SettingsService _settingsService = new();
    private readonly WindowsAutoStartService _autoStartService = new();
    private readonly IpSetSyncService _ipSetSyncService;
    private readonly ZapretWorkflowCoordinator _workflowCoordinator;
    private readonly FlowsealControlService _flowsealControlService = new();
    private readonly SelfUpdateService _selfUpdateService = new();
    private SelfUpdateCheckResult? _selfUpdateInfo;

    private TrayIconManager? _trayManager;
    private AppSettings _settings;
    private bool _isSyncingIpSet;

    private ZapretInstallation? _selectedInstallation;
    private ZapretRuntimeStatus _runtimeStatus = new();
    private IpSetStatusReport _ipSetReport = new();
    private BackupManifest? _selectedBackup;
    private GitHubReleaseInfo? _latestRelease;

    private bool _isScanning;
    private bool _isCheckingUpdates;
    private bool _isDownloading;
    private bool _isUpdating;

    private double _downloadProgress;
    private string _downloadProgressText = string.Empty;
    private double _updateProgress;
    private string _updateProgressText = string.Empty;

    private ArchiveVerificationResult? _downloadedArchiveResult;
    private string? _downloadedArchivePath;
    private UpdateResult? _lastUpdateResult;

    private string _statusMessage = "Готово";
    private string? _selectedStrategy;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ZapretInstallation> FoundInstallations { get; } = new();
    public ObservableCollection<BackupManifest> Backups { get; } = new();
    public ObservableCollection<OperationLogEntry> OperationHistory { get; } = new();

    public AppSettings Settings => _settings;

    public bool IsSyncingIpSet
    {
        get => _isSyncingIpSet;
        set => SetField(ref _isSyncingIpSet, value);
    }

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (_settings.StartWithWindows != value)
            {
                _settings.StartWithWindows = value;
                _autoStartService.SetAutoStart(value, _settings.StartMinimized);
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddHistory("Настройки", value ? "Включен автозапуск при старте Windows" : "Отключен автозапуск при старте Windows");
            }
        }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set
        {
            if (_settings.StartMinimized != value)
            {
                _settings.StartMinimized = value;
                if (_settings.StartWithWindows)
                {
                    _autoStartService.SetAutoStart(true, value);
                }
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddHistory("Настройки", value ? "Включен запуск в свернутом виде при старте Windows" : "Отключен запуск в свернутом виде при старте Windows");
            }
        }
    }

    public bool CloseToTray
    {
        get => _settings.CloseToTray;
        set
        {
            if (_settings.CloseToTray != value)
            {
                _settings.CloseToTray = value;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddHistory("Настройки", value ? "Включено сворачивание в трей при закрытии" : "Отключено сворачивание в трей при закрытии");
            }
        }
    }

    public bool AutoResumeBat
    {
        get => _settings.AutoResumeBat;
        set
        {
            if (_settings.AutoResumeBat != value)
            {
                _settings.AutoResumeBat = value;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddHistory("Настройки", value ? "Включен автозапуск сохраненной BAT-стратегии" : "Отключен автозапуск сохраненной BAT-стратегии");
            }
        }
    }

    public bool AutoUpdateSelfInBackground
    {
        get => _settings.AutoUpdateSelfInBackground;
        set
        {
            if (_settings.AutoUpdateSelfInBackground != value)
            {
                _settings.AutoUpdateSelfInBackground = value;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
            }
        }
    }

    private bool _hasSelfUpdate;
    public bool HasSelfUpdate
    {
        get => _hasSelfUpdate;
        set => SetField(ref _hasSelfUpdate, value);
    }

    private bool _isUpdatingSelf;
    public bool IsUpdatingSelf
    {
        get => _isUpdatingSelf;
        set => SetField(ref _isUpdatingSelf, value);
    }

    private string _selfUpdateButtonText = string.Empty;
    public string SelfUpdateButtonText
    {
        get => _selfUpdateButtonText;
        set => SetField(ref _selfUpdateButtonText, value);
    }

    public bool IsDarkTheme
    {
        get => _settings.IsDarkTheme;
        set
        {
            if (_settings.IsDarkTheme != value)
            {
                _settings.IsDarkTheme = value;
                _settingsService.SaveSettings(_settings);
                ZapretAU.App.Services.ThemeManager.ApplyTheme(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThemeButtonIcon));
                OnPropertyChanged(nameof(ThemeButtonText));
                OnPropertyChanged(nameof(ThemeButtonTooltip));
                AddHistory("Тема", value ? "Включена тёмная тема" : "Включена светлая тема");
            }
        }
    }

    public string ThemeButtonIcon => IsDarkTheme ? "\uf962" : "\ufcef";
    public string ThemeButtonText => IsDarkTheme ? "\uf962  Тёмная" : "\ufcef  Светлая";
    public string ThemeButtonTooltip => IsDarkTheme ? "Переключить на светлую тему" : "Переключить на тёмную тему";

    public int UpdatePolicyIndex
    {
        get => _settings.UpdatePolicy switch
        {
            UpdatePolicy.AskBeforeInstall => 0,
            UpdatePolicy.Automatic => 1,
            UpdatePolicy.Manual => 2,
            _ => 0
        };
        set
        {
            var newPolicy = value switch
            {
                0 => UpdatePolicy.AskBeforeInstall,
                1 => UpdatePolicy.Automatic,
                2 => UpdatePolicy.Manual,
                _ => UpdatePolicy.AskBeforeInstall
            };
            if (_settings.UpdatePolicy != newPolicy)
            {
                _settings.UpdatePolicy = newPolicy;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(AutoUpdateStatusText));
                OnPropertyChanged(nameof(AutoUpdateStatusColor));
                AddHistory("Настройки", $"Политика обновлений изменена: {newPolicy}");
            }
        }
    }

    public string AutoUpdateStatusText => _settings.UpdatePolicy switch
    {
        UpdatePolicy.Automatic => "Включено (полностью в фоне)",
        UpdatePolicy.AskBeforeInstall => "Спрашивать перед установкой",
        UpdatePolicy.Manual => "Выключено (только вручную)",
        _ => "Выключено"
    };

    public string AutoUpdateStatusColor => _settings.UpdatePolicy switch
    {
        UpdatePolicy.Automatic => "#059669",
        UpdatePolicy.AskBeforeInstall => "#0284C7",
        UpdatePolicy.Manual => "#64748B",
        _ => "#64748B"
    };

    private double _windowWidth = 580;
    public double WindowWidth
    {
        get => _windowWidth;
        set => SetField(ref _windowWidth, value);
    }

    private double _windowHeight = 720;
    public double WindowHeight
    {
        get => _windowHeight;
        set => SetField(ref _windowHeight, value);
    }

    private int _selectedTabIndex = 0;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetField(ref _selectedTabIndex, value);
    }

    private bool _isAdvancedMode;
    public bool IsAdvancedMode
    {
        get => _isAdvancedMode;
        set
        {
            if (SetField(ref _isAdvancedMode, value))
            {
                OnPropertyChanged(nameof(ToggleModeButtonText));
            }
        }
    }

    public string ToggleModeButtonText => _isAdvancedMode ? "\uf152  Компактный вид" : "\ufbac  Расширенное окно";

    public bool IsAutoIpSetSync
    {
        get => _settings.IpSetSyncPolicy == IpSetSyncPolicy.Automatic;
        set
        {
            var newPolicy = value ? IpSetSyncPolicy.Automatic : IpSetSyncPolicy.Manual;
            if (_settings.IpSetSyncPolicy != newPolicy)
            {
                _settings.IpSetSyncPolicy = newPolicy;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddHistory("Настройки", $"Периодическая синхронизация IPSet: {(value ? "Включена" : "Выключена")}");
            }
        }
    }

    public string LastIpSetSyncText
    {
        get
        {
            if (_settings.LastIpSetSync.HasValue)
            {
                return _settings.LastIpSetSync.Value.ToString("dd.MM.yyyy HH:mm");
            }
            return "Не выполнялась";
        }
    }

    public ZapretInstallation? SelectedInstallation
    {
        get => _selectedInstallation;
        set
        {
            if (SetField(ref _selectedInstallation, value))
            {
                OnInstallationChanged();
            }
        }
    }

    public ZapretRuntimeStatus RuntimeStatus
    {
        get => _runtimeStatus;
        set => SetField(ref _runtimeStatus, value);
    }

    public IpSetStatusReport IpSetReport
    {
        get => _ipSetReport;
        set => SetField(ref _ipSetReport, value);
    }

    public BackupManifest? SelectedBackup
    {
        get => _selectedBackup;
        set => SetField(ref _selectedBackup, value);
    }

    public GitHubReleaseInfo? LatestRelease
    {
        get => _latestRelease;
        set => SetField(ref _latestRelease, value);
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        set => SetField(ref _isCheckingUpdates, value);
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        set => SetField(ref _isDownloading, value);
    }

    public bool IsUpdating
    {
        get => _isUpdating;
        set => SetField(ref _isUpdating, value);
    }

    public double DownloadProgress
    {
        get => _downloadProgress;
        set => SetField(ref _downloadProgress, value);
    }

    public string DownloadProgressText
    {
        get => _downloadProgressText;
        set => SetField(ref _downloadProgressText, value);
    }

    public double UpdateProgress
    {
        get => _updateProgress;
        set => SetField(ref _updateProgress, value);
    }

    public string UpdateProgressText
    {
        get => _updateProgressText;
        set => SetField(ref _updateProgressText, value);
    }

    public ArchiveVerificationResult? DownloadedArchiveResult
    {
        get => _downloadedArchiveResult;
        set => SetField(ref _downloadedArchiveResult, value);
    }

    public string? DownloadedArchivePath
    {
        get => _downloadedArchivePath;
        set => SetField(ref _downloadedArchivePath, value);
    }

    public UpdateResult? LastUpdateResult
    {
        get => _lastUpdateResult;
        set => SetField(ref _lastUpdateResult, value);
    }

    public string? SelectedStrategy
    {
        get => _selectedStrategy;
        set
        {
            if (SetField(ref _selectedStrategy, value))
            {
                if (_selectedInstallation != null)
                {
                    _selectedInstallation.SelectedStrategy = value;
                }
                if (!string.IsNullOrEmpty(value))
                {
                    _settings.LastSelectedStrategy = value;
                    if (_selectedInstallation != null)
                    {
                        var cfg = _settingsService.GetOrCreateInstanceConfig(_settings, _selectedInstallation.FolderPath);
                        cfg.PreferredStrategy = value;
                    }
                    _settingsService.SaveSettings(_settings);
                }
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        set => SetField(ref _isScanning, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetField(ref _statusMessage, value);
    }

    // Flowseal Control: Game Filter
    private string _gameFilterMode = "disabled";
    public string GameFilterMode
    {
        get => _gameFilterMode;
        set
        {
            if (SetField(ref _gameFilterMode, value))
            {
                OnPropertyChanged(nameof(GameFilterStatusDescription));
            }
        }
    }

    private string _gameFilterTcpRange = "1024-65535";
    public string GameFilterTcpRange
    {
        get => _gameFilterTcpRange;
        set => SetField(ref _gameFilterTcpRange, value);
    }

    private string _gameFilterUdpRange = "1024-65535";
    public string GameFilterUdpRange
    {
        get => _gameFilterUdpRange;
        set => SetField(ref _gameFilterUdpRange, value);
    }

    public string GameFilterStatusDescription => _gameFilterMode.ToLowerInvariant() switch
    {
        "all" => "Включен (TCP и UDP)",
        "tcp" => "Включен (Только TCP)",
        "udp" => "Включен (Только UDP)",
        _ => "Отключен"
    };

    // Flowseal Control: YouTube WS (Zapret 2.0)
    private string _youtubeWsMode = "ws-disorder";
    public string YoutubeWsMode
    {
        get => _youtubeWsMode;
        set
        {
            if (SetField(ref _youtubeWsMode, value))
            {
                OnPropertyChanged(nameof(YoutubeWsStatusDescription));
            }
        }
    }

    public string YoutubeWsStatusDescription => _youtubeWsMode.ToLowerInvariant() switch
    {
        "ws-disorder" => "Включён (ws-disorder — по умолчанию, улучшает прогрузку видео)",
        "ws-disorder2" => "Включён (ws-disorder2 — альтернативные позиции разбиения)",
        "ws-fake" => "Включён (ws-fake — отправка фейк-пакета + multidisorder)",
        "disabled" => "Отключён (максимальная скорость, стандартный обход)",
        _ => _youtubeWsMode
    };

    // Flowseal Control: Active UDP Fakes
    public ObservableCollection<FakeFileInfo> AvailableFakes { get; } = new();

    private FakeFileInfo? _selectedDiscordFake;
    public FakeFileInfo? SelectedDiscordFake
    {
        get => _selectedDiscordFake;
        set => SetField(ref _selectedDiscordFake, value);
    }

    private string _currentDiscordFakeName = "(не найден)";
    public string CurrentDiscordFakeName
    {
        get => _currentDiscordFakeName;
        set => SetField(ref _currentDiscordFakeName, value);
    }

    private FakeFileInfo? _selectedGameFake;
    public FakeFileInfo? SelectedGameFake
    {
        get => _selectedGameFake;
        set => SetField(ref _selectedGameFake, value);
    }

    private string _currentGameFakeName = "(не найден)";
    public string CurrentGameFakeName
    {
        get => _currentGameFakeName;
        set => SetField(ref _currentGameFakeName, value);
    }

    // Flowseal Control: Check Updates Flag
    private bool _isFlowsealAutoUpdateEnabled;
    public bool IsFlowsealAutoUpdateEnabled
    {
        get => _isFlowsealAutoUpdateEnabled;
        set
        {
            if (SetField(ref _isFlowsealAutoUpdateEnabled, value))
            {
                if (_selectedInstallation != null)
                {
                    _flowsealControlService.SetCheckUpdatesEnabled(_selectedInstallation.FolderPath, value);
                    AddHistory("Настройки", $"Встроенная проверка Flowseal: {(value ? "Включена" : "Выключена")}");
                }
            }
        }
    }

    // Flowseal Control: Hosts File Check
    private string _hostsStatusText = "Нажмите «Проверить hosts» для сверки с Flowseal";
    public string HostsStatusText
    {
        get => _hostsStatusText;
        set => SetField(ref _hostsStatusText, value);
    }

    private string _hostsStatusColor = "#64748B";
    public string HostsStatusColor
    {
        get => _hostsStatusColor;
        set => SetField(ref _hostsStatusColor, value);
    }

    // Flowseal Control: Diagnostics & Tools
    public ObservableCollection<DiagnosticItem> DiagnosticResults { get; } = new();

    private bool _isDiagnosticsRunning;
    public bool IsDiagnosticsRunning
    {
        get => _isDiagnosticsRunning;
        set => SetField(ref _isDiagnosticsRunning, value);
    }

    // Flowseal Control Commands
    public ICommand SaveGameFilterCommand { get; }
    public ICommand SaveYoutubeWsCommand { get; }
    public ICommand ApplyDiscordFakeCommand { get; }
    public ICommand ApplyGameFakeCommand { get; }
    public ICommand RefreshFakesCommand { get; }
    public ICommand SetIpSetLoadedCommand { get; }
    public ICommand SetIpSetNoneCommand { get; }
    public ICommand SetIpSetAnyCommand { get; }
    public ICommand CheckHostsCommand { get; }
    public ICommand OpenHostsFileCommand { get; }
    public ICommand RunDiagnosticsCommand { get; }
    public ICommand EnableTcpTimestampsCommand { get; }
    public ICommand ClearDiscordCacheCommand { get; }
    public ICommand RemoveConflictingServicesCommand { get; }
    public ICommand RunTestsCommand { get; }

    // Commands
    public ICommand ScanCommand { get; }
    public ICommand RefreshStatusCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand MigrateIpSetCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DownloadReleaseCommand { get; }
    public ICommand ApplyUpdateCommand { get; }
    public ICommand SyncIpSetCommand { get; }
    public ICommand CheckAndInstallUpdateCommand { get; }
    public ICommand ToggleAdvancedModeCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand UpdateSelfCommand { get; }

    // Stage 5: Execution Mode & Service Management Commands
    public ICommand LaunchBatCommand { get; }
    public ICommand StopBatCommand { get; }
    public ICommand InstallServiceCommand { get; }
    public ICommand StartServiceCommand { get; }
    public ICommand StopServiceCommand { get; }
    public ICommand UninstallServiceCommand { get; }
    public ICommand ReinstallServiceCommand { get; }
    public ICommand ToggleZapretCommand { get; }

    public bool IsZapretActive => RuntimeStatus.IsActive;

    public string StatusTitleText
    {
        get
        {
            if (RuntimeStatus.ServiceState == ServiceState.Running) return "Служба Windows активна";
            if (RuntimeStatus.ExecutionMode == ZapretExecutionMode.BatRunning) return $"Zapret запущен ({SelectedStrategy ?? "BAT"})";
            return "Zapret остановлен";
        }
    }

    public string StatusSubtitleText
    {
        get
        {
            if (RuntimeStatus.ServiceState == ServiceState.Running) return $"Служба zapret работает со стратегией: {RuntimeStatus.ServiceStrategyName ?? SelectedStrategy ?? "general.bat"}";
            if (RuntimeStatus.ExecutionMode == ZapretExecutionMode.BatRunning) return $"Процесс winws.exe запущен через {SelectedStrategy ?? "general.bat"}";
            return "Трафик не фильтруется. Выберите стратегию и нажмите «Запустить».";
        }
    }

    public string StatusAccentColor
    {
        get
        {
            if (RuntimeStatus.IsActive) return "#10B981"; // Emerald green
            return "#64748B"; // Slate
        }
    }

    public string LaunchButtonText => RuntimeStatus.IsActive ? "\ufcd2  Остановить Zapret" : (RuntimeStatus.ServiceState == ServiceState.Stopped ? "\ufa7f  Запустить службу" : "\ufa7f  Запустить BAT");
    public string LaunchButtonBackground => RuntimeStatus.IsActive ? "#DC2626" : "#4F46E5";

    public MainViewModel()
    {
        _settings = _settingsService.LoadSettings();
        _ipSetSyncService = new IpSetSyncService(_ipSetStorageService, _runtimeController);
        _updateService = new UpdateService(_backupService, _ipSetStorageService, _gitHubService, _runtimeController);
        _workflowCoordinator = new ZapretWorkflowCoordinator(
            _statusService,
            _backupService,
            _ipSetStorageService,
            _gitHubService,
            _runtimeController,
            _updateService,
            _serviceManager,
            _serviceDetector,
            _batLauncher,
            _settingsService,
            _ipSetSyncService);

        ScanCommand = new AsyncRelayCommand(ScanAsync);
        RefreshStatusCommand = new RelayCommand(RefreshStatus);
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        CreateBackupCommand = new RelayCommand(CreateBackup);
        RestoreBackupCommand = new RelayCommand(RestoreBackup, () => SelectedBackup != null);
        MigrateIpSetCommand = new RelayCommand(MigrateIpSet);
        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckUpdatesAsync(false));
        DownloadReleaseCommand = new AsyncRelayCommand(DownloadReleaseAsync);
        ApplyUpdateCommand = new AsyncRelayCommand(ApplyUpdateAsync);
        SyncIpSetCommand = new AsyncRelayCommand(SyncIpSetAsync);
        CheckAndInstallUpdateCommand = new AsyncRelayCommand(CheckAndInstallUpdateAsync);
        ToggleAdvancedModeCommand = new RelayCommand(() => IsAdvancedMode = !IsAdvancedMode);
        ToggleThemeCommand = new RelayCommand(() => IsDarkTheme = !IsDarkTheme);
        UpdateSelfCommand = new AsyncRelayCommand(() => UpdateSelfAsync(false), () => !IsUpdatingSelf);
        ZapretAU.App.Services.ThemeManager.ApplyTheme(_settings.IsDarkTheme);

        // Stage 5 commands
        LaunchBatCommand = new RelayCommand(LaunchBat);
        StopBatCommand = new RelayCommand(StopBat);
        InstallServiceCommand = new RelayCommand(InstallService);
        StartServiceCommand = new RelayCommand(StartService);
        StopServiceCommand = new RelayCommand(StopService);
        UninstallServiceCommand = new RelayCommand(UninstallService);
        ReinstallServiceCommand = new RelayCommand(ReinstallService);
        ToggleZapretCommand = new RelayCommand(ToggleZapret);

        // Flowseal Control commands
        SaveGameFilterCommand = new RelayCommand(SaveGameFilter);
        SaveYoutubeWsCommand = new RelayCommand(SaveYoutubeWs);
        ApplyDiscordFakeCommand = new RelayCommand(ApplyDiscordFake);
        ApplyGameFakeCommand = new RelayCommand(ApplyGameFake);
        RefreshFakesCommand = new RelayCommand(RefreshFakes);
        SetIpSetLoadedCommand = new RelayCommand(() => SetIpSetFilterMode("loaded"));
        SetIpSetNoneCommand = new RelayCommand(() => SetIpSetFilterMode("none"));
        SetIpSetAnyCommand = new RelayCommand(() => SetIpSetFilterMode("any"));
        CheckHostsCommand = new AsyncRelayCommand(CheckHostsAsync);
        OpenHostsFileCommand = new RelayCommand(() => _flowsealControlService.OpenHostsFileInNotepad());
        RunDiagnosticsCommand = new AsyncRelayCommand(RunDiagnosticsAsync);
        EnableTcpTimestampsCommand = new RelayCommand(EnableTcpTimestamps);
        ClearDiscordCacheCommand = new RelayCommand(ClearDiscordCache);
        RemoveConflictingServicesCommand = new RelayCommand(RemoveConflictingServices);
        RunTestsCommand = new RelayCommand(RunTests);
    }

    public void SetTrayManager(TrayIconManager trayManager)
    {
        _trayManager = trayManager;
        UpdateTrayTooltip();
    }

    public void UpdateTrayTooltip()
    {
        if (_trayManager == null) return;
        var ver = _selectedInstallation?.Version ?? "не найдена";
        var modeDesc = _runtimeStatus.ExecutionModeDescription;
        var tip = $"Zapret-AU (v{ver})\nРежим: {modeDesc}";
        _trayManager.UpdateTooltip(tip);
    }

    public void ToggleZapret()
    {
        if (_runtimeStatus.IsActive)
        {
            if (_runtimeStatus.ServiceState == ServiceState.Running)
            {
                StopService();
            }
            else
            {
                StopBat();
            }
        }
        else
        {
            if (_runtimeStatus.ServiceState == ServiceState.Stopped)
            {
                StartService();
            }
            else
            {
                LaunchBat();
            }
        }
    }

    public void AddHistory(string category, string message, bool isError = false)
    {
        _settingsService.AddHistoryEntry(category, message, isError);
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            OperationHistory.Insert(0, new OperationLogEntry
            {
                Timestamp = DateTime.Now,
                Category = category,
                Message = message,
                IsError = isError
            });
            if (OperationHistory.Count > 50)
            {
                OperationHistory.RemoveAt(OperationHistory.Count - 1);
            }
        });
    }

    public async Task InitializeAsync()
    {
        // Load operation history
        var history = _settingsService.LoadHistory();
        OperationHistory.Clear();
        foreach (var item in history.Take(50))
        {
            OperationHistory.Add(item);
        }

        // Align autostart registry state
        var isAutoStart = _autoStartService.IsAutoStartEnabled();
        if (_settings.StartWithWindows != isAutoStart)
        {
            _settings.StartWithWindows = isAutoStart;
            _settingsService.SaveSettings(_settings);
            OnPropertyChanged(nameof(StartWithWindows));
        }

        await ScanAsync();

        // Auto-resume last active BAT strategy if requested and Zapret is not currently active
        if (_settings.AutoResumeBat && 
            _settings.LastExecutionMode == "BAT" && 
            !string.IsNullOrEmpty(_settings.LastSelectedStrategy) &&
            _selectedInstallation != null &&
            !_runtimeStatus.IsActive)
        {
            var stratToLaunch = _settings.LastSelectedStrategy;
            if (_selectedInstallation.AvailableStrategies.Contains(stratToLaunch))
            {
                StatusMessage = $"Автоматический запуск сохраненной стратегии: {stratToLaunch}...";
                var launched = _batLauncher.LaunchBatStrategy(_selectedInstallation.FolderPath, stratToLaunch);
                if (launched)
                {
                    Thread.Sleep(1000);
                    RefreshStatus();
                    AddHistory("Запуск", $"Автоматически запущена последняя стратегия: {stratToLaunch}");
                    _trayManager?.ShowNotification("Zapret-AU", $"Запущена стратегия {stratToLaunch}");
                }
            }
        }

        // Check updates strictly once at application startup (with safe background execution)
        _ = Task.Run(async () =>
        {
            if (App.StartMinimized)
            {
                // Delay 15s if launched on Windows startup so network is fully initialized
                await Task.Delay(TimeSpan.FromSeconds(15));
            }
            else
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
            await CheckUpdatesAsync(isBackground: true);
            await CheckSelfUpdateAsync();
        });
    }

    public async Task SyncIpSetAsync()
    {
        await SyncIpSetAsync(false);
    }

    public async Task SyncIpSetAsync(bool isBackground)
    {
        if (_selectedInstallation == null) return;

        IsSyncingIpSet = true;
        StatusMessage = "Синхронизация базы IPSet с Flowseal upstream...";
        AddHistory("IPSet", "Запуск синхронизации IPSet...");

        try
        {
            var res = await _workflowCoordinator.SyncIpSetSafelyAsync(_selectedInstallation.FolderPath, _selectedStrategy);
            RefreshStatus();

            if (res.Success)
            {
                StatusMessage = res.Message;
                AddHistory("IPSet", res.Message);
                _settings.LastIpSetSync = DateTime.Now;
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged(nameof(LastIpSetSyncText));

                _trayManager?.ShowNotification("Zapret-AU: IPSet синхронизирован", res.Message);

                if (!isBackground)
                {
                    MessageBox.Show(res.Message, "Синхронизация IPSet", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                StatusMessage = $"Ошибка IPSet: {res.Message}";
                AddHistory("IPSet", res.Message, isError: true);
                _trayManager?.ShowNotification("Zapret-AU: Ошибка IPSet", res.Message, isError: true);

                if (!isBackground)
                {
                    MessageBox.Show(res.Message, "Ошибка синхронизации", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка IPSet: {ex.Message}";
            AddHistory("IPSet", ex.Message, isError: true);
            if (!isBackground)
            {
                MessageBox.Show($"Исключение при синхронизации IPSet: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            IsSyncingIpSet = false;
        }
    }

    public async Task ScanAsync()
    {
        IsScanning = true;
        StatusMessage = "Поиск установленных версий Zapret...";

        try
        {
            var installations = await Task.Run(() => _statusService.Scanner.FindAllInstallations());

            FoundInstallations.Clear();
            foreach (var inst in installations)
            {
                FoundInstallations.Add(inst);
            }

            if (FoundInstallations.Count > 0)
            {
                var preferred = FoundInstallations.FirstOrDefault(i =>
                    !string.IsNullOrEmpty(_settings.LastInstallationPath) &&
                    string.Equals(i.FolderPath, _settings.LastInstallationPath, StringComparison.OrdinalIgnoreCase))
                    ?? FoundInstallations[0];

                SelectedInstallation = preferred;
                StatusMessage = $"Найдено установок: {FoundInstallations.Count}";
            }
            else
            {
                SelectedInstallation = null;
                RuntimeStatus = new ZapretRuntimeStatus
                {
                    StatusSummary = "Flowseal Zapret не найден на стандартных путях. Выберите папку вручную."
                };
                StatusMessage = "Zapret не обнаружен";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сканирования: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    public void RefreshStatus()
    {
        if (_selectedInstallation == null || string.IsNullOrWhiteSpace(_selectedInstallation.FolderPath))
        {
            RuntimeStatus = new ZapretRuntimeStatus
            {
                StatusSummary = "Папка установки не выбрана"
            };
            IpSetReport = new IpSetStatusReport();
            Backups.Clear();
            return;
        }

        var updatedMeta = _statusService.Detector.InspectInstallation(_selectedInstallation.FolderPath);
        _selectedInstallation.Version = updatedMeta.Version;
        _selectedInstallation.IpSetMode = updatedMeta.IpSetMode;
        _selectedInstallation.IpSetEffectiveCount = updatedMeta.IpSetEffectiveCount;
        _selectedInstallation.IpSetDescription = updatedMeta.IpSetDescription;
        _selectedInstallation.GameFilter = updatedMeta.GameFilter;
        _selectedInstallation.CheckUpdatesEnabled = updatedMeta.CheckUpdatesEnabled;
        _selectedInstallation.AvailableStrategies = updatedMeta.AvailableStrategies;

        if (string.IsNullOrEmpty(_selectedStrategy) || !_selectedInstallation.AvailableStrategies.Contains(_selectedStrategy))
        {
            var instanceCfg = _settingsService.GetOrCreateInstanceConfig(_settings, _selectedInstallation.FolderPath);
            if (!string.IsNullOrEmpty(instanceCfg.PreferredStrategy) && _selectedInstallation.AvailableStrategies.Contains(instanceCfg.PreferredStrategy))
            {
                SelectedStrategy = instanceCfg.PreferredStrategy;
            }
            else if (!string.IsNullOrEmpty(_settings.LastSelectedStrategy) && _selectedInstallation.AvailableStrategies.Contains(_settings.LastSelectedStrategy))
            {
                SelectedStrategy = _settings.LastSelectedStrategy;
            }
            else
            {
                SelectedStrategy = _selectedInstallation.AvailableStrategies.FirstOrDefault();
            }
        }

        RuntimeStatus = _statusService.GetRuntimeStatus(_selectedInstallation.FolderPath);
        IpSetReport = _ipSetStorageService.GetStatusReport(_selectedInstallation.FolderPath);
        LoadBackups();
        LoadFlowsealControlSettings();

        if (LatestRelease != null)
        {
            LatestRelease.IsUpdateAvailable = VersionComparer.IsNewer(LatestRelease.NormalizedVersion, _selectedInstallation.Version);
            OnPropertyChanged(nameof(LatestRelease));
        }

        StatusMessage = $"Статус обновлен в {DateTime.Now:HH:mm:ss}";
        UpdateTrayTooltip();
        OnPropertyChanged(nameof(SelectedInstallation));
        OnPropertyChanged(nameof(IsZapretActive));
        OnPropertyChanged(nameof(StatusTitleText));
        OnPropertyChanged(nameof(StatusSubtitleText));
        OnPropertyChanged(nameof(StatusAccentColor));
        OnPropertyChanged(nameof(LaunchButtonText));
        OnPropertyChanged(nameof(LaunchButtonBackground));
    }

    // --- STAGE 5: BAT LAUNCH & STOP ---

    private void LaunchBat()
    {
        if (_selectedInstallation == null || string.IsNullOrEmpty(_selectedStrategy)) return;

        // Check if service is currently running
        if (_runtimeStatus.ServiceState == ServiceState.Running)
        {
            var confirm = MessageBox.Show(
                $"Внимание: служба Windows zapret сейчас запущена!\n\n" +
                $"Одновременная работа службы и BAT-файла приведёт к конфликту драйвера WinDivert.\n\n" +
                $"Остановить службу zapret и запустить BAT-стратегию '{_selectedStrategy}'?",
                "Переключение на BAT-режим",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            _serviceManager.StopService();
        }

        // Check if another winws is already running
        if (_runtimeStatus.RunningProcessIds.Count > 0)
        {
            var confirm = MessageBox.Show(
                $"Экземпляр winws.exe уже запущен (PID: {string.Join(", ", _runtimeStatus.RunningProcessIds)}).\n\n" +
                $"Остановить предыдущий процесс перед запуском новой стратегии?",
                "Процесс уже запущен",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                _batLauncher.StopBatProcesses(_selectedInstallation.FolderPath);
            }
        }

        StatusMessage = $"Запуск стратегии {_selectedStrategy}...";
        var success = _batLauncher.LaunchBatStrategy(_selectedInstallation.FolderPath, _selectedStrategy);

        if (success)
        {
            _settings.LastSelectedStrategy = _selectedStrategy;
            _settings.LastExecutionMode = "BAT";
            if (_selectedInstallation != null)
            {
                _settings.LastInstallationPath = _selectedInstallation.FolderPath;
            }
            _settingsService.SaveSettings(_settings);

            Thread.Sleep(1000);
            RefreshStatus();
            StatusMessage = $"Стратегия {_selectedStrategy} запущена в фоновом окне";
        }
        else
        {
            StatusMessage = $"Не удалось запустить {_selectedStrategy}";
            MessageBox.Show($"Не удалось запустить стратегию {_selectedStrategy}.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void StopBat()
    {
        if (_selectedInstallation == null) return;

        StatusMessage = "Остановка процессов winws.exe...";
        var stopped = _batLauncher.StopBatProcesses(_selectedInstallation.FolderPath);
        RefreshStatus();

        if (stopped)
        {
            _settings.LastExecutionMode = "Stopped";
            _settingsService.SaveSettings(_settings);
            StatusMessage = "Процессы winws.exe успешно остановлены";
        }
        else
        {
            StatusMessage = "Не удалось остановить некоторые процессы";
        }
    }

    // --- STAGE 5: SERVICE MANAGEMENT ---

    private void InstallService()
    {
        if (_selectedInstallation == null || string.IsNullOrEmpty(_selectedStrategy)) return;

        var confirm = MessageBox.Show(
            $"Установить службу Windows zapret со стратегией '{_selectedStrategy}'?\n\n" +
            $"• Исполняемый файл: {_selectedInstallation.FolderPath}\\bin\\winws.exe\n" +
            $"• Тип запуска: Автоматически при входе в систему (start=auto)\n" +
            $"• Служба будет настроена в точном соответствии с правилами Flowseal service.bat.\n\n" +
            $"Если сейчас запущен BAT-процесс, он будет автоматически остановлен во избежание конфликта.",
            "Установка службы Windows",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        // Stop BAT process if running
        if (_runtimeStatus.RunningProcessIds.Count > 0)
        {
            _batLauncher.StopBatProcesses(_selectedInstallation.FolderPath);
        }

        StatusMessage = $"Установка службы zapret ({_selectedStrategy})...";
        var result = _serviceManager.InstallService(_selectedInstallation.FolderPath, _selectedStrategy, startNow: true);
        RefreshStatus();

        if (result.Success)
        {
            _settings.LastSelectedStrategy = _selectedStrategy;
            _settings.LastExecutionMode = "Service";
            _settings.LastInstallationPath = _selectedInstallation.FolderPath;
            _settingsService.SaveSettings(_settings);
        }

        StatusMessage = result.Message;
        MessageBox.Show(result.Message, result.Success ? "Служба установлена" : "Ошибка",
            MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
    }

    private void StartService()
    {
        if (_runtimeStatus.RunningProcessIds.Count > 0)
        {
            var confirm = MessageBox.Show(
                $"Обнаружен активный BAT-процесс winws.exe (PID: {string.Join(", ", _runtimeStatus.RunningProcessIds)}).\n\n" +
                $"Остановить BAT-процесс перед запуском службы?",
                "Конфликт режимов",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;
            if (_selectedInstallation != null) _batLauncher.StopBatProcesses(_selectedInstallation.FolderPath);
        }

        StatusMessage = "Запуск службы zapret...";
        var started = _serviceManager.StartService();
        RefreshStatus();

        if (started)
        {
            _settings.LastExecutionMode = "Service";
            if (_selectedInstallation != null)
            {
                _settings.LastInstallationPath = _selectedInstallation.FolderPath;
            }
            _settingsService.SaveSettings(_settings);
        }

        StatusMessage = started ? "Служба zapret успешно запущена" : "Не удалось запустить службу zapret";
    }

    private void StopService()
    {
        StatusMessage = "Остановка службы zapret...";
        var stopped = _serviceManager.StopService();
        RefreshStatus();

        if (stopped)
        {
            _settings.LastExecutionMode = "Stopped";
            _settingsService.SaveSettings(_settings);
        }

        StatusMessage = stopped ? "Служба zapret остановлена" : "Не удалось остановить службу zapret";
    }

    private void UninstallService()
    {
        var confirm = MessageBox.Show(
            $"Вы действительно хотите полностью удалить службу Windows zapret?\n\n" +
            $"Файлы вашей установки Zapret, пользовательские списки и настройки останутся НЕтронутыми.",
            "Подтверждение удаления службы",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        StatusMessage = "Удаление службы zapret...";
        var result = _serviceManager.UninstallService();
        RefreshStatus();

        if (result.Success)
        {
            _settings.LastExecutionMode = "Stopped";
            _settingsService.SaveSettings(_settings);
        }

        StatusMessage = result.Message;
        MessageBox.Show(result.Message, result.Success ? "Служба удалена" : "Ошибка",
            MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
    }

    private void ReinstallService()
    {
        InstallService();
    }

    // --- RELEASES & UPDATES ---

    public async Task CheckUpdatesAsync(bool isBackground = false)
    {
        IsCheckingUpdates = true;
        StatusMessage = "Проверка обновлений на GitHub...";

        try
        {
            var release = await _gitHubService.GetLatestReleaseAsync();
            if (_selectedInstallation != null)
            {
                release.IsUpdateAvailable = VersionComparer.IsNewer(release.NormalizedVersion, _selectedInstallation.Version);
            }

            LatestRelease = release;
            _settings.LastUpdateCheck = DateTime.Now;
            _settingsService.SaveSettings(_settings);

            if (release.IsUpdateAvailable)
            {
                StatusMessage = $"Доступна новая версия: v{release.NormalizedVersion} (установлена v{_selectedInstallation?.Version})";
                AddHistory("Обновление", $"Доступна новая версия Flowseal Zapret v{release.NormalizedVersion}");
                _trayManager?.ShowNotification(
                    "Доступно обновление Flowseal Zapret", 
                    $"Вышла новая версия v{release.NormalizedVersion} (у вас v{_selectedInstallation?.Version}). Кликните для открытия.");

                if (_settings.UpdatePolicy == UpdatePolicy.Automatic && !string.IsNullOrEmpty(release.ZipAssetUrl))
                {
                    AddHistory("Обновление", "Автоматическая установка обновления по расписанию...");
                    await DownloadReleaseAsync();
                    if (DownloadedArchiveResult?.IsValid == true)
                    {
                        await ApplyUpdateAsync();
                    }
                }
            }
            else
            {
                StatusMessage = $"У вас установлена актуальная версия: v{_selectedInstallation?.Version}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка проверки обновлений: {ex.Message}";
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public async Task CheckAndInstallUpdateAsync()
    {
        StatusMessage = "Проверка наличия обновлений на GitHub...";
        await CheckUpdatesAsync(false);

        if (LatestRelease == null)
        {
            MessageBox.Show(
                "Не удалось связаться с сервером обновлений GitHub. Проверьте интернет-соединение.",
                "Проверка обновлений",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!LatestRelease.IsUpdateAvailable)
        {
            var curVer = _selectedInstallation?.Version ?? "не определена";
            MessageBox.Show(
                $"У вас уже установлена актуальная версия Flowseal Zapret: v{curVer}.\nОбновление не требуется.",
                "Обновления не требуются",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"Доступна новая версия: v{LatestRelease.NormalizedVersion} (у вас установлена v{_selectedInstallation?.Version}).\n\n" +
            $"• Ваши личные домены и файлы (list-*-user.txt, ipset, ACTIVE_*.bin) будут 100% сохранены.\n" +
            $"• Перед обновлением будет автоматически создан снимок для отката.\n\n" +
            $"Начать загрузку и установку сейчас?",
            "Доступно обновление Zapret",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        // 1. Download
        await DownloadReleaseAsync();

        // 2. If download succeeded, apply update
        if (DownloadedArchiveResult?.IsValid == true)
        {
            await ApplyUpdateAsync();
        }
    }

    public async Task DownloadReleaseAsync()
    {
        if (LatestRelease == null || string.IsNullOrEmpty(LatestRelease.ZipAssetUrl))
        {
            MessageBox.Show("Релизный архив (.zip) не найден в текущем релизе на GitHub.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IsDownloading = true;
        DownloadProgress = 0;
        DownloadProgressText = "Подготовка к загрузке...";
        StatusMessage = $"Загрузка архива {LatestRelease.ZipAssetName}...";

        var downloadsDir = Path.Combine(Path.GetTempPath(), "ZapretAU", "Downloads");
        Directory.CreateDirectory(downloadsDir);
        var targetZipPath = Path.Combine(downloadsDir, LatestRelease.ZipAssetName ?? "release.zip");

        try
        {
            var progress = new Progress<double>(p =>
            {
                DownloadProgress = p * 100.0;
                DownloadProgressText = $"{DownloadProgress:F0}%";
            });

            await _gitHubService.DownloadReleaseArchiveAsync(LatestRelease.ZipAssetUrl, targetZipPath, progress);

            StatusMessage = "Архив загружен. Выполняется проверка структуры и контрольных сумм...";
            DownloadProgressText = "Проверка архива...";

            var verifyResult = _gitHubService.VerifyReleaseArchive(targetZipPath, LatestRelease.ExpectedSha256);
            DownloadedArchiveResult = verifyResult;
            DownloadedArchivePath = targetZipPath;

            if (verifyResult.IsValid)
            {
                StatusMessage = $"Архив v{LatestRelease.NormalizedVersion} успешно проверен! (SHA-256: {verifyResult.Sha256.Substring(0, 12)}...)";
            }
            else if (verifyResult.IsStructureMismatch)
            {
                var askFullReplace = MessageBox.Show(
                    $"Структура архива v{LatestRelease.NormalizedVersion} отличается от стандартной (возможно, это новое поколение Zapret):\n" +
                    $"{verifyResult.ErrorMessage}\n\n" +
                    "Безопасное обновление с сохранением ваших настроек и списков невозможно.\n" +
                    "Подготовить архив для полной замены без сохранения настроек?\n" +
                    "(Перед заменой будет создан резервный снимок текущей папки.)",
                    "Нестандартная структура архива",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (askFullReplace == MessageBoxResult.Yes)
                {
                    var forcedVerify = _gitHubService.VerifyReleaseArchive(
                        targetZipPath,
                        LatestRelease.ExpectedSha256,
                        allowStructureMismatch: true);
                    DownloadedArchiveResult = forcedVerify;
                    StatusMessage = $"Архив v{LatestRelease.NormalizedVersion} подготовлен для полной замены без сохранения настроек.";
                }
                else
                {
                    StatusMessage = $"Отменено: нестандартная структура архива ({verifyResult.ErrorMessage})";
                }
            }
            else
            {
                StatusMessage = $"Ошибка проверки архива: {verifyResult.ErrorMessage}";
                MessageBox.Show($"Архив не прошел проверку:\n{verifyResult.ErrorMessage}", "Ошибка архива",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки архива: {ex.Message}";
            MessageBox.Show($"Не удалось загрузить архив: {ex.Message}", "Ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsDownloading = false;
        }
    }

    public async Task ApplyUpdateAsync()
    {
        if (_selectedInstallation == null)
        {
            MessageBox.Show("Папка установки не выбрана.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrEmpty(DownloadedArchivePath) || !File.Exists(DownloadedArchivePath) || DownloadedArchiveResult == null || !DownloadedArchiveResult.IsValid)
        {
            if (LatestRelease != null && !string.IsNullOrEmpty(LatestRelease.ZipAssetUrl))
            {
                var ask = MessageBox.Show(
                    $"Релизный архив еще не скачан. Скачать и подготовить архив v{LatestRelease.NormalizedVersion} сейчас?",
                    "Требуется загрузка архива",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (ask != MessageBoxResult.Yes) return;

                await DownloadReleaseAsync();

                if (DownloadedArchiveResult == null || !DownloadedArchiveResult.IsValid)
                {
                    return;
                }
            }
            else
            {
                MessageBox.Show("Сначала проверьте обновления и скачайте архив релиза.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var newVer = LatestRelease?.NormalizedVersion ?? "новой версии";
        var isFullReplacement = DownloadedArchiveResult?.IsStructureMismatch == true;
        var confirmText = isFullReplacement
            ? $"Выполнить ПОЛНУЮ ЗАМЕНУ Zapret на v{newVer} без сохранения настроек?\n\n" +
              $"• Папка установки: {_selectedInstallation.FolderPath}\n" +
              $"• Текущая версия: v{_selectedInstallation.Version}\n" +
              $"• ВНИМАНИЕ: все старые файлы папки будут заменены файлами нового архива!\n\n" +
              $"Перед заменой будет создан автоматический резервный снимок текущей конфигурации."
            : $"Установить обновление Flowseal Zapret v{newVer}?\n\n" +
              $"• Папка установки: {_selectedInstallation.FolderPath}\n" +
              $"• Текущая версия: v{_selectedInstallation.Version}\n" +
              $"• Режим IPSet: {_selectedInstallation.IpSetMode} (будет сохранен)\n" +
              $"• Game Filter: {_selectedInstallation.GameFilter.Summary} (будет сохранен)\n" +
              $"• Пользовательские списки: будут сохранены\n\n" +
              $"Перед заменой файлов будет создан автоматический снимок конфигурации. В случае ошибки все изменения будут автоматически откатаны.";

        var confirm = MessageBox.Show(
            confirmText,
            isFullReplacement ? "Подтверждение полной замены" : "Подтверждение обновления",
            MessageBoxButton.YesNo,
            isFullReplacement ? MessageBoxImage.Warning : MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        IsUpdating = true;
        UpdateProgress = 0;
        UpdateProgressText = "Запуск транзакционного обновления...";
        StatusMessage = "Выполняется обновление Zapret...";

        try
        {
            var runtimeSnapshot = _statusService.CreateRuntimeSnapshot(_selectedInstallation.FolderPath, _selectedStrategy);
            var isServiceActive = runtimeSnapshot.ServiceConfig.WasInstalled && runtimeSnapshot.ServiceConfig.State == ServiceState.Running;
            var isBatActive = runtimeSnapshot.WasBatRunning;

            var progress = new Progress<UpdateProgressInfo>(p =>
            {
                UpdateProgress = p.Percentage;
                UpdateProgressText = p.StepDescription;
                StatusMessage = p.StepDescription;
            });

            var result = await Task.Run(() => _updateService.ApplyUpdateAsync(
                _selectedInstallation,
                DownloadedArchivePath!,
                runtimeSnapshot,
                progress,
                forceFullReplacement: isFullReplacement));

            LastUpdateResult = result;
            RefreshStatus();

            if (result.Success)
            {
                _settingsService.SaveInstanceConfig(
                    _selectedInstallation.FolderPath,
                    _selectedStrategy,
                    isServiceActive ? "Service" : (isBatActive ? "BAT" : _settings.LastExecutionMode),
                    result.NewVersion);
                var detailsNote = result.WasFullReplacement
                    ? "• Выполнена полная замена файлов (без переноса старых настроек).\n\n"
                    : "• Все пользовательские домены, IPSet и настройки сохранены.\n\n";
                MessageBox.Show(
                    $"Обновление успешно установлено!\n\n" +
                    $"• Новая версия: v{result.NewVersion}\n" +
                    $"• Резервный снимок: {result.BackupId}\n" +
                    detailsNote +
                    $"Способ запуска: {RuntimeStatus.ExecutionModeDescription}",
                    "Обновление завершено",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                var rollbackNote = result.WasRolledBack
                    ? "Все файлы и настройки были безопасно возвращены к исходному снимку (откат успешен)."
                    : "Внимание: проверьте резервный снимок вручную.";

                MessageBox.Show(
                    $"Не удалось применить обновление:\n{result.ErrorMessage}\n\n{rollbackNote}",
                    "Ошибка обновления",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка выполнения обновления: {ex.Message}";
            MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsUpdating = false;
        }
    }

    private void LoadBackups()
    {
        if (_selectedInstallation == null)
        {
            Backups.Clear();
            return;
        }

        var list = _backupService.GetSnapshots(_selectedInstallation.FolderPath);
        Backups.Clear();
        foreach (var b in list)
        {
            Backups.Add(b);
        }

        if (SelectedBackup == null || !Backups.Contains(SelectedBackup))
        {
            SelectedBackup = Backups.FirstOrDefault();
        }
    }

    private void CreateBackup()
    {
        if (_selectedInstallation == null) return;

        try
        {
            var serviceInfo = new ServiceSnapshotInfo
            {
                WasInstalled = _runtimeStatus.ServiceState != ServiceState.NotInstalled,
                ServiceName = _runtimeStatus.ServiceName,
                State = _runtimeStatus.ServiceState,
                ImagePath = _runtimeStatus.ServiceImagePath,
                StrategyName = _runtimeStatus.ServiceStrategyName
            };

            var manifest = _backupService.CreateSnapshot(_selectedInstallation, serviceInfo);
            LoadBackups();
            SelectedBackup = Backups.FirstOrDefault(b => b.BackupId == manifest.BackupId);

            StatusMessage = $"Снимок {manifest.BackupId} успешно создан и верифицирован ({manifest.Files.Count} файлов)";
            MessageBox.Show(
                $"Снимок успешно создан!\n\n" +
                $"• ID: {manifest.BackupId}\n" +
                $"• Сохранено файлов: {manifest.Files.Count}\n" +
                $"• Контрольные суммы SHA-256: проверены\n" +
                $"• Путь: {_backupService.GetBackupsDirectory(_selectedInstallation.FolderPath)}",
                "Снимок создан",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка создания снимка: {ex.Message}";
            MessageBox.Show($"Не удалось создать снимок: {ex.Message}", "Ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RestoreBackup()
    {
        if (_selectedInstallation == null || _selectedBackup == null) return;

        var confirm = MessageBox.Show(
            $"Вы действительно хотите восстановить конфигурацию из снимка {_selectedBackup.BackupId}?\n\n" +
            $"Целевая папка: {_selectedInstallation.FolderPath}\n" +
            $"Дата снимка: {_selectedBackup.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm:ss}\n" +
            $"Файлов в снимке: {_selectedBackup.Files.Count}\n\n" +
            $"Все защищённые и пользовательские файлы будут возвращены к состоянию снимка.",
            "Подтверждение восстановления",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var backupBase = _backupService.GetBackupsDirectory(_selectedInstallation.FolderPath);
            var backupFolder = Path.Combine(backupBase, _selectedBackup.BackupId);

            _backupService.RestoreSnapshot(backupFolder, _selectedInstallation.FolderPath);
            RefreshStatus();

            StatusMessage = $"Конфигурация успешно восстановлена из {_selectedBackup.BackupId}";
            MessageBox.Show("Конфигурация и пользовательские файлы успешно восстановлены и проверены!",
                "Восстановление завершено", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка восстановления: {ex.Message}";
            MessageBox.Show($"Ошибка при восстановлении снимка: {ex.Message}", "Ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MigrateIpSet()
    {
        if (_selectedInstallation == null) return;

        try
        {
            IpSetReport = _ipSetStorageService.InitializeOrMigrate(_selectedInstallation.FolderPath);
            RefreshStatus();
            StatusMessage = "Служебное хранилище IPSet инициализировано";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка миграции IPSet: {ex.Message}";
            MessageBox.Show($"Ошибка инициализации IPSet: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnInstallationChanged()
    {
        if (_selectedInstallation != null)
        {
            _settings.LastInstallationPath = _selectedInstallation.FolderPath;
            _settingsService.SaveSettings(_settings);

            string? targetStrat = null;
            if (!string.IsNullOrEmpty(_settings.LastSelectedStrategy) && _selectedInstallation.AvailableStrategies.Contains(_settings.LastSelectedStrategy))
            {
                targetStrat = _settings.LastSelectedStrategy;
            }
            else
            {
                targetStrat = _selectedInstallation.SelectedStrategy ?? _selectedInstallation.AvailableStrategies.FirstOrDefault();
            }

            _selectedStrategy = targetStrat;
            _selectedInstallation.SelectedStrategy = targetStrat;
            OnPropertyChanged(nameof(SelectedStrategy));
            RefreshStatus();
        }
        else
        {
            _selectedStrategy = null;
            OnPropertyChanged(nameof(SelectedStrategy));
            RuntimeStatus = new ZapretRuntimeStatus();
            IpSetReport = new IpSetStatusReport();
            Backups.Clear();
        }
    }

    private void BrowseFolder()
    {
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Выберите папку Flowseal Zapret",
                Multiselect = false
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                var folder = dialog.FolderName;
                var inspected = _statusService.Detector.InspectInstallation(folder);

                if (!inspected.IsValidStructure)
                {
                    MessageBox.Show(
                        $"Выбранная папка не похожа на Flowseal Zapret:\n" +
                        $"• bin\\winws.exe: {(inspected.HasWinws ? "найден" : "ОТСУТСТВУЕТ")}\n" +
                        $"• service.bat: {(inspected.HasServiceBat ? "найден" : "ОТСУТСТВУЕТ")}\n" +
                        $"• lists\\: {(inspected.HasListsFolder ? "найдена" : "ОТСУТСТВУЕТ")}",
                        "Некорректная структура",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var existing = FoundInstallations.FirstOrDefault(i =>
                    string.Equals(i.FolderPath, inspected.FolderPath, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    SelectedInstallation = existing;
                }
                else
                {
                    FoundInstallations.Add(inspected);
                    SelectedInstallation = inspected;
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка выбора папки: {ex.Message}", "Ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
    }

    // =========================================================================
    // FLOWSEAL SERVICE.BAT CONTROL & DIAGNOSTICS IMPLEMENTATION
    // =========================================================================

    private void LoadFlowsealControlSettings()
    {
        if (_selectedInstallation == null || !Directory.Exists(_selectedInstallation.FolderPath))
            return;

        var path = _selectedInstallation.FolderPath;

        // 1. Game filter
        var gf = _flowsealControlService.GetGameFilterSettings(path);
        _gameFilterMode = gf.Mode;
        _gameFilterTcpRange = gf.TcpRange;
        _gameFilterUdpRange = gf.UdpRange;
        OnPropertyChanged(nameof(GameFilterMode));
        OnPropertyChanged(nameof(GameFilterTcpRange));
        OnPropertyChanged(nameof(GameFilterUdpRange));
        OnPropertyChanged(nameof(GameFilterStatusDescription));

        // 1.5. YouTube WS (Zapret 2.0)
        _youtubeWsMode = _flowsealControlService.GetYoutubeWsMode(path);
        OnPropertyChanged(nameof(YoutubeWsMode));
        OnPropertyChanged(nameof(YoutubeWsStatusDescription));

        // 2. Fakes
        RefreshFakes();

        // 3. Flowseal update check: disable legacy bat-level check so cmd never pops up
        if (_flowsealControlService.GetCheckUpdatesEnabled(path))
        {
            _flowsealControlService.SetCheckUpdatesEnabled(path, false);
        }
        _isFlowsealAutoUpdateEnabled = false;
        OnPropertyChanged(nameof(IsFlowsealAutoUpdateEnabled));
    }

    private void RefreshFakes()
    {
        if (_selectedInstallation == null || !Directory.Exists(_selectedInstallation.FolderPath))
            return;

        var fakes = _flowsealControlService.GetAvailableFakes(_selectedInstallation.FolderPath, out var curDisc, out var curGame);
        AvailableFakes.Clear();
        foreach (var f in fakes)
        {
            AvailableFakes.Add(f);
        }
        CurrentDiscordFakeName = curDisc;
        CurrentGameFakeName = curGame;
        SelectedDiscordFake = AvailableFakes.FirstOrDefault(f => f.BaseName == curDisc) ?? AvailableFakes.FirstOrDefault();
        SelectedGameFake = AvailableFakes.FirstOrDefault(f => f.BaseName == curGame) ?? AvailableFakes.FirstOrDefault();
    }

    private void SaveGameFilter()
    {
        if (_selectedInstallation == null) return;
        _flowsealControlService.SaveGameFilterSettings(_selectedInstallation.FolderPath, new GameFilterSettings
        {
            Mode = GameFilterMode,
            TcpRange = GameFilterTcpRange,
            UdpRange = GameFilterUdpRange
        });
        AddHistory("Игровой фильтр", $"Сохранен режим: {GameFilterStatusDescription}, TCP: {GameFilterTcpRange}, UDP: {GameFilterUdpRange}");
        MessageBox.Show(
            $"Настройки игрового фильтра успешно сохранены в utils\\game_filter.enabled!\n\n" +
            $"• Режим: {GameFilterStatusDescription}\n" +
            $"• TCP порты: {GameFilterTcpRange}\n" +
            $"• UDP порты: {GameFilterUdpRange}\n\n" +
            $"Перезапустите стратегию или службу для применения изменений.",
            "Игровой фильтр", MessageBoxButton.OK, MessageBoxImage.Information);
        RefreshStatus();
    }

    private void SaveYoutubeWs()
    {
        if (_selectedInstallation == null) return;
        _flowsealControlService.SaveYoutubeWsMode(_selectedInstallation.FolderPath, YoutubeWsMode);
        AddHistory("YouTube WS", $"Сохранен режим: {YoutubeWsMode}");
        MessageBox.Show(
            $"Настройки YouTube WS успешно сохранены в utils\\youtube_ws.enabled!\n\n" +
            $"• Режим: {YoutubeWsStatusDescription}\n\n" +
            $"Перезапустите стратегию или переустановите службу для применения изменений.",
            "YouTube WS (Zapret 2.0)", MessageBoxButton.OK, MessageBoxImage.Information);
        RefreshStatus();
    }

    private async Task CheckSelfUpdateAsync()
    {
        try
        {
            var res = await _selfUpdateService.CheckForSelfUpdateAsync(isLite: false);
            if (!res.IsUpdateAvailable) return;

            _selfUpdateInfo = res;
            Application.Current?.Dispatcher?.Invoke(() =>
            {
                SelfUpdateButtonText = $"Обновить до v{res.LatestVersion}";
                HasSelfUpdate = true;
            });

            if (AutoUpdateSelfInBackground)
            {
                await UpdateSelfAsync(silent: true);
            }
            else
            {
                _trayManager?.ShowNotification(
                    "Доступно обновление Zapret-AU",
                    $"Вышла новая версия v{res.LatestVersion}. Нажмите кнопку в шапке окна для обновления.");
            }
        }
        catch
        {
            // Ignore self-update check errors in background
        }
    }

    public async Task UpdateSelfAsync(bool silent)
    {
        if (_selfUpdateInfo == null || IsUpdatingSelf) return;

        Application.Current?.Dispatcher?.Invoke(() =>
        {
            IsUpdatingSelf = true;
            SelfUpdateButtonText = "Обновление...";
            StatusMessage = $"Загрузка обновления Zapret-AU v{_selfUpdateInfo.LatestVersion}...";
        });

        try
        {
            var (ok, err) = await _selfUpdateService.DownloadAndApplySelfUpdateAsync(
                _selfUpdateInfo,
                restartMinimized: App.StartMinimized);

            if (ok)
            {
                Application.Current?.Dispatcher?.Invoke(() => Application.Current.Shutdown());
                return;
            }

            if (!silent)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                    MessageBox.Show(
                        $"Не удалось обновить Zapret-AU:\n{err}",
                        "Ошибка самообновления",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error));
            }
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                    MessageBox.Show(
                        $"Ошибка при обновлении Zapret-AU:\n{ex.Message}",
                        "Ошибка самообновления",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error));
            }
        }
        finally
        {
            Application.Current?.Dispatcher?.Invoke(() =>
            {
                IsUpdatingSelf = false;
                if (_selfUpdateInfo != null)
                {
                    SelfUpdateButtonText = $"Обновить до v{_selfUpdateInfo.LatestVersion}";
                }
            });
        }
    }

    private void ApplyDiscordFake()
    {
        if (_selectedInstallation == null || SelectedDiscordFake == null) return;
        var ok = _flowsealControlService.SetActiveFake(_selectedInstallation.FolderPath, isDiscord: true, SelectedDiscordFake.FileName);
        if (ok)
        {
            CurrentDiscordFakeName = SelectedDiscordFake.BaseName;
            AddHistory("Фейки UDP", $"Установлен активный фейк для Discord: {SelectedDiscordFake.BaseName}");
            MessageBox.Show($"Фейк для Discord успешно заменен на {SelectedDiscordFake.BaseName}!", "Фейки UDP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ApplyGameFake()
    {
        if (_selectedInstallation == null || SelectedGameFake == null) return;
        var ok = _flowsealControlService.SetActiveFake(_selectedInstallation.FolderPath, isDiscord: false, SelectedGameFake.FileName);
        if (ok)
        {
            CurrentGameFakeName = SelectedGameFake.BaseName;
            AddHistory("Фейки UDP", $"Установлен активный фейк для Игр: {SelectedGameFake.BaseName}");
            MessageBox.Show($"Фейк для GameFilter успешно заменен на {SelectedGameFake.BaseName}!", "Фейки UDP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void SetIpSetFilterMode(string mode)
    {
        if (_selectedInstallation == null) return;
        var ok = _flowsealControlService.SetIpSetFilterMode(_selectedInstallation.FolderPath, mode);
        if (!ok && mode == "loaded")
        {
            // If no backup to restore, trigger sync
            _ = SyncIpSetAsync();
            return;
        }
        RefreshStatus();
        AddHistory("IPSet", $"Режим фильтрации переключен на: {mode.ToUpperInvariant()}");
    }

    private async Task CheckHostsAsync()
    {
        HostsStatusText = "Проверка hosts с репозиторием Flowseal...";
        HostsStatusColor = "#0284C7";
        var (isOk, msg) = await _flowsealControlService.CheckHostsFileAsync();
        HostsStatusText = msg;
        HostsStatusColor = isOk ? "#059669" : "#D97706";
        AddHistory("Hosts", msg);
    }

    private async Task RunDiagnosticsAsync()
    {
        if (_selectedInstallation == null) return;
        IsDiagnosticsRunning = true;
        StatusMessage = "Выполняется полная системная диагностика...";
        try
        {
            var items = await _flowsealControlService.RunDiagnosticsAsync(_selectedInstallation.FolderPath);
            DiagnosticResults.Clear();
            foreach (var item in items)
            {
                DiagnosticResults.Add(item);
            }
            var warnings = items.Count(i => i.Severity == DiagnosticSeverity.Warning);
            var errors = items.Count(i => i.Severity == DiagnosticSeverity.Error);
            StatusMessage = $"Диагностика: {items.Count - warnings - errors} ОК, {warnings} пред., {errors} ошибок";
            AddHistory("Диагностика", $"Проверено {items.Count} параметров: {errors} ошибок, {warnings} предупреждений");
        }
        finally
        {
            IsDiagnosticsRunning = false;
        }
    }

    private void EnableTcpTimestamps()
    {
        var ok = _flowsealControlService.EnableTcpTimestamps();
        if (ok)
        {
            AddHistory("Система", "Включены TCP Timestamps (netsh)");
            MessageBox.Show("TCP Timestamps успешно включены в Windows!", "TCP Timestamps", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            MessageBox.Show("Не удалось включить TCP Timestamps. Запустите приложение с правами администратора.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearDiscordCache()
    {
        var (closed, cleared) = _flowsealControlService.ClearDiscordCache();
        AddHistory("Discord", $"Очищен кэш Discord (закрыто процессов: {closed}, очищено папок: {cleared})");
        MessageBox.Show($"Очистка кэша Discord завершена!\n\n• Закрыто процессов Discord: {closed}\n• Очищено каталогов кэша: {cleared}", "Очистка кэша Discord", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RemoveConflictingServices()
    {
        var res = MessageBox.Show(
            "Будет выполнена попытка принудительно остановить и удалить службы GoodbyeDPI, discordfix_zapret, WinDivert и WinDivert14.\n\nПродолжить?",
            "Удаление конфликтных служб",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (res == MessageBoxResult.Yes)
        {
            var count = _flowsealControlService.RemoveConflictingServices();
            AddHistory("Службы", $"Удалено конфликтных служб/драйверов: {count}");
            MessageBox.Show($"Удалено служб/драйверов: {count}\nРекомендуется запустить диагностику заново.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void RunTests()
    {
        if (_selectedInstallation == null) return;
        _flowsealControlService.RunConfigurationTests(_selectedInstallation.FolderPath);
        AddHistory("Тесты", "Запущен тест конфигурации (utils\\test zapret.ps1)");
    }
}

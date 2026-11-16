using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using ZapretAU.App.Common;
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

    private ZapretInstallation? _selectedInstallation;
    private ZapretRuntimeStatus _runtimeStatus = new();
    private IpSetStatusReport _ipSetReport = new();
    private BackupManifest? _selectedBackup;
    private GitHubReleaseInfo? _latestRelease;

    private bool _isScanning;
    private bool _isCheckingUpdates;
    private bool _isDownloading;
    private double _downloadProgress;
    private string _downloadProgressText = string.Empty;
    private ArchiveVerificationResult? _downloadedArchiveResult;
    private string? _downloadedArchivePath;

    private string _statusMessage = "Готово";
    private string? _selectedStrategy;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ZapretInstallation> FoundInstallations { get; } = new();
    public ObservableCollection<BackupManifest> Backups { get; } = new();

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
        private set => SetField(ref _runtimeStatus, value);
    }

    public IpSetStatusReport IpSetReport
    {
        get => _ipSetReport;
        private set => SetField(ref _ipSetReport, value);
    }

    public BackupManifest? SelectedBackup
    {
        get => _selectedBackup;
        set => SetField(ref _selectedBackup, value);
    }

    public GitHubReleaseInfo? LatestRelease
    {
        get => _latestRelease;
        private set => SetField(ref _latestRelease, value);
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        private set => SetField(ref _isCheckingUpdates, value);
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        private set => SetField(ref _isDownloading, value);
    }

    public double DownloadProgress
    {
        get => _downloadProgress;
        private set => SetField(ref _downloadProgress, value);
    }

    public string DownloadProgressText
    {
        get => _downloadProgressText;
        private set => SetField(ref _downloadProgressText, value);
    }

    public ArchiveVerificationResult? DownloadedArchiveResult
    {
        get => _downloadedArchiveResult;
        private set => SetField(ref _downloadedArchiveResult, value);
    }

    public string? DownloadedArchivePath
    {
        get => _downloadedArchivePath;
        private set => SetField(ref _downloadedArchivePath, value);
    }

    public string? SelectedStrategy
    {
        get => _selectedStrategy;
        set
        {
            if (SetField(ref _selectedStrategy, value) && _selectedInstallation != null)
            {
                _selectedInstallation.SelectedStrategy = value;
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set => SetField(ref _isScanning, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    public ICommand ScanCommand { get; }
    public ICommand RefreshStatusCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand MigrateIpSetCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DownloadReleaseCommand { get; }

    public MainViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        RefreshStatusCommand = new RelayCommand(RefreshStatus);
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        CreateBackupCommand = new RelayCommand(CreateBackup);
        RestoreBackupCommand = new RelayCommand(RestoreBackup, () => SelectedBackup != null);
        MigrateIpSetCommand = new RelayCommand(MigrateIpSet);
        CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync);
        DownloadReleaseCommand = new AsyncRelayCommand(DownloadReleaseAsync);
    }

    public async Task InitializeAsync()
    {
        await ScanAsync();
        // Check updates automatically in background
        _ = CheckUpdatesAsync();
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
                SelectedInstallation = FoundInstallations[0];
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
            SelectedStrategy = _selectedInstallation.AvailableStrategies.FirstOrDefault();
        }

        RuntimeStatus = _statusService.GetRuntimeStatus(_selectedInstallation.FolderPath);
        IpSetReport = _ipSetStorageService.GetStatusReport(_selectedInstallation.FolderPath);
        LoadBackups();

        if (LatestRelease != null)
        {
            LatestRelease.IsUpdateAvailable = VersionComparer.IsNewer(LatestRelease.NormalizedVersion, _selectedInstallation.Version);
            OnPropertyChanged(nameof(LatestRelease));
        }

        StatusMessage = $"Статус обновлен в {DateTime.Now:HH:mm:ss}";
        OnPropertyChanged(nameof(SelectedInstallation));
    }

    public async Task CheckUpdatesAsync()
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

            if (release.IsUpdateAvailable)
            {
                StatusMessage = $"Доступна новая версия: v{release.NormalizedVersion} (установлена v{_selectedInstallation?.Version})";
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
                MessageBox.Show(
                    $"Архив успешно загружен и проверен!\n\n" +
                    $"• Файл: {Path.GetFileName(targetZipPath)}\n" +
                    $"• Размер: {new FileInfo(targetZipPath).Length / 1024} КБ\n" +
                    $"• SHA-256: {verifyResult.Sha256}\n" +
                    $"• Защита Zip Slip: пройдена\n" +
                    $"• Файлов в архиве: {verifyResult.EntryCount}\n" +
                    $"• Обязательные компоненты (winws, service.bat, lists): найдены",
                    "Архив проверен",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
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
            _selectedStrategy = _selectedInstallation.SelectedStrategy ?? _selectedInstallation.AvailableStrategies.FirstOrDefault();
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
    }
}

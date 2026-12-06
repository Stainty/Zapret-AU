using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;
using ZapretAU.Core.Utils;
using ZapretAU.Lite.Common;
using ZapretAU.Lite.Services;
using ZapretAU.Windows.Services;

namespace ZapretAU.Lite.ViewModels;

public class LiteViewModel : INotifyPropertyChanged
{
    private readonly ZapretWorkflowCoordinator _coordinator;
    private readonly InstallationScanner _scanner = new();
    private readonly SettingsService _settingsService = new();
    private readonly WindowsAutoStartService _autoStartService = new("ZapretAU_Lite");
    private readonly SelfUpdateService _selfUpdateService = new();
    private SelfUpdateCheckResult? _selfUpdateInfo;

    private LiteTrayManager? _trayManager;
    private AppSettings _settings;

    private ZapretInstallation? _installation;
    private ZapretRuntimeStatus _runtimeStatus = new();
    private bool _isBusy;
    private string _statusTitle = "Запуск...";
    private string _statusSubtitle = "Инициализация Zapret-AU Lite...";
    private string _statusColor = "#3B82F6";
    private string _statusDotColor = "#3B82F6";
    private string _statusBadgeText = "Загрузка";
    private string _lastOperationResult = string.Empty;
    private bool _isLogExpanded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<OperationLogEntry> RecentLogs { get; } = new();

    public ZapretInstallation? Installation
    {
        get => _installation;
        private set
        {
            if (SetField(ref _installation, value))
            {
                OnPropertyChanged(nameof(InstalledVersionText));
                OnPropertyChanged(nameof(InstallationPathText));
                OnPropertyChanged(nameof(HasValidInstallation));
            }
        }
    }

    public bool HasValidInstallation => _installation != null && _installation.IsValidStructure;

    public string InstalledVersionText => _installation?.Version ?? "Не определена";
    public string InstallationPathText => _installation?.FolderPath ?? "Папка не выбрана";

    public string LastCheckText
    {
        get
        {
            if (_settings.LastUpdateCheck.HasValue)
            {
                var dt = _settings.LastUpdateCheck.Value;
                if (dt.Date == DateTime.Today)
                {
                    return $"Сегодня, {dt:HH:mm}";
                }
                return dt.ToString("dd.MM.yyyy HH:mm");
            }
            return "Не выполнялась";
        }
    }

    public string LaunchModeText
    {
        get
        {
            if (!HasValidInstallation) return "Не определен";
            return _runtimeStatus.ExecutionModeDescription;
        }
    }

    public string LaunchModeIcon
    {
        get
        {
            if (_runtimeStatus.ServiceState == ServiceState.Running) return "\uf013"; // cog / service
            if (_runtimeStatus.ExecutionMode == ZapretExecutionMode.BatRunning) return "\uf120"; // terminal / bat
            return "\uf28d"; // stopped / idle
        }
    }

    public bool IsAutoUpdateEnabled
    {
        get => _settings.UpdatePolicy == UpdatePolicy.Automatic;
        set
        {
            var newPolicy = value ? UpdatePolicy.Automatic : UpdatePolicy.Manual;
            if (_settings.UpdatePolicy != newPolicy)
            {
                _settings.UpdatePolicy = newPolicy;
                _settingsService.SaveSettings(_settings);
                _trayManager?.SetAutoUpdateChecked(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(AutoUpdateStatusText));
                AddLog("Настройки", value ? "Включены автоматические обновления" : "Отключены автоматические обновления");
            }
        }
    }

    public string AutoUpdateStatusText => IsAutoUpdateEnabled ? "Автоматически в фоне" : "Только вручную";

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (_settings.StartWithWindows != value)
            {
                _settings.StartWithWindows = value;
                _autoStartService.SetAutoStart(value);
                _settingsService.SaveSettings(_settings);
                OnPropertyChanged();
                AddLog("Настройки", value ? "Включен автозапуск при входе в Windows" : "Отключен автозапуск при входе в Windows");
            }
        }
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
                ThemeManager.ApplyTheme(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThemeButtonText));
            }
        }
    }

    public string ThemeButtonText => IsDarkTheme ? "\uf962" : "\ufcef";

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    public string StatusTitle
    {
        get => _statusTitle;
        private set => SetField(ref _statusTitle, value);
    }

    public string StatusSubtitle
    {
        get => _statusSubtitle;
        private set => SetField(ref _statusSubtitle, value);
    }

    public string StatusColor
    {
        get => _statusColor;
        private set => SetField(ref _statusColor, value);
    }

    public string StatusDotColor
    {
        get => _statusDotColor;
        private set => SetField(ref _statusDotColor, value);
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetField(ref _statusBadgeText, value);
    }

    public string LastOperationResult
    {
        get => _lastOperationResult;
        private set => SetField(ref _lastOperationResult, value);
    }

    public bool IsLogExpanded
    {
        get => _isLogExpanded;
        set
        {
            if (SetField(ref _isLogExpanded, value))
            {
                OnPropertyChanged(nameof(LogToggleText));
            }
        }
    }

    public string LogToggleText => _isLogExpanded ? "Скрыть журнал" : "Журнал событий";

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

    public ICommand CheckUpdatesCommand { get; }
    public ICommand SyncIpSetCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand ToggleAutoUpdateCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleLogsCommand { get; }
    public ICommand UpdateSelfCommand { get; }

    public LiteViewModel()
    {
        _settings = _settingsService.LoadSettings();
        _coordinator = new ZapretWorkflowCoordinator();

        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckAndApplyUpdatesAsync(isBackground: false), () => !IsBusy && HasValidInstallation);
        SyncIpSetCommand = new AsyncRelayCommand(() => SyncIpSetAsync(isBackground: false), () => !IsBusy && HasValidInstallation);
        BrowseFolderCommand = new RelayCommand(BrowseFolder, () => !IsBusy);
        ToggleAutoUpdateCommand = new RelayCommand(() => IsAutoUpdateEnabled = !IsAutoUpdateEnabled);
        ToggleThemeCommand = new RelayCommand(() => IsDarkTheme = !IsDarkTheme);
        ToggleLogsCommand = new RelayCommand(() => IsLogExpanded = !IsLogExpanded);
        UpdateSelfCommand = new AsyncRelayCommand(() => UpdateSelfAsync(false), () => !IsUpdatingSelf);
    }

    public void SetTrayManager(LiteTrayManager trayManager)
    {
        _trayManager = trayManager;
        _trayManager.SetAutoUpdateChecked(IsAutoUpdateEnabled);
        _trayManager.OnOpenRequested += () => Application.Current?.Dispatcher?.Invoke(() =>
        {
            if (Application.Current.MainWindow != null)
            {
                Application.Current.MainWindow.Show();
                Application.Current.MainWindow.WindowState = WindowState.Normal;
                Application.Current.MainWindow.Activate();
            }
        });
        _trayManager.OnCheckUpdatesRequested += () => _ = CheckAndApplyUpdatesAsync(isBackground: false);
        _trayManager.OnToggleAutoUpdateRequested += () => IsAutoUpdateEnabled = !IsAutoUpdateEnabled;
        _trayManager.OnOpenLogRequested += () => Application.Current?.Dispatcher?.Invoke(() =>
        {
            if (Application.Current.MainWindow != null)
            {
                Application.Current.MainWindow.Show();
                Application.Current.MainWindow.WindowState = WindowState.Normal;
                Application.Current.MainWindow.Activate();
                IsLogExpanded = true;
            }
        });
        _trayManager.OnExitRequested += () => Application.Current?.Dispatcher?.Invoke(() => Application.Current.Shutdown());

        UpdateTrayState();
    }

    public async Task InitializeAsync()
    {
        LoadLogs();

        // Sync autostart
        var isAutoStart = _autoStartService.IsAutoStartEnabled();
        if (_settings.StartWithWindows != isAutoStart)
        {
            _settings.StartWithWindows = isAutoStart;
            _settingsService.SaveSettings(_settings);
            OnPropertyChanged(nameof(StartWithWindows));
        }

        ThemeManager.ApplyTheme(_settings.IsDarkTheme);

        // Scan and resolve installation
        await ResolveInstallationAsync();

        // Check updates strictly once at application startup (with safe background execution)
        _ = Task.Run(async () =>
        {
            if (App.StartMinimized)
            {
                // Delay network operations at Windows startup so network stack is fully initialized
                await Task.Delay(TimeSpan.FromSeconds(15));
            }
            else
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
            }

            if (IsAutoUpdateEnabled && HasValidInstallation)
            {
                await CheckAndApplyUpdatesAsync(isBackground: true);
            }

            await CheckSelfUpdateAsync();
        });
    }

    public async Task ResolveInstallationAsync()
    {
        IsBusy = true;
        SetStatus("Поиск Zapret...", "Обнаружение существующей установки Flowseal...", "#3B82F6", "Поиск");

        try
        {
            var installations = await Task.Run(() => _scanner.FindAllInstallations());

            ZapretInstallation? resolved = null;

            // 1. Check if preferred path in settings exists and is valid
            if (!string.IsNullOrEmpty(_settings.LastInstallationPath) && Directory.Exists(_settings.LastInstallationPath))
            {
                resolved = installations.FirstOrDefault(i =>
                    string.Equals(i.FolderPath, _settings.LastInstallationPath, StringComparison.OrdinalIgnoreCase));

                if (resolved == null)
                {
                    var inspected = _coordinator.StatusService.Detector.InspectInstallation(_settings.LastInstallationPath);
                    if (inspected.IsValidStructure) resolved = inspected;
                }
            }

            // 2. Auto-detect if single installation found
            if (resolved == null)
            {
                if (installations.Count == 1)
                {
                    resolved = installations[0];
                    AddLog("Обнаружение", $"Автоматически найдена установка: {resolved.FolderPath}");
                }
                else if (installations.Count > 1)
                {
                    // If multiple, pick first, but log finding
                    resolved = installations[0];
                    AddLog("Обнаружение", $"Найдено несколько папок Zapret ({installations.Count}). Выбрана: {resolved.FolderPath}");
                }
            }

            if (resolved != null && resolved.IsValidStructure)
            {
                Installation = resolved;
                _settings.LastInstallationPath = resolved.FolderPath;
                _settingsService.SaveSettings(_settings);

                RefreshRuntimeStatus();
                SetStatus("Всё работает", "Zapret поддерживается в актуальном состоянии", "#10B981", "Работает");
                LastOperationResult = "Установка Flowseal Zapret успешно подключена";

                // Disable legacy Flowseal cmd-based check_updates.enabled so cmd never pops up
                if (Directory.Exists(resolved.FolderPath))
                {
                    var flagFile = Path.Combine(resolved.FolderPath, "utils", "check_updates.enabled");
                    if (File.Exists(flagFile))
                    {
                        try { File.Delete(flagFile); } catch { }
                    }
                }
            }
            else
            {
                Installation = null;
                SetStatus("Требуется внимание", "Папка Flowseal Zapret не найдена. Укажите путь вручную.", "#F59E0B", "Внимание");
                LastOperationResult = "Установка Zapret не обнаружена на стандартных путях";
            }
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка обнаружения", ex.Message, "#EF4444", "Ошибка");
            AddLog("Ошибка", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
            UpdateTrayState();
            Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
        }
    }

    public void RefreshRuntimeStatus()
    {
        if (_installation == null) return;

        var updated = _coordinator.StatusService.Detector.InspectInstallation(_installation.FolderPath);
        _installation.Version = updated.Version;
        _installation.IpSetMode = updated.IpSetMode;
        _installation.AvailableStrategies = updated.AvailableStrategies;

        _runtimeStatus = _coordinator.StatusService.GetRuntimeStatus(_installation.FolderPath);

        OnPropertyChanged(nameof(InstalledVersionText));
        OnPropertyChanged(nameof(LaunchModeText));
        OnPropertyChanged(nameof(LaunchModeIcon));
        UpdateTrayState();
    }

    public async Task CheckAndApplyUpdatesAsync(bool isBackground)
    {
        if (_installation == null || IsBusy) return;

        IsBusy = true;
        SetStatus("Проверка обновлений...", "Проверяем наличие новых версий на GitHub...", "#3B82F6", "Проверка");
        AddLog("Обновление", "Запуск проверки обновлений...");

        try
        {
            var checkResult = await _coordinator.CheckForUpdateAsync(_installation);
            _settings.LastUpdateCheck = DateTime.Now;
            _settingsService.SaveSettings(_settings);
            OnPropertyChanged(nameof(LastCheckText));

            if (!string.IsNullOrEmpty(checkResult.ErrorMessage))
            {
                SetStatus("Всё работает", $"Ошибка проверки сети: {checkResult.ErrorMessage}", "#10B981", "Работает");
                LastOperationResult = $"Сетевая ошибка: {checkResult.ErrorMessage}";
                AddLog("Обновление", checkResult.ErrorMessage, isError: true);
                return;
            }

            if (!checkResult.IsUpdateAvailable || checkResult.ReleaseInfo == null)
            {
                SetStatus("Всё работает", $"Установлена последняя версия v{_installation.Version}", "#10B981", "Работает");
                LastOperationResult = $"Установлена актуальная версия v{_installation.Version}. Обновлений нет.";
                AddLog("Обновление", $"Проверка завершена: актуальная версия v{_installation.Version}");
                return;
            }

            var newVer = checkResult.LatestVersion;
            AddLog("Обновление", $"Доступна новая версия: v{newVer}");

            // Download release archive
            SetStatus("Загрузка обновления...", $"Загрузка релиза v{newVer} с GitHub...", "#3B82F6", "Загрузка");
            var downloadResult = await _coordinator.DownloadUpdateArchiveAsync(checkResult.ReleaseInfo);
            bool forceFullReplacement = false;

            if (!downloadResult.Success || string.IsNullOrEmpty(downloadResult.ArchivePath))
            {
                if (downloadResult.VerifyResult?.IsStructureMismatch == true && !string.IsNullOrEmpty(downloadResult.ArchivePath))
                {
                    if (!isBackground)
                    {
                        var confirm = MessageBox.Show(
                            $"Структура релиза v{newVer} отличается от стандартной (возможно, вышло крупное поколение Zapret):\n" +
                            $"{downloadResult.ErrorMessage}\n\n" +
                            "Безопасное обновление с сохранением ваших настроек и списков невозможно.\n" +
                            "Выполнить полную замену файлов без сохранения настроек?\n" +
                            "(Перед заменой будет создан резервный снимок текущей папки.)",
                            "Нестандартная структура архива",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning);

                        if (confirm == MessageBoxResult.Yes)
                        {
                            forceFullReplacement = true;
                        }
                        else
                        {
                            SetStatus("Обновление отменено", "Нестандартная структура релиза", "#F59E0B", "Отменено");
                            LastOperationResult = "Обновление отменено пользователем из-за новой структуры архива.";
                            return;
                        }
                    }
                    else
                    {
                        SetStatus("Требуется подтверждение", $"Релиз v{newVer} имеет новую структуру. Нажмите «Проверить обновления» для полной замены.", "#F59E0B", "Внимание");
                        LastOperationResult = $"Релиз v{newVer} требует подтверждения полной замены.";
                        AddLog("Обновление", $"Релиз v{newVer} имеет нестандартную структуру — требуется подтверждение пользователя.", isError: false);
                        _trayManager?.ShowNotification("Zapret-AU Lite: Требуется подтверждение", $"Релиз v{newVer} имеет новую структуру. Откройте окно и нажмите «Проверить обновления».");
                        return;
                    }
                }
                else
                {
                    SetStatus("Ошибка загрузки", downloadResult.ErrorMessage ?? "Не удалось скачать архив", "#EF4444", "Ошибка");
                    LastOperationResult = $"Ошибка скачивания: {downloadResult.ErrorMessage}";
                    AddLog("Обновление", downloadResult.ErrorMessage ?? "Ошибка скачивания", isError: true);
                    _trayManager?.ShowNotification("Zapret-AU Lite: Ошибка загрузки", downloadResult.ErrorMessage ?? "Сбой загрузки релиза", isError: true);
                    return;
                }
            }

            // Apply update
            var updateMsg = forceFullReplacement
                ? $"Полная замена на v{newVer} (без сохранения настроек)..."
                : $"Установка v{newVer} с сохранением конфигурации...";
            SetStatus("Установка обновления...", updateMsg, "#3B82F6", "Обновление");
            var instConfig = _settingsService.GetOrCreateInstanceConfig(_settings, _installation.FolderPath);
            var updateResult = await _coordinator.ApplyUpdateSafelyAsync(
                _installation,
                downloadResult.ArchivePath,
                instConfig.PreferredStrategy,
                forceFullReplacement: forceFullReplacement);

            RefreshRuntimeStatus();

            if (updateResult.Success)
            {
                var modeNote = updateResult.WasFullReplacement
                    ? "Выполнена полная замена файлов (без переноса старых настроек)."
                    : "Способ запуска сохранён.";
                SetStatus("Всё работает", $"Успешно обновлено до v{updateResult.NewVersion}!", "#10B981", "Работает");
                LastOperationResult = $"Успешно обновлено до v{updateResult.NewVersion}. {modeNote}";
                AddLog("Обновление", $"Успешно обновлено: v{updateResult.PreviousVersion} -> v{updateResult.NewVersion}{(updateResult.WasFullReplacement ? " (полная замена)" : "")}");
                _trayManager?.ShowNotification("Zapret-AU Lite: Обновлено!", $"Успешно установлена версия v{updateResult.NewVersion}.");
            }
            else
            {
                var rollbackNote = updateResult.WasRolledBack ? " (выполнен автоматический откат)" : "";
                SetStatus("Ошибка обновления", $"{updateResult.ErrorMessage}{rollbackNote}", "#EF4444", "Ошибка");
                LastOperationResult = $"Ошибка: {updateResult.ErrorMessage}{rollbackNote}";
                AddLog("Обновление", $"{updateResult.ErrorMessage}{rollbackNote}", isError: true);
                _trayManager?.ShowNotification("Zapret-AU Lite: Ошибка обновления", updateResult.ErrorMessage ?? "Сбой установки", isError: true);
            }
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка", ex.Message, "#EF4444", "Ошибка");
            AddLog("Ошибка", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
            UpdateTrayState();
            Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
        }
    }

    public async Task SyncIpSetAsync(bool isBackground)
    {
        if (_installation == null || IsBusy) return;

        IsBusy = true;
        SetStatus("Синхронизация IPSet...", "Загрузка и 3-way слияние официальной базы...", "#3B82F6", "Синхронизация");
        AddLog("IPSet", "Запуск синхронизации IPSet...");

        try
        {
            var instConfig = _settingsService.GetOrCreateInstanceConfig(_settings, _installation.FolderPath);
            var result = await _coordinator.SyncIpSetSafelyAsync(_installation.FolderPath, instConfig.PreferredStrategy);

            RefreshRuntimeStatus();

            if (result.Success)
            {
                SetStatus("Всё работает", "База IPSet успешно синхронизирована", "#10B981", "Работает");
                LastOperationResult = result.Message;
                AddLog("IPSet", result.Message);
            }
            else
            {
                SetStatus("Всё работает", $"Ошибка IPSet: {result.Message}", "#10B981", "Работает");
                LastOperationResult = result.Message;
                AddLog("IPSet", result.Message, isError: true);
            }
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка IPSet", ex.Message, "#EF4444", "Ошибка");
            AddLog("IPSet", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
            UpdateTrayState();
            Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
        }
    }

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выберите папку Flowseal Zapret",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            var folder = dialog.FolderName;
            var inspected = _coordinator.StatusService.Detector.InspectInstallation(folder);
            if (inspected.IsValidStructure)
            {
                Installation = inspected;
                _settings.LastInstallationPath = inspected.FolderPath;
                _settingsService.SaveSettings(_settings);
                RefreshRuntimeStatus();
                SetStatus("Всё работает", "Zapret поддерживается в актуальном состоянии", "#10B981", "Работает");
                LastOperationResult = $"Подключена папка: {inspected.FolderPath}";
                AddLog("Настройки", $"Пользователь вручную выбрал папку: {inspected.FolderPath}");
            }
            else
            {
                MessageBox.Show(
                    "Выбранная папка не является корректной установкой Flowseal Zapret.\n" +
                    "В папке должны присутствовать service.bat, lists\\ и bin\\winws.exe.",
                    "Неверная папка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void SetStatus(string title, string subtitle, string colorHex, string badge)
    {
        StatusTitle = title;
        StatusSubtitle = subtitle;
        StatusColor = colorHex;
        StatusDotColor = colorHex;
        StatusBadgeText = badge;
    }

    private void UpdateTrayState()
    {
        var ver = _installation?.Version ?? "не найдена";
        var tip = $"Zapret-AU Lite (v{ver})\nРежим: {LaunchModeText}";
        _trayManager?.UpdateTooltip(tip);
    }

    private void LoadLogs()
    {
        RecentLogs.Clear();
        var history = _settingsService.LoadHistory();
        foreach (var entry in history.Take(25))
        {
            RecentLogs.Add(entry);
        }
    }

    private async Task CheckSelfUpdateAsync()
    {
        try
        {
            var res = await _selfUpdateService.CheckForSelfUpdateAsync(isLite: true);
            if (!res.IsUpdateAvailable) return;

            _selfUpdateInfo = res;
            Application.Current?.Dispatcher?.Invoke(() =>
            {
                SelfUpdateButtonText = $"Обновить до v{res.LatestVersion}";
                HasSelfUpdate = true;
            });

            if (AutoUpdateSelfInBackground)
            {
                AddLog("Самообновление", $"Найдена новая версия Zapret-AU Lite v{res.LatestVersion}. Автоматическое обновление...");
                await UpdateSelfAsync(silent: true);
            }
            else
            {
                _trayManager?.ShowNotification(
                    "Доступно обновление Zapret-AU Lite",
                    $"Вышла версия v{res.LatestVersion}. Нажмите кнопку в шапке окна для обновления.");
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
            LastOperationResult = $"Загрузка обновления Zapret-AU Lite v{_selfUpdateInfo.LatestVersion}...";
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

            AddLog("Самообновление", $"Ошибка: {err}", isError: true);
            if (!silent)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                    MessageBox.Show(
                        $"Не удалось обновить Zapret-AU Lite:\n{err}",
                        "Ошибка самообновления",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error));
            }
        }
        catch (Exception ex)
        {
            AddLog("Самообновление", $"Ошибка: {ex.Message}", isError: true);
            if (!silent)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                    MessageBox.Show(
                        $"Ошибка при обновлении Zapret-AU Lite:\n{ex.Message}",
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

    private void AddLog(string category, string message, bool isError = false)
    {
        _settingsService.AddHistoryEntry(category, message, isError);
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            RecentLogs.Insert(0, new OperationLogEntry
            {
                Timestamp = DateTime.Now,
                Category = category,
                Message = message,
                IsError = isError
            });
            if (RecentLogs.Count > 30) RecentLogs.RemoveAt(RecentLogs.Count - 1);
        });
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        Application.Current?.Dispatcher?.InvokeAsync(CommandManager.InvalidateRequerySuggested);
    }
}

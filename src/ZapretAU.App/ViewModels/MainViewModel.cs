using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Microsoft.Win32;
using ZapretAU.App.Common;
using ZapretAU.Core.Models;
using ZapretAU.Windows.Services;

namespace ZapretAU.App.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly ZapretStatusService _statusService = new();
    private ZapretInstallation? _selectedInstallation;
    private ZapretRuntimeStatus _runtimeStatus = new();
    private bool _isScanning;
    private string _statusMessage = "Готово";
    private string? _selectedStrategy;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ZapretInstallation> FoundInstallations { get; } = new();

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

    public MainViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        RefreshStatusCommand = new RelayCommand(RefreshStatus);
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
    }

    public async Task InitializeAsync()
    {
        await ScanAsync();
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
            return;
        }

        // Re-inspect folder metadata (version, strategies, ipset mode)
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

        // Get runtime status
        RuntimeStatus = _statusService.GetRuntimeStatus(_selectedInstallation.FolderPath);
        StatusMessage = $"Статус обновлен в {DateTime.Now:HH:mm:ss}";
        OnPropertyChanged(nameof(SelectedInstallation));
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
                    System.Windows.MessageBox.Show(
                        $"Выбранная папка не похожа на Flowseal Zapret:\n" +
                        $"• bin\\winws.exe: {(inspected.HasWinws ? "найден" : "ОТСУТСТВУЕТ")}\n" +
                        $"• service.bat: {(inspected.HasServiceBat ? "найден" : "ОТСУТСТВУЕТ")}\n" +
                        $"• lists\\: {(inspected.HasListsFolder ? "найдена" : "ОТСУТСТВУЕТ")}",
                        "Некорректная структура",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                    return;
                }

                // Check if already in list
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
            System.Windows.MessageBox.Show($"Ошибка выбора папки: {ex.Message}", "Ошибка",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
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

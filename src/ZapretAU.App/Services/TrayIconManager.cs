using System.Windows;
using ZapretAU.Windows.Services;

namespace ZapretAU.App.Services;

public class TrayIconManager : IDisposable
{
    private readonly WindowsTrayService _trayService;

    public event Action? OnOpenRequested
    {
        add => _trayService.OnOpenRequested += value;
        remove => _trayService.OnOpenRequested -= value;
    }

    public event Action? OnCheckUpdatesRequested
    {
        add => _trayService.OnCheckUpdatesRequested += value;
        remove => _trayService.OnCheckUpdatesRequested -= value;
    }

    public event Action? OnSyncIpSetRequested
    {
        add => _trayService.OnSyncIpSetRequested += value;
        remove => _trayService.OnSyncIpSetRequested -= value;
    }

    public event Action? OnToggleZapretRequested
    {
        add => _trayService.OnToggleZapretRequested += value;
        remove => _trayService.OnToggleZapretRequested -= value;
    }

    public event Action? OnExitRequested
    {
        add => _trayService.OnExitRequested += value;
        remove => _trayService.OnExitRequested -= value;
    }

    public TrayIconManager(Window window)
    {
        _trayService = new WindowsTrayService();
    }

    public void Initialize()
    {
        // Initialized and visible in WindowsTrayService
    }

    public void UpdateTooltip(string text)
    {
        _trayService.UpdateTooltip(text);
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        _trayService.ShowNotification(title, message, isError);
    }

    public void Dispose()
    {
        _trayService.Dispose();
    }
}

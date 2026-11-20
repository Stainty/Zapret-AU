using System.ComponentModel;
using System.Windows;
using ZapretAU.Lite.Services;
using ZapretAU.Lite.ViewModels;

namespace ZapretAU.Lite;

public partial class MainWindow : Window
{
    private LiteTrayManager? _trayManager;
    private bool _isExplicitExit;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
        _ = InitializeLiteAsync();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        SystemCommands.MinimizeWindow(this);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async Task InitializeLiteAsync()
    {
        _trayManager = new LiteTrayManager();
        _trayManager.OnExitRequested += () =>
        {
            _isExplicitExit = true;
            Application.Current.Shutdown();
        };

        if (DataContext is LiteViewModel vm)
        {
            vm.SetTrayManager(_trayManager);
            await vm.InitializeAsync();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_isExplicitExit)
        {
            _trayManager?.Dispose();
            return;
        }

        // Minimize to tray instead of exit
        e.Cancel = true;
        Hide();
        _trayManager?.ShowNotification("Zapret-AU Lite", "Приложение свернуто в трей и продолжает работать в фоне.");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyWindowFrameTheme(this, ThemeManager.IsDarkTheme);
    }
}

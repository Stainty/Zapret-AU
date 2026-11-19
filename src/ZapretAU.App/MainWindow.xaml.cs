using System.ComponentModel;
using System.Windows;
using ZapretAU.App.Services;
using ZapretAU.App.ViewModels;

namespace ZapretAU.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private TrayIconManager? _trayManager;
    private bool _isExplicitExit;
    private bool _hasShownCloseBalloon;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        SourceInitialized += (s, e) => ThemeManager.SetWindowDarkMode(this, _viewModel.IsDarkTheme);
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.SetWindowDarkMode(this, _viewModel.IsDarkTheme);
        _trayManager = new TrayIconManager(this);
        _trayManager.Initialize();

        _trayManager.OnOpenRequested += () =>
        {
            Dispatcher.Invoke(() =>
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            });
        };

        _trayManager.OnCheckUpdatesRequested += () =>
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.CheckUpdatesCommand.Execute(null);
            });
        };

        _trayManager.OnSyncIpSetRequested += () =>
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.SyncIpSetCommand.Execute(null);
            });
        };

        _trayManager.OnToggleZapretRequested += () =>
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.ToggleZapret();
            });
        };

        _trayManager.OnExitRequested += () =>
        {
            Dispatcher.Invoke(() =>
            {
                _isExplicitExit = true;
                _trayManager?.Dispose();
                Application.Current.Shutdown();
            });
        };

        _viewModel.SetTrayManager(_trayManager);
        await _viewModel.InitializeAsync();

        if (App.StartMinimized || _viewModel.StartMinimized)
        {
            WindowState = WindowState.Minimized;
            Hide();
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isExplicitExit && _viewModel.CloseToTray)
        {
            e.Cancel = true;
            Hide();

            if (!_hasShownCloseBalloon)
            {
                _trayManager?.ShowNotification(
                    "Zapret-AU работает в трее", 
                    "Приложение свернуто в системный трей. Кликните дважды по значку для открытия.");
                _hasShownCloseBalloon = true;
            }
        }
        else
        {
            _trayManager?.Dispose();
        }
    }
}

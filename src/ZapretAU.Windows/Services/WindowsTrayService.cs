using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace ZapretAU.Windows.Services;

public class WindowsTrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private bool _isDisposed;

    public event Action? OnOpenRequested;
    public event Action? OnCheckUpdatesRequested;
    public event Action? OnSyncIpSetRequested;
    public event Action? OnToggleZapretRequested;
    public event Action? OnExitRequested;

    public WindowsTrayService()
    {
        _notifyIcon = new NotifyIcon();

        // Load application icon from current process executable (has embedded assets/app.ico)
        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                _notifyIcon.Icon = Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application;
            }
            else
            {
                _notifyIcon.Icon = SystemIcons.Application;
            }
        }
        catch
        {
            _notifyIcon.Icon = SystemIcons.Application;
        }

        _notifyIcon.Text = "Zapret-AU";

        // Build context menu
        var menu = new ContextMenuStrip();

        var itemOpen = new ToolStripMenuItem("🖥️ Открыть главное окно")
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        itemOpen.Click += (s, e) => OnOpenRequested?.Invoke();
        menu.Items.Add(itemOpen);

        menu.Items.Add(new ToolStripSeparator());

        var itemCheck = new ToolStripMenuItem("🔄 Проверить обновления");
        itemCheck.Click += (s, e) => OnCheckUpdatesRequested?.Invoke();
        menu.Items.Add(itemCheck);

        var itemSync = new ToolStripMenuItem("🌐 Синхронизировать IPSet");
        itemSync.Click += (s, e) => OnSyncIpSetRequested?.Invoke();
        menu.Items.Add(itemSync);

        var itemToggle = new ToolStripMenuItem("⚡ Запустить / остановить Zapret");
        itemToggle.Click += (s, e) => OnToggleZapretRequested?.Invoke();
        menu.Items.Add(itemToggle);

        menu.Items.Add(new ToolStripSeparator());

        var itemExit = new ToolStripMenuItem("❌ Выход");
        itemExit.Click += (s, e) => OnExitRequested?.Invoke();
        menu.Items.Add(itemExit);

        _notifyIcon.ContextMenuStrip = menu;

        // Double click / Click to open
        _notifyIcon.DoubleClick += (s, e) => OnOpenRequested?.Invoke();
        _notifyIcon.Click += (s, e) =>
        {
            if (e is MouseEventArgs me && me.Button == MouseButtons.Left)
            {
                OnOpenRequested?.Invoke();
            }
        };

        _notifyIcon.Visible = true;
    }

    public void UpdateTooltip(string text)
    {
        if (_isDisposed) return;
        try
        {
            // Windows NotifyIcon limit is 63 characters
            _notifyIcon.Text = text.Length > 63 ? text.Substring(0, 60) + "..." : text;
        }
        catch { }
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        if (_isDisposed) return;
        try
        {
            var cleanTitle = title.Length > 63 ? title.Substring(0, 60) + "..." : title;
            var cleanMsg = message.Length > 255 ? message.Substring(0, 250) + "..." : message;
            _notifyIcon.ShowBalloonTip(4000, cleanTitle, cleanMsg, isError ? ToolTipIcon.Error : ToolTipIcon.Info);
        }
        catch { }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
        }
    }
}

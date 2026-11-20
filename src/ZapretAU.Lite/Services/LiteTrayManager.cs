using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;

namespace ZapretAU.Lite.Services;

public class LiteTrayManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _itemAutoUpdate;
    private bool _isDisposed;

    public event Action? OnOpenRequested;
    public event Action? OnCheckUpdatesRequested;
    public event Action? OnToggleAutoUpdateRequested;
    public event Action? OnOpenLogRequested;
    public event Action? OnExitRequested;

    public LiteTrayManager()
    {
        _notifyIcon = new NotifyIcon();

        try
        {
            var iconUri = new Uri("pack://application:,,,/ZapretAU.Lite;component/Assets/app.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(iconUri);
            if (streamInfo != null)
            {
                using var stream = streamInfo.Stream;
                _notifyIcon.Icon = new Icon(stream);
            }
            else
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                _notifyIcon.Icon = (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    ? (Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application)
                    : SystemIcons.Application;
            }
        }
        catch
        {
            try
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                _notifyIcon.Icon = (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    ? (Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application)
                    : SystemIcons.Application;
            }
            catch
            {
                _notifyIcon.Icon = SystemIcons.Application;
            }
        }

        _notifyIcon.Text = "Zapret-AU Lite";

        var menu = new ContextMenuStrip();

        var itemOpen = new ToolStripMenuItem("Открыть Zapret-AU Lite")
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        itemOpen.Click += (s, e) => OnOpenRequested?.Invoke();
        menu.Items.Add(itemOpen);

        menu.Items.Add(new ToolStripSeparator());

        _itemAutoUpdate = new ToolStripMenuItem("Автоматические обновления")
        {
            CheckOnClick = true,
            Checked = true
        };
        _itemAutoUpdate.Click += (s, e) => OnToggleAutoUpdateRequested?.Invoke();
        menu.Items.Add(_itemAutoUpdate);

        var itemCheck = new ToolStripMenuItem("Проверить обновления сейчас");
        itemCheck.Click += (s, e) => OnCheckUpdatesRequested?.Invoke();
        menu.Items.Add(itemCheck);

        var itemLog = new ToolStripMenuItem("Открыть журнал событий");
        itemLog.Click += (s, e) => OnOpenLogRequested?.Invoke();
        menu.Items.Add(itemLog);

        menu.Items.Add(new ToolStripSeparator());

        var itemExit = new ToolStripMenuItem("Выход");
        itemExit.Click += (s, e) => OnExitRequested?.Invoke();
        menu.Items.Add(itemExit);

        _notifyIcon.ContextMenuStrip = menu;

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

    public void SetAutoUpdateChecked(bool isChecked)
    {
        if (_isDisposed) return;
        _itemAutoUpdate.Checked = isChecked;
    }

    public void UpdateTooltip(string text)
    {
        if (_isDisposed) return;
        try
        {
            _notifyIcon.Text = text.Length > 63 ? text.Substring(0, 60) + "..." : text;
        }
        catch { }
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        if (_isDisposed) return;
        try
        {
            var tipIcon = isError ? ToolTipIcon.Error : ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(4000, title, message, tipIcon);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
    }
}

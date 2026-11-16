using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ZapretAU.App.Services;

public class TrayIconManager : IDisposable
{
    private const int WM_USER = 0x0400;
    private const int WM_TRAYCALLBACK = WM_USER + 1024;

    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONUP = 0x0202;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;

    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;

    private const int NIIF_INFO = 0x00000001;
    private const int NIIF_WARNING = 0x00000002;
    private const int NIIF_ERROR = 0x00000003;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly Window _window;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isCreated;
    private IntPtr _iconHandle;

    public event Action? OnOpenRequested;
    public event Action? OnCheckUpdatesRequested;
    public event Action? OnSyncIpSetRequested;
    public event Action? OnToggleZapretRequested;
    public event Action? OnExitRequested;

    public TrayIconManager(Window window)
    {
        _window = window;
    }

    public void Initialize()
    {
        _hwnd = new WindowInteropHelper(_window).EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        // Load application embedded icon (resource ID 1 set via <ApplicationIcon>), fallback to IDI_APPLICATION
        var hModule = GetModuleHandle(null);
        _iconHandle = LoadIcon(hModule, (IntPtr)1);
        if (_iconHandle == IntPtr.Zero)
        {
            _iconHandle = LoadIcon(IntPtr.Zero, (IntPtr)32512);
        }

        var nid = CreateNotifyData();
        nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        nid.uCallbackMessage = WM_TRAYCALLBACK;
        nid.hIcon = _iconHandle;
        nid.szTip = "Zapret-AU";

        Shell_NotifyIcon(NIM_ADD, ref nid);
        _isCreated = true;
    }

    public void UpdateTooltip(string text)
    {
        if (!_isCreated) return;
        var nid = CreateNotifyData();
        nid.uFlags = NIF_TIP;
        nid.szTip = text.Length > 120 ? text.Substring(0, 120) : text;
        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        if (!_isCreated) return;
        var nid = CreateNotifyData();
        nid.uFlags = NIF_INFO;
        nid.szInfoTitle = title.Length > 60 ? title.Substring(0, 60) : title;
        nid.szInfo = message.Length > 250 ? message.Substring(0, 250) : message;
        nid.dwInfoFlags = isError ? NIIF_ERROR : NIIF_INFO;
        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    private NOTIFYICONDATA CreateNotifyData()
    {
        return new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAYCALLBACK)
        {
            var eventCode = lParam.ToInt32();
            if (eventCode == WM_LBUTTONDBLCLK || eventCode == WM_LBUTTONUP)
            {
                OnOpenRequested?.Invoke();
                handled = true;
            }
            else if (eventCode == WM_RBUTTONUP)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        SetForegroundWindow(_hwnd);

        var menu = new ContextMenu();

        var itemOpen = new MenuItem { Header = "🖥️ Открыть главное окно", FontWeight = FontWeights.Bold };
        itemOpen.Click += (s, e) => OnOpenRequested?.Invoke();
        menu.Items.Add(itemOpen);

        menu.Items.Add(new Separator());

        var itemCheck = new MenuItem { Header = "🔄 Проверить обновления" };
        itemCheck.Click += (s, e) => OnCheckUpdatesRequested?.Invoke();
        menu.Items.Add(itemCheck);

        var itemSync = new MenuItem { Header = "🌐 Синхронизировать IPSet" };
        itemSync.Click += (s, e) => OnSyncIpSetRequested?.Invoke();
        menu.Items.Add(itemSync);

        var itemToggle = new MenuItem { Header = "⚡ Запустить / остановить Zapret" };
        itemToggle.Click += (s, e) => OnToggleZapretRequested?.Invoke();
        menu.Items.Add(itemToggle);

        menu.Items.Add(new Separator());

        var itemExit = new MenuItem { Header = "❌ Выход" };
        itemExit.Click += (s, e) => OnExitRequested?.Invoke();
        menu.Items.Add(itemExit);

        menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_isCreated)
        {
            var nid = CreateNotifyData();
            Shell_NotifyIcon(NIM_DELETE, ref nid);
            _isCreated = false;
        }

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }
}

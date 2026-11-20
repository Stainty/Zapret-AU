using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZapretAU.Lite.Services;

public static class ThemeManager
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_FRAMECHANGED = 0x0020;

    public static bool IsDarkTheme { get; private set; } = true;

    public static void ApplyTheme(bool isDark)
    {
        IsDarkTheme = isDark;
        if (Application.Current == null) return;
        var res = Application.Current.Resources;

        if (isDark)
        {
            SetBrush(res, "ThemeWindowBackgroundBrush", "#0B0F19");
            SetBrush(res, "ThemeCardBackgroundBrush", "#151E2E");
            SetBrush(res, "ThemeCardBorderBrush", "#26354A");
            SetBrush(res, "ThemeInnerPanelBackgroundBrush", "#0B1120");
            SetBrush(res, "ThemeInnerPanelBorderBrush", "#1E293B");
            SetBrush(res, "ThemeTextPrimaryBrush", "#F8FAFC");
            SetBrush(res, "ThemeTextSecondaryBrush", "#94A3B8");
            SetBrush(res, "ThemeTextMutedBrush", "#64748B");
            SetBrush(res, "ThemeButtonBackgroundBrush", "#1E293B");
            SetBrush(res, "ThemeButtonForegroundBrush", "#F8FAFC");
            SetBrush(res, "ThemeButtonBorderBrush", "#475569");
            SetBrush(res, "ThemeHeaderBadgeBgBrush", "#312E81");
            SetBrush(res, "ThemeHeaderBadgeFgBrush", "#A5B4FC");
            SetBrush(res, "ThemeSuccessColorBrush", "#10B981");
            SetBrush(res, "ThemeWarningColorBrush", "#F59E0B");
            SetBrush(res, "ThemeErrorColorBrush", "#EF4444");

            SetBrush(res, "ThemeScrollBarTrackBrush", "#0B1120");
            SetBrush(res, "ThemeScrollBarThumbBrush", "#334155");
            SetBrush(res, "ThemeScrollBarThumbHoverBrush", "#475569");
            SetBrush(res, "ThemeScrollBarThumbDraggingBrush", "#64748B");

            // Button interactive states (prevents white-on-white text disappearance and disabled white flash)
            SetBrush(res, "ThemeButtonHoverBorderBrush", "#64748B");
            SetColorBrush(res, "ThemeButtonHoverOverlayBrush", Color.FromArgb(30, 255, 255, 255));   // 12% white tint
            SetColorBrush(res, "ThemeButtonPressedOverlayBrush", Color.FromArgb(35, 0, 0, 0));        // 14% dark tint

            res[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1120"));
            res[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
        }
        else
        {
            SetBrush(res, "ThemeWindowBackgroundBrush", "#F8FAFC");
            SetBrush(res, "ThemeCardBackgroundBrush", "#FFFFFF");
            SetBrush(res, "ThemeCardBorderBrush", "#E2E8F0");
            SetBrush(res, "ThemeInnerPanelBackgroundBrush", "#F1F5F9");
            SetBrush(res, "ThemeInnerPanelBorderBrush", "#E2E8F0");
            SetBrush(res, "ThemeTextPrimaryBrush", "#0F172A");
            SetBrush(res, "ThemeTextSecondaryBrush", "#64748B");
            SetBrush(res, "ThemeTextMutedBrush", "#94A3B8");
            SetBrush(res, "ThemeButtonBackgroundBrush", "#FFFFFF");
            SetBrush(res, "ThemeButtonForegroundBrush", "#0F172A");
            SetBrush(res, "ThemeButtonBorderBrush", "#CBD5E1");
            SetBrush(res, "ThemeHeaderBadgeBgBrush", "#E0E7FF");
            SetBrush(res, "ThemeHeaderBadgeFgBrush", "#3730A3");
            SetBrush(res, "ThemeSuccessColorBrush", "#059669");
            SetBrush(res, "ThemeWarningColorBrush", "#D97706");
            SetBrush(res, "ThemeErrorColorBrush", "#DC2626");

            SetBrush(res, "ThemeScrollBarTrackBrush", "#F1F5F9");
            SetBrush(res, "ThemeScrollBarThumbBrush", "#CBD5E1");
            SetBrush(res, "ThemeScrollBarThumbHoverBrush", "#94A3B8");
            SetBrush(res, "ThemeScrollBarThumbDraggingBrush", "#64748B");

            // Button interactive states
            SetBrush(res, "ThemeButtonHoverBorderBrush", "#94A3B8");
            SetColorBrush(res, "ThemeButtonHoverOverlayBrush", Color.FromArgb(12, 0, 0, 0));         // 5% dark tint
            SetColorBrush(res, "ThemeButtonPressedOverlayBrush", Color.FromArgb(25, 0, 0, 0));        // 10% dark tint

            res[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFFFFF"));
            res[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
        }

        foreach (Window window in Application.Current.Windows)
        {
            ApplyWindowFrameTheme(window, isDark);
        }
    }

    public static void ApplyWindowFrameTheme(Window window, bool isDark)
    {
        var helper = new WindowInteropHelper(window);
        var hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero) return;

        int useDarkMode = isDark ? 1 : 0;
        int res = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int));
        if (res != 0)
        {
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDarkMode, sizeof(int));
        }

        try
        {
            int captionColor = isDark ? 0x00190F0B : 0x00FCFAF8; // BGR format
            int textColor = isDark ? 0x00FCFAF8 : 0x002A170F;
            int borderColor = isDark ? 0x004A3526 : 0x00F0E8E2;

            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
        catch { }

        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
    }

    private static void SetBrush(ResourceDictionary res, string key, string hexColor)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor));
        brush.Freeze();
        res[key] = brush;
    }

    private static void SetColorBrush(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }
}

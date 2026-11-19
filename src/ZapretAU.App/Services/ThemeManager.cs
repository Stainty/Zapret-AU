using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZapretAU.App.Services;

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
            // Dark Theme Palette (Modern Deep Slate)
            SetBrush(res, "ThemeWindowBackgroundBrush", "#0B0F19");        // Very dark background
            SetBrush(res, "ThemeCardBackgroundBrush", "#151E2E");          // Card background
            SetBrush(res, "ThemeCardBorderBrush", "#26354A");              // Card border
            SetBrush(res, "ThemeInnerPanelBackgroundBrush", "#0B1120");    // Inner sub-panels
            SetBrush(res, "ThemeInnerPanelBorderBrush", "#1E293B");        // Inner borders
            SetBrush(res, "ThemeTextPrimaryBrush", "#F8FAFC");             // Primary text
            SetBrush(res, "ThemeTextSecondaryBrush", "#94A3B8");           // Secondary / Labels
            SetBrush(res, "ThemeTextMutedBrush", "#64748B");               // Muted text
            SetBrush(res, "ThemeInputBackgroundBrush", "#0B1120");         // ComboBox / TextBox
            SetBrush(res, "ThemeInputForegroundBrush", "#F8FAFC");         // Input text
            SetBrush(res, "ThemeInputBorderBrush", "#334155");             // Input border
            SetBrush(res, "ThemeButtonBackgroundBrush", "#1E293B");        // Neutral button
            SetBrush(res, "ThemeButtonForegroundBrush", "#F8FAFC");        // Button text
            SetBrush(res, "ThemeButtonBorderBrush", "#475569");            // Button border
            SetBrush(res, "ThemeHeaderBadgeBgBrush", "#312E81");           // Version badge bg
            SetBrush(res, "ThemeHeaderBadgeFgBrush", "#A5B4FC");           // Version badge text
            SetBrush(res, "ThemeCodeBackgroundBrush", "#020617");          // Code box bg
            SetBrush(res, "ThemeCodeForegroundBrush", "#CBD5E1");          // Code box text

            // ListBox / ComboBox Items
            SetBrush(res, "ThemeListBoxItemHoverBrush", "#1E293B");        // Subtle slate hover
            SetBrush(res, "ThemeListBoxItemSelectedBrush", "#26354A");     // Slate selection

            // Button interactive states (prevents light-on-light text disappearance on hover)
            SetBrush(res, "ThemeButtonHoverBorderBrush", "#64748B");
            SetColorBrush(res, "ThemeButtonHoverOverlayBrush", Color.FromArgb(30, 255, 255, 255));   // 12% white tint
            SetColorBrush(res, "ThemeButtonPressedOverlayBrush", Color.FromArgb(35, 0, 0, 0));        // 14% dark tint

            // ScrollBars
            SetBrush(res, "ThemeScrollBarTrackBrush", "#0B1120");          // Dark track
            SetBrush(res, "ThemeScrollBarThumbBrush", "#334155");          // Slate-700 thumb
            SetBrush(res, "ThemeScrollBarThumbHoverBrush", "#475569");     // Slate-600 thumb hover
            SetBrush(res, "ThemeScrollBarThumbDraggingBrush", "#64748B");  // Slate-500 dragging

            // System keys overrides for WPF controls/popups
            res[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1120"));
            res[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
            res[SystemColors.HighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#26354A"));
            res[SystemColors.HighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
            res[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E293B"));
            res[SystemColors.InactiveSelectionHighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
        }
        else
        {
            // Light Theme Palette
            SetBrush(res, "ThemeWindowBackgroundBrush", "#F8FAFC");
            SetBrush(res, "ThemeCardBackgroundBrush", "#FFFFFF");
            SetBrush(res, "ThemeCardBorderBrush", "#E2E8F0");
            SetBrush(res, "ThemeInnerPanelBackgroundBrush", "#F8FAFC");
            SetBrush(res, "ThemeInnerPanelBorderBrush", "#E2E8F0");
            SetBrush(res, "ThemeTextPrimaryBrush", "#0F172A");
            SetBrush(res, "ThemeTextSecondaryBrush", "#64748B");
            SetBrush(res, "ThemeTextMutedBrush", "#94A3B8");
            SetBrush(res, "ThemeInputBackgroundBrush", "#FFFFFF");
            SetBrush(res, "ThemeInputForegroundBrush", "#0F172A");
            SetBrush(res, "ThemeInputBorderBrush", "#CBD5E1");
            SetBrush(res, "ThemeButtonBackgroundBrush", "#FFFFFF");
            SetBrush(res, "ThemeButtonForegroundBrush", "#0F172A");
            SetBrush(res, "ThemeButtonBorderBrush", "#CBD5E1");
            SetBrush(res, "ThemeHeaderBadgeBgBrush", "#E0E7FF");
            SetBrush(res, "ThemeHeaderBadgeFgBrush", "#3730A3");
            SetBrush(res, "ThemeCodeBackgroundBrush", "#F8FAFC");
            SetBrush(res, "ThemeCodeForegroundBrush", "#475569");

            // ListBox / ComboBox Items
            SetBrush(res, "ThemeListBoxItemHoverBrush", "#F1F5F9");
            SetBrush(res, "ThemeListBoxItemSelectedBrush", "#E2E8F0");

            // Button interactive states
            SetBrush(res, "ThemeButtonHoverBorderBrush", "#94A3B8");
            SetColorBrush(res, "ThemeButtonHoverOverlayBrush", Color.FromArgb(12, 0, 0, 0));         // 5% dark tint
            SetColorBrush(res, "ThemeButtonPressedOverlayBrush", Color.FromArgb(25, 0, 0, 0));        // 10% dark tint

            // ScrollBars
            SetBrush(res, "ThemeScrollBarTrackBrush", "#F1F5F9");
            SetBrush(res, "ThemeScrollBarThumbBrush", "#CBD5E1");
            SetBrush(res, "ThemeScrollBarThumbHoverBrush", "#94A3B8");
            SetBrush(res, "ThemeScrollBarThumbDraggingBrush", "#64748B");

            // System keys overrides for WPF controls/popups
            res[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFFFFF"));
            res[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            res[SystemColors.HighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E2E8F0"));
            res[SystemColors.HighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            res[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F1F5F9"));
            res[SystemColors.InactiveSelectionHighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
        }

        // Apply dark/light title bar to open windows
        if (Application.Current.Windows != null)
        {
            foreach (Window win in Application.Current.Windows)
            {
                SetWindowDarkMode(win, isDark);
            }
        }
    }

    public static void SetWindowDarkMode(Window? window, bool isDark)
    {
        if (window == null) return;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int useDark = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));

            // Windows 11 caption color (attribute 35), text color (attribute 36) and border color (attribute 34) in 0x00BBGGRR format
            int captionColor = isDark ? 0x00190F0B : 0x00FCFAF8; // #0B0F19 dark / #F8FAFC light
            int textColor = isDark ? 0x00FCFAF8 : 0x002A170F;    // #F8FAFC dark mode text / #0F172A light mode text
            int borderColor = isDark ? 0x004A3526 : 0x00E1D5CB;  // #26354A dark / #CBD5E1 light
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            // Force non-client frame redraw so the title bar changes instantly
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
        }
        catch
        {
            // OS may not support DWM attribute on older builds
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, string hexColor)
    {
        var color = (Color)ColorConverter.ConvertFromString(hexColor);
        res[key] = new SolidColorBrush(color);
    }

    private static void SetColorBrush(ResourceDictionary res, string key, Color color)
    {
        res[key] = new SolidColorBrush(color);
    }
}

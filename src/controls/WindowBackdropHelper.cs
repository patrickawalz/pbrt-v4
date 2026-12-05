// (not in pbrt-v4) WindowBackdropHelper.cs
//
// The system backdrop of a window of Windows 11 (acrylic, mica) through the DWM API, with rounded corners and a title bar that takes the
// backdrop: the window's own background is transparent, and the parts of the window that are to show it have translucent brushes (see
// DockTheme). Where the system has no backdrop (before Windows 11 22H2) the window is given a plain light background.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

using Microsoft.Win32;

namespace controls
{
    public enum BackdropType
    {
        Auto = 0,            // DWMSBT_AUTO
        None = 1,            // DWMSBT_NONE
        MainWindow = 2,      // DWMSBT_MAINWINDOW (Mica)
        TransientWindow = 3, // DWMSBT_TRANSIENTWINDOW (Desktop Acrylic)
        TabbedWindow = 4     // DWMSBT_TABBEDWINDOW (Mica Alt)
    }

    public enum WindowCornerPreference
    {
        Default = 0,    // DWMWCP_DEFAULT
        DoNotRound = 1, // DWMWCP_DONOTROUND
        Round = 2,      // DWMWCP_ROUND
        RoundSmall = 3  // DWMWCP_ROUNDSMALL
    }

    public static class WindowBackdropHelper
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;
        private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

        public static bool IsSystemDarkMode()
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }

        public static bool SetBackdrop(
            Window window,
            BackdropType backdrop,
            bool? useDarkMode = null, // null = auto-detect Windows theme
            Color? tintColor = null,
            double tintOpacity = 0.0)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));

            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            {
                window.Background = DockTheme.PanelSolid;
                return false;
            }

            bool dark = useDarkMode ?? IsSystemDarkMode();
            ApplyTintOverlay(window, backdrop, dark, tintColor, tintOpacity);

            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                window.SourceInitialized += (_, _) => ApplyToHwnd(window, backdrop, dark);
                return true;
            }

            return ApplyToHwnd(window, backdrop, dark);
        }

        /// <summary>
        /// Updates only the tint color and darkness/lightness without resetting the DWM backdrop.
        /// </summary>
        public static void SetTint(Window window, Color tintColor, double tintOpacity)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));

            byte alpha = (byte)(Math.Clamp(tintOpacity, 0.0, 1.0) * 255);
            window.Background = alpha == 0
                ? Brushes.Transparent
                : new SolidColorBrush(Color.FromArgb(alpha, tintColor.R, tintColor.G, tintColor.B));
        }

        public static void SetCornerPreference(Window window, WindowCornerPreference preference)
        {
            RunWhenHwndReady(window, hwnd =>
            {
                int val = (int)preference;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref val, sizeof(int));
            });
        }

        /// <summary>
        /// Sets the 1px DWM window border color. Pass null to reset to default, or Colors.Transparent to hide.
        /// </summary>
        public static void SetBorderColor(Window window, Color? color)
        {
            RunWhenHwndReady(window, hwnd =>
            {
                uint colorRef = color switch
                {
                    null => DWMWA_COLOR_DEFAULT,
                    { A: 0 } => DWMWA_COLOR_NONE,
                    Color c => ToColorRef(c)
                };
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(uint));
            });
        }

        /// <summary>
        /// Customizes the native title bar background and text colors without needing WindowChrome.
        /// </summary>
        public static void SetTitleBarColors(Window window, Color? captionColor, Color? textColor = null)
        {
            RunWhenHwndReady(window, hwnd =>
            {
                uint caption = captionColor switch
                {
                    null => DWMWA_COLOR_DEFAULT,
                    { A: 0 } => DWMWA_COLOR_NONE,
                    Color c => ToColorRef(c)
                };
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(uint));

                uint text = textColor == null ? DWMWA_COLOR_DEFAULT : ToColorRef(textColor.Value);
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(uint));
            });
        }

        private static void RunWhenHwndReady(Window window, Action<IntPtr> action)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;

            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                window.SourceInitialized += (_, _) => action(new WindowInteropHelper(window).Handle);
            else
                action(hwnd);
        }

        private static uint ToColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

        private static void ApplyTintOverlay(Window window, BackdropType backdrop, bool useDarkMode, Color? tintColor, double tintOpacity)
        {
            if (backdrop == BackdropType.None)
            {
                window.Background = useDarkMode ? new SolidColorBrush(Color.FromRgb(32, 32, 32)) : Brushes.White;
                return;
            }

            if (tintOpacity <= 0.0)
            {
                window.Background = Brushes.Transparent;
                return;
            }

            Color baseColor = tintColor ?? (useDarkMode ? Colors.Black : Colors.White);
            SetTint(window, baseColor, tintOpacity);
        }

        private static bool ApplyToHwnd(Window window, BackdropType backdrop, bool useDarkMode)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) return false;

            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;

            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
                target.BackgroundColor = Colors.Transparent;

            MARGINS margins = backdrop == BackdropType.None
                ? default
                : new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int darkMode = useDarkMode ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            int backdropValue = (int)backdrop;
            return DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropValue, sizeof(int)) == 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int cxLeftWidth;
            public int cxRightWidth;
            public int cyTopHeight;
            public int cyBottomHeight;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);
    }
}

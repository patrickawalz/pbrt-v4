// (not in pbrt-v4) SizeGrip.cs
//
// The grip at the bottom right corner of a window's status bar, as Visual Studio draws it: a triangle of small dots. The window is
// sized by taking it (the system's sizing from the bottom right corner), and it is gone while the window is maximized.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace controls
{
    // SizeGrip Definition
    public sealed class SizeGrip : FrameworkElement
    {
        // SizeGrip Public Methods
        public SizeGrip()
        {
            Width = 8;
            Height = 8;
            VerticalAlignment = VerticalAlignment.Bottom;
            HorizontalAlignment = HorizontalAlignment.Right;
            Cursor = Cursors.SizeNWSE;
            Loaded += (object sender, RoutedEventArgs e) =>
            {
                window = Window.GetWindow(this);
                if (window != null)
                {
                    window.StateChanged += OnStateChanged;
                    OnStateChanged(window, EventArgs.Empty);
                }
            };
            Unloaded += (object sender, RoutedEventArgs e) =>
            {
                if (window != null)
                {
                    window.StateChanged -= OnStateChanged;
                }
            };
            MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
            {
                if (window != null)
                {
                    IntPtr handle = new WindowInteropHelper(window).Handle;
                    // (a size from the bottom right corner)
                    SendMessage(handle, WM_SYSCOMMAND, (IntPtr)(SC_SIZE + WMSZ_BOTTOMRIGHT), IntPtr.Zero);
                    e.Handled = true;
                }
            };
        }

        // SizeGrip Protected Methods
        protected override void OnRender(DrawingContext context)
        {
            // (dots in rows that shorten towards the top: the corner of a triangle, the tallest column at the right)
            for (int row = 0; row < 4; ++row)
            {
                for (int column = 0; column + row < 4; ++column)
                {
                    context.DrawEllipse(Dots, null, new Point(ActualWidth - 0.7 - column * 1.8, ActualHeight - 0.7 - row * 1.8), 0.62, 0.62);
                }
            }
        }

        // SizeGrip Private Methods
        private void OnStateChanged(object sender, EventArgs e)
        {
            Visibility = window.WindowState == WindowState.Maximized ? Visibility.Hidden : Visibility.Visible;
        }

        private static readonly Brush Dots = new SolidColorBrush(Color.FromArgb(0x9E, 0x1E, 0x1E, 0x1E));

        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_SIZE = 0xF000;
        private const int WMSZ_BOTTOMRIGHT = 8;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        private Window window;
    }
}

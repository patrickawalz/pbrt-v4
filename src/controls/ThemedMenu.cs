// (not in pbrt-v4) controls/ThemedMenu.cs
//
// The context menus of the panels (the tabs of a group, the title of a floating panel) in the look of the system menu of the window:
// rounded corners, items of the same height with a place for an icon, the colour that lights under the cursor fading in and out as
// the colours of the buttons do, and on Windows 11 the acrylic backdrop of the menus.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace controls
{
    // ThemedMenu Definition
    public static class ThemedMenu
    {
        // ThemedMenu Public Methods
        // A menu that has the look; its entries are made with Entry
        public static ContextMenu Create()
        {
            ContextMenu menu = new ContextMenu();
            menu.Template = (ControlTemplate)XamlReader.Parse(MenuXaml);
            menu.HasDropShadow = false;
            // (nearly clear on the acrylic backdrop; where there is none, the solid ground of the panels)
            menu.Background = DockTheme.Translucent ? new SolidColorBrush(Color.FromArgb(0x08, 0xff, 0xff, 0xff)) : DockTheme.PanelSolid;
            menu.Opened += (object sender, RoutedEventArgs e) => MakeAcrylic((ContextMenu)sender);
            return menu;
        }

        // An entry with the drawing of an icon (a path in a box of 24 by 24) at its left, and the keys that do the same at its right (as
        // text; "" for none). An underscore in the text puts the line under the letter after it, the key of the entry once Alt is held
        public static MenuItem Entry(string header, string icon, string keys, bool enabled, Action action)
        {
            return Entry(header, icon, keys, enabled, action, DockTheme.Text, false);
        }

        // The icon is in the colour that the toolbar button has, solid or as lines
        public static MenuItem Entry(string header, string icon, string keys, bool enabled, Action action, Brush ink, bool filled)
        {
            MenuItem entry = new MenuItem();
            entry.Template = (ControlTemplate)XamlReader.Parse(EntryXaml);
            entry.Header = header;
            entry.InputGestureText = keys ?? "";
            entry.IsEnabled = enabled;
            if (icon != null)
            {
                entry.Icon = Icons.Draw(icon, ink, 16, filled);
            }
            entry.Click += (object sender, RoutedEventArgs e) => action();
            return entry;
        }

        // The line between the groups of entries
        public static Separator Line()
        {
            Separator line = new Separator();
            line.Template = (ControlTemplate)XamlReader.Parse(LineXaml);
            return line;
        }

        // ThemedMenu Private Methods
        // The window of the menu is given the acrylic backdrop and the round corners of the menus of the system (as the system menu of the
        // window has them); where there is no acrylic the menu has a solid ground
        // (also for the flyouts of the tool bar, which are popups of their own)
        public static void MakeAcrylic(Visual menu)
        {
            MakeAcrylic(menu, false);
        }

        // With shadow the window is also given the shadow of the system: a window that is not a menu (a popup) has none of its own, and a margin of one pixel of
        // the frame of the window into its client area is what has the system draw it
        public static void MakeAcrylic(Visual menu, bool shadow)
        {
            if (!DockTheme.Translucent)
            {
                return;
            }
            HwndSource source = PresentationSource.FromVisual(menu) as HwndSource;
            if (source == null)
            {
                return;
            }
            IntPtr window = source.Handle;
            // (the backdrop shows only where the window is clear)
            if (source.CompositionTarget != null)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
            ACCENT_POLICY accent = new ACCENT_POLICY();
            accent.AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND;
            // (the tint is a number that has alpha, blue, green and red: the light grey of the panels, as for the system menu)
            accent.GradientColor = 0xB0F3F3F3u;
            IntPtr data = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ACCENT_POLICY)));
            Marshal.StructureToPtr(accent, data, false);
            WINDOWCOMPOSITIONATTRIBDATA attribute = new WINDOWCOMPOSITIONATTRIBDATA();
            attribute.Attribute = WCA_ACCENT_POLICY;
            attribute.Data = data;
            attribute.SizeOfData = Marshal.SizeOf(typeof(ACCENT_POLICY));
            SetWindowCompositionAttribute(window, ref attribute);
            Marshal.FreeHGlobal(data);
            int round = 2;
            DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            if (shadow)
            {
                MARGINS margins = new MARGINS();
                margins.Left = 1;
                margins.Right = 1;
                margins.Top = 1;
                margins.Bottom = 1;
                DwmExtendFrameIntoClientArea(window, ref margins);
            }
        }

        // ThemedMenu Private Members
        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        [StructLayout(LayoutKind.Sequential)]
        private struct ACCENT_POLICY
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWCOMPOSITIONATTRIBDATA
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr window, ref WINDOWCOMPOSITIONATTRIBDATA data);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref MARGINS margins);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // The menu: a box with round corners that has the items, with the room round them that the system menu has
        private const string MenuXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ContextMenu'>" +
            "<Border CornerRadius='8' BorderThickness='1' BorderBrush='#26000000' Background='{TemplateBinding Background}' Padding='0,4,0,4' MinWidth='190' SnapsToDevicePixels='True'>" +
            "<StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>" +
            "</Border></ControlTemplate>";

        private const string LineXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Separator'>" +
            "<Border Height='1' Margin='12,4,12,4' Background='#D0D0D7'/></ControlTemplate>";

        // An item: the height of those of the system menu, a place for the icon, the text, and a light under the cursor with round corners
        // that fades in (quickly) and out (a little slower)
        private const string EntryXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>" +
            "<Border x:Name='box' Height='32' Margin='4,1,4,1' CornerRadius='4' SnapsToDevicePixels='True' Background='Transparent'>" +
            "<Border.Background><SolidColorBrush Color='#00C9DEF5'/></Border.Background>" +
            "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width='40'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
            "<ContentPresenter ContentSource='Icon' HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
            "<ContentPresenter Grid.Column='1' ContentSource='Header' VerticalAlignment='Center' RecognizesAccessKey='True' TextElement.FontSize='13' TextElement.Foreground='#1E1E1E'/>" +
            "<Border x:Name='cap' Grid.Column='2' Margin='24,0,12,0' Padding='5,0,5,0' Height='18' VerticalAlignment='Center' CornerRadius='3' BorderThickness='1' BorderBrush='#D0D0D7' Background='#FAFAFA'>" +
            "<TextBlock Text='{TemplateBinding InputGestureText}' VerticalAlignment='Center' FontSize='11' Foreground='#5A5A5A'/></Border>" +
            "</Grid></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsHighlighted' Value='True'>" +
            "<Trigger.EnterActions><BeginStoryboard><Storyboard>" +
            "<ColorAnimation Storyboard.TargetName='box' Storyboard.TargetProperty='Background.Color' To='#FFC9DEF5' Duration='0:0:0.09'><ColorAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></ColorAnimation.EasingFunction></ColorAnimation>" +
            "</Storyboard></BeginStoryboard></Trigger.EnterActions>" +
            "<Trigger.ExitActions><BeginStoryboard><Storyboard>" +
            "<ColorAnimation Storyboard.TargetName='box' Storyboard.TargetProperty='Background.Color' To='#00C9DEF5' Duration='0:0:0.17'><ColorAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></ColorAnimation.EasingFunction></ColorAnimation>" +
            "</Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger>" +
            "<Trigger Property='InputGestureText' Value=''><Setter TargetName='cap' Property='Visibility' Value='Collapsed'/></Trigger>" +
            "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='box' Property='Opacity' Value='0.4'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>";
    }
}

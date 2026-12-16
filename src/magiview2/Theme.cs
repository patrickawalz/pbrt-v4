// (not in pbrt-v4) magiview2/Theme.cs
//
// The look of the program: the colours, the type and the sizes of Windows 11 (Fluent) in its dark and light themes, the theme being the
// one that the system is in. Everything the program draws takes its brushes from here, so that one change is a change of all of it.
// The colours are those of the mockup (BG, PANEL, CARD, CARD2, the strokes, the three greys of text and the accent).

using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace magiview2
{
    // Theme Definition
    public static class Theme
    {
        public static bool Dark = true;

        public static Brush Background;
        public static Brush Panel;
        public static Brush Card;
        public static Brush CardRaised;
        public static Brush CardHover;
        public static Brush Stroke;
        public static Brush StrokeStrong;
        public static Brush Text;
        public static Brush TextSecondary;
        public static Brush TextTertiary;
        public static Brush Accent;
        public static Brush AccentText;
        public static Brush AccentSoft;
        public static Brush Ok;
        public static Brush Warning;
        public static Brush Danger;
        public static Brush OkSoft;
        public static Brush Viewport;
        public static Brush Transparent = Brushes.Transparent;

        public static Color AccentColor;
        public static Color OkColor;
        public static Color BackgroundColor;
        public static Color PanelColor;

        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily FontDisplay = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        public const double ControlHeight = 32;
        public const double CardRadius = 8;
        public const double ControlRadius = 4;
        public const double TextSize = 12;
        public const double SmallSize = 11;
        public const double TitleSize = 13;

        public static event EventHandler Changed;

        // Reads the theme of the system and makes the brushes
        public static void Load()
        {
            Dark = !SystemUsesLightApps();
            Make();
            SystemEvents.UserPreferenceChanged += (object sender, UserPreferenceChangedEventArgs e) =>
            {
                bool dark = !SystemUsesLightApps();
                if (dark != Dark)
                {
                    Dark = dark;
                    Make();
                    if (Changed != null)
                    {
                        Changed(null, EventArgs.Empty);
                    }
                }
            };
        }

        public static bool SystemUsesLightApps()
        {
            try
            {
                object value = Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "AppsUseLightTheme", 0);
                return value is int && (int)value != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static Brush Solid(byte r, byte g, byte b, byte a = 255)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        public static Brush WithAlpha(Color color, byte alpha)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }

        public static Pen MakePen(Brush brush, double thickness)
        {
            Pen pen = new Pen(brush, thickness);
            pen.Freeze();
            return pen;
        }

        private static void Make()
        {
            if (Dark)
            {
                BackgroundColor = Color.FromRgb(0x1c, 0x1c, 0x1c);
                PanelColor = Color.FromRgb(0x26, 0x26, 0x26);
                Background = Solid(0x1c, 0x1c, 0x1c);
                Panel = Solid(0x26, 0x26, 0x26);
                Card = Solid(0x2d, 0x2d, 0x2d);
                CardRaised = Solid(0x38, 0x38, 0x38);
                CardHover = Solid(0x3d, 0x3d, 0x3d);
                Stroke = Solid(255, 255, 255, 23);
                StrokeStrong = Solid(255, 255, 255, 46);
                Text = Solid(255, 255, 255);
                TextSecondary = Solid(0xd2, 0xd2, 0xd2);
                TextTertiary = Solid(0xa3, 0xa3, 0xa3);
                AccentColor = Color.FromRgb(0x60, 0xcd, 0xff);
                AccentText = Solid(0x00, 0x13, 0x20);
                OkColor = Color.FromRgb(0x6c, 0xcb, 0x5f);
                Warning = Solid(0xfc, 0xe1, 0x00);
                Danger = Solid(0xff, 0x99, 0xa4);
                Viewport = Solid(0x14, 0x14, 0x14);
            }
            else
            {
                BackgroundColor = Color.FromRgb(0xf3, 0xf3, 0xf3);
                PanelColor = Color.FromRgb(0xf9, 0xf9, 0xf9);
                Background = Solid(0xf3, 0xf3, 0xf3);
                Panel = Solid(0xf9, 0xf9, 0xf9);
                Card = Solid(0xff, 0xff, 0xff);
                CardRaised = Solid(0xf6, 0xf6, 0xf6);
                CardHover = Solid(0xee, 0xee, 0xee);
                Stroke = Solid(0, 0, 0, 20);
                StrokeStrong = Solid(0, 0, 0, 40);
                Text = Solid(0x1b, 0x1b, 0x1b);
                TextSecondary = Solid(0x3a, 0x3a, 0x3a);
                TextTertiary = Solid(0x60, 0x60, 0x60);
                AccentColor = Color.FromRgb(0x00, 0x5f, 0xb8);
                AccentText = Solid(255, 255, 255);
                OkColor = Color.FromRgb(0x0f, 0x7b, 0x0f);
                Warning = Solid(0x9d, 0x5d, 0x00);
                Danger = Solid(0xc4, 0x2b, 0x1c);
                Viewport = Solid(0xe6, 0xe6, 0xe6);
            }
            Accent = Solid(AccentColor.R, AccentColor.G, AccentColor.B);
            AccentSoft = WithAlpha(AccentColor, 40);
            Ok = Solid(OkColor.R, OkColor.G, OkColor.B);
            OkSoft = WithAlpha(OkColor, 34);
        }
    }
}

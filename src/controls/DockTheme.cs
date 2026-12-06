// (not in pbrt-v4) DockTheme.cs
//
// The colours of the docked and floating panels: a light theme in the manner of the light themes of Adobe Photoshop and Visual Studio
// (light grey panels, a strip of tabs a shade darker, the selected tab as light as its panel with a line of the accent colour above it, a
// thin accent border around a floating window).

using System;
using System.Windows;
using System.Windows.Media;

namespace controls
{
    // DockTheme Definition
    public static class DockTheme
    {
        // Whether the panels are translucent, to show the acrylic backdrop of the window (Windows 11 22H2 and later; see
        // WindowBackdropHelper). Elsewhere they are solid
        public static readonly bool Translucent = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        // The body of a panel, and the tab that is selected
        public static readonly Brush Panel = Make(Translucent ? (byte)0xb4 : (byte)0xff, 0xf3, 0xf3, 0xf3);
        // The same, solid (what is shown over the film)
        public static readonly Brush PanelSolid = Make(0xf3, 0xf3, 0xf3);
        // The strip of tabs of a group, and the tabs that are not selected
        public static readonly Brush Strip = Make(Translucent ? (byte)0x8c : (byte)0xff, 0xee, 0xee, 0xf2);
        // (laid over the strip it adds up to the colour of the body below it, so the selected tab joins the body)
        public static readonly Brush TabSelected = Make(Translucent ? (byte)0x58 : (byte)0xff, 0xf8, 0xf8, 0xf8);
        // (a tab of the title bar under the cursor)
        public static readonly Brush TabHover = Make(0x28, 0x00, 0x00, 0x00);
        public static readonly Brush TabIdle = Brushes.Transparent;
        // The text of a panel, and its secondary text
        public static readonly Brush Text = Make(0x1e, 0x1e, 0x1e);
        public static readonly Brush TextDim = Make(0x5a, 0x5a, 0x5a);
        // The accent: the line over the selected tab and the border of a floating window
        public static readonly Brush Accent = Make(0x00, 0x78, 0xd4);
        // The lines between the groups and between the areas and the film
        // The ground of the image: a soft light that falls off to the edges, with the backdrop of the window showing through
        public static readonly Brush FilmGround = MakeGround();
        // The bars of the window (the toolbar, the status bar) and the dividers between the panels and the film: one colour, translucent
        public static readonly Brush Bar = Make(Translucent ? (byte)0x8c : (byte)0xff, 0xee, 0xee, 0xf2);
        public static readonly Brush Splitter = Bar;
        // The bars that come over the film (the tools and the zoom bar)
        public static readonly Brush Floating = Make(Translucent ? (byte)0xb8 : (byte)0xff, 0xf3, 0xf3, 0xf3);
        // What the film is shown on
        public static readonly Brush Canvas = Make(0xbe, 0xbe, 0xbe);
        // A button of the strips and toolbars under the cursor, and one that is on
        public static readonly Brush Hover = Make(0xd6, 0xd6, 0xdc);
        // The small buttons of the panels and over the film: the blues of the buttons of the toolbar, the same under the cursor and when
        // pressed
        public static readonly Brush ButtonHover = Make(0xc9, 0xde, 0xf5);
        public static readonly Brush ButtonPressed = Make(0xa8, 0xcc, 0xf0);
        public static readonly Brush Checked = Make(0xc9, 0xe0, 0xf5);
        // The card of a light group, and its line
        public static readonly Brush Card = Make(Translucent ? (byte)0xc8 : (byte)0xff, 0xff, 0xff, 0xff);
        public static readonly Brush CardLine = Make(0xd0, 0xd0, 0xd7);
        // The place a dragged panel would go to
        public static readonly Brush DropFill = new SolidColorBrush(Color.FromArgb(70, 0x00, 0x78, 0xd4));
        public static readonly Brush DropStroke = Make(0x00, 0x78, 0xd4);

        private static Brush Make(byte r, byte g, byte b)
        {
            return Make(0xff, r, g, b);
        }

        private static Brush Make(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        static DockTheme()
        {
            DropFill.Freeze();
        }

        private static Brush MakeGround()
        {
            RadialGradientBrush brush = new RadialGradientBrush();
            brush.Center = new Point(0.5, 0.45);
            brush.GradientOrigin = new Point(0.5, 0.35);
            brush.RadiusX = 0.85;
            brush.RadiusY = 0.85;
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0xff, 0xff, 0xff), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x40, 0xc8, 0xcc, 0xd6), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0x70, 0x78, 0x88), 1));
            brush.Freeze();
            return brush;
        }
    }
}

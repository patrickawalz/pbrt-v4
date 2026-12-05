// (not in pbrt-v4) DockTheme.cs
//
// The colours of the docked and floating panels: a light theme in the manner of the light themes of Adobe Photoshop and Visual Studio
// (light grey panels, a strip of tabs a shade darker, the selected tab as light as its panel with a line of the accent colour above it, a
// thin accent border around a floating window).

using System.Windows.Media;

namespace controls
{
    // DockTheme Definition
    public static class DockTheme
    {
        // The body of a panel, and the tab that is selected
        public static readonly Brush Panel = Make(0xf3, 0xf3, 0xf3);
        // The strip of tabs of a group, and the tabs that are not selected
        public static readonly Brush Strip = Make(0xee, 0xee, 0xf2);
        public static readonly Brush TabIdle = Make(0xee, 0xee, 0xf2);
        // The text of a panel, and its secondary text
        public static readonly Brush Text = Make(0x1e, 0x1e, 0x1e);
        public static readonly Brush TextDim = Make(0x5a, 0x5a, 0x5a);
        // The accent: the line over the selected tab and the border of a floating window
        public static readonly Brush Accent = Make(0x00, 0x78, 0xd4);
        // The lines between the groups and between the areas and the film
        public static readonly Brush Splitter = Make(0xcc, 0xce, 0xdb);
        // What the film is shown on
        public static readonly Brush Canvas = Make(0xbe, 0xbe, 0xbe);
        // A button of the strips and toolbars under the cursor, and one that is on
        public static readonly Brush Hover = Make(0xd6, 0xd6, 0xdc);
        public static readonly Brush Checked = Make(0xc9, 0xe0, 0xf5);
        // The card of a light group, and its line
        public static readonly Brush Card = Make(0xff, 0xff, 0xff);
        public static readonly Brush CardLine = Make(0xd0, 0xd0, 0xd7);
        // The place a dragged panel would go to
        public static readonly Brush DropFill = new SolidColorBrush(Color.FromArgb(70, 0x00, 0x78, 0xd4));
        public static readonly Brush DropStroke = Make(0x00, 0x78, 0xd4);

        private static Brush Make(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        static DockTheme()
        {
            DropFill.Freeze();
        }
    }
}

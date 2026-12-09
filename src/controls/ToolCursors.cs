// (not in pbrt-v4) ToolCursors.cs
//
// The cursors of the tools that the system has none for: drawn here and made into a cursor of the system with a hot spot, so that they are sharp and
// have a light edge that shows on dark and on light films.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace controls
{
    // ToolCursors Definition
    public static class ToolCursors
    {
        // ToolCursors Public Methods
        // The paint bucket, tipped to pour at the lower left; the hot spot is the drop that falls from it, as in Photoshop
        public static Cursor Bucket
        {
            get
            {
                if (bucket == null)
                {
                    bucket = Make(BucketPath, true, 3.5, 19.6, true);
                }
                return bucket;
            }
        }

        // The magic wand, with its sparkles at the upper right; the hot spot is where the wand ends under them
        public static Cursor Wand
        {
            get
            {
                return WandWith(SelectionCombine.Replace);
            }
        }

        // The wand with the sign of how the selection will join the one there is, at its lower right: a plus (add), a minus (subtract) or a cross (intersect),
        // as in Photoshop; none for a new selection
        public static Cursor WandWith(SelectionCombine combine)
        {
            int at = (int)combine;
            if (wands[at] == null)
            {
                wands[at] = Make(WandPath + Badge(combine), false, 13.5, 10.5, false);
            }
            return wands[at];
        }

        // Whether the cursor is one of the selection cursors (the wand and the cross, with or without a sign)
        public static bool IsSelection(Cursor cursor)
        {
            return cursor != null && (Array.IndexOf(wands, cursor) >= 0 || Array.IndexOf(crosses, cursor) >= 0);
        }

        // The cross of the selections (the marquee, the ellipse, the lasso), with the same signs; the hot spot is the middle of the cross
        public static Cursor CrossWith(SelectionCombine combine)
        {
            int at = (int)combine;
            if (crosses[at] == null)
            {
                crosses[at] = Make(CrossPath + Badge(combine), false, 12, 12, false);
            }
            return crosses[at];
        }

        // The magnifier of the zoom tool with a plus (zoom in) and with a minus (zoom out, while Alt is held); the hot spot is the middle of the lens
        public static Cursor ZoomIn
        {
            get
            {
                if (zoomIn == null)
                {
                    zoomIn = Make(LensPath + " M7,10 H13 M10,7 V13", false, 10, 10, false);
                }
                return zoomIn;
            }
        }

        public static Cursor ZoomOut
        {
            get
            {
                if (zoomOut == null)
                {
                    zoomOut = Make(LensPath + " M7,10 H13", false, 10, 10, false);
                }
                return zoomOut;
            }
        }

        // ToolCursors Private Methods
        // The size of the canvas of a cursor: what the system gives its own cursors (SM_CXCURSOR, 32 at 100% of the scale of the display, and the same
        // share of it where the display is scaled), and more where the person has chosen a larger pointer in the settings of accessibility (which keep their
        // base size in the registry as 32 for the smallest). A cursor that is made here is not scaled by the system, so it is sized as the system's would be
        private static int CursorSize()
        {
            int size = 32;
            try
            {
                size = GetSystemMetricsForDpi(SM_CXCURSOR, GetDpiForSystem());
            }
            catch (EntryPointNotFoundException)
            {
                size = GetSystemMetrics(SM_CXCURSOR);
            }
            try
            {
                object baseSize = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", 32);
                if (baseSize is int && (int)baseSize > 32)
                {
                    size = (int)Math.Round(size * Math.Min(8.0, (int)baseSize / 32.0));
                }
            }
            catch (Exception)
            {
            }
            return Math.Max(32, size);
        }

        // A cursor from a line drawing in a box of 24 by 24 (flipped across if mirror is set), with a white edge round a black line; the hot spot is a
        // point of the box
        private static Cursor Make(string path, bool mirror, double hotX, double hotY, bool fill)
        {
            int size = CursorSize();
            // (the drawing fills 9 tenths of the canvas, as the drawings of the cursors of the system leave a margin round them)
            double unit = size * 0.9 / 24.0, margin = size * 0.05;
            Geometry geometry = Geometry.Parse(path);
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                Matrix matrix = mirror ? new Matrix(-unit, 0, 0, unit, size - margin, margin) : new Matrix(unit, 0, 0, unit, margin, margin);
                context.PushTransform(new MatrixTransform(matrix));
                Pen halo = new Pen(Brushes.White, 3.4);
                halo.LineJoin = PenLineJoin.Round;
                halo.StartLineCap = PenLineCap.Round;
                halo.EndLineCap = PenLineCap.Round;
                Pen ink = new Pen(Brushes.Black, 1.6);
                ink.LineJoin = PenLineJoin.Round;
                ink.StartLineCap = PenLineCap.Round;
                ink.EndLineCap = PenLineCap.Round;
                context.DrawGeometry(fill ? Brushes.White : null, halo, geometry);
                context.DrawGeometry(fill ? Brushes.Black : null, ink, geometry);
                context.Pop();
            }
            RenderTargetBitmap bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] pixels = new byte[size * size * 4];
            bitmap.CopyPixels(pixels, size * 4, 0);

            IntPtr color = CreateBitmap(size, size, 1, 32, pixels);
            IntPtr mask = CreateBitmap(size, size, 1, 1, new byte[(size + 15) / 16 * 2 * size]);
            ICONINFO info = new ICONINFO();
            info.IsIcon = false;
            info.HotspotX = (int)Math.Round(margin + (mirror ? 24 - hotX : hotX) * unit);
            info.HotspotY = (int)Math.Round(margin + hotY * unit);
            info.Mask = mask;
            info.Color = color;
            IntPtr icon = CreateIconIndirect(ref info);
            DeleteObject(color);
            DeleteObject(mask);
            if (icon == IntPtr.Zero)
            {
                return Cursors.Cross;
            }
            return CursorInteropHelper.Create(new IconHandle(icon));
        }

        // ToolCursors Private Members
        private static Cursor bucket, zoomIn, zoomOut;
        private static readonly Cursor[] wands = new Cursor[4], crosses = new Cursor[4];

        // (the arms of the cross have a gap where they meet, so that what is under the hot spot is seen)
        private const string CrossPath = "M12,3 V9.5 M12,14.5 V21 M3,12 H9.5 M14.5,12 H21";

        private static string Badge(SelectionCombine combine)
        {
            return combine == SelectionCombine.Add ? " M17.5,19 H22.5 M20,16.5 V21.5" :
                combine == SelectionCombine.Subtract ? " M17.5,19 H22.5" :
                combine == SelectionCombine.Intersect ? " M17.5,16.5 L22.5,21.5 M22.5,16.5 L17.5,21.5" : "";
        }

        private const string LensPath = "M16.5,10 A6.5,6.5 0 1 1 3.5,10 A6.5,6.5 0 1 1 16.5,10 Z M15,15 L21,21";

        private const string WandPath = "M4,20 L13.5,10.5 M15,3.5 V7.5 M13,5.5 H17 M19.5,10 V13 M18,11.5 H21 M8.5,4 V6.5 M7.25,5.25 H9.75 M12.5,9.5 L14.5,11.5";

        // (the bucket of the toolbar with the drop at the lower right; the cursor is its mirror image, with the drop at the lower left; the bucket is filled
        // white so that the cursor is not see-through)
        private const string BucketPath = "M4.5,11.5 L11.5,18.5 L18.5,11.5 L11.5,4.5 Z M4.5,11.5 L11.5,4.5 M6.5,9.5 C5.5,5.5 9,2.5 13.5,4 M20.5,14.5 C21.7,16 22.3,16.9 22.3,17.6 A1.8,1.8 0 0 1 18.7,17.6 C18.7,16.9 19.3,16 20.5,14.5 Z";

        private sealed class IconHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public IconHandle(IntPtr handle) : base(true)
            {
                SetHandle(handle);
            }

            protected override bool ReleaseHandle()
            {
                return DestroyIcon(handle);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool IsIcon;
            public int HotspotX;
            public int HotspotY;
            public IntPtr Mask;
            public IntPtr Color;
        }

        private const int SM_CXCURSOR = 13;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern IntPtr CreateIconIndirect(ref ICONINFO info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] bits);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr handle);
    }
}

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
                    bucket = Make(BucketPath, true, 3, 28);
                }
                return bucket;
            }
        }

        // ToolCursors Private Methods
        // A cursor of 32 by 32 from a line drawing in a box of 24 by 24 (flipped across if mirror is set), with a white edge round a black line
        private static Cursor Make(string path, bool mirror, int hotX, int hotY)
        {
            const int Size = 32;
            Geometry geometry = Geometry.Parse(path);
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                Matrix matrix = mirror ? new Matrix(-Size / 24.0, 0, 0, Size / 24.0, Size, 0) : new Matrix(Size / 24.0, 0, 0, Size / 24.0, 0, 0);
                context.PushTransform(new MatrixTransform(matrix));
                Pen halo = new Pen(Brushes.White, 3.0 * 24.0 / Size);
                halo.LineJoin = PenLineJoin.Round;
                halo.StartLineCap = PenLineCap.Round;
                halo.EndLineCap = PenLineCap.Round;
                Pen ink = new Pen(Brushes.Black, 1.4 * 24.0 / Size);
                ink.LineJoin = PenLineJoin.Round;
                ink.StartLineCap = PenLineCap.Round;
                ink.EndLineCap = PenLineCap.Round;
                context.DrawGeometry(Brushes.White, halo, geometry);
                context.DrawGeometry(Brushes.Black, ink, geometry);
                context.Pop();
            }
            RenderTargetBitmap bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] pixels = new byte[Size * Size * 4];
            bitmap.CopyPixels(pixels, Size * 4, 0);

            IntPtr color = CreateBitmap(Size, Size, 1, 32, pixels);
            IntPtr mask = CreateBitmap(Size, Size, 1, 1, new byte[Size * Size / 8]);
            ICONINFO info = new ICONINFO();
            info.IsIcon = false;
            info.HotspotX = hotX;
            info.HotspotY = hotY;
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
        private static Cursor bucket;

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

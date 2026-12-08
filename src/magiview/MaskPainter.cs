// (not in pbrt-v4) MaskPainter.cs
//
// The importance mask of a scene as the viewer has it: a byte for every pixel of the image (0 black, no extra samples wanted, 255 white, the
// most), painted with a round brush, filled in a rectangle, or cleared. The pixels that changed since the last call of TakeChanges are
// kept as a rectangle, which is what goes to the render (SharedRender.WriteMask) and to the picture of the overlay.

using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace magiview
{
    // MaskPainter Definition
    public sealed class MaskPainter
    {
        // MaskPainter Public Methods
        public MaskPainter(int width, int height)
        {
            Width = width;
            Height = height;
            Pixels = new byte[width * height];
            SelectionActive = false;
            changedLeft = int.MaxValue;
            changedTop = int.MaxValue;
            changedRight = -1;
            changedBottom = -1;
        }

        public int Width { get; private set; }

        public int Height { get; private set; }

        public byte[] Pixels { get; private set; }

        // The rectangle that limits the painting (none: the whole image)
        public bool SelectionActive { get; private set; }

        public Int32Rect Selection { get; private set; }

        // Whether anything has been painted: until then the render does not read the mask
        public bool IsPainted { get; private set; }

        public void Select(Rect imageRect)
        {
            if (imageRect.IsEmpty)
            {
                SelectionActive = false;
                return;
            }
            int left = Math.Max(0, (int)Math.Floor(imageRect.Left));
            int top = Math.Max(0, (int)Math.Floor(imageRect.Top));
            int right = Math.Min(Width, (int)Math.Ceiling(imageRect.Right));
            int bottom = Math.Min(Height, (int)Math.Ceiling(imageRect.Bottom));
            if (right <= left || bottom <= top)
            {
                SelectionActive = false;
                return;
            }
            Selection = new Int32Rect(left, top, right - left, bottom - top);
            SelectionActive = true;
        }

        // A stroke from the last point to this one, stamps a quarter of a radius apart: value 0 to 1 is what the brush paints toward (0 erases),
        // hardness 0 to 1 how far from the centre the stamp stays whole
        public void Stroke(Point start, Point end, bool first, double radius, double value, double hardness)
        {
            double distance = Math.Sqrt((end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y));
            double spacing = Math.Max(1, radius * 0.25);
            int steps = first ? 0 : (int)Math.Ceiling(distance / spacing);
            if (first)
            {
                Stamp(end.X, end.Y, radius, value, hardness);
                return;
            }
            for (int i = 1; i <= steps; ++i)
            {
                double t = (double)i / steps;
                Stamp(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t, radius, value, hardness);
            }
        }

        // Every pixel of the selection (or of the image) is set to the value
        public void Fill(double value)
        {
            Int32Rect area = SelectionActive ? Selection : new Int32Rect(0, 0, Width, Height);
            byte target = (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
            for (int y = area.Y; y < area.Y + area.Height; ++y)
            {
                for (int x = area.X; x < area.X + area.Width; ++x)
                {
                    Pixels[y * Width + x] = target;
                }
            }
            Mark(area.X, area.Y, area.X + area.Width - 1, area.Y + area.Height - 1);
            IsPainted = true;
        }

        // The whole image is black again (the selection does not limit this)
        public void Clear()
        {
            Array.Clear(Pixels, 0, Pixels.Length);
            Mark(0, 0, Width - 1, Height - 1);
            IsPainted = true;
        }

        // The pixels that changed since the last call as a rectangle with their values, or false if none did
        public bool TakeChanges(out int x, out int y, out int width, out int height, out byte[] block)
        {
            x = changedLeft;
            y = changedTop;
            width = changedRight - changedLeft + 1;
            height = changedBottom - changedTop + 1;
            block = null;
            if (changedRight < 0)
            {
                return false;
            }
            block = new byte[width * height];
            for (int row = 0; row < height; ++row)
            {
                Array.Copy(Pixels, (y + row) * Width + x, block, row * width, width);
            }
            changedLeft = int.MaxValue;
            changedTop = int.MaxValue;
            changedRight = -1;
            changedBottom = -1;
            return true;
        }

        // The overlay: red, as opaque as the mask is white (BGRA, premultiplied), written into the rectangle of the bitmap
        public void DrawOverlay(WriteableBitmap bitmap, int x, int y, int width, int height, double opacity)
        {
            byte[] bgra = new byte[4 * width * height];
            for (int row = 0; row < height; ++row)
            {
                for (int column = 0; column < width; ++column)
                {
                    double alpha = Pixels[(y + row) * Width + x + column] / 255.0 * opacity;
                    int at = 4 * (row * width + column);
                    bgra[at] = (byte)Math.Round(40 * alpha);
                    bgra[at + 1] = (byte)Math.Round(40 * alpha);
                    bgra[at + 2] = (byte)Math.Round(255 * alpha);
                    bgra[at + 3] = (byte)Math.Round(255 * alpha);
                }
            }
            bitmap.WritePixels(new Int32Rect(x, y, width, height), bgra, 4 * width, 0);
        }

        // MaskPainter Private Methods
        private void Stamp(double centerX, double centerY, double radius, double value, double hardness)
        {
            int left = Math.Max(0, (int)Math.Floor(centerX - radius));
            int right = Math.Min(Width - 1, (int)Math.Ceiling(centerX + radius));
            int top = Math.Max(0, (int)Math.Floor(centerY - radius));
            int bottom = Math.Min(Height - 1, (int)Math.Ceiling(centerY + radius));
            if (SelectionActive)
            {
                left = Math.Max(left, Selection.X);
                right = Math.Min(right, Selection.X + Selection.Width - 1);
                top = Math.Max(top, Selection.Y);
                bottom = Math.Min(bottom, Selection.Y + Selection.Height - 1);
            }
            if (right < left || bottom < top)
            {
                return;
            }
            double target = Math.Clamp(value, 0, 1) * 255;
            for (int y = top; y <= bottom; ++y)
            {
                for (int x = left; x <= right; ++x)
                {
                    double distance = Math.Sqrt((x + 0.5 - centerX) * (x + 0.5 - centerX) + (y + 0.5 - centerY) * (y + 0.5 - centerY)) / radius;
                    if (distance >= 1)
                    {
                        continue;
                    }
                    // Whole up to the hardness, then falling smoothly to the edge
                    double flow = distance <= hardness ? 1 : 1 - (distance - hardness) / Math.Max(1e-6, 1 - hardness);
                    flow = flow * flow * (3 - 2 * flow);
                    int at = y * Width + x;
                    double now = Pixels[at];
                    Pixels[at] = (byte)Math.Round(now + (target - now) * flow);
                }
            }
            Mark(left, top, right, bottom);
            IsPainted = true;
        }

        private void Mark(int left, int top, int right, int bottom)
        {
            changedLeft = Math.Min(changedLeft, left);
            changedTop = Math.Min(changedTop, top);
            changedRight = Math.Max(changedRight, right);
            changedBottom = Math.Max(changedBottom, bottom);
        }

        // MaskPainter Private Members
        private int changedLeft, changedTop, changedRight, changedBottom;
    }
}

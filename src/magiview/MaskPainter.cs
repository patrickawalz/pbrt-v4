// (not in pbrt-v4) MaskPainter.cs
//
// The importance mask of a scene as the viewer has it: a byte for every pixel of the image (0 black, no extra samples wanted, 255 white, the
// most), painted with a round brush, filled in the selection (a shape of the pixels, as the selections of Photoshop are), or cleared. The pixels that changed since the last call of TakeChanges are
// kept as a rectangle, which is what goes to the render (SharedRender.WriteMask) and to the picture of the overlay.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using controls;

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
            changedLeft = int.MaxValue;
            changedTop = int.MaxValue;
            changedRight = -1;
            changedBottom = -1;
        }

        public int Width { get; private set; }

        public int Height { get; private set; }

        public byte[] Pixels { get; private set; }

        // The selection that limits the painting (none: the whole image), and the rectangle that holds it
        public bool SelectionActive
        {
            get { return selected != null; }
        }

        public Int32Rect Selection { get; private set; }

        // Whether anything has been painted: until then the render does not read the mask
        public bool IsPainted { get; private set; }

        // Whether the pixel of the image at the point is selected
        public bool Contains(Point imagePoint)
        {
            int x = (int)Math.Floor(imagePoint.X), y = (int)Math.Floor(imagePoint.Y);
            return selected != null && x >= 0 && y >= 0 && x < Width && y < Height && selected[y * Width + x] != 0;
        }

        // A new shape joins the selection. No points is a click, which takes the selection away (but not with Shift or Alt held)
        public void Select(SelectionShape shape, Point[] points, SelectionCombine combine)
        {
            if (points == null || points.Length == 0)
            {
                if (combine == SelectionCombine.Replace)
                {
                    Deselect();
                }
                return;
            }
            Join(Rasterize(shape, points), combine);
        }

        // The magic wand: the pixels that are like the one at the seed join the selection. pixels are the bitmap of the film (four bytes a pixel, in
        // bitmapWidth by bitmapHeight, which may not be the size of the mask); a pixel is like the seed when no channel differs by more than the
        // tolerance, and with contiguous only those that touch the seed through such pixels (four ways) are taken
        public void SelectSimilar(byte[] pixels, int bitmapWidth, int bitmapHeight, Point seed, int tolerance, bool contiguous, SelectionCombine combine)
        {
            int seedX = (int)Math.Floor(seed.X), seedY = (int)Math.Floor(seed.Y);
            if (pixels == null || seedX < 0 || seedY < 0 || seedX >= Width || seedY >= Height || pixels.Length < bitmapWidth * bitmapHeight * 4)
            {
                return;
            }
            int seedAt = BitmapIndex(seedX, seedY, bitmapWidth, bitmapHeight);
            byte seedB = pixels[seedAt], seedG = pixels[seedAt + 1], seedR = pixels[seedAt + 2];
            byte[] area = new byte[Width * Height];
            if (!contiguous)
            {
                for (int y = 0; y < Height; ++y)
                {
                    for (int x = 0; x < Width; ++x)
                    {
                        if (IsLike(pixels, BitmapIndex(x, y, bitmapWidth, bitmapHeight), seedB, seedG, seedR, tolerance))
                        {
                            area[y * Width + x] = 255;
                        }
                    }
                }
            }
            else
            {
                Stack<int> pending = new Stack<int>();
                area[seedY * Width + seedX] = 255;
                pending.Push(seedY * Width + seedX);
                while (pending.Count > 0)
                {
                    int at = pending.Pop();
                    int x = at % Width, y = at / Width;
                    for (int side = 0; side < 4; ++side)
                    {
                        int nx = side == 0 ? x - 1 : side == 1 ? x + 1 : x;
                        int ny = side == 2 ? y - 1 : side == 3 ? y + 1 : y;
                        if (nx < 0 || ny < 0 || nx >= Width || ny >= Height || area[ny * Width + nx] != 0)
                        {
                            continue;
                        }
                        if (IsLike(pixels, BitmapIndex(nx, ny, bitmapWidth, bitmapHeight), seedB, seedG, seedR, tolerance))
                        {
                            area[ny * Width + nx] = 255;
                            pending.Push(ny * Width + nx);
                        }
                    }
                }
            }
            Join(area, combine);
        }

        // The byte of the film bitmap that the pixel of the mask is at
        private int BitmapIndex(int x, int y, int bitmapWidth, int bitmapHeight)
        {
            int bx = Math.Min(bitmapWidth - 1, (int)((long)x * bitmapWidth / Width));
            int by = Math.Min(bitmapHeight - 1, (int)((long)y * bitmapHeight / Height));
            return (by * bitmapWidth + bx) * 4;
        }

        private static bool IsLike(byte[] pixels, int at, byte seedB, byte seedG, byte seedR, int tolerance)
        {
            return Math.Abs(pixels[at] - seedB) <= tolerance && Math.Abs(pixels[at + 1] - seedG) <= tolerance && Math.Abs(pixels[at + 2] - seedR) <= tolerance;
        }

        // The area is combined with the selection there is, and becomes the selection
        private void Join(byte[] area, SelectionCombine combine)
        {
            byte[] joined;
            if (combine == SelectionCombine.Replace || selected == null && combine != SelectionCombine.Subtract)
            {
                joined = area;
            }
            else if (selected == null)
            {
                joined = null;
            }
            else
            {
                joined = new byte[selected.Length];
                for (int i = 0; i < joined.Length; ++i)
                {
                    bool was = selected[i] != 0, now = area[i] != 0;
                    bool result = combine == SelectionCombine.Add ? was || now : combine == SelectionCombine.Subtract ? was && !now : was && now;
                    joined[i] = result ? (byte)255 : (byte)0;
                }
            }
            Take(joined);
        }

        // Whether a selected pixel is within the radius (pixels) of the point: a selection that the wand made of a noisy film is full of holes, and the
        // point inside the marching ants may be on one
        public bool ContainsNear(Point point, int radius)
        {
            if (selected == null)
            {
                return false;
            }
            int centerX = (int)Math.Floor(point.X), centerY = (int)Math.Floor(point.Y);
            for (int y = Math.Max(0, centerY - radius); y <= Math.Min(Height - 1, centerY + radius); ++y)
            {
                for (int x = Math.Max(0, centerX - radius); x <= Math.Min(Width - 1, centerX + radius); ++x)
                {
                    if (selected[y * Width + x] != 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public void Deselect()
        {
            Take(null);
        }

        // What is selected is not, and the other way round (with no selection: the whole image)
        public void Invert()
        {
            byte[] flipped = new byte[Width * Height];
            for (int i = 0; i < flipped.Length; ++i)
            {
                flipped[i] = selected == null || selected[i] == 0 ? (byte)255 : (byte)0;
            }
            Take(flipped);
        }

        // The edge of the selection as lines in the units of the image: closed paths that follow the sides of the pixels, for the marching ants
        public Geometry Outline()
        {
            if (selected == null)
            {
                return null;
            }
            if (outline != null)
            {
                return outline;
            }
            int stride = Width + 1;
            List<int> starts = new List<int>(), ends = new List<int>();
            Dictionary<int, int> firstOut = new Dictionary<int, int>(), secondOut = new Dictionary<int, int>();
            int right = Selection.X + Selection.Width, bottom = Selection.Y + Selection.Height;
            for (int y = Selection.Y; y < bottom; ++y)
            {
                for (int x = Selection.X; x < right; ++x)
                {
                    if (selected[y * Width + x] == 0)
                    {
                        continue;
                    }
                    bool above = y == 0 || selected[(y - 1) * Width + x] == 0;
                    bool toRight = x == Width - 1 || selected[y * Width + x + 1] == 0;
                    bool below = y == Height - 1 || selected[(y + 1) * Width + x] == 0;
                    bool toLeft = x == 0 || selected[y * Width + x - 1] == 0;
                    // (each side of a pixel runs clockwise around it)
                    if (above)
                    {
                        AddEdge(starts, ends, firstOut, secondOut, y * stride + x, y * stride + x + 1);
                    }
                    if (toRight)
                    {
                        AddEdge(starts, ends, firstOut, secondOut, y * stride + x + 1, (y + 1) * stride + x + 1);
                    }
                    if (below)
                    {
                        AddEdge(starts, ends, firstOut, secondOut, (y + 1) * stride + x + 1, (y + 1) * stride + x);
                    }
                    if (toLeft)
                    {
                        AddEdge(starts, ends, firstOut, secondOut, (y + 1) * stride + x, y * stride + x);
                    }
                }
            }
            bool[] used = new bool[starts.Count];
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                for (int start = 0; start < starts.Count; ++start)
                {
                    if (used[start])
                    {
                        continue;
                    }
                    // The loop of edges that starts here
                    List<Point> corners = new List<Point>();
                    int edge = start;
                    while (true)
                    {
                        used[edge] = true;
                        corners.Add(new Point(starts[edge] % stride, starts[edge] / stride));
                        int vertex = ends[edge], next = -1, candidate;
                        if (firstOut.TryGetValue(vertex, out candidate) && !used[candidate])
                        {
                            next = candidate;
                        }
                        else if (secondOut.TryGetValue(vertex, out candidate) && !used[candidate])
                        {
                            next = candidate;
                        }
                        if (next < 0)
                        {
                            break;
                        }
                        edge = next;
                    }
                    // Only the corners: the points on a straight run are left out
                    List<Point> kept = new List<Point>();
                    for (int i = 0; i < corners.Count; ++i)
                    {
                        Point before = corners[(i + corners.Count - 1) % corners.Count], at = corners[i], after = corners[(i + 1) % corners.Count];
                        if ((at.X - before.X) * (after.Y - at.Y) != (at.Y - before.Y) * (after.X - at.X))
                        {
                            kept.Add(at);
                        }
                    }
                    if (kept.Count >= 3)
                    {
                        context.BeginFigure(kept[0], false, true);
                        for (int i = 1; i < kept.Count; ++i)
                        {
                            context.LineTo(kept[i], true, false);
                        }
                    }
                }
            }
            geometry.Freeze();
            outline = geometry;
            return outline;
        }

        // A stroke starts the last point to this one, stamps a quarter of a radius apart: value 0 to 1 is what the brush paints toward (0 erases),
        // hardness 0 to 1 how far starts the centre the stamp stays whole
        // (spacing is the distance between the stamps as a share of the diameter, square makes them squares instead of discs)
        public void Stroke(Point start, Point end, bool first, double radius, double value, double hardness, double spacing, bool square)
        {
            double distance = Math.Sqrt((end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y));
            double step = Math.Max(1, 2 * radius * Math.Max(0.01, spacing));
            int steps = first ? 0 : (int)Math.Ceiling(distance / step);
            if (first)
            {
                Stamp(end.X, end.Y, radius, value, hardness, square);
                return;
            }
            for (int i = 1; i <= steps; ++i)
            {
                double t = (double)i / steps;
                Stamp(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t, radius, value, hardness, square);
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
                    if (selected == null || selected[y * Width + x] != 0)
                    {
                        Pixels[y * Width + x] = target;
                    }
                }
            }
            Mark(area.X, area.Y, area.X + area.Width - 1, area.Y + area.Height - 1);
            IsPainted = true;
        }

        // The whole image is set to a value (the selection does not limit this)
        public void FillAll(double value)
        {
            byte target = (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
            Array.Fill(Pixels, target);
            Mark(0, 0, Width - 1, Height - 1);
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

        // The pixels (255, the others 0) that a shape covers: those whose centres are in it
        private byte[] Rasterize(SelectionShape shape, Point[] points)
        {
            byte[] area = new byte[Width * Height];
            if (shape == SelectionShape.SingleRow)
            {
                int y = (int)Math.Floor(points[0].Y);
                if (y >= 0 && y < Height)
                {
                    for (int x = 0; x < Width; ++x)
                    {
                        area[y * Width + x] = 255;
                    }
                }
            }
            else if (shape == SelectionShape.SingleColumn)
            {
                int x = (int)Math.Floor(points[0].X);
                if (x >= 0 && x < Width)
                {
                    for (int y = 0; y < Height; ++y)
                    {
                        area[y * Width + x] = 255;
                    }
                }
            }
            else if (shape == SelectionShape.Rectangle || shape == SelectionShape.Ellipse)
            {
                Rect box = new Rect(points[0], points[points.Length - 1]);
                int left = Math.Max(0, (int)Math.Ceiling(box.Left - 0.5)), right = Math.Min(Width - 1, (int)Math.Floor(box.Right - 0.5));
                int top = Math.Max(0, (int)Math.Ceiling(box.Top - 0.5)), bottom = Math.Min(Height - 1, (int)Math.Floor(box.Bottom - 0.5));
                double centerX = box.X + 0.5 * box.Width, centerY = box.Y + 0.5 * box.Height;
                double radiusX = 0.5 * box.Width, radiusY = 0.5 * box.Height;
                for (int y = top; y <= bottom; ++y)
                {
                    for (int x = left; x <= right; ++x)
                    {
                        if (shape == SelectionShape.Ellipse)
                        {
                            double dx = (x + 0.5 - centerX) / radiusX, dy = (y + 0.5 - centerY) / radiusY;
                            if (dx * dx + dy * dy > 1)
                            {
                                continue;
                            }
                        }
                        area[y * Width + x] = 255;
                    }
                }
            }
            else
            {
                FillPolygon(area, points);
            }
            return area;
        }

        // The inside of a closed path (a pixel is in it when a line starts its centre crosses the path an odd number of times)
        private void FillPolygon(byte[] area, Point[] corners)
        {
            double low = double.MaxValue, high = double.MinValue;
            for (int i = 0; i < corners.Length; ++i)
            {
                low = Math.Min(low, corners[i].Y);
                high = Math.Max(high, corners[i].Y);
            }
            List<double> crossings = new List<double>();
            for (int y = Math.Max(0, (int)Math.Floor(low)); y <= Math.Min(Height - 1, (int)Math.Ceiling(high)); ++y)
            {
                double line = y + 0.5;
                crossings.Clear();
                for (int i = 0; i < corners.Length; ++i)
                {
                    Point a = corners[i], b = corners[(i + 1) % corners.Length];
                    if ((a.Y <= line && b.Y > line) || (b.Y <= line && a.Y > line))
                    {
                        crossings.Add(a.X + (line - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                    }
                }
                crossings.Sort();
                for (int i = 0; i + 1 < crossings.Count; i += 2)
                {
                    int firstX = Math.Max(0, (int)Math.Ceiling(crossings[i] - 0.5)), lastX = Math.Min(Width - 1, (int)Math.Floor(crossings[i + 1] - 0.5));
                    for (int x = firstX; x <= lastX; ++x)
                    {
                        area[y * Width + x] = 255;
                    }
                }
            }
        }

        // The selection is this (null: none), with the rectangle that holds it; one with no pixel is none
        private void Take(byte[] area)
        {
            outline = null;
            selected = null;
            if (area == null)
            {
                return;
            }
            int left = Width, top = Height, right = -1, bottom = -1;
            for (int y = 0; y < Height; ++y)
            {
                for (int x = 0; x < Width; ++x)
                {
                    if (area[y * Width + x] != 0)
                    {
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = y;
                    }
                }
            }
            if (right < 0)
            {
                return;
            }
            selected = area;
            Selection = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        }

        private static void AddEdge(List<int> starts, List<int> ends, Dictionary<int, int> firstOut, Dictionary<int, int> secondOut, int start, int end)
        {
            int edge = starts.Count;
            starts.Add(start);
            ends.Add(end);
            if (!firstOut.ContainsKey(start))
            {
                firstOut[start] = edge;
            }
            else
            {
                secondOut[start] = edge;
            }
        }

        private void Stamp(double centerX, double centerY, double radius, double value, double hardness, bool square)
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
                    double dx = x + 0.5 - centerX, dy = y + 0.5 - centerY;
                    double distance = (square ? Math.Max(Math.Abs(dx), Math.Abs(dy)) : Math.Sqrt(dx * dx + dy * dy)) / radius;
                    if (distance >= 1)
                    {
                        continue;
                    }
                    // Whole up to the hardness, then falling smoothly to the edge
                    double flow = distance <= hardness ? 1 : 1 - (distance - hardness) / Math.Max(1e-6, 1 - hardness);
                    flow = flow * flow * (3 - 2 * flow);
                    int at = y * Width + x;
                    if (selected != null && selected[at] == 0)
                    {
                        continue;
                    }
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
        private byte[] selected;
        private Geometry outline;
    }
}

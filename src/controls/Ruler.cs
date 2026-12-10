// (not in pbrt-v4) Ruler.cs
//
// A ruler along an edge of the film, as Photoshop has them: the pixels of the image, with ticks that are made finer as the zoom grows (the
// step between the numbers is one of 1, 2, 5, 10, 20, 50 ... pixels, the smallest that leaves the numbers room), and a mark that follows
// the cursor. It reads the part of the image that the ZoomPanel shows and is drawn again when that changes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace controls
{
    // Ruler Definition
    public sealed class Ruler : FrameworkElement
    {
        // Ruler Public Methods
        public Ruler()
        {
            IsHitTestVisible = false;
            SnapsToDevicePixels = true;
            // (the ticks and numbers at the ends of the ruler are cut at its edge, not drawn on what is beside it)
            ClipToBounds = true;
        }

        // Horizontal: along the top of the film, with the numbers of x. Vertical: along its left, with those of y
        public Orientation Orientation
        {
            get { return orientation; }
            set
            {
                orientation = value;
                InvalidateVisual();
            }
        }

        // The panel whose view the ruler measures
        public ZoomPanel Panel
        {
            get { return panel; }
            set
            {
                if (panel != null)
                {
                    panel.ViewChanged -= OnViewChanged;
                }
                panel = value;
                if (panel != null)
                {
                    panel.ViewChanged += OnViewChanged;
                }
                InvalidateVisual();
            }
        }

        // The place of the cursor along the ruler, in pixels of the image (NaN: none)
        public double Mark
        {
            get { return mark; }
            set
            {
                if (mark.Equals(value))
                {
                    return;
                }
                mark = value;
                InvalidateVisual();
            }
        }

        // Ruler Protected Methods
        protected override void OnRender(DrawingContext context)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            if (panel == null || width <= 0 || height <= 0)
            {
                return;
            }
            bool horizontal = orientation == Orientation.Horizontal;
            context.DrawRectangle(Background, null, new Rect(0, 0, width, height));
            // (the line on the side of the film)
            if (horizontal)
            {
                context.DrawRectangle(Edge, null, new Rect(0, height - 1, width, 1));
            }
            else
            {
                context.DrawRectangle(Edge, null, new Rect(width - 1, 0, 1, height));
            }
            Rect view = panel.VisibleRect;
            double length = horizontal ? width : height;
            double start = horizontal ? view.X : view.Y;
            double span = horizontal ? view.Width : view.Height;
            if (span <= 0)
            {
                return;
            }
            // (screen units for a pixel of the image)
            double scale = length / span;
            double step = NiceStep(MinimumLabelRoom / scale);
            double fine = step / 10;
            if (fine * scale < 5)
            {
                fine = step / 5;
            }
            if (fine * scale < 5)
            {
                fine = step / 2;
            }
            double thickness = horizontal ? height : width;
            double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            long first = (long)Math.Floor(start / fine);
            long last = (long)Math.Ceiling((start + span) / fine);
            long perStep = (long)Math.Round(step / fine);
            for (long index = first; index <= last; ++index)
            {
                double value = index * fine;
                double at = Math.Round((value - start) * scale);
                bool major = perStep > 0 && index % perStep == 0;
                bool medium = !major && perStep % 2 == 0 && index % (perStep / 2) == 0;
                double size = major ? thickness - 2 : (medium ? thickness * 0.45 : thickness * 0.25);
                if (horizontal)
                {
                    context.DrawRectangle(major ? MajorTick : Tick, null, new Rect(at, thickness - 1 - size, 1, size));
                }
                else
                {
                    context.DrawRectangle(major ? MajorTick : Tick, null, new Rect(thickness - 1 - size, at, size, 1));
                }
                if (major)
                {
                    FormattedText text = new FormattedText(Math.Round(value, 6).ToString("0.######", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                                                           FlowDirection.LeftToRight, LabelFace, 9, DockTheme.TextDim, pixelsPerDip);
                    if (horizontal)
                    {
                        context.DrawText(text, new Point(at + 3, 1));
                    }
                    else
                    {
                        // (the digits read downward, beside the tick)
                        context.PushTransform(new TranslateTransform(text.Height + 2, at + 3));
                        context.PushTransform(new RotateTransform(90));
                        context.DrawText(text, new Point(0, 0));
                        context.Pop();
                        context.Pop();
                    }
                }
            }
            // (the mark of the cursor)
            if (!double.IsNaN(mark) && mark >= start && mark <= start + span)
            {
                double at = Math.Round((mark - start) * scale);
                if (horizontal)
                {
                    context.DrawRectangle(DockTheme.Accent, null, new Rect(at, 0, 1, height));
                }
                else
                {
                    context.DrawRectangle(DockTheme.Accent, null, new Rect(0, at, width, 1));
                }
            }
        }

        // Ruler Private Methods
        // The smallest of 1, 2, 5, 10, 20, 50 ... (in tenths too, at a deep zoom) that is not less than the number
        private static double NiceStep(double least)
        {
            if (least <= 0 || double.IsNaN(least) || double.IsInfinity(least))
            {
                return 1;
            }
            double power = Math.Pow(10, Math.Floor(Math.Log10(least)));
            foreach (double factor in new double[] { 1, 2, 5, 10 })
            {
                if (factor * power >= least)
                {
                    return factor * power;
                }
            }
            return 10 * power;
        }

        private void OnViewChanged(object sender, EventArgs e)
        {
            InvalidateVisual();
        }

        private ZoomPanel panel;
        private Orientation orientation = Orientation.Horizontal;
        private double mark = double.NaN;

        // The room that the numbers need, in screen units
        private const double MinimumLabelRoom = 64;
        private static readonly Typeface LabelFace = new Typeface("Segoe UI");
        private static readonly Brush Background = Make(0x8c, 0xee, 0xee, 0xf2);
        private static readonly Brush Edge = Make(0xff, 0xc4, 0xc6, 0xd2);
        private static readonly Brush Tick = Make(0xff, 0x9a, 0x9c, 0xaa);
        private static readonly Brush MajorTick = Make(0xff, 0x5a, 0x5a, 0x5a);

        private static Brush Make(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}

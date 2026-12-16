// (not in pbrt-v4) magiview2/Charts.cs
//
// The small drawings of the panes: the chart of noise against time, the histogram of the image, the ellipse of the polarisation at the
// probe, the navigator (the whole image with the part that the viewport shows), the contribution bar of the light groups and the
// difference of two renders.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace magiview2
{
    // ChartSeries Definition
    public sealed class ChartSeries
    {
        public string Name;
        public Color Colour;
        public List<Point> Points = new List<Point>();
        public bool Dashed;
    }

    // NoiseChart Definition: noise against time, both axes logarithmic, with the reference line of one over the root of the time
    public sealed class NoiseChart : FrameworkElement
    {
        public readonly List<ChartSeries> Series = new List<ChartSeries>();
        public bool ShowLegend = true;

        public NoiseChart()
        {
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext context)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double width = ActualWidth;
            double height = ActualHeight;
            context.DrawRoundedRectangle(Theme.CardRaised, null, new Rect(0, 0, width, height), 4, 4);
            Rect plot = new Rect(40, 10, Math.Max(10, width - 52), Math.Max(10, height - 34));
            double minX = double.MaxValue, maxX = 0, minY = double.MaxValue, maxY = 0;
            foreach (ChartSeries series in Series)
            {
                foreach (Point point in series.Points)
                {
                    if (point.X > 0 && point.Y > 0)
                    {
                        minX = Math.Min(minX, point.X);
                        maxX = Math.Max(maxX, point.X);
                        minY = Math.Min(minY, point.Y);
                        maxY = Math.Max(maxY, point.Y);
                    }
                }
            }
            if (minX >= maxX || minY > maxY)
            {
                FormattedText empty = Text("Noise against time appears as the render goes", Theme.TextTertiary, 11, dpi);
                context.DrawText(empty, new Point((width - empty.Width) / 2, height / 2 - 7));
                return;
            }
            double lx0 = Math.Log10(minX), lx1 = Math.Log10(maxX);
            double ly0 = Math.Log10(minY) - 0.1, ly1 = Math.Log10(maxY) + 0.1;
            if (ly1 - ly0 < 0.3)
            {
                ly1 = ly0 + 0.3;
            }
            Pen grid = Theme.MakePen(Theme.Stroke, 1);
            for (int i = (int)Math.Floor(ly0); i <= (int)Math.Ceiling(ly1); ++i)
            {
                double y = plot.Bottom - (i - ly0) / (ly1 - ly0) * plot.Height;
                if (y < plot.Top || y > plot.Bottom)
                {
                    continue;
                }
                context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
                FormattedText label = Text(Math.Pow(10, i).ToString("G3", CultureInfo.InvariantCulture), Theme.TextTertiary, 9, dpi);
                context.DrawText(label, new Point(plot.Left - label.Width - 4, y - 6));
            }
            for (int i = (int)Math.Floor(lx0); i <= (int)Math.Ceiling(lx1); ++i)
            {
                double x = plot.Left + (i - lx0) / Math.Max(1e-9, lx1 - lx0) * plot.Width;
                if (x < plot.Left || x > plot.Right)
                {
                    continue;
                }
                context.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
                FormattedText label = Text(Math.Pow(10, i).ToString("G3", CultureInfo.InvariantCulture) + " s", Theme.TextTertiary, 9, dpi);
                context.DrawText(label, new Point(x - label.Width / 2, plot.Bottom + 3));
            }
            double legendX = plot.Left + 8;
            foreach (ChartSeries series in Series)
            {
                Pen pen = Theme.MakePen(new SolidColorBrush(series.Colour), 2);
                if (series.Dashed)
                {
                    pen = new Pen(new SolidColorBrush(series.Colour), 1.5);
                    pen.DashStyle = DashStyles.Dash;
                    pen.Freeze();
                }
                StreamGeometry geometry = new StreamGeometry();
                using (StreamGeometryContext path = geometry.Open())
                {
                    bool started = false;
                    foreach (Point point in series.Points)
                    {
                        if (point.X <= 0 || point.Y <= 0)
                        {
                            continue;
                        }
                        double x = plot.Left + (Math.Log10(point.X) - lx0) / Math.Max(1e-9, lx1 - lx0) * plot.Width;
                        double y = plot.Bottom - (Math.Log10(point.Y) - ly0) / (ly1 - ly0) * plot.Height;
                        if (!started)
                        {
                            path.BeginFigure(new Point(x, y), false, false);
                            started = true;
                        }
                        else
                        {
                            path.LineTo(new Point(x, y), true, false);
                        }
                    }
                }
                geometry.Freeze();
                context.DrawGeometry(null, pen, geometry);
                if (series.Points.Count == 1)
                {
                    double dotX = plot.Left + (Math.Log10(series.Points[0].X) - lx0) / Math.Max(1e-9, lx1 - lx0) * plot.Width;
                    double dotY = plot.Bottom - (Math.Log10(series.Points[0].Y) - ly0) / (ly1 - ly0) * plot.Height;
                    context.DrawEllipse(new SolidColorBrush(series.Colour), null, new Point(dotX, dotY), 4, 4);
                }
                if (ShowLegend)
                {
                    FormattedText name = Text(series.Name, Theme.TextSecondary, 10, dpi);
                    context.DrawRectangle(new SolidColorBrush(series.Colour), null, new Rect(legendX, plot.Top + 4, 10, 3));
                    context.DrawText(name, new Point(legendX + 14, plot.Top - 2));
                    legendX += name.Width + 30;
                }
            }
        }

        private static FormattedText Text(string text, Brush brush, double size, double dpi)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, dpi);
        }
    }

    // HistogramView Definition: the histogram of the luminance of the picture on the screen, in 64 bins
    public sealed class HistogramView : FrameworkElement
    {
        private readonly double[] bins = new double[64];
        private double peak = 1;

        public HistogramView()
        {
            Height = 70;
        }

        public void SetPixels(byte[] bgra, int width, int height)
        {
            Array.Clear(bins, 0, bins.Length);
            int count = width * height;
            int stride = Math.Max(1, count / 40000);
            for (int i = 0; i < count; i += stride)
            {
                double luminance = 0.0722 * bgra[4 * i] + 0.7152 * bgra[4 * i + 1] + 0.2126 * bgra[4 * i + 2];
                bins[Math.Min(63, (int)(luminance / 4))] += 1;
            }
            peak = 1;
            for (int i = 1; i < 63; ++i)
            {
                peak = Math.Max(peak, bins[i]);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            context.DrawRoundedRectangle(Theme.CardRaised, null, new Rect(0, 0, width, height), 4, 4);
            double barWidth = (width - 8) / bins.Length;
            for (int i = 0; i < bins.Length; ++i)
            {
                double h = Math.Min(1, bins[i] / peak) * (height - 8);
                context.DrawRectangle(Theme.WithAlpha(Theme.AccentColor, 200), null, new Rect(4 + i * barWidth, height - 4 - h, Math.Max(1, barWidth - 1), h));
            }
        }
    }

    // PolarisationEllipse Definition: the ellipse of the polarisation state of the Stokes vector (S1, S2 and S3 over S0)
    public sealed class PolarisationEllipse : FrameworkElement
    {
        private double s0, s1, s2, s3;
        private bool valid;

        public PolarisationEllipse()
        {
            Width = 92;
            Height = 92;
        }

        public void Set(double s0, double s1, double s2, double s3, bool valid)
        {
            this.s0 = s0;
            this.s1 = s1;
            this.s2 = s2;
            this.s3 = s3;
            this.valid = valid;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            Point centre = new Point(ActualWidth / 2, ActualHeight / 2);
            double radius = Math.Min(ActualWidth, ActualHeight) / 2 - 3;
            context.DrawEllipse(Theme.CardRaised, Theme.MakePen(Theme.Stroke, 1), centre, radius, radius);
            context.DrawLine(Theme.MakePen(Theme.Stroke, 1), new Point(centre.X - radius, centre.Y), new Point(centre.X + radius, centre.Y));
            context.DrawLine(Theme.MakePen(Theme.Stroke, 1), new Point(centre.X, centre.Y - radius), new Point(centre.X, centre.Y + radius));
            if (!valid || s0 <= 1e-12)
            {
                return;
            }
            double polarised = Math.Sqrt(s1 * s1 + s2 * s2 + s3 * s3);
            double dop = Math.Min(1, polarised / s0);
            double psi = 0.5 * Math.Atan2(s2, s1);
            double chi = polarised > 1e-12 ? 0.5 * Math.Asin(Math.Max(-1, Math.Min(1, s3 / polarised))) : 0;
            double a = radius * (0.15 + 0.85 * dop);
            double b = Math.Abs(a * Math.Tan(chi));
            b = Math.Min(a, b);
            context.PushTransform(new RotateTransform(-psi * 180 / Math.PI, centre.X, centre.Y));
            context.DrawEllipse(Theme.WithAlpha(Theme.AccentColor, 60), Theme.MakePen(Theme.Accent, 1.5), centre, a, Math.Max(1.5, b));
            context.Pop();
        }
    }

    // Navigator Definition: the picture of the whole image, with a frame around what the viewport shows
    public sealed class Navigator : FrameworkElement
    {
        public BitmapSource Picture;
        public Viewport Target;

        public Navigator()
        {
            Height = 120;
            Cursor = System.Windows.Input.Cursors.Hand;
        }

        private Rect PictureRect()
        {
            if (Picture == null)
            {
                return Rect.Empty;
            }
            double scale = Math.Min((ActualWidth - 8) / Picture.PixelWidth, (ActualHeight - 8) / Picture.PixelHeight);
            double w = Picture.PixelWidth * scale;
            double h = Picture.PixelHeight * scale;
            return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Move(e.GetPosition(this));
            CaptureMouse();
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsMouseCaptured)
            {
                Move(e.GetPosition(this));
            }
        }

        protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            ReleaseMouseCapture();
        }

        private void Move(Point position)
        {
            Rect rect = PictureRect();
            if (Target == null || rect.IsEmpty)
            {
                return;
            }
            // (the point that was clicked goes to the middle of the viewport)
            double ix = (position.X - rect.X) / rect.Width * Picture.PixelWidth;
            double iy = (position.Y - rect.Y) / rect.Height * Picture.PixelHeight;
            Rect frame = Target.Frame();
            double left = Viewport.RulerSize;
            double wantedX = left + (Target.ActualWidth - left) / 2 - ix * Target.Zoom;
            double wantedY = left + (Target.ActualHeight - left) / 2 - iy * Target.Zoom;
            Target.Offset = new Vector(wantedX - (left + (Target.ActualWidth - left - frame.Width) / 2), wantedY - (left + (Target.ActualHeight - left - frame.Height) / 2));
            Target.FitMode = false;
            Target.Refresh();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            context.DrawRoundedRectangle(Theme.CardRaised, null, new Rect(0, 0, ActualWidth, ActualHeight), 4, 4);
            Rect rect = PictureRect();
            if (rect.IsEmpty)
            {
                return;
            }
            context.DrawImage(Picture, rect);
            if (Target != null && Target.Picture != null)
            {
                Rect frame = Target.Frame();
                double left = Viewport.RulerSize;
                Rect shown = new Rect(left, left, Target.ActualWidth - left, Target.ActualHeight - left);
                shown.Intersect(frame);
                if (!shown.IsEmpty)
                {
                    double sx = rect.Width / frame.Width;
                    double sy = rect.Height / frame.Height;
                    Rect view = new Rect(rect.X + (shown.X - frame.X) * sx, rect.Y + (shown.Y - frame.Y) * sy, shown.Width * sx, shown.Height * sy);
                    context.DrawRectangle(Theme.WithAlpha(Theme.AccentColor, 30), Theme.MakePen(Theme.Accent, 1.5), view);
                }
            }
        }
    }

    // ContributionBar Definition: how much each light group adds to the image, as the parts of one bar
    public sealed class ContributionBar : FrameworkElement
    {
        public readonly List<KeyValuePair<string, double>> Parts = new List<KeyValuePair<string, double>>();
        public readonly List<Color> Colours = new List<Color>();

        public ContributionBar()
        {
            Height = 14;
        }

        protected override void OnRender(DrawingContext context)
        {
            double total = 0;
            foreach (KeyValuePair<string, double> part in Parts)
            {
                total += Math.Max(0, part.Value);
            }
            context.DrawRoundedRectangle(Theme.CardRaised, null, new Rect(0, 0, ActualWidth, ActualHeight), 4, 4);
            if (total <= 0)
            {
                return;
            }
            double x = 0;
            for (int i = 0; i < Parts.Count; ++i)
            {
                double w = Math.Max(0, Parts[i].Value) / total * ActualWidth;
                context.DrawRectangle(new SolidColorBrush(Colours[i % Colours.Count]), null, new Rect(x, 0, Math.Max(0, w - 1), ActualHeight));
                x += w;
            }
        }
    }
}

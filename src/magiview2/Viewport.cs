// (not in pbrt-v4) magiview2/Viewport.cs
//
// The picture of the render and what is drawn over it: the image at the zoom and place that the user has chosen (the wheel zooms about the
// pointer, the middle button or the Pan tool moves it), the rulers, the mask of the noise aware importance, the region that is chosen, the
// object that is selected in the Scene view, the point that the Probe tool reads, and the compare chip. The tools are the strip at the
// left of the viewport; what each does is told to the window by events.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace magiview2
{
    public enum ViewTool
    {
        Pan,
        Probe,
        Region,
        Wand,
        Brush,
        Select
    }

    // Viewport Definition
    public sealed class Viewport : FrameworkElement
    {
        public const double RulerSize = 20;

        public ViewTool Tool = ViewTool.Pan;
        public BitmapSource Picture;
        public WriteableBitmap MaskPicture;
        public double MaskOpacity = 0.5;
        public bool ShowRulers = true;
        public bool Rendering;
        public string Chip = "";
        public Point? ProbePoint;
        public Rect? Region;
        public Point? SelectedPoint;
        public string SelectedLabel = "";
        public double BrushRadius = 12;
        public bool BrushActive;
        // A second picture shown beside this one (the Compare view's slider and side by side use CompareView; this is the dim copy of the other run)
        public double Zoom = 1;
        public Vector Offset = new Vector(0, 0);

        public event EventHandler<Point> ProbeMoved;
        public event EventHandler<Point> ImageClicked;
        public event EventHandler<Rect> RegionChosen;
        public event EventHandler ViewChanged;
        public event EventHandler<BrushEventArgs> BrushStroke;

        private bool panning;
        private Point panStart;
        private Vector panOffset;
        private bool dragging;
        private Point dragStart;
        private Point? brushLast;
        private bool fitted;

        public Viewport()
        {
            ClipToBounds = true;
            Focusable = true;
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
            SizeChanged += (object sender, SizeChangedEventArgs e) =>
            {
                if (!fitted || FitMode)
                {
                    Fit();
                }
            };
        }

        public bool FitMode = true;

        public int PictureWidth
        {
            get { return Picture == null ? 0 : Picture.PixelWidth; }
        }

        public int PictureHeight
        {
            get { return Picture == null ? 0 : Picture.PixelHeight; }
        }

        public void SetPicture(BitmapSource picture)
        {
            bool first = Picture == null || Picture.PixelWidth != picture.PixelWidth || Picture.PixelHeight != picture.PixelHeight;
            Picture = picture;
            if (first)
            {
                Fit();
            }
            InvalidateVisual();
        }

        public void Fit()
        {
            if (Picture == null || ActualWidth < 10 || ActualHeight < 10)
            {
                return;
            }
            double left = ShowRulers ? RulerSize : 0;
            double availableWidth = ActualWidth - left - 16;
            double availableHeight = ActualHeight - left - 16;
            Zoom = Math.Max(0.005, Math.Min(availableWidth / Picture.PixelWidth, availableHeight / Picture.PixelHeight));
            Offset = new Vector(0, 0);
            FitMode = true;
            fitted = true;
            Changed();
        }

        // The device independent pixels that are one pixel of the screen (the zoom is drawn in the former, and read by a person in the latter)
        public double PixelsPerDip
        {
            get { return VisualTreeHelper.GetDpi(this).PixelsPerDip; }
        }

        // The zoom as a person reads it: 100% is one pixel of the image on one pixel of the screen, at any scaling of the display
        public double ZoomPercent
        {
            get { return ZoomModel.ToPercent(Zoom, PixelsPerDip); }
        }

        public void SetZoomPercent(double percent, Point? about = null)
        {
            SetZoom(ZoomModel.ToScale(ZoomModel.Clamp(percent), PixelsPerDip), about);
        }

        public void ZoomIn(Point? about = null)
        {
            SetZoomPercent(ZoomModel.Next(ZoomPercent), about);
        }

        public void ZoomOut(Point? about = null)
        {
            SetZoomPercent(ZoomModel.Previous(ZoomPercent), about);
        }

        public void SetZoom(double zoom, Point? about = null)
        {
            double pixels = PixelsPerDip;
            zoom = Math.Max(ZoomModel.ToScale(ZoomModel.MinimumPercent, pixels), Math.Min(ZoomModel.ToScale(ZoomModel.MaximumPercent, pixels), zoom));
            Point centre = about ?? new Point(ActualWidth / 2, ActualHeight / 2);
            Point imagePoint = ToImage(centre);
            Zoom = zoom;
            Rect frame = Frame();
            // (the image point stays under the pointer)
            Vector shift = centre - new Point(frame.X + imagePoint.X * Zoom, frame.Y + imagePoint.Y * Zoom);
            Offset += shift;
            FitMode = false;
            Changed();
        }

        // Where the image is, in the coordinates of the element
        public Rect Frame()
        {
            double width = PictureWidth * Zoom;
            double height = PictureHeight * Zoom;
            double left = ShowRulers ? RulerSize : 0;
            double x = left + (ActualWidth - left - width) / 2 + Offset.X;
            double y = left + (ActualHeight - left - height) / 2 + Offset.Y;
            return new Rect(x, y, width, height);
        }

        public Point ToImage(Point point)
        {
            Rect frame = Frame();
            return new Point((point.X - frame.X) / Zoom, (point.Y - frame.Y) / Zoom);
        }

        public Point FromImage(Point point)
        {
            Rect frame = Frame();
            return new Point(frame.X + point.X * Zoom, frame.Y + point.Y * Zoom);
        }

        private void Changed()
        {
            RenderOptions.SetBitmapScalingMode(this, ZoomPercent >= 200 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            InvalidateVisual();
            if (ViewChanged != null)
            {
                ViewChanged(this, EventArgs.Empty);
            }
        }

        public void Refresh()
        {
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            // (the steps of the usual image editors, so that 100% can be reached)
            if (e.Delta > 0)
            {
                ZoomIn(e.GetPosition(this));
            }
            else
            {
                ZoomOut(e.GetPosition(this));
            }
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            Point position = e.GetPosition(this);
            if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Tool == ViewTool.Pan))
            {
                panning = true;
                panStart = position;
                panOffset = Offset;
                CaptureMouse();
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }
            Point image = ToImage(position);
            if (Tool == ViewTool.Probe)
            {
                ProbePoint = image;
                Raise(ProbeMoved, image);
                InvalidateVisual();
            }
            else if (Tool == ViewTool.Region)
            {
                dragging = true;
                dragStart = image;
                Region = new Rect(image, image);
                CaptureMouse();
                InvalidateVisual();
            }
            else if (Tool == ViewTool.Select || Tool == ViewTool.Wand)
            {
                Raise(ImageClicked, image);
            }
            else if (Tool == ViewTool.Brush)
            {
                dragging = true;
                brushLast = image;
                CaptureMouse();
                StrokeTo(image, true);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point position = e.GetPosition(this);
            if (panning)
            {
                Offset = panOffset + (position - panStart);
                FitMode = false;
                Changed();
                return;
            }
            Point image = ToImage(position);
            if (dragging && Tool == ViewTool.Region)
            {
                Region = new Rect(dragStart, ClampToImage(image));
                InvalidateVisual();
            }
            else if (dragging && Tool == ViewTool.Brush)
            {
                StrokeTo(image, false);
            }
            else if (Tool == ViewTool.Probe && e.LeftButton == MouseButtonState.Pressed)
            {
                ProbePoint = image;
                Raise(ProbeMoved, image);
                InvalidateVisual();
            }
            else if (Tool == ViewTool.Brush)
            {
                InvalidateVisual();
            }
            hoverPoint = position;
        }

        private Point hoverPoint;

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (panning)
            {
                panning = false;
                ReleaseMouseCapture();
                Cursor = CursorOfTool();
                return;
            }
            if (dragging)
            {
                dragging = false;
                ReleaseMouseCapture();
                if (Tool == ViewTool.Region && Region.HasValue && Region.Value.Width > 3 && Region.Value.Height > 3)
                {
                    if (RegionChosen != null)
                    {
                        RegionChosen(this, Region.Value);
                    }
                }
                brushLast = null;
            }
        }

        public void ToolChanged()
        {
            Cursor = CursorOfTool();
            InvalidateVisual();
        }

        private Cursor CursorOfTool()
        {
            switch (Tool)
            {
            case ViewTool.Pan:
                return Cursors.Hand;
            case ViewTool.Brush:
                return Cursors.None;
            default:
                return Cursors.Cross;
            }
        }

        private Point ClampToImage(Point point)
        {
            return new Point(Math.Max(0, Math.Min(PictureWidth, point.X)), Math.Max(0, Math.Min(PictureHeight, point.Y)));
        }

        private void StrokeTo(Point image, bool first)
        {
            if (BrushStroke != null && brushLast.HasValue)
            {
                BrushStroke(this, new BrushEventArgs(brushLast.Value, image, first));
            }
            brushLast = image;
        }

        private void Raise(EventHandler<Point> handler, Point value)
        {
            if (handler != null)
            {
                handler(this, value);
            }
        }

        protected override void OnRender(DrawingContext context)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            context.DrawRectangle(Theme.Viewport, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (Picture != null)
            {
                Rect frame = Frame();
                context.DrawRectangle(Brushes.Black, null, frame);
                context.DrawImage(Picture, frame);
                if (MaskPicture != null)
                {
                    context.PushOpacity(MaskOpacity);
                    context.DrawImage(MaskPicture, frame);
                    context.Pop();
                }
                if (Rendering)
                {
                    context.DrawRectangle(null, Theme.MakePen(Theme.WithAlpha(Theme.AccentColor, 150), 1), new Rect(frame.X - 0.5, frame.Y - 0.5, frame.Width + 1, frame.Height + 1));
                }
                if (Region.HasValue)
                {
                    Rect a = RegionOnScreen(Region.Value);
                    context.DrawRectangle(Theme.WithAlpha(Theme.AccentColor, 36), Theme.MakePen(Theme.Accent, 1), a);
                }
                if (SelectedPoint.HasValue)
                {
                    Point p = FromImage(SelectedPoint.Value);
                    context.DrawEllipse(null, Theme.MakePen(Theme.Accent, 2), p, 16, 16);
                    context.DrawEllipse(Theme.Accent, null, p, 3, 3);
                    if (SelectedLabel.Length > 0)
                    {
                        FormattedText label = Label(SelectedLabel, Theme.AccentText, 11, dpi);
                        Rect box = new Rect(p.X + 20, p.Y - 10, label.Width + 14, 20);
                        context.DrawRoundedRectangle(Theme.Accent, null, box, 4, 4);
                        context.DrawText(label, new Point(box.X + 7, box.Y + 3));
                    }
                }
                if (ProbePoint.HasValue)
                {
                    Point p = FromImage(ProbePoint.Value);
                    Pen pen = Theme.MakePen(Theme.Text, 1);
                    context.DrawLine(pen, new Point(p.X - 10, p.Y), new Point(p.X - 3, p.Y));
                    context.DrawLine(pen, new Point(p.X + 3, p.Y), new Point(p.X + 10, p.Y));
                    context.DrawLine(pen, new Point(p.X, p.Y - 10), new Point(p.X, p.Y - 3));
                    context.DrawLine(pen, new Point(p.X, p.Y + 3), new Point(p.X, p.Y + 10));
                }
                if (Tool == ViewTool.Brush && IsMouseOver)
                {
                    context.DrawEllipse(null, Theme.MakePen(Theme.Text, 1), hoverPoint, BrushRadius * Zoom, BrushRadius * Zoom);
                }
            }
            if (ShowRulers)
            {
                DrawRulers(context, dpi);
            }
            if (Chip.Length > 0)
            {
                FormattedText chip = Label(Chip, Theme.Text, 11, dpi);
                Rect box = new Rect(RulerSize + 10, RulerSize + 10, chip.Width + 20, 24);
                context.DrawRoundedRectangle(Theme.WithAlpha(BackgroundColor(), 220), Theme.MakePen(Theme.Stroke, 1), box, 12, 12);
                context.DrawText(chip, new Point(box.X + 10, box.Y + 5));
            }
        }

        private static Color BackgroundColor()
        {
            return Theme.PanelColor;
        }

        private Rect RegionOnScreen(Rect imageRect)
        {
            Point a = FromImage(imageRect.TopLeft);
            Point b = FromImage(imageRect.BottomRight);
            return new Rect(a, b);
        }

        private static FormattedText Label(string text, Brush brush, double size, double dpi)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, dpi);
        }

        private void DrawRulers(DrawingContext context, double dpi)
        {
            context.DrawRectangle(Theme.Panel, null, new Rect(0, 0, ActualWidth, RulerSize));
            context.DrawRectangle(Theme.Panel, null, new Rect(0, 0, RulerSize, ActualHeight));
            if (Picture == null)
            {
                return;
            }
            Rect frame = Frame();
            double step = NiceStep(60 / Zoom);
            Pen pen = Theme.MakePen(Theme.TextTertiary, 1);
            for (double x = 0; x <= PictureWidth; x += step)
            {
                double sx = frame.X + x * Zoom;
                if (sx < RulerSize || sx > ActualWidth)
                {
                    continue;
                }
                context.DrawLine(pen, new Point(sx, RulerSize - 5), new Point(sx, RulerSize));
                context.DrawText(Label(((int)x).ToString(CultureInfo.InvariantCulture), Theme.TextTertiary, 9, dpi), new Point(sx + 2, 2));
            }
            for (double y = 0; y <= PictureHeight; y += step)
            {
                double sy = frame.Y + y * Zoom;
                if (sy < RulerSize || sy > ActualHeight)
                {
                    continue;
                }
                context.DrawLine(pen, new Point(RulerSize - 5, sy), new Point(RulerSize, sy));
                FormattedText text = Label(((int)y).ToString(CultureInfo.InvariantCulture), Theme.TextTertiary, 9, dpi);
                context.PushTransform(new RotateTransform(-90, 2, sy - 2));
                context.DrawText(text, new Point(2, sy - 2 - 12));
                context.Pop();
            }
            context.DrawLine(Theme.MakePen(Theme.Stroke, 1), new Point(0, RulerSize), new Point(ActualWidth, RulerSize));
            context.DrawLine(Theme.MakePen(Theme.Stroke, 1), new Point(RulerSize, 0), new Point(RulerSize, ActualHeight));
        }

        private static double NiceStep(double raw)
        {
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-6, raw))));
            double fraction = raw / magnitude;
            double nice = fraction <= 1 ? 1 : (fraction <= 2 ? 2 : (fraction <= 5 ? 5 : 10));
            return nice * magnitude;
        }
    }

    // BrushEventArgs Definition
    public sealed class BrushEventArgs : EventArgs
    {
        public readonly Point From;
        public readonly Point To;
        public readonly bool First;

        public BrushEventArgs(Point from, Point to, bool first)
        {
            From = from;
            To = to;
            First = first;
        }
    }
}

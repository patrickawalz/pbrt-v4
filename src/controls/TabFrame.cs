// (not in pbrt-v4) TabFrame.cs
//
// The frame of a tab, as the tabs of Microsoft Edge have it: the top corners are rounded and the bottom corners are turned the other
// way (a negative radius), flaring out into the strip the tab stands on, so that the selected tab flows into the body below it. The
// flares reach beyond the sides of the tab by the radius; the fill is drawn as one shape, so a translucent colour is not doubled where
// they meet the tab.

using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace controls
{
    // TabFrame Definition
    public class TabFrame : Decorator
    {
        // TabFrame Public Methods
        public TabFrame()
        {
            // (the tabs that stand beneath the top one are cut by it, when they are laid out and as the mouse moves over them)
            // (the tab under the cursor is over the others, as the selected one is, so that the flares of two tabs that fade one into the other
            // as the cursor passes are not drawn over each other)
            MouseEnter += (object sender, MouseEventArgs e) => Reclip();
            MouseLeave += (object sender, MouseEventArgs e) => Reclip();
            Loaded += (object sender, RoutedEventArgs e) => LayoutUpdated += OnLayoutUpdated;
            Unloaded += (object sender, RoutedEventArgs e) => LayoutUpdated -= OnLayoutUpdated;
        }

        public static readonly DependencyProperty IsRaisedProperty = DependencyProperty.Register("IsRaised", typeof(bool), typeof(TabFrame),
            new FrameworkPropertyMetadata(false, (DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TabFrame)d).Reclip()));

        // Whether the tab is the selected one of its strip, which is drawn over the others. The flares of the tabs beside it, and what they hold, that are under the top one are not drawn, so that
        // the translucent colours of the tabs are not seen through each other where they overlap
        public bool IsRaised
        {
            get { return (bool)GetValue(IsRaisedProperty); }
            set { SetValue(IsRaisedProperty, value); }
        }

        public static readonly DependencyProperty FlatLeftProperty = DependencyProperty.Register("FlatLeft", typeof(bool), typeof(TabFrame),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TabFrame)d).Reclip()));

        public static readonly DependencyProperty FlatRightProperty = DependencyProperty.Register("FlatRight", typeof(bool), typeof(TabFrame),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TabFrame)d).Reclip()));

        // Whether the left (or right) side of the tab is against the edge of the panel it is in: the side is then straight, with no
        // rounded corner at the top and no flare at the foot, as the tabs of Visual Studio have it
        public bool FlatLeft
        {
            get { return (bool)GetValue(FlatLeftProperty); }
            set { SetValue(FlatLeftProperty, value); }
        }

        public bool FlatRight
        {
            get { return (bool)GetValue(FlatRightProperty); }
            set { SetValue(FlatRightProperty, value); }
        }

        // Whether the selected tab has a sheen: a line of one pixel along its top and its sides, white at the top and clear by half way down, as the edge
        // of a pane of cut glass catches the light
        public static readonly DependencyProperty HasSheenProperty = DependencyProperty.Register("HasSheen", typeof(bool), typeof(TabFrame),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        public bool HasSheen
        {
            get { return (bool)GetValue(HasSheenProperty); }
            set { SetValue(HasSheenProperty, value); }
        }

        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(TabFrame),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TopLineProperty = DependencyProperty.Register("TopLine", typeof(Brush), typeof(TabFrame),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TopLineThicknessProperty = DependencyProperty.Register("TopLineThickness", typeof(double),
            typeof(TabFrame), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(TabFrame),
            new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register("Padding", typeof(Thickness), typeof(TabFrame),
            new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure));

        // The colour of the tab
        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        // A line along the top of the tab (the accent colour of the selected tab of a panel)
        public Brush TopLine
        {
            get { return (Brush)GetValue(TopLineProperty); }
            set { SetValue(TopLineProperty, value); }
        }

        public double TopLineThickness
        {
            get { return (double)GetValue(TopLineThicknessProperty); }
            set { SetValue(TopLineThicknessProperty, value); }
        }

        // The radius of the top corners, and of the flares at the bottom
        public double Radius
        {
            get { return (double)GetValue(RadiusProperty); }
            set { SetValue(RadiusProperty, value); }
        }

        public Thickness Padding
        {
            get { return (Thickness)GetValue(PaddingProperty); }
            set { SetValue(PaddingProperty, value); }
        }

        // TabFrame Protected Methods
        protected override Size MeasureOverride(Size constraint)
        {
            Thickness padding = Padding;
            double across = padding.Left + padding.Right;
            double down = padding.Top + padding.Bottom;
            UIElement child = Child;
            if (child == null)
            {
                return new Size(across, down);
            }
            child.Measure(new Size(Math.Max(0, constraint.Width - across), Math.Max(0, constraint.Height - down)));
            return new Size(child.DesiredSize.Width + across, child.DesiredSize.Height + down);
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            Thickness padding = Padding;
            UIElement child = Child;
            if (child != null)
            {
                child.Arrange(new Rect(padding.Left, padding.Top, Math.Max(0, arrangeSize.Width - padding.Left - padding.Right),
                    Math.Max(0, arrangeSize.Height - padding.Top - padding.Bottom)));
            }
            return arrangeSize;
        }

        protected override void OnRender(DrawingContext context)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            double r = Math.Min(Radius, Math.Min(width / 2, height));
            if (width <= 0 || height <= 0 || r <= 0)
            {
                return;
            }
            Brush fill = Fill;
            if (fill != null)
            {
                StreamGeometry shape = MakeOuter(width, height, r, FlatLeft, FlatRight);
                context.DrawGeometry(fill, null, shape);
            }
            Brush line = TopLine;
            double thickness = TopLineThickness;
            if (line != null && thickness > 0)
            {
                // (made as the inner shadow of a box is, without the blur: the body of the tab less the body moved down by the thickness of
                // the line leaves a band along the top that follows the corners)
                Geometry body = MakeBody(0, width, height, r, FlatLeft, FlatRight);
                Geometry moved = MakeBody(thickness, width, height, r, FlatLeft, FlatRight);
                CombinedGeometry band = new CombinedGeometry(GeometryCombineMode.Exclude, body, moved);
                band.Freeze();
                context.DrawGeometry(line, null, band);
            }
            if (HasSheen && IsRaised)
            {
                // (the body of the tab less the body moved down by a pixel is the line; its colour is white at the top and clear half way down)
                Geometry edge = new CombinedGeometry(GeometryCombineMode.Exclude, MakeBody(0, width, height, r, FlatLeft, FlatRight), MakeBody(1, width, height, r, FlatLeft, FlatRight));
                edge.Freeze();
                LinearGradientBrush sheen = new LinearGradientBrush(Color.FromArgb(SheenAlpha, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 1));
                sheen.MappingMode = BrushMappingMode.Absolute;
                sheen.StartPoint = new Point(0, 0);
                sheen.EndPoint = new Point(0, height / 2);
                sheen.Freeze();
                context.DrawGeometry(sheen, null, edge);
            }
        }

        // The white of the sheen at the top of the tab, of 255 (about 8% opaque, the counterpart of the shadow under the tab)
        private const byte SheenAlpha = 20;

        // The shape of the tab, flares and all, in the coordinates of another element (the shadow that is under it uses it)
        public Geometry ShapeIn(UIElement target, out double radius)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            radius = Math.Min(Radius, Math.Min(width / 2, height));
            Geometry shape = MakeOuter(width, height, Math.Max(radius, 0.01), FlatLeft, FlatRight).Clone();
            Point origin = TranslatePoint(new Point(0, 0), target);
            shape.Transform = new TranslateTransform(origin.X, origin.Y);
            return shape;
        }

        // TabFrame Private Methods
        // The tab with its flares: from the foot of the left flare, up its curve to the left side, round the top left corner, along the
        // top, round the top right corner, down the right side and out along the right flare to the foot
        private static StreamGeometry MakeOuter(double width, double height, double r, bool flatLeft, bool flatRight)
        {
            StreamGeometry shape = new StreamGeometry();
            using (StreamGeometryContext path = shape.Open())
            {
                // (a flat side has no flare at the foot; the top corner is rounded still)
                if (flatLeft)
                {
                    path.BeginFigure(new Point(0, height), true, true);
                }
                else
                {
                    path.BeginFigure(new Point(-r, height), true, true);
                    path.ArcTo(new Point(0, height - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                }
                path.LineTo(new Point(0, r), true, false);
                path.ArcTo(new Point(r, 0), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                path.LineTo(new Point(width - r, 0), true, false);
                path.ArcTo(new Point(width, r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                if (flatRight)
                {
                    path.LineTo(new Point(width, height), true, false);
                }
                else
                {
                    path.LineTo(new Point(width, height - r), true, false);
                    path.ArcTo(new Point(width + r, height), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                }
            }
            shape.Freeze();
            return shape;
        }

        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            // (one tab of the strip does it for all of them)
            Panel strip = Parent as Panel;
            if (strip != null)
            {
                foreach (UIElement child in strip.Children)
                {
                    if (child is TabFrame)
                    {
                        if (child == this)
                        {
                            Reclip();
                        }
                        break;
                    }
                }
            }
        }

        // The tabs are drawn with the selected one last (over the others), and the others in the reverse of their order, so that the first of
        // them is over the second, and so on. The others are only cut by the selected tab (the shape of it, flares as well), so that none shows through
        // it, whatever colour it has; among themselves they are drawn as they stand
        private void Reclip()
        {
            Panel strip = Parent as Panel;
            if (strip == null)
            {
                return;
            }
            List<TabFrame> tabs = new List<TabFrame>();
            foreach (UIElement child in strip.Children)
            {
                TabFrame tab = child as TabFrame;
                if (tab != null)
                {
                    tabs.Add(tab);
                }
            }
            for (int i = 0; i < tabs.Count; ++i)
            {
                Panel.SetZIndex(tabs[i], tabs[i].IsRaised ? tabs.Count + 2 : (tabs[i].IsMouseOver ? tabs.Count + 1 : tabs.Count - i));
            }
            foreach (TabFrame tab in tabs)
            {
                List<TabFrame> over = new List<TabFrame>();
                foreach (TabFrame other in tabs)
                {
                    if (other != tab && (other.IsRaised || other.IsMouseOver) && Panel.GetZIndex(other) > Panel.GetZIndex(tab))
                    {
                        over.Add(other);
                    }
                }
                tab.CutBy(over);
            }
        }

        // This tab without what the selected tab covers (its shape, flares as well)
        private void CutBy(List<TabFrame> over)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            double r = Math.Min(Radius, Math.Min(width / 2, height));
            Rect own = new Rect(-r - 2, -2, width + 2 * r + 4, height + 4);
            Geometry cut = new RectangleGeometry(own);
            StringBuilder key = new StringBuilder();
            bool any = false;
            if (width > 0 && IsVisible)
            {
                foreach (TabFrame top in over)
                {
                    if (top.ActualWidth <= 0 || !top.IsVisible)
                    {
                        continue;
                    }
                    double topR = Math.Min(top.Radius, Math.Min(top.ActualWidth / 2, top.ActualHeight));
                    Point origin;
                    try
                    {
                        // (the tabs are in one strip, and are only moved)
                        origin = top.TranslatePoint(new Point(0, 0), this);
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    Rect covered = new Rect(origin.X - topR, origin.Y, top.ActualWidth + 2 * topR, top.ActualHeight);
                    if (!own.IntersectsWith(covered))
                    {
                        continue;
                    }
                    Geometry shape = MakeOuter(top.ActualWidth, top.ActualHeight, topR, top.FlatLeft, top.FlatRight).Clone();
                    shape.Transform = new TranslateTransform(origin.X, origin.Y);
                    cut = new CombinedGeometry(GeometryCombineMode.Exclude, cut, shape);
                    key.Append(origin.X.ToString("R")).Append(',').Append(origin.Y.ToString("R")).Append(',').Append(top.ActualWidth.ToString("R"))
                       .Append(',').Append(top.ActualHeight.ToString("R")).Append(',').Append(topR.ToString("R")).Append(top.FlatLeft ? 'l' : 'n').Append(top.FlatRight ? 'r' : 'n').Append(';');
                    any = true;
                }
            }
            if (!any)
            {
                if (Clip != null)
                {
                    Clip = null;
                }
                clipKey = null;
                return;
            }
            // (nothing is made again when nothing has moved)
            key.Append(width.ToString("R")).Append(',').Append(height.ToString("R")).Append(',').Append(r.ToString("R"));
            string text = key.ToString();
            if (text == clipKey && Clip != null)
            {
                return;
            }
            clipKey = text;
            cut.Freeze();
            Clip = cut;
        }

        private string clipKey;

        // The tab without its flares: rounded at the top, square at the bottom, moved down by the offset
        private static Geometry MakeBody(double offset, double width, double height, double r, bool flatLeft, bool flatRight)
        {
            StreamGeometry shape = new StreamGeometry();
            using (StreamGeometryContext path = shape.Open())
            {
                path.BeginFigure(new Point(0, height), true, true);
                path.LineTo(new Point(0, offset + r), true, false);
                path.ArcTo(new Point(r, offset), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                path.LineTo(new Point(width - r, offset), true, false);
                path.ArcTo(new Point(width, offset + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                path.LineTo(new Point(width, height), true, false);
            }
            shape.Freeze();
            return shape;
        }
    }
}

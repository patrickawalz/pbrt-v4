// (not in pbrt-v4) TabShadow.cs
//
// The shadow of the selected tab of a strip, over the tabs beside it and the strip above the body it flows into. The lower half of the tab (its
// flares too) is joined with the upper half of the body under the strip (the toolbar, or the panel of a docked group), over the whole length
// of it; the joined shape is moved up by one pixel and the shape itself is taken from it, which leaves a band of one pixel over the junction.
// The band is a quarter black at the junction and clear half a tab above it, and is blurred by two pixels. The element lies over the strip (it is
// not hit by the mouse) and the shape of the selected tab is cut from what it draws, so the tab is over the shadow and the others under it.

using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace controls
{
    // TabShadow Definition
    public sealed class TabShadow : FrameworkElement
    {
        // TabShadow Public Methods
        public TabShadow()
        {
            IsHitTestVisible = false;
            Loaded += (object sender, RoutedEventArgs e) => LayoutUpdated += OnLayoutUpdated;
            Unloaded += (object sender, RoutedEventArgs e) => LayoutUpdated -= OnLayoutUpdated;
        }

        // The strips whose selected tab casts the shadow
        public List<Panel> Strips { get; } = new List<Panel>();

        // The body that the strips sit on (the toolbar, or the panel of a group): the shadow lies along the top edge of it
        public FrameworkElement Body { get; set; }

        protected override void OnRender(DrawingContext context)
        {
            TabFrame tab = Selected();
            double width = ActualWidth;
            if (tab == null || width <= 0 || tab.ActualWidth <= 0)
            {
                return;
            }
            double radius;
            Geometry outer = tab.ShapeIn(this, out radius);
            Point origin = tab.TranslatePoint(new Point(0, 0), this);
            double height = tab.ActualHeight;
            // (the top edge of the body is the junction; the tab is taken down to it where it does not reach it)
            double junction = origin.Y + height;
            if (Body != null && Body.IsVisible)
            {
                junction = Body.TranslatePoint(new Point(0, 0), this).Y;
            }
            double down = junction - (origin.Y + height);
            double ignored;
            Geometry joinedTab = tab.ShapeIn(this, out ignored);
            joinedTab.Transform = new TranslateTransform(origin.X, origin.Y + down);
            Point joinedOrigin = new Point(origin.X, origin.Y + down);
            Geometry band = new CombinedGeometry(GeometryCombineMode.Exclude, Joined(joinedTab, joinedOrigin, tab.ActualWidth, radius, height, width, junction, true),
                                                 Joined(joinedTab, joinedOrigin, tab.ActualWidth, radius, height, width, junction, false));
            band.Freeze();
            // (half black at the junction, clear half a tab above it)
            LinearGradientBrush brush = new LinearGradientBrush(Color.FromArgb(ShadowAlpha, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0, 0), new Point(0, 1));
            brush.MappingMode = BrushMappingMode.Absolute;
            brush.StartPoint = new Point(0, junction);
            brush.EndPoint = new Point(0, junction - height / 2);
            brush.Freeze();
            // (the body of the tab is not drawn over, as its colour is translucent; its flares are, so the shadow runs on unbroken under them)
            Geometry outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, junction - height - 4 - Math.Abs(down), width, height + 4 + BodyHalf + 2 * Math.Abs(down))),
                                                    new RectangleGeometry(new Rect(origin.X, origin.Y, tab.ActualWidth, height)));
            outside.Freeze();
            context.PushClip(outside);
            // (the blur of two pixels: strokes that spread the band, the widest first, and the band over them)
            for (int layer = 0; layer < BlurWidths.Length; ++layer)
            {
                Pen pen = new Pen(brush, BlurWidths[layer]);
                pen.LineJoin = PenLineJoin.Round;
                pen.Freeze();
                context.PushOpacity(BlurStrengths[layer]);
                context.DrawGeometry(null, pen, band);
                context.Pop();
            }
            context.PushOpacity(0.5);
            context.DrawGeometry(brush, null, band);
            context.Pop();
            context.Pop();
        }

        // TabShadow Private Methods
        // The lower half of the tab with the upper half of the body, over all of its length; moved up by a pixel or not
        private static Geometry Joined(Geometry outer, Point origin, double tabWidth, double radius, double height, double width, double junction, bool movedUp)
        {
            Geometry lowerHalf = new CombinedGeometry(GeometryCombineMode.Intersect, outer,
                                                      new RectangleGeometry(new Rect(origin.X - radius - 8, origin.Y + height / 2, tabWidth + 2 * radius + 16, height / 2 + 8)));
            Geometry bodyTop = new RectangleGeometry(new Rect(0, junction, width, BodyHalf));
            CombinedGeometry joined = new CombinedGeometry(GeometryCombineMode.Union, lowerHalf, bodyTop);
            if (movedUp)
            {
                joined.Transform = new TranslateTransform(0, -1);
            }
            return joined;
        }

        private TabFrame Selected()
        {
            foreach (Panel strip in Strips)
            {
                foreach (UIElement child in strip.Children)
                {
                    TabFrame tab = child as TabFrame;
                    if (tab != null && tab.IsRaised && tab.IsVisible)
                    {
                        return tab;
                    }
                }
            }
            return null;
        }

        // The shadow is made again when the selected tab, or the room, has changed
        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            string key = "";
            TabFrame tab = Selected();
            if (tab != null && tab.IsLoaded && IsLoaded)
            {
                try
                {
                    Point origin = tab.TranslatePoint(new Point(0, 0), this);
                    key = origin.X.ToString("R") + "," + origin.Y.ToString("R") + "," + tab.ActualWidth.ToString("R") + "," + tab.ActualHeight.ToString("R") + "," +
                          tab.Radius.ToString("R") + "," + tab.FlatLeft + "," + tab.FlatRight + "," + ActualWidth.ToString("R") + "," +
                          (Body != null && Body.IsVisible ? Body.TranslatePoint(new Point(0, 0), this).Y.ToString("R") : "");
                }
                catch (InvalidOperationException)
                {
                    key = "";
                }
            }
            if (key != shown)
            {
                shown = key;
                InvalidateVisual();
            }
        }

        private string shown = "";

        // How much of the body is joined (its top half: only its top edge matters), and the strokes of the blur (widths, strengths)
        private const double BodyHalf = 12;

        // The black at the junction, of 255 (the band, and the two strokes of the blur over it, add up to a little under a third of it again)
        private const byte ShadowAlpha = 24;
        private static readonly double[] BlurWidths = { 4, 2 };
        private static readonly double[] BlurStrengths = { 0.12, 0.25 };
    }
}

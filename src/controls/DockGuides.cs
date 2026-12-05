// (not in pbrt-v4) DockGuides.cs
//
// The guides that show while a panel is dragged over the site, as the dock guides of Visual Studio do: a button at each edge of the site
// (the panel docks in a group of its own at that side), and a compass of three buttons over the group that the cursor is over (the panel
// goes in the group as a tab, or in a group of its own above or below it). The guide that the cursor is on is lit, and the site shows the
// place that dropping on it would give. The guides are drawn on the layer of the site that shows where a panel would go.

using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace controls
{
    // GuideKind Definition
    internal enum GuideKind
    {
        EdgeLeft,
        EdgeRight,
        Top,
        Center,
        Bottom
    }

    // DockGuide Definition: a button of a guide, the place it is at (on the site) and what it is for
    internal sealed class DockGuide
    {
        public GuideKind Kind;
        public DockGroup Group;
        public Rect Box;
        public Border Visual;
        public bool IsCompass;
    }

    // DockGuides Definition
    internal sealed class DockGuides
    {
        // DockGuides Public Methods
        public DockGuides(Canvas layer)
        {
            this.layer = layer;
        }

        // Whether the guides are on show (a panel is being dragged over the site)
        public bool IsShown
        {
            get { return shown; }
        }

        // The edge guides of a site of the size; the compass comes with SetGroup
        public void Begin(Size size)
        {
            End();
            shown = true;
            Add(GuideKind.EdgeLeft, null, new Rect(12, 0.5 * size.Height - 16, ButtonSize, ButtonSize), false);
            Add(GuideKind.EdgeRight, null, new Rect(size.Width - 12 - ButtonSize, 0.5 * size.Height - 16, ButtonSize, ButtonSize), false);
        }

        public void End()
        {
            foreach (DockGuide guide in guides)
            {
                layer.Children.Remove(guide.Visual);
            }
            guides.Clear();
            if (backdrop != null)
            {
                layer.Children.Remove(backdrop);
                backdrop = null;
            }
            compassGroup = null;
            compassBox = Rect.Empty;
            hovered = null;
            shown = false;
        }

        // The compass is over the group (and goes where the box of the group is); no group takes it away
        public void SetGroup(DockGroup group, Rect box)
        {
            if (!shown || (group == compassGroup && box == compassBox))
            {
                return;
            }
            for (int i = guides.Count - 1; i >= 0; --i)
            {
                if (guides[i].IsCompass)
                {
                    layer.Children.Remove(guides[i].Visual);
                    if (hovered == guides[i])
                    {
                        hovered = null;
                    }
                    guides.RemoveAt(i);
                }
            }
            if (backdrop != null)
            {
                layer.Children.Remove(backdrop);
                backdrop = null;
            }
            compassGroup = group;
            compassBox = box;
            if (group == null || box.Height < 130 || box.Width < 70)
            {
                return;
            }
            double x = box.X + 0.5 * box.Width;
            double y = box.Y + 0.5 * box.Height;
            backdrop = new Border();
            backdrop.Width = ButtonSize + 12;
            backdrop.Height = 3 * ButtonSize + 28;
            backdrop.Background = new SolidColorBrush(Color.FromArgb(232, 0xff, 0xff, 0xff));
            backdrop.BorderBrush = DockTheme.Accent;
            backdrop.BorderThickness = new Thickness(1);
            backdrop.CornerRadius = new CornerRadius(4);
            Canvas.SetLeft(backdrop, x - 0.5 * backdrop.Width);
            Canvas.SetTop(backdrop, y - 0.5 * backdrop.Height);
            layer.Children.Add(backdrop);
            Add(GuideKind.Top, group, new Rect(x - 16, y - 16 - 39, ButtonSize, ButtonSize), true);
            Add(GuideKind.Center, group, new Rect(x - 16, y - 16, ButtonSize, ButtonSize), true);
            Add(GuideKind.Bottom, group, new Rect(x - 16, y - 16 + 39, ButtonSize, ButtonSize), true);
        }

        // The guide that the point is on, or null
        public DockGuide Hit(Point at)
        {
            foreach (DockGuide guide in guides)
            {
                if (guide.Box.Contains(at))
                {
                    return guide;
                }
            }
            return null;
        }

        // The guide that the cursor is on is lit
        public void Hover(DockGuide guide)
        {
            if (guide == hovered)
            {
                return;
            }
            if (hovered != null)
            {
                Light(hovered, false);
            }
            hovered = guide;
            if (hovered != null)
            {
                Light(hovered, true);
            }
        }

        // DockGuides Private Methods
        private void Add(GuideKind kind, DockGroup group, Rect box, bool compass)
        {
            DockGuide guide = new DockGuide();
            guide.Kind = kind;
            guide.Group = group;
            guide.Box = box;
            guide.IsCompass = compass;
            Border visual = new Border();
            visual.Width = box.Width;
            visual.Height = box.Height;
            visual.CornerRadius = new CornerRadius(3);
            visual.Child = Icon(kind);
            guide.Visual = visual;
            Canvas.SetLeft(visual, box.X);
            Canvas.SetTop(visual, box.Y);
            layer.Children.Add(visual);
            guides.Add(guide);
            Light(guide, false);
        }

        private static void Light(DockGuide guide, bool on)
        {
            guide.Visual.Background = on ? DockTheme.Checked : new SolidColorBrush(Color.FromArgb(240, 0xff, 0xff, 0xff));
            guide.Visual.BorderBrush = on ? DockTheme.Accent : DockTheme.CardLine;
            guide.Visual.BorderThickness = new Thickness(on ? 2 : 1);
        }

        // The page and the part of it that the panel would take
        private static FrameworkElement Icon(GuideKind kind)
        {
            Grid icon = new Grid();
            icon.Width = 24;
            icon.Height = 24;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            Path frame = new Path();
            frame.Data = Geometry.Parse("M3.5,4.5 H20.5 V19.5 H3.5 Z");
            frame.Stroke = DockTheme.TextDim;
            frame.StrokeThickness = 1.2;
            frame.Fill = Brushes.White;
            icon.Children.Add(frame);
            Path part = new Path();
            switch (kind)
            {
                case GuideKind.EdgeLeft:
                    part.Data = Geometry.Parse("M3.5,4.5 H9 V19.5 H3.5 Z");
                    break;
                case GuideKind.EdgeRight:
                    part.Data = Geometry.Parse("M15,4.5 H20.5 V19.5 H15 Z");
                    break;
                case GuideKind.Top:
                    part.Data = Geometry.Parse("M3.5,4.5 H20.5 V11 H3.5 Z");
                    break;
                case GuideKind.Bottom:
                    part.Data = Geometry.Parse("M3.5,13 H20.5 V19.5 H3.5 Z");
                    break;
                default:
                    part.Data = Geometry.Parse("M6.5,8 H17.5 V16.5 H6.5 Z");
                    break;
            }
            part.Fill = DockTheme.Accent;
            icon.Children.Add(part);
            return icon;
        }

        // DockGuides Private Members
        private const double ButtonSize = 32;
        private readonly Canvas layer;
        private readonly List<DockGuide> guides = new List<DockGuide>();
        private Border backdrop;
        private DockGroup compassGroup;
        private Rect compassBox = Rect.Empty;
        private DockGuide hovered;
        private bool shown;
    }
}

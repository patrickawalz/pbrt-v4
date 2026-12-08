// (not in pbrt-v4) TabStripPanel.cs
//
// The panel of a strip of tabs, one after the other. The tabs have a width each (the same for all): they share the room there is, so
// they grow narrower as there are more of them, to a least width (and no wider than a greatest width). When they do not fit at that width
// the strip scrolls (with the wheel of the mouse), the edge where more tabs are hidden fades out, and a tab can be brought into view.
// Whether the tabs are more than fit is told by OverflowChanged (for a button that lists them all).

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace controls
{
    // TabStripPanel Definition
    public sealed class TabStripPanel : Panel
    {
        // TabStripPanel Public Methods
        public TabStripPanel()
        {
            ClipToBounds = true;
        }

        // The room of a tab (its width with the space after it): the least that it is made, and the greatest
        public double MinSlot { get; set; } = 94;

        public double MaxSlot { get; set; } = 224;

        // The room kept at both ends of the strip, for the flared corners of the first and the last tab, which reach beyond them
        public double Gutter { get; set; } = 8;

        // The width of the edge that fades where tabs are hidden
        public double FadeWidth { get; set; } = 28;

        // Whether the tabs are more than fit at their least width
        public bool IsOverflowing
        {
            get { return overflowing; }
        }

        // Raised (after the layout) when the tabs come to be more than fit, or fit again
        public event EventHandler OverflowChanged;

        // The tab is brought into view when the strip is laid out next
        public void ScrollIntoView(UIElement tab)
        {
            reveal = tab;
            InvalidateArrange();
        }

        protected override Size MeasureOverride(Size available)
        {
            int count = VisibleCount();
            double room = double.IsInfinity(available.Width) ? double.PositiveInfinity : Math.Max(0, available.Width - 2 * Gutter);
            slot = SlotWidth(count, room);
            double height = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed)
                {
                    continue;
                }
                child.Measure(new Size(slot, double.IsInfinity(available.Height) ? double.PositiveInfinity : available.Height));
                height = Math.Max(height, child.DesiredSize.Height);
            }
            content = count * slot;
            bool over = !double.IsInfinity(room) && content > room + 0.5;
            if (over != overflowing)
            {
                overflowing = over;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (OverflowChanged != null)
                    {
                        OverflowChanged(this, EventArgs.Empty);
                    }
                }), DispatcherPriority.Loaded);
            }
            if (count == 0)
            {
                return new Size(0, 0);
            }
            double width = double.IsInfinity(room) ? content : Math.Min(content, room);
            return new Size(width + 2 * Gutter, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double room = Math.Max(0, final.Width - 2 * Gutter);
            double longest = Math.Max(0, content - room);
            if (reveal != null)
            {
                int index = 0;
                foreach (UIElement child in InternalChildren)
                {
                    if (child.Visibility == Visibility.Collapsed)
                    {
                        continue;
                    }
                    if (child == reveal)
                    {
                        double left = index * slot;
                        if (left < offset)
                        {
                            offset = left;
                        }
                        else if (left + slot > offset + room)
                        {
                            offset = left + slot - room;
                        }
                        break;
                    }
                    ++index;
                }
                reveal = null;
            }
            offset = Math.Max(0, Math.Min(offset, longest));
            double x = Gutter - offset;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed)
                {
                    continue;
                }
                child.Arrange(new Rect(x, 0, slot, final.Height));
                x += slot;
            }
            ShowFades(final.Width, longest);
            return final;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (overflowing)
            {
                offset -= Math.Sign(e.Delta) * Math.Max(40, slot / 2);
                InvalidateArrange();
                e.Handled = true;
            }
            base.OnMouseWheel(e);
        }

        // TabStripPanel Private Methods
        private int VisibleCount()
        {
            int count = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility != Visibility.Collapsed)
                {
                    ++count;
                }
            }
            return count;
        }

        private double SlotWidth(int count, double room)
        {
            if (count == 0)
            {
                return MinSlot;
            }
            if (double.IsInfinity(room))
            {
                return MaxSlot;
            }
            return Math.Max(MinSlot, Math.Min(MaxSlot, room / count));
        }

        // The edge that has tabs hidden beyond it fades out
        private void ShowFades(double width, double longest)
        {
            bool left = longest > 0 && offset > 0.5;
            bool right = longest > 0 && offset < longest - 0.5;
            if ((!left && !right) || width <= 2 * FadeWidth)
            {
                OpacityMask = null;
                return;
            }
            Color opaque = Color.FromArgb(255, 0, 0, 0);
            Color clear = Color.FromArgb(0, 0, 0, 0);
            // (in the units of the strip, from its left edge to its right: the box that a relative brush would use takes in the tabs that
            // are scrolled out of view, and puts the fades far from the edges that are seen)
            LinearGradientBrush mask = new LinearGradientBrush();
            mask.MappingMode = BrushMappingMode.Absolute;
            mask.StartPoint = new Point(0, 0);
            mask.EndPoint = new Point(width, 0);
            double fade = FadeWidth / width;
            mask.GradientStops.Add(new GradientStop(left ? clear : opaque, 0));
            mask.GradientStops.Add(new GradientStop(opaque, left ? fade : 0));
            mask.GradientStops.Add(new GradientStop(opaque, right ? 1 - fade : 1));
            mask.GradientStops.Add(new GradientStop(right ? clear : opaque, 1));
            OpacityMask = mask;
        }

        // TabStripPanel Private Members
        private double slot, content, offset;
        private bool overflowing;
        private UIElement reveal;
    }
}

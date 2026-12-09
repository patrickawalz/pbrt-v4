// (not in pbrt-v4) EdgeReveal.cs
//
// What makes an overlay of the film (the toolbar at its corner, the zoom bar at its bottom) show itself when the cursor comes to its
// place and fade out again a moment after the cursor has left, as the contextual toolbars of Photoshop do. The overlay is in a grid
// over the film; the grid gives the cursor.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace controls
{
    // EdgeReveal Definition
    internal sealed class EdgeReveal
    {
        // EdgeReveal Public Methods
        public EdgeReveal(FrameworkElement overlay, Grid host, Func<Point, bool> inPlace, Func<bool> holds = null)
        {
            this.overlay = overlay;
            overlay.Opacity = 0;
            overlay.IsHitTestVisible = false;
            hideTimer = new DispatcherTimer();
            hideTimer.Interval = TimeSpan.FromMilliseconds(700);
            hideTimer.Tick += (object sender, EventArgs e) =>
            {
                hideTimer.Stop();
                if (!this.overlay.IsMouseOver && (holds == null || !holds()))
                {
                    Fade(false);
                }
            };
            host.PreviewMouseMove += (object sender, MouseEventArgs e) =>
            {
                Point at = e.GetPosition(host);
                if (inPlace(at) || (shown && IsOver(e)))
                {
                    hideTimer.Stop();
                    Fade(true);
                }
                else if (shown && !hideTimer.IsEnabled)
                {
                    hideTimer.Start();
                }
            };
            host.MouseLeave += (object sender, MouseEventArgs e) =>
            {
                if (shown && !hideTimer.IsEnabled)
                {
                    hideTimer.Start();
                }
            };
        }

        // The overlay is shown, and stays while holds says so (the toolbar while an options bar is open)
        public void Show()
        {
            hideTimer.Stop();
            Fade(true);
        }

        // EdgeReveal Private Methods

        // On the overlay, or a few pixels around it
        private bool IsOver(MouseEventArgs e)
        {
            Point at = e.GetPosition(overlay);
            return at.X >= -12 && at.Y >= -12 && at.X <= overlay.ActualWidth + 12 && at.Y <= overlay.ActualHeight + 12;
        }

        private void Fade(bool on)
        {
            if (shown == on)
            {
                return;
            }
            shown = on;
            overlay.IsHitTestVisible = on;
            overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 120 : 250)));
        }

        // EdgeReveal Private Members
        private readonly FrameworkElement overlay;
        private readonly DispatcherTimer hideTimer;
        private bool shown;
    }
}

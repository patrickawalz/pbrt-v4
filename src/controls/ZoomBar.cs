// (not in pbrt-v4) ZoomBar.cs
//
// The zoom of the film as a bar over the bottom of the film, which shows itself when the cursor comes to the bottom of the film (see
// EdgeReveal): zoom out, the zoom (a drop box of the zoom levels), zoom in, fit on screen, and actual pixels.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace controls
{
    // ZoomBar Definition
    public sealed class ZoomBar : Border
    {
        // ZoomBar Public Methods
        public ZoomBar(ZoomPanel panel)
        {
            this.panel = panel;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 0, 12);
            Padding = new Thickness(3);
            Background = DockTheme.Floating;
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            IconButton zoomOut = new IconButton(Icons.Minus, "Zoom Out (Ctrl -)", 28);
            zoomOut.Click += (object sender, EventArgs e) => this.panel.ZoomOut();
            row.Children.Add(zoomOut);

            // The zoom, as a drop box of its levels
            levels = new ZoomComboBox();
            levels.Panel = panel;
            levels.Margin = new Thickness(2, 1, 2, 1);
            row.Children.Add(levels);

            IconButton zoomIn = new IconButton(Icons.Plus, "Zoom In (Ctrl +)", 28);
            zoomIn.Click += (object sender, EventArgs e) => this.panel.ZoomIn();
            row.Children.Add(zoomIn);
            Border line = new Border();
            line.Width = 1;
            line.Margin = new Thickness(4, 3, 4, 3);
            line.Background = DockTheme.CardLine;
            row.Children.Add(line);
            IconButton fit = new IconButton(Icons.Fit, "Fit On Screen (Ctrl 0)", 28);
            fit.Click += (object sender, EventArgs e) => this.panel.ZoomToFit();
            row.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual Pixels (Ctrl 1)", 28, true);
            actual.Click += (object sender, EventArgs e) => this.panel.Zoom100Percent();
            row.Children.Add(actual);
            Child = row;

        }

        // The bar shows itself when the cursor is in the lower part of the grid (the film is in), near its middle
        public void Attach(Grid host)
        {
            new EdgeReveal(this, host, (Point at) => at.Y > host.ActualHeight - ZoneHeight && Math.Abs(at.X - 0.5 * host.ActualWidth) < 280);
        }

        public const double ZoneHeight = 70;

        // ZoomBar Private Members
        private readonly ZoomPanel panel;
        private readonly ZoomComboBox levels;
    }
}

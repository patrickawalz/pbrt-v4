// (not in pbrt-v4) ImageToolbar.cs
//
// The toolbar over the film that shows itself when the cursor is at its corner (as Photoshop's tool buttons come to hand): the tools
// that say what the left button does on the film (hand, zoom, marquee) and the buttons for fit and 100%. It is put over a
// ZoomPanel in a grid and fades in as the cursor comes to the corner of the grid, and out again when the cursor leaves it.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace controls
{
    // ImageToolbar Definition
    public sealed class ImageToolbar : Border
    {
        // ImageToolbar Public Methods
        public ImageToolbar(ZoomPanel panel)
        {
            this.panel = panel;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(8);
            Padding = new Thickness(3);
            Background = new SolidColorBrush(Color.FromArgb(235, 0xf3, 0xf3, 0xf3));
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);

            StackPanel column = new StackPanel();
            hand = Tool(Icons.Hand, "Hand: drag to pan, double click to fit (H)", ZoomPanelMode.Move);
            zoom = Tool(Icons.Zoom, "Zoom: click to zoom in, Alt click to zoom out (Z)", ZoomPanelMode.Zoom);
            marquee = Tool(Icons.Marquee, "Marquee: drag a rectangle to zoom to it (M)", ZoomPanelMode.Rectangle);
            marquee.SetPath(Icons.Marquee, new double[] { 2.2, 2.2 });
            column.Children.Add(hand);
            column.Children.Add(zoom);
            column.Children.Add(marquee);
            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(3, 3, 3, 3);
            line.Background = DockTheme.CardLine;
            column.Children.Add(line);
            IconButton fit = new IconButton(Icons.Fit, "Fit on screen (Ctrl 0)", 28);
            fit.Click += (object sender, EventArgs e) => this.panel.ZoomToFit();
            column.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual pixels (Ctrl 1)", 28, true);
            actual.Click += (object sender, EventArgs e) => this.panel.Zoom100Percent();
            column.Children.Add(actual);
            Child = column;

            ShowMode();
        }

        // The tool that is on
        public ZoomPanelMode Mode
        {
            get { return panel.ZoomMode; }
            set
            {
                panel.ZoomMode = value;
                ShowMode();
            }
        }

        // The toolbar shows itself when the cursor is within CornerSize of the corner of the grid that it and the panel are in, or over
        // the toolbar itself
        public void Attach(Grid host)
        {
            new EdgeReveal(this, host, (Point at) => at.X < CornerSize && at.Y < CornerSize);
        }

        public const double CornerSize = 90;

        // ImageToolbar Private Methods
        private IconButton Tool(string path, string toolTip, ZoomPanelMode mode)
        {
            IconButton button = new IconButton(path, toolTip, 28);
            button.Click += (object sender, EventArgs e) => Mode = mode;
            return button;
        }

        private void ShowMode()
        {
            hand.IsOn = panel.ZoomMode == ZoomPanelMode.Move;
            zoom.IsOn = panel.ZoomMode == ZoomPanelMode.Zoom;
            marquee.IsOn = panel.ZoomMode == ZoomPanelMode.Rectangle;
        }

        // ImageToolbar Private Members
        private readonly ZoomPanel panel;
        private readonly IconButton hand, zoom, marquee;
    }
}

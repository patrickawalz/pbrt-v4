// (not in pbrt-v4) ZoomBar.cs
//
// The zoom of the film as a bar over the bottom of the film, which shows itself when the cursor comes to the bottom of the film (see
// EdgeReveal): zoom out, the zoom (a click on it opens the list of the zoom levels), zoom in, fit on screen, and actual pixels.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
            Background = new SolidColorBrush(Color.FromArgb(235, 0xf3, 0xf3, 0xf3));
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            IconButton zoomOut = new IconButton(Icons.Minus, "Zoom out (Ctrl -)", 28);
            zoomOut.Click += (object sender, EventArgs e) => this.panel.ZoomOut();
            row.Children.Add(zoomOut);

            // The zoom, with the arrow of a list
            level = new Border();
            level.MinWidth = 78;
            level.Height = 28;
            level.Background = Brushes.Transparent;
            level.CornerRadius = new CornerRadius(2);
            level.ToolTip = "Zoom levels";
            StackPanel readout = new StackPanel();
            readout.Orientation = Orientation.Horizontal;
            readout.HorizontalAlignment = HorizontalAlignment.Center;
            readout.VerticalAlignment = VerticalAlignment.Center;
            text = new TextBlock();
            text.Foreground = DockTheme.Text;
            text.VerticalAlignment = VerticalAlignment.Center;
            readout.Children.Add(text);
            FrameworkElement arrow = Icons.Draw(Icons.Chevron, DockTheme.TextDim, 14);
            arrow.Margin = new Thickness(3, 0, 0, 0);
            readout.Children.Add(arrow);
            level.Child = readout;
            level.MouseEnter += (object sender, MouseEventArgs e) => level.Background = DockTheme.Hover;
            level.MouseLeave += (object sender, MouseEventArgs e) => level.Background = Brushes.Transparent;
            level.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => OpenLevels();
            row.Children.Add(level);

            IconButton zoomIn = new IconButton(Icons.Plus, "Zoom in (Ctrl +)", 28);
            zoomIn.Click += (object sender, EventArgs e) => this.panel.ZoomIn();
            row.Children.Add(zoomIn);
            Border line = new Border();
            line.Width = 1;
            line.Margin = new Thickness(4, 3, 4, 3);
            line.Background = DockTheme.CardLine;
            row.Children.Add(line);
            IconButton fit = new IconButton(Icons.Fit, "Fit on screen (Ctrl 0)", 28);
            fit.Click += (object sender, EventArgs e) => this.panel.ZoomToFit();
            row.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual pixels (Ctrl 1)", 28, true);
            actual.Click += (object sender, EventArgs e) => this.panel.Zoom100Percent();
            row.Children.Add(actual);
            Child = row;

            panel.ZoomFactorChanged += (object sender, EventArgs e) => ShowZoom();
            ShowZoom();
        }

        // The bar shows itself when the cursor is in the lower part of the grid (the film is in), near its middle
        public void Attach(Grid host)
        {
            new EdgeReveal(this, host, (Point at) => at.Y > host.ActualHeight - ZoneHeight && Math.Abs(at.X - 0.5 * host.ActualWidth) < 280);
        }

        public const double ZoneHeight = 70;

        // ZoomBar Private Methods
        private static string ZoomText(double factor)
        {
            return (100 * factor).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        private void ShowZoom()
        {
            text.Text = ZoomText(panel.ZoomFactor);
        }

        // The list: Fit, and the levels
        private void OpenLevels()
        {
            ContextMenu menu = new ContextMenu();
            MenuItem fit = new MenuItem();
            fit.Header = "Fit";
            fit.Click += (object sender, RoutedEventArgs e) => panel.ZoomToFit();
            menu.Items.Add(fit);
            for (int i = 0; i < ZoomPanel.LevelCount; ++i)
            {
                double factor = ZoomPanel.Level(i);
                MenuItem item = new MenuItem();
                item.Header = ZoomText(factor);
                item.Click += (object sender, RoutedEventArgs e) => panel.ZoomTo(factor);
                menu.Items.Add(item);
            }
            menu.PlacementTarget = level;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }

        // ZoomBar Private Members
        private readonly ZoomPanel panel;
        private readonly Border level;
        private readonly TextBlock text;
    }
}

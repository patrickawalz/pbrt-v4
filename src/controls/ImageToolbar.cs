// (not in pbrt-v4) ImageToolbar.cs
//
// The toolbar over the film that shows itself when the cursor is at its corner (as Photoshop's tool buttons come to hand): the tools
// that say what the left button does on the film (hand, zoom, marquee, and for the importance mask the brush, the eraser and the selection)
// and the buttons for fit and 100%. Under it comes the contextual bar of the mask tools (PaintOptionsBar), which is there while one of them is
// on. It is put over a ZoomPanel in a grid and fades in as the cursor comes to the corner of the grid, and out again when the cursor leaves it.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace controls
{
    // ImageToolbar Definition
    public sealed class ImageToolbar : StackPanel
    {
        // ImageToolbar Public Methods
        public ImageToolbar(ZoomPanel panel)
        {
            this.panel = panel;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(8);
            Orientation = Orientation.Vertical;

            Border tools = new Border();
            tools.Padding = new Thickness(3);
            tools.Background = DockTheme.Floating;
            tools.BorderBrush = DockTheme.CardLine;
            tools.BorderThickness = new Thickness(1);
            tools.CornerRadius = new CornerRadius(4);
            tools.HorizontalAlignment = HorizontalAlignment.Left;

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
            brush = Tool(Icons.BrushTool, "Importance brush: paint where the render should take more samples (B)", ZoomPanelMode.Paint);
            eraser = Tool(Icons.EraserTool, "Importance eraser (E)", ZoomPanelMode.Erase);
            selectTool = Tool(Icons.SelectRegion, "Selection: drag a rectangle that limits the painting, click to take it away (S)", ZoomPanelMode.Select);
            selectTool.SetPath(Icons.SelectRegion, new double[] { 2.2, 2.2 });
            column.Children.Add(brush);
            column.Children.Add(eraser);
            column.Children.Add(selectTool);
            Border line2 = new Border();
            line2.Height = 1;
            line2.Margin = new Thickness(3, 3, 3, 3);
            line2.Background = DockTheme.CardLine;
            column.Children.Add(line2);
            IconButton fit = new IconButton(Icons.Fit, "Fit On Screen (Ctrl 0)", 28);
            fit.Click += (object sender, EventArgs e) => this.panel.ZoomToFit();
            column.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual Pixels (Ctrl 1)", 28, true);
            actual.Click += (object sender, EventArgs e) => this.panel.Zoom100Percent();
            column.Children.Add(actual);
            tools.Child = column;
            Children.Add(tools);

            Options = new PaintOptionsBar();
            Options.Margin = new Thickness(0, 4, 0, 0);
            Options.Visibility = Visibility.Collapsed;
            Children.Add(Options);

            ShowMode();
        }

        // The contextual bar under the tools: the brush, the selection and the overlay of the importance mask
        public PaintOptionsBar Options { get; private set; }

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
            brush.IsOn = panel.ZoomMode == ZoomPanelMode.Paint;
            eraser.IsOn = panel.ZoomMode == ZoomPanelMode.Erase;
            selectTool.IsOn = panel.ZoomMode == ZoomPanelMode.Select;
            // (the contextual bar is there for the tools of the mask; the selection has no brush)
            bool paints = panel.ZoomMode == ZoomPanelMode.Paint || panel.ZoomMode == ZoomPanelMode.Erase;
            bool masks = paints || panel.ZoomMode == ZoomPanelMode.Select;
            Options.Visibility = masks ? Visibility.Visible : Visibility.Collapsed;
            Options.ShowBrush(paints);
        }

        // ImageToolbar Private Members
        private readonly ZoomPanel panel;
        private readonly IconButton hand, zoom, marquee, brush, eraser, selectTool;
    }

    // PaintOptionsBar Definition: the contextual bar of the mask tools, under the vertical tool bar
    public sealed class PaintOptionsBar : Border
    {
        // PaintOptionsBar Public Methods
        public PaintOptionsBar()
        {
            Padding = new Thickness(6);
            Background = DockTheme.Floating;
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            HorizontalAlignment = HorizontalAlignment.Left;
            Width = 168;

            StackPanel column = new StackPanel();
            title = new TextBlock();
            title.Text = "Importance mask";
            title.Foreground = DockTheme.Text;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 0, 4);
            column.Children.Add(title);
            brushRows = new StackPanel();
            size = Row(brushRows, "Size", 1, 400, 24);
            flow = Row(brushRows, "Intensity", 0, 100, 100);
            hardness = Row(brushRows, "Hardness", 0, 100, 50);
            column.Children.Add(brushRows);
            blend = Row(column, "Mix with flat", 0, 100, 50);
            blend.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                if (BlendChanged != null)
                {
                    BlendChanged(this, EventArgs.Empty);
                }
            };
            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.Margin = new Thickness(0, 6, 0, 0);
            buttons.Children.Add(Command("Fill", "Fill the selection (or the image) with the intensity", () => Raise(FillClicked)));
            buttons.Children.Add(Command("Clear", "Make the whole mask black again", () => Raise(ClearClicked)));
            buttons.Children.Add(Command("Deselect", "Take the selection away", () => Raise(DeselectClicked)));
            column.Children.Add(buttons);
            overlay = new CheckBox();
            overlay.Content = "Show the mask";
            overlay.IsChecked = true;
            overlay.Foreground = DockTheme.Text;
            overlay.Margin = new Thickness(0, 6, 0, 0);
            overlay.Checked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            overlay.Unchecked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            column.Children.Add(overlay);
            Child = column;
        }

        // The radius of the brush (pixels of the image), the value it paints (0 to 1), and how much of the radius is whole (0 to 1)
        public double Radius { get { return size.Value / 2; } }

        public double Intensity { get { return flow.Value / 100; } }

        public double Hardness { get { return hardness.Value / 100; } }

        // The share of the importance that the mask is (0 to 1)
        public double Blend
        {
            get { return blend.Value / 100; }
            set { blend.Value = value * 100; }
        }

        public bool ShowsOverlay { get { return overlay.IsChecked == true; } }

        public void GrowBrush(double factor)
        {
            size.Value = Math.Max(size.Minimum, Math.Min(size.Maximum, size.Value * factor));
        }

        public event EventHandler FillClicked, ClearClicked, DeselectClicked, OverlayChanged, BlendChanged, BrushChanged;

        public void ShowBrush(bool brush)
        {
            brushRows.Visibility = brush ? Visibility.Visible : Visibility.Collapsed;
            title.Text = brush ? "Importance brush" : "Importance selection";
        }

        // PaintOptionsBar Private Methods
        private Slider Row(Panel parent, string label, double minimum, double maximum, double value)
        {
            TextBlock text = new TextBlock();
            text.Text = label;
            text.Foreground = DockTheme.TextDim;
            text.FontSize = 11;
            Slider slider = new Slider();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.Margin = new Thickness(0, 0, 0, 2);
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => Raise(BrushChanged);
            parent.Children.Add(text);
            parent.Children.Add(slider);
            return slider;
        }

        private Button Command(string text, string toolTip, Action action)
        {
            Button button = new Button();
            button.Content = text;
            button.ToolTip = toolTip;
            button.Padding = new Thickness(6, 2, 6, 2);
            button.Margin = new Thickness(0, 0, 4, 0);
            button.Click += (object sender, RoutedEventArgs e) => action();
            return button;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        // PaintOptionsBar Private Members
        private readonly TextBlock title;
        private readonly StackPanel brushRows;
        private readonly Slider size, flow, hardness, blend;
        private readonly CheckBox overlay;
    }
}

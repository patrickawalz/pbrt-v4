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
using System.Windows.Shapes;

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

            // The tools of the film (hand, zoom, marquee, fit, 100%) are one group, and those of the importance mask (brush, eraser, selection, and
            // what can be done with a selection) are another under it, the same space between them as there is around them
            StackPanel column = new StackPanel();
            hand = Tool(Icons.Hand, "Hand: drag to pan, double click to fit (H)", ZoomPanelMode.Move);
            zoom = Tool(Icons.Zoom, "Zoom: click to zoom in, Alt click to zoom out (Z)", ZoomPanelMode.Zoom);
            marquee = Tool(Icons.Marquee, "Marquee: drag a rectangle to zoom to it (M)", ZoomPanelMode.Rectangle);
            marquee.SetPath(Icons.Marquee, new double[] { 2.2, 2.2 });
            column.Children.Add(hand);
            column.Children.Add(zoom);
            column.Children.Add(marquee);
            column.Children.Add(Line());
            IconButton fit = new IconButton(Icons.Fit, "Fit On Screen (Ctrl 0)", 28);
            fit.Click += (object sender, EventArgs e) => this.panel.ZoomToFit();
            column.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual Pixels (Ctrl 1)", 28, true);
            actual.Click += (object sender, EventArgs e) => this.panel.Zoom100Percent();
            column.Children.Add(actual);
            Children.Add(Group(column));

            StackPanel noise = new StackPanel();
            brush = Tool(Icons.BrushTool, "Importance brush: paint where the render should take more samples (B)", ZoomPanelMode.Paint);
            eraser = Tool(Icons.EraserTool, "Importance eraser (E)", ZoomPanelMode.Erase);
            selectTool = Tool(Icons.SelectRectangle, "", ZoomPanelMode.Select);
            selectTool.HasFlyout = true;
            selectTool.LongPressed += (object sender, EventArgs e) => OpenFlyout();
            noise.Children.Add(brush);
            noise.Children.Add(eraser);
            noise.Children.Add(selectTool);
            // (what can be done with the selection, there while there is one, and the mask itself, there once something is painted)
            contextual = new StackPanel();
            contextual.Children.Add(Line());
            fill = Command(Icons.FillSelection, "Fill the selection with the intensity of the brush", () => Raise(FillClicked));
            invert = Command(Icons.InvertSelection, "Invert the selection (Ctrl Shift I)", () => Raise(InvertClicked));
            deselect = Command(Icons.DeselectRegion, "Deselect (Ctrl D)", () => Raise(DeselectClicked));
            clear = Command(Icons.ClearMask, "Clear the mask: the whole image is black again", () => Raise(ClearClicked));
            contextual.Children.Add(fill);
            contextual.Children.Add(invert);
            contextual.Children.Add(deselect);
            contextual.Children.Add(clear);
            noise.Children.Add(contextual);
            Children.Add(Group(noise));

            Options = new PaintOptionsBar();
            Options.Visibility = Visibility.Collapsed;
            Children.Add(Options);

            SetShape(SelectionShape.Rectangle);
            SetContext(false, false);
            ShowMode();
        }

        // The next shape of the selection (Shift S)
        public void CycleShape()
        {
            Mode = ZoomPanelMode.Select;
            SetShape((SelectionShape)(((int)panel.SelectionShape + 1) % shapes.Length));
        }

        // Raised by the buttons for what can be done with a selection and with the mask
        public event EventHandler FillClicked, InvertClicked, DeselectClicked, ClearClicked;

        // What the contextual buttons are for: fill, invert and deselect when there is a selection, clear when something is painted
        public void SetContext(bool selection, bool painted)
        {
            fill.Visibility = selection ? Visibility.Visible : Visibility.Collapsed;
            invert.Visibility = selection ? Visibility.Visible : Visibility.Collapsed;
            deselect.Visibility = selection ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = painted ? Visibility.Visible : Visibility.Collapsed;
            contextual.Visibility = selection || painted ? Visibility.Visible : Visibility.Collapsed;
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
            new EdgeReveal(this, host, (Point at) => at.X < CornerSize && at.Y < CornerSize, () => flyout != null && flyout.IsOpen);
        }

        public const double CornerSize = 90;

        // ImageToolbar Private Methods
        private IconButton Tool(string path, string toolTip, ZoomPanelMode mode)
        {
            IconButton button = new IconButton(path, toolTip, 28);
            button.Click += (object sender, EventArgs e) => Mode = mode;
            return button;
        }

        private Border Group(UIElement content)
        {
            Border group = new Border();
            group.Padding = new Thickness(3);
            group.Background = DockTheme.Floating;
            group.BorderBrush = DockTheme.CardLine;
            group.BorderThickness = new Thickness(1);
            group.CornerRadius = new CornerRadius(4);
            group.HorizontalAlignment = HorizontalAlignment.Left;
            group.Margin = new Thickness(0, 0, 0, 8);
            group.Child = content;
            return group;
        }

        private static Border Line()
        {
            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(3, 3, 3, 3);
            line.Background = DockTheme.CardLine;
            return line;
        }

        private IconButton Command(string path, string toolTip, Action action)
        {
            IconButton button = new IconButton(path, toolTip, 28);
            button.Click += (object sender, EventArgs e) => action();
            return button;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        // The drawing and the tip of the selection tool are those of the shape it makes
        private void SetShape(SelectionShape shape)
        {
            panel.SelectionShape = shape;
            ShapeInfo info = shapes[(int)shape];
            selectTool.SetPath(info.Icon, new double[] { 2.2, 2.2 });
            selectTool.ToolTip = info.Name + " (S, Shift S for the next shape): hold the button for the other shapes. Shift adds to the selection, Alt takes away from it";
        }

        // The flyout of the shapes, as the one of the marquee of Photoshop: a list at the side of the tool
        private void OpenFlyout()
        {
            if (flyout == null)
            {
                flyout = new System.Windows.Controls.Primitives.Popup();
                flyout.PlacementTarget = selectTool;
                flyout.Placement = System.Windows.Controls.Primitives.PlacementMode.Right;
                flyout.HorizontalOffset = 4;
                flyout.StaysOpen = false;
                flyout.AllowsTransparency = true;
                Border frame = new Border();
                frame.Padding = new Thickness(3);
                frame.Background = DockTheme.Floating;
                frame.BorderBrush = DockTheme.CardLine;
                frame.BorderThickness = new Thickness(1);
                frame.CornerRadius = new CornerRadius(4);
                StackPanel list = new StackPanel();
                flyoutChecks = new Path[shapes.Length];
                for (int i = 0; i < shapes.Length; ++i)
                {
                    SelectionShape shape = (SelectionShape)i;
                    ShapeInfo info = shapes[i];
                    Grid row = new Grid();
                    row.Height = 26;
                    row.MinWidth = 210;
                    row.Background = Brushes.Transparent;
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Path check = new Path();
                    check.Data = Geometry.Parse("M4,9 L7.5,12.5 L14,5.5");
                    check.Stroke = DockTheme.Text;
                    check.StrokeThickness = 1.6;
                    check.HorizontalAlignment = HorizontalAlignment.Center;
                    check.VerticalAlignment = VerticalAlignment.Center;
                    flyoutChecks[i] = check;
                    Grid.SetColumn(check, 0);
                    row.Children.Add(check);
                    FrameworkElement drawing = Icons.Draw(info.Icon, DockTheme.Text, 18);
                    drawing.HorizontalAlignment = HorizontalAlignment.Center;
                    drawing.VerticalAlignment = VerticalAlignment.Center;
                    Viewbox icon = new Viewbox();
                    icon.Width = 18;
                    icon.Height = 18;
                    icon.Child = drawing;
                    icon.HorizontalAlignment = HorizontalAlignment.Center;
                    icon.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(icon, 1);
                    row.Children.Add(icon);
                    TextBlock name = new TextBlock();
                    name.Text = info.Name;
                    name.Foreground = DockTheme.Text;
                    name.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(name, 2);
                    row.Children.Add(name);
                    TextBlock key = new TextBlock();
                    key.Text = info.Key;
                    key.Foreground = DockTheme.TextDim;
                    key.Margin = new Thickness(18, 0, 6, 0);
                    key.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(key, 3);
                    row.Children.Add(key);
                    row.MouseEnter += (object sender, MouseEventArgs e) => row.Background = DockTheme.ButtonHover;
                    row.MouseLeave += (object sender, MouseEventArgs e) => row.Background = Brushes.Transparent;
                    row.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
                    {
                        flyout.IsOpen = false;
                        Mode = ZoomPanelMode.Select;
                        SetShape(shape);
                        e.Handled = true;
                    };
                    list.Children.Add(row);
                }
                frame.Child = list;
                flyout.Child = frame;
            }
            for (int i = 0; i < flyoutChecks.Length; ++i)
            {
                flyoutChecks[i].Visibility = i == (int)panel.SelectionShape ? Visibility.Visible : Visibility.Hidden;
            }
            flyout.IsOpen = true;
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
        private readonly IconButton fill, invert, deselect, clear;
        private readonly StackPanel contextual;
        private System.Windows.Controls.Primitives.Popup flyout;
        private Path[] flyoutChecks;

        // The shapes of the selection in the order of SelectionShape: the name, the drawing and the key that is shown in the flyout
        private struct ShapeInfo
        {
            public string Name, Icon, Key;

            public ShapeInfo(string name, string icon, string key)
            {
                Name = name;
                Icon = icon;
                Key = key;
            }
        }

        private static readonly ShapeInfo[] shapes =
        {
            new ShapeInfo("Rectangular Selection", Icons.SelectRectangle, "S"),
            new ShapeInfo("Elliptical Selection", Icons.SelectEllipse, "Shift S"),
            new ShapeInfo("Single Row Selection", Icons.SelectRow, ""),
            new ShapeInfo("Single Column Selection", Icons.SelectColumn, ""),
            new ShapeInfo("Lasso Selection", Icons.SelectLasso, ""),
            new ShapeInfo("Polygonal Lasso Selection (closed piecewise shape)", Icons.SelectPolygon, "")
        };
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

        public event EventHandler OverlayChanged, BlendChanged, BrushChanged;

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

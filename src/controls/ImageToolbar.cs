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
using System.Windows.Media.Imaging;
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
            // (the shapes that are lines of ants are dashed, as the selection is; the lasso is the rope itself)
            selectTool.SetPath(info.Icon, info.Dashed ? new double[] { 2.2, 2.2 } : null);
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
                flyoutRows = new Grid[shapes.Length];
                for (int i = 0; i < shapes.Length; ++i)
                {
                    if (i == 4)
                    {
                        // (the marquees, then the lassos)
                        Border divider = Line();
                        divider.Margin = new Thickness(2, 3, 2, 3);
                        list.Children.Add(divider);
                    }
                    SelectionShape shape = (SelectionShape)i;
                    ShapeInfo info = shapes[i];
                    Grid row = new Grid();
                    row.Height = 26;
                    row.MinWidth = 250;
                    row.Background = Brushes.Transparent;
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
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
                    Path glyph = new Path();
                    glyph.Data = Geometry.Parse(info.Icon);
                    glyph.Stroke = DockTheme.Text;
                    glyph.StrokeThickness = 1.6;
                    glyph.StrokeLineJoin = PenLineJoin.Round;
                    glyph.StrokeStartLineCap = PenLineCap.Round;
                    glyph.StrokeEndLineCap = PenLineCap.Round;
                    glyph.StrokeDashArray = info.Dashed ? new DoubleCollection(new double[] { 1.6, 1.3 }) : null;
                    glyph.Width = 24;
                    glyph.Height = 24;
                    Viewbox icon = new Viewbox();
                    icon.Width = 20;
                    icon.Height = 20;
                    icon.Child = glyph;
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
                    row.MouseLeave += (object sender, MouseEventArgs e) => row.Background = shape == panel.SelectionShape ? DockTheme.Checked : Brushes.Transparent;
                    row.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
                    {
                        flyout.IsOpen = false;
                        Mode = ZoomPanelMode.Select;
                        SetShape(shape);
                        e.Handled = true;
                    };
                    flyoutRows[i] = row;
                    list.Children.Add(row);
                }
                frame.Child = list;
                flyout.Child = frame;
            }
            for (int i = 0; i < flyoutChecks.Length; ++i)
            {
                flyoutChecks[i].Visibility = i == (int)panel.SelectionShape ? Visibility.Visible : Visibility.Hidden;
                flyoutRows[i].Background = i == (int)panel.SelectionShape ? DockTheme.Checked : Brushes.Transparent;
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
            // (the brush window is there for the brush and the eraser)
            bool paints = panel.ZoomMode == ZoomPanelMode.Paint || panel.ZoomMode == ZoomPanelMode.Erase;
            Options.Visibility = paints ? Visibility.Visible : Visibility.Collapsed;
        }

        // ImageToolbar Private Members
        private readonly ZoomPanel panel;
        private readonly IconButton hand, zoom, marquee, brush, eraser, selectTool;
        private readonly IconButton fill, invert, deselect, clear;
        private readonly StackPanel contextual;
        private System.Windows.Controls.Primitives.Popup flyout;
        private Path[] flyoutChecks;
        private Grid[] flyoutRows;

        // The shapes of the selection in the order of SelectionShape: the name, the drawing and the key that is shown in the flyout
        private struct ShapeInfo
        {
            public string Name, Icon, Key;
            public bool Dashed;

            public ShapeInfo(string name, string icon, string key, bool dashed)
            {
                Name = name;
                Icon = icon;
                Key = key;
                Dashed = dashed;
            }
        }

        private static readonly ShapeInfo[] shapes =
        {
            new ShapeInfo("Rectangular Selection", Icons.SelectRectangle, "S", true),
            new ShapeInfo("Elliptical Selection", Icons.SelectEllipse, "Shift S", true),
            new ShapeInfo("Single Row Selection", Icons.SelectRow, "", true),
            new ShapeInfo("Single Column Selection", Icons.SelectColumn, "", true),
            new ShapeInfo("Lasso Selection", Icons.SelectLasso, "", false),
            new ShapeInfo("Polygonal Lasso Selection", Icons.SelectPolygon, "", true)
        };
    }

    // PaintOptionsBar Definition: the brush window of the importance mask, under the vertical tool bar (a smaller one than that of Photoshop: the mask
    // is a grey that the brush paints toward, so it has no colour, no texture and no scattering)
    public sealed class PaintOptionsBar : Border
    {
        // PaintOptionsBar Public Methods
        public PaintOptionsBar()
        {
            Background = DockTheme.Floating;
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            HorizontalAlignment = HorizontalAlignment.Left;
            Width = 252;

            StackPanel column = new StackPanel();
            column.Children.Add(Section(Header("Brush"), false));
            // The stroke that the brush makes with these settings (made by the viewer with the painter of the mask, so that it is the stroke itself)
            preview = new Image();
            preview.Stretch = Stretch.None;
            preview.Height = PreviewHeight;
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            Border previewFrame = new Border();
            previewFrame.Background = Brushes.White;
            previewFrame.BorderBrush = DockTheme.CardLine;
            previewFrame.BorderThickness = new Thickness(1);
            previewFrame.Margin = new Thickness(8, 8, 8, 0);
            previewFrame.Child = preview;
            column.Children.Add(previewFrame);

            StackPanel tips = new StackPanel();
            tips.Orientation = Orientation.Horizontal;
            tips.Margin = new Thickness(8, 8, 8, 2);
            TextBlock tipLabel = new TextBlock();
            tipLabel.Text = "Tip";
            tipLabel.Foreground = DockTheme.TextDim;
            tipLabel.Width = 60;
            tipLabel.VerticalAlignment = VerticalAlignment.Center;
            tips.Children.Add(tipLabel);
            round = new IconButton("M12,4.5 A7.5,7.5 0 1 0 12.01,4.5 Z", "Round tip", 28);
            square = new IconButton("M5,5 H19 V19 H5 Z", "Square tip", 28);
            round.IsOn = true;
            round.Click += (object sender, EventArgs e) => SetTip(false);
            square.Click += (object sender, EventArgs e) => SetTip(true);
            tips.Children.Add(round);
            tips.Children.Add(square);
            column.Children.Add(tips);

            StackPanel shape = new StackPanel();
            shape.Margin = new Thickness(8, 4, 8, 4);
            size = Row(shape, "Size", 1, 400, 48, " px");
            hardness = Row(shape, "Hardness", 0, 100, 50, " %");
            spacing = Row(shape, "Spacing", 1, 100, 12, " %");
            column.Children.Add(shape);
            column.Children.Add(Line());

            StackPanel paint = new StackPanel();
            paint.Margin = new Thickness(8, 4, 8, 4);
            flow = Row(paint, "Intensity", 0, 100, 100, " %");
            smoothing = Row(paint, "Smoothing", 0, 100, 20, " %");
            pressureSize = Check(paint, "Pen pressure changes size", true);
            pressureFlow = Check(paint, "Pen pressure changes intensity", false);
            column.Children.Add(paint);
            column.Children.Add(Line());

            TextBlock hint = new TextBlock();
            hint.Text = "[ and ] change the size. The ring at the cursor is the size; the pen end that erases erases the mask.";
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Foreground = DockTheme.TextDim;
            hint.FontSize = 11;
            hint.Margin = new Thickness(8, 6, 8, 8);
            column.Children.Add(hint);
            Child = column;
        }

        public const int PreviewWidth = 234;

        public const int PreviewHeight = 54;

        // The radius of the brush (pixels of the image), the value it paints (0 to 1), and how much of the radius is whole (0 to 1)
        public double Radius { get { return size.Value / 2; } }

        public double Intensity { get { return flow.Value / 100; } }

        public double Hardness { get { return hardness.Value / 100; } }

        // The distance between the stamps as a share of the diameter, and how far the stroke follows the pen late (0 to 1: 0 follows it exactly)
        public double Spacing { get { return spacing.Value / 100; } }

        public double Smoothing { get { return smoothing.Value / 100; } }

        public bool SquareTip { get { return square.IsOn; } }

        public bool PressureChangesSize { get { return pressureSize.IsChecked == true; } }

        public bool PressureChangesIntensity { get { return pressureFlow.IsChecked == true; } }

        public void GrowBrush(double factor)
        {
            size.Value = Math.Max(size.Minimum, Math.Min(size.Maximum, size.Value * factor));
        }

        // The picture of the stroke: grey values, white where nothing is painted, PreviewWidth by PreviewHeight
        public void SetPreview(byte[] grey)
        {
            preview.Source = BitmapSource.Create(PreviewWidth, PreviewHeight, 96, 96, PixelFormats.Gray8, null, grey, PreviewWidth);
        }

        public event EventHandler BrushChanged;

        // PaintOptionsBar Private Methods
        private void SetTip(bool squareTip)
        {
            square.IsOn = squareTip;
            round.IsOn = !squareTip;
            Raise();
        }

        private static TextBlock Header(string text)
        {
            TextBlock title = new TextBlock();
            title.Text = text;
            title.Foreground = DockTheme.Text;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(8, 4, 8, 4);
            return title;
        }

        private static Border Section(UIElement content, bool line)
        {
            Border section = new Border();
            section.BorderBrush = DockTheme.CardLine;
            section.BorderThickness = new Thickness(0, 0, 0, 1);
            section.Child = content;
            return section;
        }

        private static Border Line()
        {
            Border line = new Border();
            line.Height = 1;
            line.Background = DockTheme.CardLine;
            return line;
        }

        // A slider with its name, and its value in the units, over it
        private Slider Row(Panel parent, string label, double minimum, double maximum, double value, string units)
        {
            Grid heading = new Grid();
            TextBlock text = new TextBlock();
            text.Text = label;
            text.Foreground = DockTheme.TextDim;
            text.FontSize = 11;
            TextBlock number = new TextBlock();
            number.Foreground = DockTheme.Text;
            number.FontSize = 11;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            heading.Children.Add(text);
            heading.Children.Add(number);
            Slider slider = new Slider();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.Margin = new Thickness(0, 0, 0, 4);
            number.Text = Math.Round(value) + units;
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = Math.Round(slider.Value) + units;
                Raise();
            };
            parent.Children.Add(heading);
            parent.Children.Add(slider);
            return slider;
        }

        private CheckBox Check(Panel parent, string text, bool on)
        {
            CheckBox box = new CheckBox();
            box.Content = text;
            box.IsChecked = on;
            box.Foreground = DockTheme.Text;
            box.Margin = new Thickness(0, 2, 0, 2);
            box.Checked += (object sender, RoutedEventArgs e) => Raise();
            box.Unchecked += (object sender, RoutedEventArgs e) => Raise();
            parent.Children.Add(box);
            return box;
        }

        private void Raise()
        {
            if (BrushChanged != null)
            {
                BrushChanged(this, EventArgs.Empty);
            }
        }

        // PaintOptionsBar Private Members
        private readonly Image preview;
        private readonly IconButton round, square;
        private readonly Slider size, hardness, spacing, flow, smoothing;
        private readonly CheckBox pressureSize, pressureFlow;
    }
}

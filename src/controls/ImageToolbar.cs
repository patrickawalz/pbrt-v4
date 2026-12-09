// (not in pbrt-v4) ImageToolbar.cs
//
// The toolbar over the film that shows itself when the cursor is at its corner (as Photoshop's tool buttons come to hand): the tools
// that say what the left button does on the film (hand, zoom, marquee, and for the importance mask the brush, the eraser and the selection)
// and the buttons for fit and 100%. Under it comes the contextual bar of the mask tools (PaintOptionsBar), which is there while one of them is
// on. It is put over a ZoomPanel in a grid and fades in as the cursor comes to the corner of the grid, and out again when the cursor leaves it.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            wand = Tool(Icons.Wand, "Magic wand: click to select the pixels of the film that are like the one clicked (W)", ZoomPanelMode.Wand);
            noise.Children.Add(wand);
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

        // The brush window of the importance mask (a panel of the dock: the Window menu opens it)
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
        // The flyout of the selection shapes (style C): a grid of the shapes, three across, with the name and the way of using the one that is under the
        // cursor (or the one that is on) under it. It opens to the right of the button, as a menu does, with the shadow of one
        private void OpenFlyout()
        {
            if (flyout == null)
            {
                flyout = new System.Windows.Controls.Primitives.Popup();
                flyout.PlacementTarget = selectTool;
                // (to the right of the button; the left of it only where the screen has no room on the right)
                flyout.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
                flyout.CustomPopupPlacementCallback = (Size popupSize, Size targetSize, Point offset) => new System.Windows.Controls.Primitives.CustomPopupPlacement[]
                {
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(targetSize.Width - 6, -8), System.Windows.Controls.Primitives.PopupPrimaryAxis.None),
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(6 - popupSize.Width, -8), System.Windows.Controls.Primitives.PopupPrimaryAxis.None)
                };
                flyout.StaysOpen = false;
                flyout.AllowsTransparency = true;
                Border frame = new Border();
                frame.Padding = new Thickness(6);
                frame.Background = DockTheme.Floating;
                frame.BorderBrush = DockTheme.CardLine;
                frame.BorderThickness = new Thickness(1);
                frame.CornerRadius = new CornerRadius(6);
                // (the menu drop shadow, in the room around the frame that the transparent popup leaves for it)
                frame.Margin = new Thickness(12);
                frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 315, Opacity = 0.45, Color = Colors.Black };
                StackPanel column = new StackPanel();
                column.Width = 3 * 52;
                UniformGrid grid = new UniformGrid();
                grid.Columns = 3;
                flyoutCells = new Border[shapes.Length];
                for (int i = 0; i < shapes.Length; ++i)
                {
                    int index = i;
                    ShapeInfo info = shapes[i];
                    Border cell = new Border();
                    cell.Height = 40;
                    cell.Margin = new Thickness(1);
                    cell.CornerRadius = new CornerRadius(4);
                    cell.BorderThickness = new Thickness(1);
                    cell.Background = Brushes.Transparent;
                    cell.ToolTip = null;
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
                    icon.Width = 24;
                    icon.Height = 24;
                    icon.Child = glyph;
                    cell.Child = icon;
                    cell.MouseEnter += (object sender, MouseEventArgs e) => ShowFlyoutName(index);
                    cell.MouseLeave += (object sender, MouseEventArgs e) => ShowFlyoutName((int)panel.SelectionShape);
                    cell.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
                    {
                        flyout.IsOpen = false;
                        Mode = ZoomPanelMode.Select;
                        SetShape((SelectionShape)index);
                        e.Handled = true;
                    };
                    flyoutCells[i] = cell;
                    grid.Children.Add(cell);
                }
                column.Children.Add(grid);
                Border divider = Line();
                divider.Margin = new Thickness(2, 6, 2, 6);
                column.Children.Add(divider);
                flyoutName = new TextBlock();
                flyoutName.Foreground = DockTheme.Text;
                flyoutName.FontSize = 14;
                flyoutName.Margin = new Thickness(4, 0, 4, 0);
                column.Children.Add(flyoutName);
                flyoutHint = new TextBlock();
                flyoutHint.Foreground = DockTheme.TextDim;
                flyoutHint.TextWrapping = TextWrapping.Wrap;
                flyoutHint.Margin = new Thickness(4, 0, 4, 2);
                flyoutHint.MinHeight = 54;
                column.Children.Add(flyoutHint);
                frame.Child = column;
                flyout.Child = frame;
            }
            ShowFlyoutName((int)panel.SelectionShape);
            flyout.IsOpen = true;
        }

        // The shape that is on has the blue cell; the name and the hint are those of the shape at index
        private void ShowFlyoutName(int index)
        {
            for (int i = 0; i < flyoutCells.Length; ++i)
            {
                bool on = i == (int)panel.SelectionShape;
                flyoutCells[i].Background = on ? DockTheme.Checked : i == index ? DockTheme.ButtonHover : Brushes.Transparent;
                flyoutCells[i].BorderBrush = on ? DockTheme.Accent : Brushes.Transparent;
            }
            flyoutName.Text = shapes[index].Name;
            flyoutHint.Text = shapes[index].Hint;
        }

        private void ShowMode()
        {
            hand.IsOn = panel.ZoomMode == ZoomPanelMode.Move;
            zoom.IsOn = panel.ZoomMode == ZoomPanelMode.Zoom;
            marquee.IsOn = panel.ZoomMode == ZoomPanelMode.Rectangle;
            brush.IsOn = panel.ZoomMode == ZoomPanelMode.Paint;
            eraser.IsOn = panel.ZoomMode == ZoomPanelMode.Erase;
            selectTool.IsOn = panel.ZoomMode == ZoomPanelMode.Select;
            wand.IsOn = panel.ZoomMode == ZoomPanelMode.Wand;
            if (Options != null)
            {
                Options.ShowTool(panel.ZoomMode);
            }
        }

        // ImageToolbar Private Members
        private readonly ZoomPanel panel;
        private readonly IconButton hand, zoom, marquee, brush, eraser, selectTool, wand;
        private readonly IconButton fill, invert, deselect, clear;
        private readonly StackPanel contextual;
        private System.Windows.Controls.Primitives.Popup flyout;
        private Border[] flyoutCells;
        private TextBlock flyoutName, flyoutHint;

        // The shapes of the selection in the order of SelectionShape: the name, the drawing and the key that is shown in the flyout
        private struct ShapeInfo
        {
            public string Name, Icon, Key, Hint;
            public bool Dashed;

            public ShapeInfo(string name, string icon, string key, string hint, bool dashed)
            {
                Name = name;
                Icon = icon;
                Key = key;
                Hint = hint;
                Dashed = dashed;
            }
        }

        private static readonly ShapeInfo[] shapes =
        {
            new ShapeInfo("Rectangular marquee", Icons.SelectRectangle, "S", "Drag a rectangle (S)", true),
            new ShapeInfo("Elliptical marquee", Icons.SelectEllipse, "Shift S", "Drag an ellipse (Shift S cycles the shapes)", true),
            new ShapeInfo("Single row marquee", Icons.SelectRow, "", "Click to select the row of pixels", true),
            new ShapeInfo("Single column marquee", Icons.SelectColumn, "", "Click to select the column of pixels", true),
            new ShapeInfo("Lasso", Icons.SelectLasso, "", "Drag a free shape around what to select", false),
            new ShapeInfo("Polygonal lasso", Icons.SelectPolygon, "", "Click corners, click the first one or press Enter to close", true)
        };
    }

    // PaintOptionsBar Definition: the brush window of the importance mask, under the vertical tool bar (a smaller one than that of Photoshop: the mask
    // is a grey that the brush paints toward, so it has no colour, no texture and no scattering)
    public sealed class PaintOptionsBar : Border
    {
        // PaintOptionsBar Public Methods
        public PaintOptionsBar()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch;

            StackPanel column = new StackPanel();
            
            brushSection = new StackPanel();
            // The stroke that the brush makes with these settings (made by the viewer with the painter of the mask, so that it is the stroke itself), across the
            // window on white
            preview = new Image();
            preview.Stretch = Stretch.Uniform;
            preview.StretchDirection = StretchDirection.DownOnly;
            preview.Height = PreviewHeight;
            preview.HorizontalAlignment = HorizontalAlignment.Center;
            Border previewFrame = new Border();
            previewFrame.Background = Brushes.White;
            previewFrame.Padding = new Thickness(0, 12, 0, 12);
            previewFrame.Child = preview;
            brushSection.Children.Add(previewFrame);
            brushSection.Children.Add(Line());

            StackPanel tips = new StackPanel();
            tips.Margin = new Thickness(10, 8, 10, 10);
            TextBlock tipLabel = new TextBlock();
            tipLabel.Text = "Tip";
            tipLabel.Foreground = DockTheme.TextDim;
            tipLabel.Margin = new Thickness(0, 0, 0, 6);
            tips.Children.Add(tipLabel);
            StackPanel tipRow = new StackPanel();
            tipRow.Orientation = Orientation.Horizontal;
            Ellipse hardDot = new Ellipse { Width = 26, Height = 26, Fill = DockTheme.Text };
            Ellipse softDot = new Ellipse { Width = 26, Height = 26 };
            RadialGradientBrush softFill = new RadialGradientBrush();
            softFill.GradientStops.Add(new GradientStop(Color.FromRgb(0x1e, 0x1e, 0x1e), 0));
            softFill.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x1e, 0x1e, 0x1e), 1));
            softDot.Fill = softFill;
            Rectangle squareDot = new Rectangle { Width = 24, Height = 24, Fill = DockTheme.Text };
            round = TipButton(hardDot, "Round tip");
            soft = TipButton(softDot, "Soft round tip (hardness 0)");
            square = TipButton(squareDot, "Square tip");
            round.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => SetTip(0);
            soft.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => SetTip(1);
            square.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => SetTip(2);
            tipRow.Children.Add(round);
            tipRow.Children.Add(soft);
            tipRow.Children.Add(square);
            tips.Children.Add(tipRow);
            brushSection.Children.Add(tips);
            brushSection.Children.Add(Line());

            StackPanel shape = new StackPanel();
            shape.Margin = new Thickness(10, 6, 10, 6);
            size = Row(shape, "Size", 1, 400, 48, " px");
            hardness = Row(shape, "Hardness", 0, 100, 50, " %");
            spacing = Row(shape, "Spacing", 1, 100, 25, " %");
            hardness.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => ShowTip();
            brushSection.Children.Add(shape);
            brushSection.Children.Add(Line());

            StackPanel paint = new StackPanel();
            paint.Margin = new Thickness(10, 6, 10, 8);
            flow = Row(paint, "Intensity", 0, 100, 100, " %");
            smoothing = Row(paint, "Smoothing", 0, 100, 20, " %");
            pressureSize = Check(paint, "Pen pressure changes size", true);
            pressureFlow = Check(paint, "Pen pressure changes intensity", false);
            brushSection.Children.Add(paint);
            brushSection.Children.Add(Line());

            TextBlock hint = new TextBlock();
            hint.Text = "Brush at the cursor: ring shows size, inner ring shows hardness. [ and ] change size, Shift [ and Shift ] change hardness. The pen end that erases erases the mask.";
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Foreground = DockTheme.TextDim;
            hint.Margin = new Thickness(10, 8, 10, 10);
            brushSection.Children.Add(hint);
            ShowTip();

            // The options of the magic wand
            wandSection = new StackPanel();
            wandSection.Margin = new Thickness(8, 8, 8, 8);
            tolerance = Row(wandSection, "Tolerance", 0, 255, 32, "");
            contiguous = Check(wandSection, "Contiguous (only the pixels that touch the one clicked)", true);
            TextBlock wandHint = new TextBlock();
            wandHint.Text = "Click the film. Shift adds to the selection, Alt takes away from it, Shift and Alt together keep what both have.";
            wandHint.TextWrapping = TextWrapping.Wrap;
            wandHint.Foreground = DockTheme.TextDim;
            wandHint.FontSize = 11;
            wandHint.Margin = new Thickness(0, 6, 0, 0);
            wandSection.Children.Add(wandHint);

            selectSection = new TextBlock();
            selectSection.Text = "Drag on the film to select. S and Shift S change the shape. Shift adds, Alt takes away.";
            selectSection.TextWrapping = TextWrapping.Wrap;
            selectSection.Foreground = DockTheme.TextDim;
            selectSection.FontSize = 11;
            selectSection.Margin = new Thickness(8, 8, 8, 8);

            heading = new TextBlock();
            heading.Foreground = DockTheme.Text;
            heading.FontSize = 14;
            heading.Margin = new Thickness(10, 8, 10, 8);
            column.Children.Add(heading);
            column.Children.Add(Line());
            column.Children.Add(brushSection);
            column.Children.Add(wandSection);
            column.Children.Add(selectSection);

            ScrollViewer scroller = new ScrollViewer();
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.PanningMode = PanningMode.VerticalOnly;
            scroller.Content = column;
            Child = scroller;
            ShowTool(ZoomPanelMode.Paint);
        }

        // The window follows the tool: the brush for the brush and the eraser, the wand's own for the wand, a line for the selections
        public void ShowTool(ZoomPanelMode mode)
        {
            bool isBrush = mode == ZoomPanelMode.Paint || mode == ZoomPanelMode.Erase;
            bool isWand = mode == ZoomPanelMode.Wand;
            brushSection.Visibility = isBrush ? Visibility.Visible : Visibility.Collapsed;
            wandSection.Visibility = isWand ? Visibility.Visible : Visibility.Collapsed;
            selectSection.Visibility = isBrush || isWand ? Visibility.Collapsed : Visibility.Visible;
            heading.Text = mode == ZoomPanelMode.Erase ? "Eraser" : isBrush ? "Brush" : isWand ? "Magic wand" : mode == ZoomPanelMode.Select ? "Selection" : "View tools";
        }

        // How far (the largest difference of a colour channel, 0 to 255) a pixel may be from the one clicked, and whether it must touch it
        public int Tolerance { get { return (int)Math.Round(tolerance.Value); } }

        public bool Contiguous { get { return contiguous.IsChecked == true; } }

        public const int PreviewWidth = 234;

        public const int PreviewHeight = 54;

        // The radius of the brush (pixels of the image), the value it paints (0 to 1), and how much of the radius is whole (0 to 1)
        public double Radius { get { return size.Value / 2; } }

        public double Intensity { get { return flow.Value / 100; } }

        public double Hardness { get { return hardness.Value / 100; } }

        // The distance between the stamps as a share of the diameter, and how far the stroke follows the pen late (0 to 1: 0 follows it exactly)
        public double Spacing { get { return spacing.Value / 100; } }

        public double Smoothing { get { return smoothing.Value / 100; } }

        public bool SquareTip { get { return tip == 2; } }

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
        // The round tip (0), the soft round tip (1: hardness 0) or the square tip (2)
        private void SetTip(int kind)
        {
            if (kind == 1)
            {
                hardness.Value = 0;
            }
            else if (hardness.Value <= 25)
            {
                hardness.Value = 50;
            }
            tip = kind == 2 ? 2 : 0;
            ShowTip();
            Raise();
        }

        // The tip that is on has the blue frame: the square one, or the soft one while the hardness is low, or the round one
        private void ShowTip()
        {
            int shown = tip == 2 ? 2 : hardness.Value <= 25 ? 1 : 0;
            Border[] buttons = { round, soft, square };
            for (int i = 0; i < buttons.Length; ++i)
            {
                buttons[i].Background = i == shown ? DockTheme.Checked : Brushes.White;
                buttons[i].BorderBrush = i == shown ? DockTheme.Accent : DockTheme.CardLine;
            }
        }

        private static Border TipButton(UIElement drawing, string toolTip)
        {
            Border button = new Border();
            button.Width = 46;
            button.Height = 46;
            button.Margin = new Thickness(0, 0, 8, 0);
            button.CornerRadius = new CornerRadius(4);
            button.BorderThickness = new Thickness(1);
            button.ToolTip = toolTip;
            button.Child = drawing;
            return button;
        }

        // The hardness moves by the amount (percent, Shift [ and Shift ])
        public void ChangeHardness(double delta)
        {
            hardness.Value = Math.Max(hardness.Minimum, Math.Min(hardness.Maximum, hardness.Value + delta));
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
            TextBlock number = new TextBlock();
            number.Foreground = DockTheme.Text;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            heading.Children.Add(text);
            heading.Children.Add(number);
            Slider slider = ThemedSlider.Create(minimum, maximum, value);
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
            CheckBox box = ThemedSlider.Check(new CheckBox());
            box.Content = text;
            box.IsChecked = on;
            box.Foreground = DockTheme.Text;
            box.Margin = new Thickness(0, 3, 0, 3);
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
        private readonly Border round, soft, square;
        private int tip;
        private readonly Slider size, hardness, spacing, flow, smoothing;
        private readonly CheckBox pressureSize, pressureFlow, contiguous;
        private readonly Slider tolerance;
        private readonly StackPanel brushSection, wandSection;
        private readonly TextBlock selectSection, heading;
    }
}

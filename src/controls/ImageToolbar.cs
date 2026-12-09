// (not in pbrt-v4) ImageToolbar.cs
//
// The toolbar over the film that shows itself when the cursor is at its corner (as Photoshop's tool buttons come to hand): the tools
// that say what the left button does on the film (hand, zoom, marquee, and for the importance mask the brush, the eraser and the selection)
// and the buttons for fit and 100%. Under it comes the contextual bar of the mask tools (PaintOptionsBar), which is there while one of them is
// on. It is put over a ZoomPanel in a grid and fades in as the cursor comes to the corner of the grid, and out again when the cursor leaves it.

using System;
using System.Collections.Generic;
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
            bucket = Tool(Icons.FillSelection, "Paint bucket: click inside the selection to fill it with the intensity of the brush, anywhere else to fill the whole film (G)", ZoomPanelMode.Bucket);
            eraser = Tool(Icons.EraserTool, "Importance eraser (E)", ZoomPanelMode.Erase);
            selectTool = Tool(Icons.SelectRectangle, "", ZoomPanelMode.Select);
            selectTool.HasFlyout = true;
            selectTool.LongPressed += (object sender, EventArgs e) => OpenFlyout();
            noise.Children.Add(brush);
            noise.Children.Add(bucket);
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
        // The flyout of the selection shapes (style C of the mockup): a palette of the shapes, three across, in a frame of 190 with corners of 8 and 6 of
        // padding, tiles of 38 high three apart, and under a line the name of the shape (the one under the cursor, or the one that is on) and how it is
        // used, both at 12. It opens to the right of the button, 6 from the edge of the tool bar and 14 above the button, with the shadow of a menu
        private void OpenFlyout()
        {
            if (flyout == null)
            {
                // (a menu of its own, made as the others are, so that it has their acrylic, corners and shadow: the palette is its one item)
                flyout = ThemedMenu.Create();
                flyout.PlacementTarget = selectTool;
                // (to the right of the button; the left of it only where the screen has no room on the right)
                flyout.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
                flyout.CustomPopupPlacementCallback = (Size popupSize, Size targetSize, Point offset) => new System.Windows.Controls.Primitives.CustomPopupPlacement[]
                {
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(targetSize.Width + 10 - FlyoutShadow, -14 - FlyoutShadow), System.Windows.Controls.Primitives.PopupPrimaryAxis.None),
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(-10 - popupSize.Width + FlyoutShadow, -14 - FlyoutShadow), System.Windows.Controls.Primitives.PopupPrimaryAxis.None)
                };
                // (the frame of the menu is 190 wide with the border; the palette is inside it with 6 around)
                StackPanel column = new StackPanel();
                column.Width = 176;
                column.Margin = new Thickness(6, 2, 6, 2);
                TextOptions.SetTextFormattingMode(column, TextFormattingMode.Display);
                UniformGrid grid = new UniformGrid();
                grid.Columns = 3;
                flyoutCells = new Border[shapes.Length];
                for (int i = 0; i < shapes.Length; ++i)
                {
                    int index = i;
                    ShapeInfo info = shapes[i];
                    Border cell = new Border();
                    cell.Height = 38;
                    cell.Margin = new Thickness(1.5);
                    cell.CornerRadius = new CornerRadius(4);
                    cell.BorderThickness = new Thickness(1);
                    cell.Background = Brushes.Transparent;
                    Path glyph = new Path();
                    glyph.Data = Geometry.Parse(info.Icon);
                    glyph.Stroke = DockTheme.Text;
                    glyph.StrokeThickness = 1.6;
                    glyph.StrokeLineJoin = PenLineJoin.Round;
                    glyph.StrokeStartLineCap = PenLineCap.Round;
                    glyph.StrokeEndLineCap = PenLineCap.Round;
                    glyph.StrokeDashArray = info.Dashed ? new DoubleCollection(new double[] { 1.625, 1.25 }) : null;
                    glyph.Width = 24;
                    glyph.Height = 24;
                    glyph.HorizontalAlignment = HorizontalAlignment.Center;
                    glyph.VerticalAlignment = VerticalAlignment.Center;
                    cell.Child = glyph;
                    cell.MouseEnter += (object sender, MouseEventArgs e) => ShowFlyoutName(index);
                    cell.MouseLeave += (object sender, MouseEventArgs e) => ShowFlyoutName(-1);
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
                // (the footer: a line, 6 under the tiles, and 6 over the name)
                Border footer = new Border();
                footer.Margin = new Thickness(0, 6, 0, 0);
                footer.Padding = new Thickness(2, 6, 2, 0);
                footer.BorderBrush = DockTheme.CardLine;
                footer.BorderThickness = new Thickness(0, 1, 0, 0);
                StackPanel words = new StackPanel();
                flyoutName = new TextBlock();
                flyoutName.FontSize = 12;
                flyoutName.Foreground = DockTheme.Text;
                flyoutName.FontWeight = FontWeights.Medium;
                words.Children.Add(flyoutName);
                flyoutHint = new TextBlock();
                flyoutHint.FontSize = 12;
                flyoutHint.Foreground = DockTheme.TextDim;
                flyoutHint.TextWrapping = TextWrapping.Wrap;
                words.Children.Add(flyoutHint);
                footer.Child = words;
                column.Children.Add(footer);
                // (a menu wraps what it holds in an item with the padding, the gutter for an icon and the highlight of an entry: this item has none of them, only
                // the palette, and a click on it does not close the menu - the tiles do that)
                MenuItem holder = new MenuItem();
                holder.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='MenuItem'><ContentPresenter ContentSource='Header'/></ControlTemplate>");
                holder.Header = column;
                holder.Padding = new Thickness(0);
                holder.Focusable = false;
                holder.StaysOpenOnClick = true;
                flyout.Items.Add(holder);
            }
            ShowFlyoutName(-1);
            flyout.IsOpen = true;
        }

        // The room that the popup leaves around the flyout for its shadow
        private const double FlyoutShadow = 0;

        // The shape that is on has the blue cell with the blue frame; the name and the hint are those of the shape at index (-1: the one that is on)
        private void ShowFlyoutName(int index)
        {
            int on = (int)panel.SelectionShape;
            for (int i = 0; i < flyoutCells.Length; ++i)
            {
                flyoutCells[i].Background = i == on ? DockTheme.Checked : i == index ? DockTheme.ButtonHover : Brushes.Transparent;
                flyoutCells[i].BorderBrush = i == on ? DockTheme.Accent : Brushes.Transparent;
            }
            int shown = index < 0 ? on : index;
            flyoutName.Text = shapes[shown].Name;
            flyoutHint.Text = shapes[shown].Hint;
        }

        private void ShowMode()
        {
            hand.IsOn = panel.ZoomMode == ZoomPanelMode.Move;
            zoom.IsOn = panel.ZoomMode == ZoomPanelMode.Zoom;
            marquee.IsOn = panel.ZoomMode == ZoomPanelMode.Rectangle;
            brush.IsOn = panel.ZoomMode == ZoomPanelMode.Paint;
            bucket.IsOn = panel.ZoomMode == ZoomPanelMode.Bucket;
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
        private readonly IconButton hand, zoom, marquee, brush, bucket, eraser, selectTool, wand;
        private readonly IconButton fill, invert, deselect, clear;
        private readonly StackPanel contextual;
        private ContextMenu flyout;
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

    // PaintOptionsBar Definition: the brush window of the importance mask, made as its mockup is (a smaller window than that of Photoshop: the mask is a
    // grey that the brush paints toward, so it has no colour, no texture and no scattering). It follows the tool: the options of the magic wand for the
    // wand, a line for the selections
    public sealed class PaintOptionsBar : Border
    {
        // PaintOptionsBar Public Methods
        public PaintOptionsBar()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch;
            StackPanel column = new StackPanel();
            column.Children.Add(PanelKit.Header("Brush", out title, new KeyValuePair<string, Action>("Reset brush", Reset)));

            brushSection = new StackPanel();
            // The stroke that the brush makes with these settings (made by the viewer with the painter of the mask, so that it is the stroke itself), across
            // the window on white, 54 high
            preview = new Image();
            preview.Stretch = Stretch.Uniform;
            preview.StretchDirection = StretchDirection.DownOnly;
            preview.Height = PreviewHeight;
            preview.HorizontalAlignment = HorizontalAlignment.Center;
            Border previewFrame = new Border();
            previewFrame.Background = Brushes.White;
            previewFrame.BorderBrush = DockTheme.CardLine;
            previewFrame.BorderThickness = new Thickness(0, 0, 0, 1);
            previewFrame.Child = preview;
            brushSection.Children.Add(previewFrame);

            // The tip: three tiles of 38, four apart
            StackPanel tips = new StackPanel();
            TextBlock tipLabel = new TextBlock();
            tipLabel.Text = "Tip";
            tipLabel.Foreground = DockTheme.TextDim;
            tipLabel.Margin = new Thickness(0, 0, 0, 2);
            tips.Children.Add(tipLabel);
            StackPanel tipRow = new StackPanel();
            tipRow.Orientation = Orientation.Horizontal;
            Ellipse hardDot = new Ellipse { Width = 18, Height = 18, Fill = DockTheme.Text };
            Ellipse softDot = new Ellipse { Width = 20, Height = 20 };
            RadialGradientBrush softFill = new RadialGradientBrush();
            softFill.GradientStops.Add(new GradientStop(Color.FromRgb(0x1e, 0x1e, 0x1e), 0));
            softFill.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x1e, 0x1e, 0x1e), 1));
            softDot.Fill = softFill;
            Rectangle squareDot = new Rectangle { Width = 18, Height = 18, Fill = DockTheme.Text };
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
            brushSection.Children.Add(PanelKit.Section(tips, null, false));

            StackPanel shape = new StackPanel();
            size = PanelKit.LabelledSlider(shape, "Size", 1, 400, 48, " px", Raise);
            hardness = PanelKit.LabelledSlider(shape, "Hardness", 0, 100, 50, " %", Raise);
            spacing = PanelKit.LabelledSlider(shape, "Spacing", 1, 100, 25, " %", Raise);
            hardness.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => ShowTip();
            brushSection.Children.Add(PanelKit.Section(shape, null, false));

            StackPanel paint = new StackPanel();
            flow = PanelKit.LabelledSlider(paint, "Intensity", 0, 100, 100, " %", Raise);
            smoothing = PanelKit.LabelledSlider(paint, "Smoothing", 0, 100, 20, " %", Raise);
            pressureSize = PanelKit.Check("Pen pressure changes size", true);
            pressureFlow = PanelKit.Check("Pen pressure changes intensity", false);
            pressureSize.Checked += (object sender, RoutedEventArgs e) => Raise();
            pressureSize.Unchecked += (object sender, RoutedEventArgs e) => Raise();
            pressureFlow.Checked += (object sender, RoutedEventArgs e) => Raise();
            pressureFlow.Unchecked += (object sender, RoutedEventArgs e) => Raise();
            paint.Children.Add(pressureSize);
            paint.Children.Add(pressureFlow);
            brushSection.Children.Add(PanelKit.Section(paint, null, false));

            TextBlock hint = new TextBlock();
            hint.Text = "Brush at the cursor: ring shows size, inner ring shows hardness. [ and ] change size, Shift [ and Shift ] change hardness.";
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Foreground = DockTheme.TextDim;
            brushSection.Children.Add(PanelKit.Section(hint, null, true));
            column.Children.Add(brushSection);

            // The options of the magic wand
            wandSection = new StackPanel();
            StackPanel wand = new StackPanel();
            tolerance = PanelKit.LabelledSlider(wand, "Tolerance", 0, 255, 32, "", () => { });
            contiguous = PanelKit.Check("Contiguous (only the pixels that touch the one clicked)", true);
            wand.Children.Add(contiguous);
            wandSection.Children.Add(PanelKit.Section(wand, null, false));
            TextBlock wandHint = new TextBlock();
            wandHint.Text = "Click the film. Shift adds to the selection, Alt takes away from it, Shift and Alt together keep what both have.";
            wandHint.TextWrapping = TextWrapping.Wrap;
            wandHint.Foreground = DockTheme.TextDim;
            wandSection.Children.Add(PanelKit.Section(wandHint, null, true));
            column.Children.Add(wandSection);

            TextBlock selectHint = new TextBlock();
            selectHint.Text = "Drag on the film to select. S and Shift S change the shape. Shift adds, Alt takes away.";
            selectHint.TextWrapping = TextWrapping.Wrap;
            selectHint.Foreground = DockTheme.TextDim;
            selectSection = PanelKit.Section(selectHint, null, true);
            column.Children.Add(selectSection);

            PanelKit.Style(this);
            ScrollViewer scroller = new ScrollViewer();
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.PanningMode = PanningMode.VerticalOnly;
            scroller.Content = column;
            Child = scroller;
            ShowTip();
            ShowTool(ZoomPanelMode.Paint);
        }

        public const int PreviewWidth = 234;

        public const int PreviewHeight = 54;

        // The window follows the tool: the brush for the brush and the eraser, the options of the wand for the wand, a line for the selections
        public void ShowTool(ZoomPanelMode mode)
        {
            bool isBrush = mode == ZoomPanelMode.Paint || mode == ZoomPanelMode.Erase || mode == ZoomPanelMode.Bucket;
            bool isWand = mode == ZoomPanelMode.Wand;
            brushSection.Visibility = isBrush ? Visibility.Visible : Visibility.Collapsed;
            wandSection.Visibility = isWand ? Visibility.Visible : Visibility.Collapsed;
            selectSection.Visibility = isBrush || isWand ? Visibility.Collapsed : Visibility.Visible;
            title.Text = mode == ZoomPanelMode.Erase ? "Eraser" : mode == ZoomPanelMode.Bucket ? "Paint bucket" : isBrush ? "Brush" : isWand ? "Magic wand" : mode == ZoomPanelMode.Select ? "Selection" : "View tools";
        }

        // How far (the largest difference of a colour channel, 0 to 255) a pixel may be from the one clicked, and whether it must touch it
        public int Tolerance { get { return (int)Math.Round(tolerance.Value); } }

        public bool Contiguous { get { return contiguous.IsChecked == true; } }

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

        // The hardness moves by the amount (percent, Shift [ and Shift ])
        public void ChangeHardness(double delta)
        {
            hardness.Value = Math.Max(hardness.Minimum, Math.Min(hardness.Maximum, hardness.Value + delta));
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

        // A tile of 38 with a frame of 1, corners of 3, white
        private static Border TipButton(UIElement drawing, string toolTip)
        {
            Border button = new Border();
            button.Width = 38;
            button.Height = 38;
            button.Margin = new Thickness(0, 0, 4, 0);
            button.CornerRadius = new CornerRadius(3);
            button.BorderThickness = new Thickness(1);
            button.ToolTip = toolTip;
            button.Child = drawing;
            return button;
        }

        private void Reset()
        {
            size.Value = 48;
            hardness.Value = 50;
            spacing.Value = 25;
            flow.Value = 100;
            smoothing.Value = 20;
            pressureSize.IsChecked = true;
            pressureFlow.IsChecked = false;
            SetTip(0);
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
        private readonly Slider size, hardness, spacing, flow, smoothing, tolerance;
        private readonly CheckBox pressureSize, pressureFlow, contiguous;
        private readonly StackPanel brushSection, wandSection;
        private readonly Border selectSection;
        private readonly TextBlock title;
    }
}

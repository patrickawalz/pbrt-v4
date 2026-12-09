// (not in pbrt-v4) IconButton.cs
//
// A small flat button with a line drawing for its icon (or a few letters), for the strips of the dock panels and the toolbar over
// the film. The icon is a geometry in a box of 24 by 24, drawn with a line; the button lights under the cursor, and a toggle stays
// lit while it is on.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace controls
{
    // IconButton Definition
    public sealed class IconButton : Border
    {
        // IconButton Public Methods
        public IconButton(string path, string toolTip, double size)
        {
            Width = size;
            Height = size;
            // (brushes of their own, that fade from one colour to the next: the cursor on the button, a press, a toggle)
            ground = HoverFade.Make(Brushes.Transparent);
            edge = HoverFade.Make(Brushes.Transparent);
            Background = ground;
            BorderThickness = new Thickness(1);
            BorderBrush = edge;
            CornerRadius = new CornerRadius(2);
            ToolTip = toolTip;
            Cursor = Cursors.Arrow;
            Path drawing = new Path();
            drawing.Data = Geometry.Parse(path);
            drawing.Stroke = DockTheme.Text;
            drawing.StrokeThickness = 1.6;
            drawing.StrokeStartLineCap = PenLineCap.Round;
            drawing.StrokeEndLineCap = PenLineCap.Round;
            drawing.StrokeLineJoin = PenLineJoin.Round;
            drawing.Width = 24;
            drawing.Height = 24;
            drawing.RenderTransformOrigin = new Point(0.5, 0.5);
            this.drawing = drawing;
            Viewbox box = new Viewbox();
            box.Margin = new Thickness(2);
            box.Child = drawing;
            // (the small triangle at the corner of a tool that has others under it, as in Photoshop)
            corner = new Polygon();
            corner.Points = new PointCollection(new Point[] { new Point(0, 4), new Point(4, 4), new Point(4, 0) });
            corner.Fill = DockTheme.Text;
            corner.Width = 4;
            corner.Height = 4;
            corner.HorizontalAlignment = HorizontalAlignment.Right;
            corner.VerticalAlignment = VerticalAlignment.Bottom;
            corner.Margin = new Thickness(0, 0, 1, 1);
            corner.Visibility = Visibility.Collapsed;
            corner.IsHitTestVisible = false;
            Grid stack = new Grid();
            stack.Children.Add(box);
            stack.Children.Add(corner);
            Child = stack;
            Show();
        }

        // Letters in place of a drawing
        public IconButton(string text, string toolTip, double size, bool letters)
        {
            Width = size;
            Height = size;
            // (brushes of their own, that fade from one colour to the next: the cursor on the button, a press, a toggle)
            ground = HoverFade.Make(Brushes.Transparent);
            edge = HoverFade.Make(Brushes.Transparent);
            Background = ground;
            BorderThickness = new Thickness(1);
            BorderBrush = edge;
            CornerRadius = new CornerRadius(2);
            ToolTip = toolTip;
            TextBlock label = new TextBlock();
            label.Text = text;
            label.FontSize = 10;
            label.FontWeight = FontWeights.SemiBold;
            label.Foreground = DockTheme.Text;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            Child = label;
            Show();
        }

        // Raised when the button is pressed and let go on itself
        public event EventHandler Click;

        // (not in pbrt-v4) Raised when the button is held down for a moment, or the right button is let go on it: the other tools under it come
        // up as a flyout (the press is then not a click)
        public event EventHandler LongPressed;

        // A tool with a flyout has the small triangle at its corner
        public bool HasFlyout
        {
            get { return corner != null && corner.Visibility == Visibility.Visible; }
            set
            {
                if (corner != null)
                {
                    corner.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }

        // A toggle stays lit while it is on
        public bool IsToggle { get; set; }

        public bool IsOn
        {
            get { return isOn; }
            set
            {
                isOn = value;
                Show();
            }
        }

        // The drawing turned by an angle (the pin lies down when it is not pinned)
        public void Turn(double degrees)
        {
            if (drawing != null)
            {
                drawing.RenderTransform = new RotateTransform(degrees);
            }
        }

        // The drawing of the button, and its dash if it has one
        public void SetPath(string path, double[] dashes)
        {
            if (drawing != null)
            {
                drawing.Data = Geometry.Parse(path);
                drawing.StrokeDashArray = dashes == null ? null : new DoubleCollection(dashes);
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            over = true;
            Show();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            over = false;
            pressed = false;
            StopHolding();
            Show();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            pressed = true;
            if (HasFlyout)
            {
                if (holdTimer == null)
                {
                    holdTimer = new System.Windows.Threading.DispatcherTimer();
                    holdTimer.Interval = TimeSpan.FromMilliseconds(400);
                    holdTimer.Tick += (object sender, EventArgs args) =>
                    {
                        holdTimer.Stop();
                        if (pressed && over)
                        {
                            pressed = false;
                            Show();
                            if (LongPressed != null)
                            {
                                LongPressed(this, EventArgs.Empty);
                            }
                        }
                    };
                }
                holdTimer.Start();
            }
            Show();
            e.Handled = true;
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            if (HasFlyout && LongPressed != null)
            {
                LongPressed(this, EventArgs.Empty);
                e.Handled = true;
            }
            base.OnMouseRightButtonUp(e);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            StopHolding();
            if (pressed)
            {
                pressed = false;
                if (IsToggle)
                {
                    isOn = !isOn;
                }
                Show();
                if (Click != null)
                {
                    Click(this, EventArgs.Empty);
                }
            }
            e.Handled = true;
            base.OnMouseLeftButtonUp(e);
        }

        // IconButton Private Methods
        private void StopHolding()
        {
            if (holdTimer != null)
            {
                holdTimer.Stop();
            }
        }

        private void Show()
        {
            Brush back;
            Brush line;
            if (pressed && over)
            {
                back = DockTheme.ButtonPressed;
                line = DockTheme.ButtonPressed;
            }
            else if (isOn)
            {
                back = DockTheme.Checked;
                line = DockTheme.Accent;
            }
            else if (over)
            {
                back = DockTheme.ButtonHover;
                line = DockTheme.ButtonHover;
            }
            else
            {
                back = Brushes.Transparent;
                line = Brushes.Transparent;
            }
            // (quick onto a colour, and a little slower off it)
            bool arriving = over || pressed || isOn;
            HoverFade.To(ground, back, arriving);
            HoverFade.To(edge, line, arriving);
        }

        // IconButton Private Members
        private readonly Path drawing;
        private readonly Polygon corner;
        private readonly SolidColorBrush ground, edge;
        private System.Windows.Threading.DispatcherTimer holdTimer;
        private bool over, pressed, isOn;
    }

    // Icons Definition: the drawings, in a box of 24 by 24
    public static class Icons
    {
        public const string Hand = "M9,12 V5.5 a1.3,1.3 0 0 1 2.6,0 V11 M11.6,11 V4 a1.3,1.3 0 0 1 2.6,0 V11 M14.2,11 V5 a1.3,1.3 0 0 1 2.6,0 V12 M16.8,9.5 a1.3,1.3 0 0 1 2.6,0 V15 C19.4,19 17,21.5 13,21.5 C10,21.5 8.5,20 7,17.5 L4.8,13.8 a1.3,1.3 0 0 1 2.2,-1.4 L9,14.5 V12";
        public const string ActualSize = "M4.5,9.5 L7,7.5 V16.5 M12,10.5 V10.51 M12,14.5 V14.51 M17,9.5 L19.5,7.5 V16.5";
        // (a part that starts with a colour and a colon, as "#C98A00:M...", is drawn in that colour whatever the ink is)
        public const string OpenInExplorer = "#C98A00:M3.5,18 V6.5 A1.5,1.5 0 0 1 5,5 H9.2 L11.2,7 H14 M3.8,18.5 L6,11.2 A1.5,1.5 0 0 1 7.4,10.2 H20.6 A1,1 0 0 1 21.6,11.5 L19.6,17.8 A1.5,1.5 0 0 1 18.2,18.8 H4.3|#0078D4:M15.5,9 V7.5 A2,2 0 0 1 17.5,5.5 H20.5 M18.5,3.5 L20.5,5.5 L18.5,7.5";
        public const string Terminal = "M6,4.5 H18 A1.5,1.5 0 0 1 19.5,6 V18 A1.5,1.5 0 0 1 18,19.5 H6 A1.5,1.5 0 0 1 4.5,18 V6 A1.5,1.5 0 0 1 6,4.5 Z M4.5,8.5 H19.5 M8,12.5 L10.5,14.5 L8,16.5 M12.5,16.5 H16";
        // (three pages and the arrow that opens them: the pages are lines of the ink on a light fill, the arrow is blue)
        public const string OpenScene = "M6.1,10 V17.5 A1.5,1.5 0 0 0 7.6,19 H9.7|M13.3,10 V6.8 A1.6,1.6 0 0 1 14.9,5.2 H20.4 A1.6,1.6 0 0 1 22,6.8 V14.4 A1.6,1.6 0 0 1 20.4,16 H18.7|M11.3,10 H17.1 A1.6,1.6 0 0 1 18.7,11.6 V19.5 A1.6,1.6 0 0 1 17.1,21.1 H11.3 A1.6,1.6 0 0 1 9.7,19.5 V11.6 A1.6,1.6 0 0 1 11.3,10 Z|#0078D4:M3.4,9.6 V8.6 A3.4,3.4 0 0 1 6.8,5.2 H10.9 M8.6,2.9 L11,5.3 L8.6,7.9";
        public const string Zoom = "M10,3.5 a6.5,6.5 0 1 0 0.01,0 Z M14.8,14.8 L20.5,20.5 M7,10 H13 M10,7 V13";
        public const string Marquee = "M4.5,4.5 H19.5 V19.5 H4.5 Z";
        public const string BrushTool = "M19.5,4.5 L11,13 M11,13 C8.3,12.4 6.2,14.3 6.2,16.8 C6.2,18.6 5.3,19.6 4.5,20 C8,21 12,20.2 12.6,16.8 C12.8,15.4 12.2,13.8 11,13 Z";
        public const string EraserTool = "M8,19.5 L4.6,16.1 A1.5,1.5 0 0 1 4.6,14 L13.6,5 A1.5,1.5 0 0 1 15.7,5 L19.4,8.7 A1.5,1.5 0 0 1 19.4,10.8 L10.7,19.5 Z M8,19.5 H20.5 M8.8,10.2 L14.4,15.8";
        public const string SelectRegion = "M4.5,4.5 H15 V15 H4.5 Z M18.5,13 V21 M14.5,17 H22.5";
        // (the shapes of the selection tool, and what can be done with a selection)
        public const string SelectRectangle = "M4,6 H20 V18 H4 Z";
        public const string SelectEllipse = "M12,5.5 C16.7,5.5 20.5,8.4 20.5,12 C20.5,15.6 16.7,18.5 12,18.5 C7.3,18.5 3.5,15.6 3.5,12 C3.5,8.4 7.3,5.5 12,5.5 Z";
        public const string SelectRow = "M2,10 H22 V14 H2 Z";
        public const string SelectColumn = "M10,2 H14 V22 H10 Z";
        public const string SelectLasso = "M8,9.5 C4,10.5 4,15 9,16 C13,16.8 18,14.5 19,11.5 C20,8 15,6 11.5,6.5 C9.5,6.8 9,8.5 8,9.5 Z M9,16 C8,18 9,19.5 11,20.5";
        public const string SelectPolygon = "M4.5,17 L8.5,5.5 L19.5,9 L16,19.5 Z M3.2,17 a1.3,1.3 0 1 0 2.6,0 a1.3,1.3 0 1 0 -2.6,0 M7.2,5.5 a1.3,1.3 0 1 0 2.6,0 a1.3,1.3 0 1 0 -2.6,0 M18.2,9 a1.3,1.3 0 1 0 2.6,0 a1.3,1.3 0 1 0 -2.6,0 M14.7,19.5 a1.3,1.3 0 1 0 2.6,0 a1.3,1.3 0 1 0 -2.6,0";
        public const string FillSelection = "M4.5,11.5 L11.5,18.5 L18.5,11.5 L11.5,4.5 Z M4.5,11.5 L11.5,4.5 M6.5,9.5 C5.5,5.5 9,2.5 13.5,4 M20.5,14.5 C21.7,16 22.3,16.9 22.3,17.6 A1.8,1.8 0 0 1 18.7,17.6 C18.7,16.9 19.3,16 20.5,14.5 Z";
        public const string InvertSelection = "M3.5,3.5 H6.1 M8.1,3.5 H10.7 M12.7,3.5 H15.3 M17.3,3.5 H19.9 M3.5,20.5 H6.1 M8.1,20.5 H10.7 M12.7,20.5 H15.3 M17.3,20.5 H19.9 M3.5,3.5 V6.1 M3.5,8.1 V10.7 M3.5,12.7 V15.3 M3.5,17.3 V19.9 M20.5,3.5 V6.1 M20.5,8.1 V10.7 M20.5,12.7 V15.3 M20.5,17.3 V19.9 M8,8 H10.6 M12.6,8 H15.2 M8,16 H10.6 M12.6,16 H15.2 M8,8 V10.6 M8,12.6 V15.2 M16,8 V10.6 M16,12.6 V15.2";
        public const string DeselectRegion = "M4.5,4.5 H7.1 M9.1,4.5 H11.7 M13.7,4.5 H16.3 M18.3,4.5 H19.5 M4.5,19.5 H7.1 M9.1,19.5 H11.7 M13.7,19.5 H16.3 M18.3,19.5 H19.5 M4.5,4.5 V7.1 M4.5,9.1 V11.7 M4.5,13.7 V16.3 M4.5,18.3 V19.5 M19.5,4.5 V7.1 M19.5,9.1 V11.7 M19.5,13.7 V16.3 M19.5,18.3 V19.5 M9,9 L15,15 M15,9 L9,15";
        public const string ClearMask = "M5,7 H19 M9.5,7 V4.5 H14.5 V7 M7,7 L8,19.5 H16 L17,7 M10.5,10.5 V16 M13.5,10.5 V16";
        public const string Fit = "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15";
        public const string NewWindow = "M4.5,6.5 H19.5 V19.5 H4.5 Z M4.5,10.5 H19.5 M12,12.5 V17.5 M9.5,15 H14.5";
        public const string Float = "M9,4.5 H19.5 V15 H9 Z M4.5,9 V19.5 H15";
        public const string Dock = "M4.5,5.5 H19.5 V18.5 H4.5 Z M14,5.5 V18.5";
        public const string MoveLeft = "M19.5,12 H5 M10.5,6.5 L5,12 L10.5,17.5";
        public const string MoveRight = "M4.5,12 H19 M13.5,6.5 L19,12 L13.5,17.5";
        public const string Copy = "M9.5,8 H17.5 A1.5,1.5 0 0 1 19,9.5 V18.5 A1.5,1.5 0 0 1 17.5,20 H9.5 A1.5,1.5 0 0 1 8,18.5 V9.5 A1.5,1.5 0 0 1 9.5,8 Z M16,8 V5.5 A1.5,1.5 0 0 0 14.5,4 H6.5 A1.5,1.5 0 0 0 5,5.5 V14.5 A1.5,1.5 0 0 0 6.5,16 H8";
        public const string CloseAll = "M7.5,7.5 H18.5 V18.5 H7.5 Z M10,10 L16,16 M16,10 L10,16 M5,15.5 V5 H15.5";
        public const string Close = "M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5";
        // The pin stands up when the panel is pinned and lies down when it is not
        public const string Pin = "M9,3.5 H15 M10,3.5 V10 L7,14 H17 L14,10 V3.5 M12,14 V21";
        public const string Chevron = "M7,10 L12,15 L17,10";
        public const string Plus = "M5.5,12 H18.5 M12,5.5 V18.5";
        public const string Minus = "M5.5,12 H18.5";
        // The panels and the buttons of the window
        public const string Eye = "M2,12 C5,6.5 8.5,5 12,5 C15.5,5 19,6.5 22,12 C19,17.5 15.5,19 12,19 C8.5,19 5,17.5 2,12 Z M12,9 A3,3 0 1 0 12.01,9 Z";
        public const string Wand = "M4,20 L13.5,10.5 M15,3.5 V7.5 M13,5.5 H17 M19.5,10 V13 M18,11.5 H21 M8.5,4 V6.5 M7.25,5.25 H9.75 M12.5,9.5 L14.5,11.5";
        public const string NoiseAware = "M12,3.5 C13,7 17.5,8.5 17.5,13.5 A5.5,5.5 0 0 1 6.5,13.5 C6.5,11 8,9.5 9,8 C9.5,9.5 10,10 11,10 C10.5,7.5 11,5.5 12,3.5 Z M12,19 C10.4,19 9.2,17.8 9.2,16.2 C9.2,14.8 10.2,14 11,13 C11.6,14 14.8,14.6 14.8,16.2 C14.8,17.8 13.6,19 12,19 Z";
        public const string Layers = "M12,4 L20,8.5 L12,13 L4,8.5 Z|M4,12.2 L12,16.7 L20,12.2 M4,15.8 L12,20.3 L20,15.8";
        public const string Light = "M12,3.5 A5.5,5.5 0 0 0 8.9,13.5 V16 H15.1 V13.5 A5.5,5.5 0 0 0 12,3.5 Z|M9.5,19 H14.5 M10.5,21.5 H13.5";
        public const string Histogram = "M5.5,12 H7 A1,1 0 0 1 8,13 V18.5 A1,1 0 0 1 7,19.5 H5.5 A1,1 0 0 1 4.5,18.5 V13 A1,1 0 0 1 5.5,12 Z M11.2,5 H12.7 A1,1 0 0 1 13.7,6 V18.5 A1,1 0 0 1 12.7,19.5 H11.2 A1,1 0 0 1 10.2,18.5 V6 A1,1 0 0 1 11.2,5 Z M16.9,9 H18.4 A1,1 0 0 1 19.4,10 V18.5 A1,1 0 0 1 18.4,19.5 H16.9 A1,1 0 0 1 15.9,18.5 V10 A1,1 0 0 1 16.9,9 Z|";
        public const string Navigator = "M6.5,16.5 L10.5,10.5 L13.5,14.5 L15.5,12 L18,16.5 Z|M6,5 H18 A2.5,2.5 0 0 1 20.5,7.5 V16.5 A2.5,2.5 0 0 1 18,19 H6 A2.5,2.5 0 0 1 3.5,16.5 V7.5 A2.5,2.5 0 0 1 6,5 Z";
        public const string Open = "M3.5,18 V6.5 A1.5,1.5 0 0 1 5,5 H9.2 L11.2,7 H18 A1.5,1.5 0 0 1 19.5,8.5 V10 M3.8,18.5 L6,11.2 A1.5,1.5 0 0 1 7.4,10.2 H20.6 A1,1 0 0 1 21.6,11.5 L19.6,17.8 A1.5,1.5 0 0 1 18.2,18.8 H4.3";
        public const string Save = "M6,4.5 H16.4 L19.5,7.6 V18 A1.5,1.5 0 0 1 18,19.5 H6 A1.5,1.5 0 0 1 4.5,18 V6 A1.5,1.5 0 0 1 6,4.5 Z M8,4.5 V8.5 H15 V4.5 M8,19.5 V13.5 H16 V19.5";
        public const string Play = "M8,5.6 A1,1 0 0 1 9.5,4.7 L19,11.1 A1,1 0 0 1 19,12.9 L9.5,19.3 A1,1 0 0 1 8,18.4 Z";
        public const string Pause = "M7.7,5 H9.3 A1.2,1.2 0 0 1 10.5,6.2 V17.8 A1.2,1.2 0 0 1 9.3,19 H7.7 A1.2,1.2 0 0 1 6.5,17.8 V6.2 A1.2,1.2 0 0 1 7.7,5 Z M14.7,5 H16.3 A1.2,1.2 0 0 1 17.5,6.2 V17.8 A1.2,1.2 0 0 1 16.3,19 H14.7 A1.2,1.2 0 0 1 13.5,17.8 V6.2 A1.2,1.2 0 0 1 14.7,5 Z";
        public const string Stop = "M8,6 H16 A2,2 0 0 1 18,8 V16 A2,2 0 0 1 16,18 H8 A2,2 0 0 1 6,16 V8 A2,2 0 0 1 8,6 Z";

        // A drawing as an element of a size (a box of 24 by 24 scaled), drawn with a line of the brush. A drawing in two parts, divided by a
        // bar, has the shapes of the first part filled with a pale wash of the accent colour, and the second part is only its lines
        // The drawing of a 24 by 24 box into a drawing context, for the owner-drawn menus: each part is lines of the ink, or of a colour of its own
        // (a part that starts with "#RRGGBB:"), or filled with a colour ("fill#RRGGBB:")
        public static void DrawParts(DrawingContext context, string path, Brush ink, double thickness)
        {
            foreach (string part in path.Split('|'))
            {
                string data = part.Trim();
                if (data.Length == 0)
                {
                    continue;
                }
                Brush stroke = ink;
                Brush fill = null;
                if (data.StartsWith("both#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(4, colon - 4)));
                    data = data.Substring(colon + 1);
                }
                else if (data.StartsWith("fill#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(4, colon - 4)));
                    stroke = null;
                    data = data.Substring(colon + 1);
                }
                else if (data.StartsWith("#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(0, colon)));
                    data = data.Substring(colon + 1);
                }
                Pen pen = null;
                if (stroke != null)
                {
                    pen = new Pen(stroke, thickness);
                    pen.LineJoin = PenLineJoin.Round;
                    pen.StartLineCap = PenLineCap.Round;
                    pen.EndLineCap = PenLineCap.Round;
                }
                context.DrawGeometry(fill, pen, Geometry.Parse(data));
            }
        }

        public static FrameworkElement Draw(string path, Brush stroke, double size)
        {
            return Draw(path, stroke, size, false);
        }

        // The drawing in one colour: filled solid (the play, the pause and the stop of the toolbar) or as lines (the save)
        public static FrameworkElement Draw(string path, Brush ink, double size, bool filled)
        {
            Brush stroke = filled ? null : ink;
            string[] parts = path.Split('|');
            Grid layers = new Grid();
            layers.Width = 24;
            layers.Height = 24;
            for (int i = 0; i < parts.Length; ++i)
            {
                if (parts[i].Trim().Length == 0)
                {
                    continue;
                }
                Path drawing = new Path();
                string data = parts[i].Trim();
                Brush partStroke = stroke;
                bool coloured = false;
                Brush partFill = null;
                if (data.StartsWith("both#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    partFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(4, colon - 4)));
                    data = data.Substring(colon + 1);
                    coloured = true;
                }
                else if (data.StartsWith("fill#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    partFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(4, colon - 4)));
                    data = data.Substring(colon + 1);
                    partStroke = null;
                    coloured = true;
                }
                else if (data.StartsWith("#") && data.IndexOf(':') > 0)
                {
                    int colon = data.IndexOf(':');
                    partStroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(data.Substring(0, colon)));
                    data = data.Substring(colon + 1);
                    coloured = true;
                }
                drawing.Data = Geometry.Parse(data);
                drawing.Stroke = partStroke;
                drawing.Fill = partFill;
                drawing.StrokeThickness = 1.6;
                drawing.StrokeStartLineCap = PenLineCap.Round;
                drawing.StrokeEndLineCap = PenLineCap.Round;
                drawing.StrokeLineJoin = PenLineJoin.Round;
                if (coloured)
                {
                    // (a part of its own colour is only its lines)
                }
                else if (filled)
                {
                    drawing.Fill = ink;
                }
                else if (parts.Length > 1 && i == 0 && path.IndexOf('#') < 0)
                {
                    SolidColorBrush wash = new SolidColorBrush(((SolidColorBrush)DockTheme.Accent).Color);
                    wash.Opacity = 0.4;
                    drawing.Fill = wash;
                }
                layers.Children.Add(drawing);
            }
            Viewbox box = new Viewbox();
            box.Width = size;
            box.Height = size;
            box.Child = layers;
            return box;
        }
    }
}

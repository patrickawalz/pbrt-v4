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
            Child = box;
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
            Show();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            pressed = true;
            Show();
            e.Handled = true;
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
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
        private readonly SolidColorBrush ground, edge;
        private bool over, pressed, isOn;
    }

    // Icons Definition: the drawings, in a box of 24 by 24
    public static class Icons
    {
        public const string Hand = "M9,12 V5.5 a1.3,1.3 0 0 1 2.6,0 V11 M11.6,11 V4 a1.3,1.3 0 0 1 2.6,0 V11 M14.2,11 V5 a1.3,1.3 0 0 1 2.6,0 V12 M16.8,9.5 a1.3,1.3 0 0 1 2.6,0 V15 C19.4,19 17,21.5 13,21.5 C10,21.5 8.5,20 7,17.5 L4.8,13.8 a1.3,1.3 0 0 1 2.2,-1.4 L9,14.5 V12";
        public const string Zoom = "M10,3.5 a6.5,6.5 0 1 0 0.01,0 Z M14.8,14.8 L20.5,20.5 M7,10 H13 M10,7 V13";
        public const string Marquee = "M4.5,4.5 H19.5 V19.5 H4.5 Z";
        public const string Fit = "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15";
        public const string NewWindow = "M4.5,6.5 H19.5 V19.5 H4.5 Z M4.5,10.5 H19.5 M12,12.5 V17.5 M9.5,15 H14.5";
        public const string Float = "M9,4.5 H19.5 V15 H9 Z M4.5,9 V19.5 H15";
        public const string Dock = "M4.5,5.5 H19.5 V18.5 H4.5 Z M14,5.5 V18.5";
        public const string MoveLeft = "M19.5,12 H5 M10.5,6.5 L5,12 L10.5,17.5";
        public const string MoveRight = "M4.5,12 H19 M13.5,6.5 L19,12 L13.5,17.5";
        public const string Close = "M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5";
        // The pin stands up when the panel is pinned and lies down when it is not
        public const string Pin = "M9,3.5 H15 M10,3.5 V10 L7,14 H17 L14,10 V3.5 M12,14 V21";
        public const string Chevron = "M7,10 L12,15 L17,10";
        public const string Plus = "M5.5,12 H18.5 M12,5.5 V18.5";
        public const string Minus = "M5.5,12 H18.5";
        // The panels and the buttons of the window
        public const string Layers = "M12,4 L20,8.5 L12,13 L4,8.5 Z M4,12 L12,16.5 L20,12 M4,15.5 L12,20 L20,15.5";
        public const string Light = "M9,19 H15 M10,21.5 H14 M12,3 A5.5,5.5 0 0 0 8.8,13 V16.5 H15.2 V13 A5.5,5.5 0 0 0 12,3 Z";
        public const string Histogram = "M3.5,19.5 H20.5 M6.5,19.5 V14 M10.5,19.5 V6 M14.5,19.5 V10 M18.5,19.5 V4.5";
        public const string Navigator = "M3.5,5.5 H20.5 V18.5 H3.5 Z M7,15 L10.5,10.5 L13,13.5 L15,11.5 L17.5,15";
        public const string Open = "M3.5,6.5 H9.5 L11.5,8.5 H20.5 V18.5 H3.5 Z M3.5,11 H20.5";
        public const string Save = "M4.5,4.5 H16.5 L19.5,7.5 V19.5 H4.5 Z M8,4.5 V9 H15 V4.5 M8,19.5 V13 H16 V19.5";
        public const string Play = "M7.5,5 L18.5,12 L7.5,19 Z";
        public const string Pause = "M8.5,5 V19 M15.5,5 V19";
        public const string Stop = "M6.5,6.5 H17.5 V17.5 H6.5 Z";

        // A drawing as an element of a size (a box of 24 by 24 scaled), drawn with a line of the brush
        public static FrameworkElement Draw(string path, Brush stroke, double size)
        {
            Path drawing = new Path();
            drawing.Data = Geometry.Parse(path);
            drawing.Stroke = stroke;
            drawing.StrokeThickness = 1.6;
            drawing.StrokeStartLineCap = PenLineCap.Round;
            drawing.StrokeEndLineCap = PenLineCap.Round;
            drawing.StrokeLineJoin = PenLineJoin.Round;
            drawing.Width = 24;
            drawing.Height = 24;
            Viewbox box = new Viewbox();
            box.Width = size;
            box.Height = size;
            box.Child = drawing;
            return box;
        }
    }
}

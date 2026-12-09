// (not in pbrt-v4) Navigator.cs
//
// The Navigator panel of Adobe Photoshop: a small picture of the whole image with a red rectangle on the part that a ZoomPanel
// shows. Dragging the rectangle (or clicking anywhere on the picture, and dragging on) pans the ZoomPanel; a drag with Ctrl
// held draws a rectangle on the picture and zooms to it. Below the picture are a drop box of the zoom, a slider and the buttons of the
// zoom levels (the slider is on the logarithm of the zoom, as Photoshop's is).

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace controls
{
    // Navigator Definition
    public sealed class Navigator : Grid
    {
        // Navigator Public Methods
        public Navigator()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            picture = new Image();
            picture.Stretch = Stretch.Uniform;
            picture.HorizontalAlignment = HorizontalAlignment.Stretch;
            picture.VerticalAlignment = VerticalAlignment.Stretch;
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            overlay = new NavigatorOverlay(this);
            Grid pictureCell = new Grid();
            // (no ground and no shadow: the picture sits flat on the panel, as the pictures of the rows of the Layers panel do)
            pictureCell.Background = Brushes.Transparent;
            pictureCell.ClipToBounds = true;
            // (room around the picture for its shadow: the picture and the rectangle over it have the same margin)
            picture.Margin = new Thickness(PictureMargin);
            overlay.Margin = new Thickness(PictureMargin);
            pictureCell.Children.Add(picture);
            pictureCell.Children.Add(overlay);
            SetRow(pictureCell, 0);
            Children.Add(pictureCell);

            // The zoom: out, a slider, in, and the zoom as a number
            DockPanel zoomRow = new DockPanel();
            zoomRow.Margin = new Thickness(8, 8, 8, 8);
            zoomBox = new ZoomComboBox();
            zoomBox.MinWidth = 74;
            DockPanel.SetDock(zoomBox, Dock.Right);
            zoomRow.Children.Add(zoomBox);
            IconButton smaller = new IconButton(Icons.Minus, "Zoom Out", 24);
            smaller.Click += (object sender, EventArgs e) => { if (panel != null) { panel.ZoomOut(); } };
            DockPanel.SetDock(smaller, Dock.Left);
            zoomRow.Children.Add(smaller);
            // (fit on screen and actual pixels, which were buttons of the tool bar over the film)
            IconButton fit = new IconButton(Icons.Fit, "Fit On Screen (Ctrl 0)", 24);
            fit.Click += (object sender, EventArgs e) => { if (panel != null) { panel.ZoomToFit(); } };
            DockPanel.SetDock(fit, Dock.Left);
            zoomRow.Children.Add(fit);
            IconButton actual = new IconButton("1:1", "Actual Pixels (Ctrl 1)", 24, true);
            actual.Click += (object sender, EventArgs e) => { if (panel != null) { panel.Zoom100Percent(); } };
            DockPanel.SetDock(actual, Dock.Left);
            zoomRow.Children.Add(actual);
            IconButton larger = new IconButton(Icons.Plus, "Zoom In", 24);
            larger.Click += (object sender, EventArgs e) => { if (panel != null) { panel.ZoomIn(); } };
            larger.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(larger, Dock.Right);
            zoomRow.Children.Add(larger);
            // (the slider of the windows: the thin track, blue up to the round thumb)
            slider = ThemedSlider.Create(Math.Log(ZoomPanel.Level(0)), Math.Log(ZoomPanel.Level(ZoomPanel.LevelCount - 1)), Math.Log(ZoomPanel.Level(0)));
            slider.IsMoveToPointEnabled = true;
            slider.Margin = new Thickness(6, 0, 6, 0);
            slider.VerticalAlignment = VerticalAlignment.Center;
            slider.ValueChanged += OnSliderChanged;
            zoomRow.Children.Add(slider);
            SetRow(zoomRow, 1);
            Children.Add(zoomRow);
        }

        // The picture of the whole image (the bitmap that the ZoomPanel's image shows, which this draws small)
        public ImageSource Picture
        {
            get { return picture.Source; }
            set
            {
                picture.Source = value;
                overlay.InvalidateVisual();
            }
        }

        // The ZoomPanel that this shows the view of, and moves
        public void Attach(ZoomPanel zoomPanel)
        {
            if (panel != null)
            {
                panel.ViewChanged -= OnViewChanged;
                panel.ZoomFactorChanged -= OnViewChanged;
            }
            panel = zoomPanel;
            zoomBox.Panel = zoomPanel;
            if (panel != null)
            {
                panel.ViewChanged += OnViewChanged;
                panel.ZoomFactorChanged += OnViewChanged;
            }
            ShowZoom();
            overlay.InvalidateVisual();
        }

        // Navigator Private Methods

        private void OnViewChanged(object sender, EventArgs e)
        {
            ShowZoom();
            overlay.InvalidateVisual();
        }

        // The zoom in the box and the slider (the slider's change is not a zoom being chosen)
        private void ShowZoom()
        {
            if (panel == null)
            {
                return;
            }
            showing = true;
            slider.Value = Math.Max(slider.Minimum, Math.Min(slider.Maximum, Math.Log(panel.ZoomFactor)));
            showing = false;
        }

        private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!showing && panel != null)
            {
                panel.ZoomTo(Math.Exp(e.NewValue));
            }
        }

        // Where the image is on the picture's area: its size on the screen, and its upper left corner (Stretch.Uniform)
        internal bool ImageBox(out double scale, out double left, out double top)
        {
            scale = 0;
            left = 0;
            top = 0;
            if (panel == null || picture.Source == null)
            {
                return false;
            }
            Size content = panel.ContentSize;
            double width = overlay.ActualWidth, height = overlay.ActualHeight;
            if (content.Width <= 0 || content.Height <= 0 || width <= 0 || height <= 0)
            {
                return false;
            }
            scale = Math.Min(width / content.Width, height / content.Height);
            left = 0.5 * (width - content.Width * scale);
            top = 0.5 * (height - content.Height * scale);
            return true;
        }

        internal ZoomPanel Panel
        {
            get { return panel; }
        }

        // NavigatorOverlay Definition: the red rectangle, and what a drag on the picture does
        private sealed class NavigatorOverlay : FrameworkElement
        {
            public NavigatorOverlay(Navigator owner)
            {
                this.owner = owner;
                // (a transparent background is what makes the whole area take the mouse)
                Cursor = Cursors.Hand;
            }

            protected override void OnRender(DrawingContext context)
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
                double scale, left, top;
                if (!owner.ImageBox(out scale, out left, out top))
                {
                    return;
                }
                Size content = owner.Panel.ContentSize;
                Rect image = new Rect(left, top, content.Width * scale, content.Height * scale);
                Rect view = owner.Panel.VisibleRect;
                Rect box = new Rect(left + view.X * scale, top + view.Y * scale, view.Width * scale, view.Height * scale);
                // (the part of the image outside the view is dimmed, as Photoshop's Navigator has it with a dark overlay colour)
                Rect shown = Rect.Intersect(box, image);
                Geometry dim = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(image),
                                                    new RectangleGeometry(shown.IsEmpty ? new Rect(0, 0, 0, 0) : shown));
                context.DrawGeometry(dimBrush, null, dim);
                // (the box of the view is not drawn while the view takes in the whole image: there is nothing to tell apart then, and the box
                // would only be lines along the edges of the area)
                bool whole = box.Left <= image.Left + 0.5 && box.Top <= image.Top + 0.5 && box.Right >= image.Right - 0.5 && box.Bottom >= image.Bottom - 0.5;
                if (!whole)
                {
                    context.DrawRectangle(null, viewPen, box.Width >= 2 && box.Height >= 2 ? box : new Rect(box.X - 1, box.Y - 1, 2, 2));
                }
                if (marquee.HasValue)
                {
                    context.DrawRectangle(marqueeFill, marqueePen, marquee.Value);
                }
            }

            protected override void OnMouseDown(MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left || owner.Panel == null)
                {
                    return;
                }
                Point position = e.GetPosition(this);
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    // A rectangle to zoom to
                    marqueeStart = position;
                    marquee = new Rect(position, position);
                    dragging = Dragging.Marquee;
                }
                else
                {
                    // The rectangle is carried from where it is taken; a click outside it puts its middle there first
                    double scale, left, top;
                    if (owner.ImageBox(out scale, out left, out top))
                    {
                        Rect view = owner.Panel.VisibleRect;
                        Point imagePoint = new Point((position.X - left) / scale, (position.Y - top) / scale);
                        if (!view.Contains(imagePoint))
                        {
                            owner.Panel.CenterOn(Clamp(imagePoint));
                            view = owner.Panel.VisibleRect;
                        }
                        grabX = imagePoint.X - (view.X + 0.5 * view.Width);
                        grabY = imagePoint.Y - (view.Y + 0.5 * view.Height);
                        if (!view.Contains(imagePoint))
                        {
                            grabX = 0;
                            grabY = 0;
                        }
                    }
                    dragging = Dragging.View;
                }
                CaptureMouse();
                e.Handled = true;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (dragging == Dragging.None)
                {
                    return;
                }
                Point position = e.GetPosition(this);
                double scale, left, top;
                if (!owner.ImageBox(out scale, out left, out top))
                {
                    return;
                }
                if (dragging == Dragging.View)
                {
                    owner.Panel.CenterOn(Clamp(new Point((position.X - left) / scale - grabX, (position.Y - top) / scale - grabY)));
                }
                else
                {
                    marquee = new Rect(marqueeStart, position);
                    InvalidateVisual();
                }
            }

            protected override void OnMouseUp(MouseButtonEventArgs e)
            {
                if (dragging == Dragging.None)
                {
                    return;
                }
                Dragging ended = dragging;
                dragging = Dragging.None;
                ReleaseMouseCapture();
                if (ended == Dragging.Marquee)
                {
                    double scale, left, top;
                    Rect drawn = marquee.HasValue ? marquee.Value : Rect.Empty;
                    marquee = null;
                    if (owner.ImageBox(out scale, out left, out top) && !drawn.IsEmpty && drawn.Width > 3 && drawn.Height > 3)
                    {
                        owner.Panel.SetViewbox(new Rect((drawn.X - left) / scale, (drawn.Y - top) / scale, drawn.Width / scale, drawn.Height / scale));
                    }
                    InvalidateVisual();
                }
                e.Handled = true;
            }

            // The middle of the view stays on the image
            private Point Clamp(Point imagePoint)
            {
                Size content = owner.Panel.ContentSize;
                return new Point(Math.Max(0, Math.Min(content.Width, imagePoint.X)), Math.Max(0, Math.Min(content.Height, imagePoint.Y)));
            }

            private enum Dragging
            {
                None,
                View,
                Marquee
            }

            private static readonly Brush dimBrush = MakeBrush(Color.FromArgb(110, 0, 0, 0));
            private static readonly Brush marqueeFill = MakeBrush(Color.FromArgb(48, 255, 255, 255));
            private static readonly Pen viewPen = new Pen(new SolidColorBrush(Color.FromRgb(0xff, 0x30, 0x30)), 2);
            private static readonly Pen marqueePen = new Pen(Brushes.White, 1);
            private readonly Navigator owner;
            private Dragging dragging;
            private double grabX, grabY;
            private Point marqueeStart;
            private Rect? marquee;

            private static Brush MakeBrush(Color color)
            {
                SolidColorBrush brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }

        private const double PictureMargin = 8;

        // Navigator Private Members
        private readonly Image picture;
        private readonly NavigatorOverlay overlay;
        private readonly ZoomComboBox zoomBox;
        private readonly Slider slider;
        private ZoomPanel panel;
        private bool showing;
    }
}

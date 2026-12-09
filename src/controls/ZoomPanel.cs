// (not in pbrt-v4) ZoomPanel.cs
//
// A panel that shows its child (the film image) zoomed and panned, as the image window of Adobe Photoshop does.
//
//   * The zoom is a percentage of the actual pixels (100%: one pixel of the image on one pixel of the screen) and goes through
//     Photoshop's zoom levels, between MinZoomFactor and MaxZoomFactor.
//   * ZoomMode says what the left button does: Move pans (a double click fits), Zoom zooms in a level about the click (out with
//     Alt), Rectangle draws a marquee and zooms to it. The middle button, and the left one with the space bar held, pan in
//     every mode. The wheel zooms about the cursor. Two fingers pan and pinch.
//   * A pan that is let go while moving keeps its velocity and slows down (IsInertial, Friction): with the mouse and with
//     touch.
//   * A change of zoom is animated (IsAnimated, AnimationSeconds) about the point that stays where it is.
//   * "Fit" keeps the whole image in the panel as the panel or the image changes size, until another zoom or a pan.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace controls
{
    // ZoomPanelMode Definition
    public enum ZoomPanelMode
    {
        Move,
        Zoom,
        Rectangle,
        // (not in pbrt-v4) The importance mask: the left button paints it (Paint), erases it (Erase), or drags the rectangle that limits the
        // painting (Select)
        Paint,
        Erase,
        Select,
        // (not in pbrt-v4) The magic wand: a click selects the pixels of the film that are like the one clicked
        Wand,
        // (not in pbrt-v4) The paint bucket: a click fills the selection that it is in, or the whole film
        Bucket
    }

    // (not in pbrt-v4) The shapes of the selection tool, as the marquee and lasso tools of Photoshop: Polygon is the closed piecewise shape (a click
    // for each corner, closed by a click on the first corner or a double click)
    public enum SelectionShape
    {
        Rectangle,
        Ellipse,
        SingleRow,
        SingleColumn,
        Lasso,
        Polygon
    }

    // How a new selection joins the one there is (Shift adds, Alt takes away, both keep what the two have in common)
    public enum SelectionCombine
    {
        Replace,
        Add,
        Subtract,
        Intersect
    }

    // What a stroke of the brush is doing
    public enum PaintPhase
    {
        Begin,
        Move,
        End
    }

    // ZoomPanel Definition
    public sealed class ZoomPanel : Border
    {
        // ZoomPanel Public Methods
        public ZoomPanel()
        {
            ClipToBounds = true;
            // (the cursor of the zoom tool is the magnifier with a minus while Alt is held, which a key does without the pointer moving)
            Loaded += (object sender, RoutedEventArgs e) => InputManager.Current.PostProcessInput += OnInputProcessed;
            Unloaded += (object sender, RoutedEventArgs e) => InputManager.Current.PostProcessInput -= OnInputProcessed;
            IsManipulationEnabled = true;
            Focusable = true;
            FocusVisualStyle = null;
            transform = new MatrixTransform();
            overlay = new DrawingVisual();
            AddVisualChild(overlay);
            ants = new DrawingVisual();
            AddVisualChild(ants);
            clock = Stopwatch.StartNew();
            zoom = 1;
            targetZoom = 1;
            fitted = true;
            ZoomMode = ZoomPanelMode.Move;
            IsAnimated = true;
            AnimationSeconds = 0.2;
            IsInertial = true;
            Friction = 4;
            MinZoomFactor = levels[0];
            MaxZoomFactor = levels[levels.Length - 1];
        }

        // The zoom levels of Photoshop (1: 100%)
        public static int LevelCount
        {
            get { return levels.Length; }
        }

        public static double Level(int index)
        {
            return levels[index];
        }

        // What the left button does (a piecewise selection that is half made is dropped when it changes)
        public ZoomPanelMode ZoomMode
        {
            get { return zoomMode; }
            set
            {
                if (value != zoomMode)
                {
                    CancelSelection();
                }
                zoomMode = value;
            }
        }

        // A change of zoom takes AnimationSeconds
        public bool IsAnimated { get; set; }

        public double AnimationSeconds { get; set; }

        // A pan let go while moving goes on and loses its velocity at the rate Friction (per second)
        public bool IsInertial { get; set; }

        public double Friction { get; set; }

        // The least and the largest zoom (the fit may be less than the least)
        public double MinZoomFactor { get; set; }

        public double MaxZoomFactor { get; set; }

        // The zoom: 1 is 100%, a pixel of the image on a pixel of the screen
        public double ZoomFactor
        {
            get { return zoom; }
        }

        // Raised when the zoom has changed
        public event EventHandler ZoomFactorChanged;

        // (not in pbrt-v4) Raised by the left button, or by the pen, in the modes Paint and Erase, at points of the image (in its units, a pixel each):
        // the point, the phase of the stroke, how hard the pen presses (0 to 1; a mouse presses with 1) and whether the pen is turned to the end that
        // erases. A pen that moves fast brings several points with one move, and each of them is raised
        public event Action<Point, PaintPhase, double, bool> Stroke;

        // (not in pbrt-v4) Raised when the Select mode has made a shape: its points in the units of the image (two corners for the rectangle and the
        // ellipse, the point for a row or a column, the corners or the path for the polygon and the lasso), and how it joins the selection there is.
        // No points: a click, which takes the selection away
        public event Action<SelectionShape, Point[], SelectionCombine> Selected;

        // The wand: the pixel of the image that was clicked, and how the selection combines with the one there is
        public event Action<Point, SelectionCombine> WandClicked;

        // Raised by a click of the left button with the paint bucket (the point is in the units of the image)
        public event Action<Point> BucketClicked;

        // The shape that the Select mode makes
        public SelectionShape SelectionShape
        {
            get { return selectionShape; }
            set
            {
                if (value != selectionShape)
                {
                    CancelSelection();
                }
                selectionShape = value;
            }
        }

        // Whether a piecewise selection is half made
        public bool IsBuildingSelection
        {
            get { return polygon != null; }
        }

        // The outline of the selection there is, in the units of the image: it is drawn as marching ants, one pixel of the screen wide whatever
        // the zoom (null: none)
        public void SetSelectionOutline(Geometry geometry)
        {
            outline = geometry;
            UpdateAnts();
        }

        // The piecewise selection is closed on the corners it has (it needs three)
        public void CommitPolygon()
        {
            if (polygon != null)
            {
                List<Point> corners = polygon;
                SelectionCombine combine = polygonCombine;
                polygon = null;
                preview = null;
                UpdateAnts();
                if (corners.Count >= 3 && Selected != null)
                {
                    Selected(SelectionShape.Polygon, corners.ToArray(), combine);
                }
            }
        }

        // What is half made is dropped
        public void CancelSelection()
        {
            polygon = null;
            if (drag == Drag.Select)
            {
                drag = Drag.None;
                ReleaseMouseCapture();
            }
            selectPoints = null;
            preview = null;
            UpdateAnts();
        }

        // (not in pbrt-v4) The radius of the brush in the units of the image: a ring of that size follows the cursor in the modes Paint and Erase
        public double BrushRadius { get; set; } = 20;

        // (not in pbrt-v4) How much of the radius of the brush is whole (0 to 1), and whether its tip is square: the ring of the cursor shows both
        public double BrushHardness { get; set; } = 0.5;

        // (not in pbrt-v4) How a new selection joins the one there is when no key is held: the buttons of the options bar set it
        public SelectionCombine CombineMode { get; set; }

        public bool BrushSquare { get; set; }

        // Raised when the part of the image in the panel has changed: by a zoom, a pan, or a change of the size of the panel or of
        // the image (the Navigator draws the part)
        public event EventHandler ViewChanged;

        // The size of the child, in the units of the image
        public Size ContentSize
        {
            get { return contentSize; }
        }

        // The part of the image that the panel shows, in the units of the image (it extends past the image where the image is
        // smaller than the panel)
        public Rect VisibleRect
        {
            get
            {
                double scale = zoom / ScreenScale();
                if (scale <= 0)
                {
                    return new Rect(0, 0, 0, 0);
                }
                return new Rect(-offsetX / scale, -offsetY / scale, viewSize.Width / scale, viewSize.Height / scale);
            }
        }

        // The point of the image (in the units of the image) in the middle of the panel, at once and at the zoom there is
        public void CenterOn(Point imagePoint)
        {
            Settle();
            fitted = false;
            double scale = zoom / ScreenScale();
            GoTo(zoom, 0.5 * viewSize.Width - imagePoint.X * scale, 0.5 * viewSize.Height - imagePoint.Y * scale, false);
        }

        // The whole image in the panel; stays so when the panel or the image changes size, until another zoom or a pan
        public void ZoomToFit()
        {
            fitted = true;
            Fit(true);
        }

        // The zoom about the middle of the panel
        public void ZoomTo(double factor)
        {
            ZoomAbout(new Point(0.5 * viewSize.Width, 0.5 * viewSize.Height), factor);
        }

        public void Zoom100Percent()
        {
            ZoomTo(1);
        }

        // The next zoom level above and below the zoom
        public void ZoomIn()
        {
            ZoomTo(LevelAbove());
        }

        public void ZoomOut()
        {
            ZoomTo(LevelBelow());
        }

        // The image moved by the distance (in the units of the panel)
        public void MoveBy(double dx, double dy)
        {
            fitted = false;
            GoTo(targetZoom, targetX + dx, targetY + dy, true);
        }

        // The part of the image (in the units of the image) as large as the panel has room for, in its middle
        public void SetViewbox(Rect part)
        {
            if (part.Width > 0 && part.Height > 0 && viewSize.Width > 0 && viewSize.Height > 0)
            {
                double factor = Math.Min(MaxZoomFactor, Math.Min(viewSize.Width / part.Width, viewSize.Height / part.Height) * ScreenScale());
                double scale = factor / ScreenScale();
                fitted = false;
                GoTo(factor, 0.5 * viewSize.Width - (part.X + 0.5 * part.Width) * scale, 0.5 * viewSize.Height - (part.Y + 0.5 * part.Height) * scale, true);
            }
        }

        // ZoomPanel Protected Methods

        // The child, and over it the marquee
        protected override int VisualChildrenCount
        {
            get { return base.VisualChildrenCount + 2; }
        }

        protected override Visual GetVisualChild(int index)
        {
            if (index < base.VisualChildrenCount)
            {
                return base.GetVisualChild(index);
            }
            return index == base.VisualChildrenCount ? overlay : ants;
        }

        // The child has the size it asks for (an image: its pixels), whatever the size of the panel
        protected override Size MeasureOverride(Size constraint)
        {
            UIElement child = Child;
            if (child != null)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }
            return new Size(0, 0);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            viewSize = finalSize;
            UIElement child = Child;
            if (child != null)
            {
                contentSize = child.DesiredSize;
                child.Arrange(new Rect(new Point(0, 0), contentSize));
                if (child.RenderTransform != transform)
                {
                    child.RenderTransform = transform;
                }
                if (fitted)
                {
                    Fit(false);
                }
                else
                {
                    GoTo(targetZoom, targetX, targetY, false);
                }
            }
            return finalSize;
        }

        // The wheel: a zoom level in or out, about the cursor
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            ZoomAbout(e.GetPosition(this), e.Delta > 0 ? LevelAbove() : LevelBelow());
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            bool left = e.ChangedButton == MouseButton.Left;
            bool pans = e.ChangedButton == MouseButton.Middle || (left && (ZoomMode == ZoomPanelMode.Move || Keyboard.IsKeyDown(Key.Space)));
            Point position = e.GetPosition(this);
            if (left && e.ClickCount == 2 && ZoomMode == ZoomPanelMode.Move)
            {
                ZoomToFit();
            }
            else if (pans)
            {
                // (whatever was moving stops under the hand)
                Settle();
                drag = Drag.Pan;
                last = position;
                lastTime = clock.Elapsed.TotalSeconds;
                velocityX = 0;
                velocityY = 0;
                CaptureMouse();
                Cursor = Cursors.ScrollAll;
            }
            else if (left && ZoomMode == ZoomPanelMode.Zoom)
            {
                ZoomAbout(position, (Keyboard.Modifiers & ModifierKeys.Alt) != 0 ? LevelBelow() : LevelAbove());
            }
            else if (left && (ZoomMode == ZoomPanelMode.Paint || ZoomMode == ZoomPanelMode.Erase))
            {
                Settle();
                drag = Drag.Paint;
                CaptureMouse();
                Cursor = Cursors.None;
                RaiseStroke(e, position, PaintPhase.Begin);
                ShowBrush(position);
            }
            else if (left && ZoomMode == ZoomPanelMode.Select)
            {
                Settle();
                Focus();
                SelectionCombine combine = CombineOfKeys();
                if (selectionShape == SelectionShape.Polygon)
                {
                    PolygonDown(position, combine, e.ClickCount);
                }
                else if (selectionShape == SelectionShape.SingleRow || selectionShape == SelectionShape.SingleColumn)
                {
                    if (Selected != null)
                    {
                        Selected(selectionShape, new Point[] { ToImage(position) }, combine);
                    }
                }
                else
                {
                    drag = Drag.Select;
                    last = position;
                    selectCombine = combine;
                    // (Shift and Alt held when the drag starts say how the selection joins the one there is; the shape is made square or from its middle by the
                    // keys pressed after that, as in Photoshop)
                    constrainArmed = (Keyboard.Modifiers & ModifierKeys.Shift) == 0;
                    centreArmed = (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
                    selectPoints = new List<Point>();
                    selectPoints.Add(ToImage(position));
                    selectAt = selectPoints[0];
                    CaptureMouse();
                    Cursor = ToolCursors.CrossWith(combine);
                }
            }
            else if (left && ZoomMode == ZoomPanelMode.Wand)
            {
                Settle();
                Focus();
                if (WandClicked != null)
                {
                    WandClicked(ToImage(position), CombineOfKeys());
                }
            }
            else if (left && ZoomMode == ZoomPanelMode.Bucket)
            {
                Settle();
                Focus();
                if (BucketClicked != null)
                {
                    BucketClicked(ToImage(position));
                }
            }
            else if (left && ZoomMode == ZoomPanelMode.Rectangle)
            {
                Settle();
                drag = Drag.Marquee;
                last = position;
                CaptureMouse();
                Cursor = Cursors.Cross;
            }
            else
            {
                return;
            }
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point position = e.GetPosition(this);
            if (drag == Drag.Pan)
            {
                double now = clock.Elapsed.TotalSeconds, elapsed = now - lastTime;
                double dx = position.X - last.X, dy = position.Y - last.Y;
                if (elapsed > 0)
                {
                    // The velocity of the hand: that of the last moves, the newest counting the most
                    double weight = 1 - Math.Exp(-elapsed / 0.04);
                    velocityX += (dx / elapsed - velocityX) * weight;
                    velocityY += (dy / elapsed - velocityY) * weight;
                }
                last = position;
                lastTime = now;
                fitted = false;
                GoTo(zoom, offsetX + dx, offsetY + dy, false);
            }
            else if (drag == Drag.Marquee)
            {
                DrawingContext context = overlay.RenderOpen();
                context.DrawRectangle(marqueeFill, marqueePen, new Rect(last, position));
                context.Close();
            }
            else if (drag == Drag.Paint)
            {
                RaiseStroke(e, position, PaintPhase.Move);
                ShowBrush(position);
            }
            else if (drag == Drag.Select)
            {
                Point at = ToImage(position);
                if (selectionShape == SelectionShape.Lasso)
                {
                    // (a point where the cursor has gone a pixel or two: the path is not made of every move)
                    Point previous = selectPoints[selectPoints.Count - 1];
                    double scale = zoom / ScreenScale();
                    if (Math.Abs(at.X - previous.X) * scale + Math.Abs(at.Y - previous.Y) * scale >= 2)
                    {
                        selectPoints.Add(at);
                    }
                    preview = PathOf(selectPoints, at);
                }
                else
                {
                    selectAt = at;
                    preview = BoxPreview();
                }
                UpdateAnts();
            }
            else if (polygon != null)
            {
                Cursor = ToolCursors.CrossWith(polygonCombine);
                preview = PathOf(polygon, ToImage(position));
                UpdateAnts();
            }
            else if (ZoomMode == ZoomPanelMode.Bucket)
            {
                Cursor = ToolCursors.Bucket;
            }
            else if (ZoomMode == ZoomPanelMode.Wand)
            {
                Cursor = ToolCursors.WandWith(CombineOfKeys());
            }
            else if (ZoomMode == ZoomPanelMode.Zoom)
            {
                Cursor = ZoomCursor();
            }
            else if (ZoomMode == ZoomPanelMode.Select)
            {
                Cursor = ToolCursors.CrossWith(CombineOfKeys());
            }
            else if (ZoomMode == ZoomPanelMode.Paint || ZoomMode == ZoomPanelMode.Erase)
            {
                Cursor = Cursors.None;
                ShowBrush(position);
            }
            else if (Cursor == Cursors.None || Cursor == Cursors.Cross || Cursor == ToolCursors.Bucket || ToolCursors.IsSelection(Cursor) || Cursor == ToolCursors.ZoomIn || Cursor == ToolCursors.ZoomOut)
            {
                Cursor = null;
                overlay.RenderOpen().Close();
            }
        }

        // The magnifier of the zoom tool: with a plus, and with a minus while Alt is held (a click then zooms out)
        private Cursor ZoomCursor()
        {
            return (Keyboard.Modifiers & ModifierKeys.Alt) != 0 ? ToolCursors.ZoomOut : ToolCursors.ZoomIn;
        }

        private void OnInputProcessed(object sender, ProcessInputEventArgs e)
        {
            KeyEventArgs key = e.StagingItem.Input as KeyEventArgs;
            if (key == null)
            {
                return;
            }
            Key pressed = key.Key == Key.System ? key.SystemKey : key.Key;
            bool alt = pressed == Key.LeftAlt || pressed == Key.RightAlt;
            bool shift = pressed == Key.LeftShift || pressed == Key.RightShift;
            if (!alt && !shift)
            {
                return;
            }
            if (drag == Drag.Select)
            {
                // (the state of the keys is that of the event that is being processed, so it is asked after it: a key that was held when the drag began
                // does not square or centre the shape until it has been let go of and pressed again)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (drag != Drag.Select)
                    {
                        return;
                    }
                    constrainArmed |= (Keyboard.Modifiers & ModifierKeys.Shift) == 0;
                    centreArmed |= (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
                    if (selectionShape != SelectionShape.Lasso)
                    {
                        preview = BoxPreview();
                        UpdateAnts();
                    }
                }), System.Windows.Threading.DispatcherPriority.Input);
                return;
            }
            if (!IsMouseOver || drag != Drag.None)
            {
                return;
            }
            if (ZoomMode == ZoomPanelMode.Zoom && alt)
            {
                Dispatcher.BeginInvoke(new Action(() => Cursor = ZoomCursor()), System.Windows.Threading.DispatcherPriority.Input);
            }
            else if (ZoomMode == ZoomPanelMode.Wand)
            {
                Dispatcher.BeginInvoke(new Action(() => Cursor = ToolCursors.WandWith(CombineOfKeys())), System.Windows.Threading.DispatcherPriority.Input);
            }
            else if (ZoomMode == ZoomPanelMode.Select)
            {
                Dispatcher.BeginInvoke(new Action(() => Cursor = ToolCursors.CrossWith(polygon != null ? polygonCombine : CombineOfKeys())), System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        // The corners of the rectangle or the ellipse that the drag makes, from where it began to where it is: with Shift (pressed after it began) the sides
        // are equal, and with Alt (the same) it is made from its middle
        private Point[] ShapeCorners(Point first, Point at)
        {
            double dx = at.X - first.X, dy = at.Y - first.Y;
            if (constrainArmed && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                dx = dx < 0 ? -side : side;
                dy = dy < 0 ? -side : side;
            }
            Point end = new Point(first.X + dx, first.Y + dy);
            Point start = centreArmed && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 ? new Point(first.X - dx, first.Y - dy) : first;
            return new Point[] { start, end };
        }

        // The outline of the shape that is being dragged
        private Geometry BoxPreview()
        {
            Point[] corners = ShapeCorners(selectPoints[0], selectAt);
            Rect box = new Rect(corners[0], corners[1]);
            return selectionShape == SelectionShape.Ellipse ?
                (Geometry)new EllipseGeometry(new Point(box.X + 0.5 * box.Width, box.Y + 0.5 * box.Height), 0.5 * box.Width, 0.5 * box.Height) :
                new RectangleGeometry(box);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (drag == Drag.None)
            {
                overlay.RenderOpen().Close();
            }
        }

        // The stroke of the brush at the event: the mouse, or the pen with its pressure, and the end of it that touches the film. Of the points that
        // the pen has made since the last event every one is raised, so that a fast stroke is not cut into straight lines
        private void RaiseStroke(InputEventArgs e, Point position, PaintPhase phase)
        {
            if (Stroke == null)
            {
                return;
            }
            StylusDevice device = e is MouseEventArgs ? ((MouseEventArgs)e).StylusDevice : null;
            bool pen = device != null && device.TabletDevice != null && device.TabletDevice.Type == TabletDeviceType.Stylus;
            bool inverted = pen && device.Inverted;
            double pressure = 1;
            if (pen)
            {
                StylusPointCollection points = device.GetStylusPoints(this);
                if (phase == PaintPhase.Move && points.Count > 1)
                {
                    for (int i = 0; i < points.Count; ++i)
                    {
                        Stroke(ToImage(new Point(points[i].X, points[i].Y)), phase, points[i].PressureFactor, inverted);
                    }
                    return;
                }
                if (points.Count > 0)
                {
                    pressure = points[points.Count - 1].PressureFactor;
                }
            }
            Stroke(ToImage(position), phase, pressure, inverted);
        }

        // A point of the panel in the units of the image (for the menu of the film, which says what is under the cursor)
        public Point PanelToImage(Point position)
        {
            return ToImage(position);
        }

        // The keys that add to or take away from the selection: Shift adds, Alt takes away, both keep what the two have in common
        private SelectionCombine CombineOfKeys()
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            // (without a key the buttons of the options bar say how the selection joins the one there is)
            return shift && alt ? SelectionCombine.Intersect : shift ? SelectionCombine.Add : alt ? SelectionCombine.Subtract : CombineMode;
        }

        // A click of the piecewise selection: the first starts it, the next add a corner, a click on the first corner or a double click closes it
        private void PolygonDown(Point position, SelectionCombine combine, int clicks)
        {
            Point at = ToImage(position);
            if (polygon == null)
            {
                polygon = new List<Point>();
                polygonCombine = combine;
                polygon.Add(at);
            }
            else
            {
                double scale = zoom / ScreenScale();
                Point first = polygon[0];
                bool onFirst = polygon.Count >= 3 && Math.Abs(at.X - first.X) * scale <= 6 && Math.Abs(at.Y - first.Y) * scale <= 6;
                if (clicks >= 2 || onFirst)
                {
                    CommitPolygon();
                    return;
                }
                polygon.Add(at);
            }
            preview = PathOf(polygon, at);
            UpdateAnts();
        }

        // A path through the points and one more, not closed
        private static Geometry PathOf(List<Point> points, Point extra)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(points[0], false, false);
                for (int i = 1; i < points.Count; ++i)
                {
                    context.LineTo(points[i], true, false);
                }
                context.LineTo(extra, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        // The marching ants: the outline of the selection, and the shape that is being made, in white with black dashes that go along
        private void UpdateAnts()
        {
            bool needed = outline != null || preview != null;
            if (needed && !antsRunning)
            {
                antsRunning = true;
                CompositionTarget.Rendering += OnAntsFrame;
            }
            else if (!needed && antsRunning)
            {
                antsRunning = false;
                CompositionTarget.Rendering -= OnAntsFrame;
            }
            if (needed)
            {
                DrawAnts();
            }
            else
            {
                ants.RenderOpen().Close();
            }
        }

        private void OnAntsFrame(object sender, EventArgs e)
        {
            DrawAnts();
        }

        private void DrawAnts()
        {
            double scale = zoom / ScreenScale();
            if (scale <= 0)
            {
                return;
            }
            // (the pen is a pixel of the screen wide whatever the zoom, and its dashes are in widths of the pen: four pixels, four pixels)
            double width = 1.0 / scale;
            Pen white = new Pen(Brushes.White, width);
            Pen black = new Pen(Brushes.Black, width);
            black.DashStyle = new DashStyle(new double[] { 4, 4 }, (clock.Elapsed.TotalSeconds * 10) % 8);
            DrawingContext context = ants.RenderOpen();
            context.PushTransform(new MatrixTransform(scale, 0, 0, scale, offsetX, offsetY));
            if (outline != null)
            {
                context.DrawGeometry(null, white, outline);
                context.DrawGeometry(null, black, outline);
            }
            if (preview != null)
            {
                context.DrawGeometry(null, white, preview);
                context.DrawGeometry(null, black, preview);
            }
            context.Pop();
            context.Close();
        }

        // The point of the panel in the units of the image
        private Point ToImage(Point position)
        {
            double scale = zoom / ScreenScale();
            return new Point((position.X - offsetX) / scale, (position.Y - offsetY) / scale);
        }

        // The ring of the brush at the cursor
        private void ShowBrush(Point position)
        {
            double radius = BrushRadius * zoom / ScreenScale();
            DrawingContext context = overlay.RenderOpen();
            if (radius < 3)
            {
                // (a brush that is a few pixels across is a cross, as in Photoshop: a ring of that size could not be seen)
                double arm = 6;
                context.DrawLine(brushShadow, new Point(position.X - arm, position.Y), new Point(position.X + arm, position.Y));
                context.DrawLine(brushShadow, new Point(position.X, position.Y - arm), new Point(position.X, position.Y + arm));
                context.DrawLine(brushRing, new Point(position.X - arm, position.Y), new Point(position.X + arm, position.Y));
                context.DrawLine(brushRing, new Point(position.X, position.Y - arm), new Point(position.X, position.Y + arm));
            }
            else
            {
                // The size of the tip: a dark line with a light line over it, so that it shows on any film, and for a soft tip a second, fainter one at
                // the end of the part that is whole
                DrawTip(context, position, radius, brushShadow, brushRing);
                if (BrushHardness < 0.99 && BrushHardness > 0.01 && radius * BrushHardness >= 3)
                {
                    DrawTip(context, position, radius * BrushHardness, brushInnerShadow, brushInnerRing);
                }
            }
            context.Close();
        }

        private void DrawTip(DrawingContext context, Point position, double radius, Pen shadow, Pen ring)
        {
            if (BrushSquare)
            {
                Rect box = new Rect(position.X - radius, position.Y - radius, 2 * radius, 2 * radius);
                context.DrawRectangle(null, shadow, box);
                context.DrawRectangle(null, ring, box);
            }
            else
            {
                context.DrawEllipse(null, shadow, position, radius, radius);
                context.DrawEllipse(null, ring, position, radius, radius);
            }
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (drag == Drag.None)
            {
                return;
            }
            Drag ended = drag;
            drag = Drag.None;
            ReleaseMouseCapture();
            Cursor = null;
            if (ended == Drag.Pan)
            {
                // Let go while moving (and not after the hand has come to rest): the image goes on
                double speed = Math.Sqrt(velocityX * velocityX + velocityY * velocityY);
                if (IsInertial && clock.Elapsed.TotalSeconds - lastTime < 0.1 && speed > 60)
                {
                    coasting = true;
                    Run();
                }
            }
            else if (ended == Drag.Paint)
            {
                RaiseStroke(e, e.GetPosition(this), PaintPhase.End);
                overlay.RenderOpen().Close();
            }
            else if (ended == Drag.Select)
            {
                Point at = ToImage(e.GetPosition(this));
                List<Point> points = selectPoints;
                selectPoints = null;
                preview = null;
                UpdateAnts();
                Rect box = new Rect(last, e.GetPosition(this));
                Point[] shape = new Point[0];
                if (selectionShape == SelectionShape.Lasso)
                {
                    points.Add(at);
                    shape = points.Count >= 3 && (box.Width > 2 || box.Height > 2 || points.Count > 8) ? points.ToArray() : shape;
                }
                else if (box.Width > 2 && box.Height > 2)
                {
                    selectAt = at;
                    shape = ShapeCorners(points[0], at);
                }
                // (a click, with no shape, takes the selection away)
                if (Selected != null)
                {
                    Selected(selectionShape, shape, selectCombine);
                }
            }
            else
            {
                overlay.RenderOpen().Close();
                Rect marquee = new Rect(last, e.GetPosition(this));
                if (marquee.Width > 4 && marquee.Height > 4)
                {
                    double scale = zoom / ScreenScale();
                    SetViewbox(new Rect((marquee.X - offsetX) / scale, (marquee.Y - offsetY) / scale, marquee.Width / scale, marquee.Height / scale));
                }
            }
            e.Handled = true;
        }

        // Touch: fingers pan and pinch, and the pan goes on when they leave
        protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
        {
            Settle();
            e.ManipulationContainer = this;
            e.Mode = ManipulationModes.Translate | ManipulationModes.Scale;
            e.Handled = true;
        }

        protected override void OnManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e)
        {
            // (10 inches a second, each second: the deceleration is in the units of the panel a millisecond squared)
            e.TranslationBehavior.DesiredDeceleration = IsInertial ? 10.0 * 96.0 / (1000.0 * 1000.0) : 1.0;
            e.Handled = true;
        }

        protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
        {
            double factor = Math.Max(Math.Min(MinZoomFactor, zoom), Math.Min(MaxZoomFactor, zoom * e.DeltaManipulation.Scale.X));
            double before = zoom / ScreenScale(), after = factor / ScreenScale();
            double x = e.ManipulationOrigin.X - (e.ManipulationOrigin.X - offsetX) / before * after + e.DeltaManipulation.Translation.X;
            double y = e.ManipulationOrigin.Y - (e.ManipulationOrigin.Y - offsetY) / before * after + e.DeltaManipulation.Translation.Y;
            double oldZoom = zoom, oldX = offsetX, oldY = offsetY;
            fitted = false;
            GoTo(factor, x, y, false);
            if (e.IsInertial && zoom == oldZoom && offsetX == oldX && offsetY == oldY)
            {
                // (against the edge: nothing left to coast)
                e.Complete();
            }
            e.Handled = true;
        }

        // ZoomPanel Private Methods

        // The units of the panel for a pixel of the screen
        private double ScreenScale()
        {
            return VisualTreeHelper.GetDpi(this).DpiScaleX;
        }

        private double LevelAbove()
        {
            for (int i = 0; i < levels.Length; ++i)
            {
                if (levels[i] > targetZoom * 1.0001)
                {
                    return levels[i];
                }
            }
            return levels[levels.Length - 1];
        }

        private double LevelBelow()
        {
            for (int i = levels.Length - 1; i >= 0; --i)
            {
                if (levels[i] < targetZoom * 0.9999)
                {
                    return levels[i];
                }
            }
            return Math.Min(levels[0], targetZoom);
        }

        // The zoom that leaves the point of the panel on the same point of the image (from where the image is going to, if it
        // is on its way: the turns of the wheel add up)
        private void ZoomAbout(Point anchor, double factor)
        {
            factor = Math.Max(Math.Min(MinZoomFactor, targetZoom), Math.Min(MaxZoomFactor, factor));
            double before = targetZoom / ScreenScale(), after = factor / ScreenScale();
            fitted = false;
            GoTo(factor, anchor.X - (anchor.X - targetX) / before * after, anchor.Y - (anchor.Y - targetY) / before * after, true);
        }

        // The space that Fit leaves around the image, in device independent pixels (for the shadow of the image)
        public double FitMargin { get; set; }

        private void Fit(bool animate)
        {
            if (contentSize.Width > 0 && contentSize.Height > 0 && viewSize.Width > 0 && viewSize.Height > 0)
            {
                double scale = Math.Min(Math.Max(1, viewSize.Width - 2 * FitMargin) / contentSize.Width,
                                        Math.Max(1, viewSize.Height - 2 * FitMargin) / contentSize.Height);
                GoTo(scale * ScreenScale(), 0, 0, animate);
            }
        }

        // Where the image may be at the zoom: one smaller than the panel is in its middle, a larger one does not leave a gap at
        // a side
        private void Limit(double factor, ref double x, ref double y)
        {
            double scale = factor / ScreenScale();
            double width = contentSize.Width * scale, height = contentSize.Height * scale;
            x = width <= viewSize.Width ? 0.5 * (viewSize.Width - width) : Math.Max(viewSize.Width - width, Math.Min(0, x));
            y = height <= viewSize.Height ? 0.5 * (viewSize.Height - height) : Math.Max(viewSize.Height - height, Math.Min(0, y));
        }

        // The image at the zoom and the place, at once or over AnimationSeconds
        private void GoTo(double factor, double x, double y, bool animate)
        {
            Limit(factor, ref x, ref y);
            targetZoom = factor;
            targetX = x;
            targetY = y;
            coasting = false;
            if (animate && IsAnimated && AnimationSeconds > 0 && (factor != zoom || x != offsetX || y != offsetY))
            {
                startZoom = zoom;
                startX = offsetX;
                startY = offsetY;
                animationStart = clock.Elapsed.TotalSeconds;
                animating = true;
                Run();
            }
            else
            {
                animating = false;
                Show(factor, x, y);
            }
        }

        // What is moving stops where it is
        private void Settle()
        {
            animating = false;
            coasting = false;
            targetZoom = zoom;
            targetX = offsetX;
            targetY = offsetY;
        }

        private void Show(double factor, double x, double y)
        {
            bool changed = factor != zoom;
            zoom = factor;
            offsetX = x;
            offsetY = y;
            UIElement child = Child;
            if (child != null)
            {
                double scale = zoom / ScreenScale();
                transform.Matrix = new Matrix(scale, 0, 0, scale, offsetX, offsetY);
                // (enlarged, the pixels are squares; reduced, they are averaged)
                RenderOptions.SetBitmapScalingMode(child, zoom > 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            }
            if (changed && ZoomFactorChanged != null)
            {
                ZoomFactorChanged(this, EventArgs.Empty);
            }
            if (ViewChanged != null)
            {
                ViewChanged(this, EventArgs.Empty);
            }
        }

        // The frames of an animation or of a coasting pan
        private void Run()
        {
            if (!running)
            {
                running = true;
                lastFrame = clock.Elapsed.TotalSeconds;
                CompositionTarget.Rendering += OnFrame;
            }
        }

        private void OnFrame(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (animating)
            {
                double t = (now - animationStart) / AnimationSeconds;
                if (t >= 1)
                {
                    animating = false;
                    Show(targetZoom, targetX, targetY);
                }
                else
                {
                    // (fast at first, then coming to rest: 1 - (1 - t)^5)
                    double rest = 1 - t;
                    double eased = 1 - rest * rest * rest * rest * rest;
                    if (startZoom != targetZoom)
                    {
                        // The zoom in equal ratios, about the point of the panel that shows the same point of the image before
                        // and after
                        double factor = startZoom * Math.Pow(targetZoom / startZoom, eased);
                        double fixedX = (startX * targetZoom - targetX * startZoom) / (targetZoom - startZoom);
                        double fixedY = (startY * targetZoom - targetY * startZoom) / (targetZoom - startZoom);
                        Show(factor, fixedX + (startX - fixedX) * factor / startZoom, fixedY + (startY - fixedY) * factor / startZoom);
                    }
                    else
                    {
                        Show(zoom, startX + (targetX - startX) * eased, startY + (targetY - startY) * eased);
                    }
                }
            }
            else if (coasting)
            {
                double elapsed = now - lastFrame;
                double x = offsetX + velocityX * elapsed, y = offsetY + velocityY * elapsed;
                double wantedX = x, wantedY = y;
                Limit(zoom, ref x, ref y);
                // (against an edge the image stops that way)
                velocityX = x != wantedX ? 0 : velocityX * Math.Exp(-Friction * elapsed);
                velocityY = y != wantedY ? 0 : velocityY * Math.Exp(-Friction * elapsed);
                Show(zoom, x, y);
                targetX = x;
                targetY = y;
                if (velocityX * velocityX + velocityY * velocityY < 10 * 10)
                {
                    coasting = false;
                }
            }
            lastFrame = now;
            if (!animating && !coasting)
            {
                running = false;
                CompositionTarget.Rendering -= OnFrame;
            }
        }

        // ZoomPanel Private Members
        private enum Drag
        {
            None,
            Pan,
            Marquee,
            Paint,
            Select
        }

        private static readonly double[] levels =
        {
            0.0625, 0.0833, 0.125, 0.1667, 0.25, 0.3333, 0.5, 0.6667, 1, 2, 3, 4, 5, 6, 7, 8, 12, 16, 32, 64
        };

        private static readonly Brush marqueeFill = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
        private static readonly Pen marqueePen = new Pen(Brushes.White, 1);
        private static readonly Pen brushRing = new Pen(Brushes.White, 1);
        private static readonly Pen brushShadow = new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 3);
        private static readonly Pen brushInnerRing = new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1);
        private static readonly Pen brushInnerShadow = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 3);

        private readonly MatrixTransform transform;
        private readonly DrawingVisual overlay, ants;
        private ZoomPanelMode zoomMode;
        private SelectionShape selectionShape;
        // The selection: its outline, the shape being dragged (its points and how it joins), the piecewise one being clicked, and what is drawn of them
        private Geometry outline, preview;
        private List<Point> selectPoints, polygon;
        private SelectionCombine selectCombine, polygonCombine;
        private Point selectAt;
        private bool constrainArmed, centreArmed;
        private bool antsRunning;
        private readonly Stopwatch clock;
        private Size viewSize, contentSize;
        // What is shown, and what it is going to
        private double zoom, offsetX, offsetY;
        private double targetZoom, targetX, targetY;
        private bool fitted;
        // The animation
        private bool running, animating;
        private double startZoom, startX, startY, animationStart, lastFrame;
        // The drag and the velocity it leaves (units of the panel a second)
        private Drag drag;
        private Point last;
        private double lastTime, velocityX, velocityY;
        private bool coasting;
    }
}

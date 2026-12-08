// (not in pbrt-v4) DockSite.cs
//
// Panels that dock at the sides of a window, as those of Adobe Photoshop do.
//
//   * A DockSite has its Center (the film) and a dock area at its left and at its right. An area is a vertical stack of groups;
//     a group is a set of panels as tabs. The splitters between the areas and the Center, and between the groups of an area,
//     are dragged to size them; a click on the arrow of a group collapses it to its tabs.
//   * A tab or the strip beside the tabs that is pulled out of the window floats at once, under the cursor, and goes on being dragged.
//   * A tab is dragged to another group (the group's tab strip), to between or above or below two groups (a new group there),
//     to an empty side (the strip at the edge of the window), or out of the window (it floats in a window of its own). The
//     place it would go to is shown while it is dragged. The menu of a group's tab strip floats, docks and closes a panel.
//   * A floating window that is dragged by its title bar over the site shows where it would dock, as the floating windows of
//     AvalonDock do, and docks there when it is let go (the window procedure of the window is hooked for its move: WM_MOVING and
//     WM_EXITSIZEMOVE). Holding Ctrl while it is let go keeps it floating.
//   * A floating panel is docked again when its window is closed, or by the menu, at the side where it was last docked.
//   * SaveLayout() and RestoreLayout() write and read the places of the panels as text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace controls
{
    // DockSide Definition
    public enum DockSide
    {
        Left,
        Right,
        Floating
    }

    // DockPanelItem Definition: a panel that can be docked, with the title on its tab
    public sealed class DockPanelItem
    {
        public DockPanelItem(string id, string title, UIElement content)
        {
            Id = id;
            Title = title;
            Content = content;
            Side = DockSide.Right;
            DockedSide = DockSide.Right;
        }

        public string Id { get; private set; }
        public string Title { get; private set; }

        // The drawing (a path in a box of 24 by 24, as in Icons) on the tab and the strip tab of the panel, or null
        public string Icon { get; set; }
        public UIElement Content { get; private set; }

        // Where the panel is (Floating: in a window of its own) and, when it floats or is closed, where it is docked again
        public DockSide Side { get; internal set; }
        public DockSide DockedSide { get; internal set; }

        // False when the panel has been closed (the menu of the window opens it)
        public bool IsOpen { get; internal set; }

        internal DockGroup Group;
    }

    // DockSite Definition
    public sealed class DockSite : Grid
    {
        // DockSite Public Methods
        public DockSite()
        {
            // (a strip for the groups that are folded away at each edge; an area, and the splitter between it and the film, inside it)
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // (the areas, the gutters beside them and the splitters are all laid out on whole pixels, or a line of the bare backdrop shows between
            // the edge of a panel and the gutter where the width of an area is a fraction)
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            leftArea = new DockArea(this, DockSide.Left);
            rightArea = new DockArea(this, DockSide.Right);
            // (a margin at the edge of the window, that looks as wide as the splitter at the other side: the panels sit between two equal gaps)
            leftArea.Margin = new Thickness(EdgeMargin, 0, 0, 0);
            rightArea.Margin = new Thickness(0, 0, EdgeMargin, 0);
            // (the colour of the splitters and the bars, in the margins)
            leftGutter = MakeGutter(HorizontalAlignment.Left);
            rightGutter = MakeGutter(HorizontalAlignment.Right);
            SetColumn(leftGutter, LeftAreaColumn);
            SetColumn(rightGutter, RightAreaColumn);
            leftSplitter = MakeSplitter();
            rightSplitter = MakeSplitter();
            leftStrip = new AutoHideStrip(this, DockSide.Left);
            rightStrip = new AutoHideStrip(this, DockSide.Right);
            SetColumn(leftStrip, LeftStripColumn);
            SetColumn(leftArea, LeftAreaColumn);
            SetColumn(leftSplitter, LeftSplitterColumn);
            SetColumn(rightSplitter, RightSplitterColumn);
            SetColumn(rightArea, RightAreaColumn);
            SetColumn(rightStrip, RightStripColumn);
            centerHost = new Border();
            SetColumn(centerHost, CenterColumn);
            Children.Add(leftStrip);
            Children.Add(leftGutter);
            Children.Add(leftArea);
            Children.Add(leftSplitter);
            Children.Add(centerHost);
            Children.Add(rightSplitter);
            Children.Add(rightGutter);
            Children.Add(rightArea);
            Children.Add(rightStrip);

            // The group of a strip that is shown over the film (it slides out from its edge, and folds away again when the cursor leaves it)
            flyout = new Border();
            flyout.Visibility = Visibility.Collapsed;
            flyout.Background = DockTheme.Panel;
            flyout.BorderBrush = DockTheme.Accent;
            flyout.BorderThickness = new Thickness(1);
            flyout.RenderTransform = new TranslateTransform();
            flyout.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35 };
            SetColumn(flyout, CenterColumn);
            Panel.SetZIndex(flyout, 50);
            Children.Add(flyout);
            flyout.MouseEnter += (object sender, MouseEventArgs e) => flyoutTimer.Stop();
            flyout.MouseLeave += (object sender, MouseEventArgs e) => flyoutTimer.Start();
            flyoutTimer = new System.Windows.Threading.DispatcherTimer();
            flyoutTimer.Interval = TimeSpan.FromMilliseconds(650);
            flyoutTimer.Tick += (object sender, EventArgs e) =>
            {
                flyoutTimer.Stop();
                if (flyoutGroup != null && !flyout.IsMouseOver && !leftStrip.IsMouseOver && !rightStrip.IsMouseOver && !IsDragging &&
                    !flyout.IsMouseCaptureWithin)
                {
                    HideFlyout();
                }
            };
            // A press anywhere but on the group that is shown folds it away (as it does in Visual Studio)
            PreviewMouseLeftButtonDown += OnSitePressed;

            // What shows where a dragged tab would go
            dropLayer = new Canvas();
            dropLayer.IsHitTestVisible = false;
            SetColumn(dropLayer, 0);
            SetColumnSpan(dropLayer, 7);
            Panel.SetZIndex(dropLayer, 100);
            dropShape = new Rectangle();
            dropShape.Fill = DockTheme.DropFill;
            dropShape.Stroke = DockTheme.DropStroke;
            dropShape.StrokeThickness = 2;
            dropShape.Visibility = Visibility.Collapsed;
            dropLayer.Children.Add(dropShape);
            Children.Add(dropLayer);
            guides = new DockGuides(dropLayer);
            ShowAreas();
        }

        // The film, or whatever else is in the middle
        public UIElement Center
        {
            get { return centerHost.Child; }
            set { centerHost.Child = value; }
        }

        // The panels, in the order they were added
        public IList<DockPanelItem> Items
        {
            get { return items; }
        }

        // Raised when a panel has been moved, closed or opened, or a group collapsed
        public event EventHandler LayoutChanged;

        // The panel is docked at the side, as a tab of the group of that index (or a group of its own at the end if the index is
        // not that of a group), or floats
        public void Add(DockPanelItem item, DockSide side, int groupIndex)
        {
            if (!items.Contains(item))
            {
                items.Add(item);
            }
            Place(item, side, groupIndex, true);
        }

        public bool IsOpen(DockPanelItem item)
        {
            return item.IsOpen;
        }

        // A closed panel is opened where it was; an open one is closed
        public void Toggle(DockPanelItem item)
        {
            if (item.IsOpen)
            {
                Close(item);
            }
            else
            {
                Place(item, item.DockedSide, -1, true);
            }
        }

        // A closed panel is opened as a tab of the group of another panel, if that one is docked; otherwise where it was. An open one is
        // closed
        public void OpenWith(DockPanelItem item, DockPanelItem other)
        {
            if (item.IsOpen)
            {
                Close(item);
            }
            else if (other != null && other.IsOpen && other.Group != null && other.Side != DockSide.Floating && other.Group.Area != null)
            {
                Place(item, other.Side, other.Group.IndexInArea(), true);
            }
            else
            {
                Place(item, item.DockedSide, -1, true);
            }
        }

        public void Close(DockPanelItem item)
        {
            Detach(item);
            item.IsOpen = false;
            ShowAreas();
            RaiseLayoutChanged();
        }

        // The panel floats in a window of its own, near where the window is
        public void Float(DockPanelItem item)
        {
            if (item.Side == DockSide.Floating)
            {
                return;
            }
            Point at = ToDips(PointToScreen(new Point(0.5 * ActualWidth - 140, 60)));
            FloatAt(item, at, new Size(300, 380));
        }

        // The panel is docked at the side it was docked at last
        public void Dock(DockPanelItem item, DockSide side)
        {
            Place(item, side, -1, true);
        }

        // Where the panels are, as text
        public string SaveLayout()
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("area|Left|" + F(ColumnDefinitions[LeftAreaColumn].Width.Value));
            text.AppendLine("area|Right|" + F(ColumnDefinitions[RightAreaColumn].Width.Value));
            foreach (DockArea area in new DockArea[] { leftArea, rightArea })
            {
                foreach (DockGroup group in area.Groups)
                {
                    text.AppendLine("group|" + area.Side + "|" + group.Selected.Id + "|" + (group.AutoHide ? "H" : (group.IsCollapsed ? "1" : "0")) + "|" + IdList(group));
                }
            }
            foreach (FloatingWindow window in floating)
            {
                text.AppendLine("float|" + F(window.Left) + "|" + F(window.Top) + "|" + F(window.Width) + "|" + F(window.Height) + "|" +
                                window.Group.Selected.Id + "|" + IdList(window.Group));
            }
            foreach (DockPanelItem item in items)
            {
                if (!item.IsOpen)
                {
                    text.AppendLine("closed|" + item.Id + "|" + item.DockedSide);
                }
            }
            return text.ToString();
        }

        // The places that SaveLayout wrote (a panel that the text does not name stays where it is; a name that is not a panel is
        // skipped)
        public void RestoreLayout(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            foreach (string line in text.Split('\n'))
            {
                string[] parts = line.Trim().Split('|');
                if (parts.Length < 2)
                {
                    continue;
                }
                if (parts[0] == "area" && parts.Length >= 3)
                {
                    double width = Parse(parts[2], 0);
                    DockSide side = parts[1] == "Left" ? DockSide.Left : DockSide.Right;
                    areaWidths[side] = width;
                }
                else if (parts[0] == "group" && parts.Length >= 5)
                {
                    DockSide side = parts[1] == "Left" ? DockSide.Left : DockSide.Right;
                    DockGroup group = null;
                    foreach (string id in parts[4].Split(','))
                    {
                        DockPanelItem item = Find(id);
                        if (item == null)
                        {
                            continue;
                        }
                        if (group == null)
                        {
                            Place(item, side, -1, false);
                            group = item.Group;
                        }
                        else
                        {
                            Place(item, side, group.IndexInArea(), false);
                        }
                    }
                    DockPanelItem selected = Find(parts[2]);
                    if (group != null && selected != null && selected.Group == group)
                    {
                        group.Select(selected);
                    }
                    if (group != null)
                    {
                        group.SetCollapsed(parts[3] == "1");
                        // (H: folded away to the strip at the edge)
                        group.AutoHide = parts[3] == "H";
                        group.Area.Rebuild();
                    }
                }
                else if (parts[0] == "float" && parts.Length >= 7)
                {
                    DockGroup group = null;
                    foreach (string id in parts[6].Split(','))
                    {
                        DockPanelItem item = Find(id);
                        if (item == null)
                        {
                            continue;
                        }
                        if (group == null)
                        {
                            FloatAt(item, new Point(Parse(parts[1], 100), Parse(parts[2], 100)), new Size(Parse(parts[3], 300), Parse(parts[4], 380)), false);
                            group = item.Group;
                        }
                        else
                        {
                            Detach(item);
                            item.IsOpen = true;
                            item.Side = DockSide.Floating;
                            group.Add(item, -1);
                        }
                    }
                }
                else if (parts[0] == "closed")
                {
                    DockPanelItem item = Find(parts[1]);
                    if (item != null)
                    {
                        if (parts.Length >= 3 && parts[2] == "Left")
                        {
                            item.DockedSide = DockSide.Left;
                        }
                        Detach(item);
                        item.IsOpen = false;
                    }
                }
            }
            ShowAreas();
            foreach (KeyValuePair<DockSide, double> width in areaWidths)
            {
                DockArea area = width.Key == DockSide.Left ? leftArea : rightArea;
                if (area.VisibleCount > 0 && width.Value >= 160)
                {
                    ColumnDefinitions[width.Key == DockSide.Left ? LeftAreaColumn : RightAreaColumn].Width = new GridLength(width.Value);
                }
            }
            RaiseLayoutChanged();
        }

        // DockSite Internal Methods

        // A tab is being dragged
        internal bool IsDragging
        {
            get { return dragItem != null; }
        }

        internal void BeginDrag(DockPanelItem item, UIElement tab, MouseEventArgs e)
        {
            dragItem = item;
            dragTab = tab;
            tab.CaptureMouse();
            dropShape.Visibility = Visibility.Collapsed;
            guides.Begin(new Size(ActualWidth, ActualHeight));
        }

        internal void ContinueDrag(MouseEventArgs e)
        {
            if (dragItem == null)
            {
                return;
            }
            Point p = PointFromScreen(dragTab.PointToScreen(e.GetPosition(dragTab)));
            dropTarget = Locate(p);
            if (dropTarget.Kind == DropKind.Float && e.LeftButton == MouseButtonState.Pressed)
            {
                // The tab has been pulled out of the window: its panel floats at once, under the cursor, and the window goes on being
                // dragged (as the floating windows of AvalonDock do), and docks again where it is let go over the window
                DockPanelItem pulled = dragItem;
                Point cursor = dragTab.PointToScreen(e.GetPosition(dragTab));
                dragItem = null;
                dropTarget = null;
                dropShape.Visibility = Visibility.Collapsed;
                dragTab.ReleaseMouseCapture();
                dragTab = null;
                guides.End();
                FloatingWindow pulledWindow = FloatAt(pulled, ToDips(cursor) - new Vector(120, 14), new Size(300, 380));
                pulledWindow.BeginMove();
                return;
            }
            if (dropTarget.Highlight.IsEmpty)
            {
                dropShape.Visibility = Visibility.Collapsed;
            }
            else
            {
                dropShape.Visibility = Visibility.Visible;
                Canvas.SetLeft(dropShape, dropTarget.Highlight.X);
                Canvas.SetTop(dropShape, dropTarget.Highlight.Y);
                dropShape.Width = Math.Max(0, dropTarget.Highlight.Width);
                dropShape.Height = Math.Max(0, dropTarget.Highlight.Height);
            }
        }

        internal void EndDrag(MouseEventArgs e, bool drop)
        {
            if (dragItem == null)
            {
                return;
            }
            DockPanelItem item = dragItem;
            UIElement tab = dragTab;
            DropTarget target = dropTarget;
            dragItem = null;
            dragTab = null;
            dropTarget = null;
            dropShape.Visibility = Visibility.Collapsed;
            guides.End();
            tab.ReleaseMouseCapture();
            if (!drop || target == null)
            {
                return;
            }
            if (target.Kind == DropKind.Float)
            {
                Point screen = ToDips(tab.PointToScreen(e.GetPosition(tab)));
                FloatAt(item, new Point(screen.X - 120, screen.Y - 12), new Size(300, 380));
            }
            else
            {
                ApplyDrop(item, target);
            }
        }

        // A floating window is being moved by its title bar: where the cursor is (in pixels of the screen) shows where it would dock
        internal void FloatMoving(FloatingWindow window, Point cursor, bool dockAllowed)
        {
            Point at = PointFromScreen(cursor);
            bool inside = dockAllowed && at.X >= 0 && at.Y >= 0 && at.X <= ActualWidth && at.Y <= ActualHeight;
            if (inside && !guides.IsShown)
            {
                guides.Begin(new Size(ActualWidth, ActualHeight));
            }
            else if (!inside && guides.IsShown)
            {
                guides.End();
            }
            DropTarget target = Locate(at);
            bool docks = dockAllowed && (target.Kind == DropKind.IntoGroup || target.Kind == DropKind.NewGroup);
            dropTarget = docks ? target : null;
            // (the window is see-through over the site, so that the places to dock at can be seen under it)
            window.Opacity = inside ? 0.5 : 1;
            if (!docks || target.Highlight.IsEmpty)
            {
                dropShape.Visibility = Visibility.Collapsed;
                return;
            }
            dropShape.Visibility = Visibility.Visible;
            Canvas.SetLeft(dropShape, target.Highlight.X);
            Canvas.SetTop(dropShape, target.Highlight.Y);
            dropShape.Width = Math.Max(0, target.Highlight.Width);
            dropShape.Height = Math.Max(0, target.Highlight.Height);
        }

        // The window has been let go: it docks where it was shown to dock, if it was
        internal void FloatMoved(FloatingWindow window, bool dockAllowed)
        {
            DropTarget target = dropTarget;
            dropTarget = null;
            dropShape.Visibility = Visibility.Collapsed;
            guides.End();
            window.Opacity = 1;
            if (!dockAllowed || target == null)
            {
                return;
            }
            List<DockPanelItem> panels = new List<DockPanelItem>(window.Group.Items);
            if (panels.Count == 0)
            {
                return;
            }
            // (after the first panel is placed, the others join it; the window closes when its group is empty)
            ApplyDrop(panels[0], target);
            for (int i = 1; i < panels.Count; ++i)
            {
                MoveInto(panels[i], panels[0].Group);
            }
            RaiseLayoutChanged();
        }

        // The panel goes where the target is: into its group, or in a new group at its place
        private void ApplyDrop(DockPanelItem item, DropTarget target)
        {
            if (target.Kind == DropKind.IntoGroup)
            {
                if (target.Group != item.Group)
                {
                    MoveInto(item, target.Group);
                }
            }
            else if (target.Kind == DropKind.NewGroup)
            {
                // (a panel alone in its group leaves a gap that the groups below close up)
                int index = target.Index;
                DockGroup previous = item.Group;
                if (previous != null && previous.Area != null && previous.Area.Side == target.Side && previous.Items.Count == 1 && previous.IndexInArea() < index)
                {
                    --index;
                }
                Place(item, target.Side, index, true, true);
            }
        }

        // The strip of a group is pulled out of the window: all of its panels float together, under the cursor, and the window goes on
        // being dragged
        internal void FloatGroupLive(DockGroup group, Point cursorDevice)
        {
            List<DockPanelItem> panels = new List<DockPanelItem>(group.Items);
            if (panels.Count == 0)
            {
                return;
            }
            DockPanelItem selected = group.Selected;
            FloatingWindow window = FloatAt(panels[0], ToDips(cursorDevice) - new Vector(120, 14), new Size(300, 380));
            for (int i = 1; i < panels.Count; ++i)
            {
                MoveInto(panels[i], panels[0].Group);
            }
            if (selected != null)
            {
                panels[0].Group.Select(selected);
            }
            window.BeginMove();
        }

        internal void RaiseLayoutChanged()
        {
            if (LayoutChanged != null)
            {
                LayoutChanged(this, EventArgs.Empty);
            }
        }

        // The group of a strip is shown over the film, with the panel of the tab that was pointed at or pressed chosen
        internal void ShowFlyout(DockGroup group, DockPanelItem item)
        {
            flyoutTimer.Stop();
            if (group.Area == null)
            {
                return;
            }
            if (flyoutGroup != null && flyoutGroup != group)
            {
                HideFlyout();
            }
            group.Select(item);
            if (flyoutGroup == group)
            {
                RefreshStrips();
                return;
            }
            DockSide side = group.Area.Side;
            double width = ColumnDefinitions[side == DockSide.Left ? LeftAreaColumn : RightAreaColumn].Width.Value;
            double remembered;
            if (width < 160)
            {
                width = areaWidths.TryGetValue(side, out remembered) && remembered >= 160 ? remembered : 300;
            }
            width = Math.Max(160, Math.Min(width, ActualWidth - 260));
            flyoutGroup = group;
            flyout.Width = width;
            flyout.HorizontalAlignment = side == DockSide.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            flyout.Child = group;
            flyout.Visibility = Visibility.Visible;
            TranslateTransform slide = (TranslateTransform)flyout.RenderTransform;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(side == DockSide.Left ? -width : width, 0, TimeSpan.FromMilliseconds(140)));
            RefreshStrips();
        }

        // The cursor is on a strip or on the group shown over the film (keep it shown), or has left it (fold it away after a moment)
        internal void KeepFlyout(bool keep)
        {
            if (keep)
            {
                flyoutTimer.Stop();
            }
            else if (flyoutGroup != null)
            {
                flyoutTimer.Start();
            }
        }

        // The group that was shown over the film folds away again
        internal void HideFlyout()
        {
            flyoutTimer.Stop();
            if (flyoutGroup == null)
            {
                return;
            }
            flyoutGroup = null;
            flyout.Child = null;
            flyout.Visibility = Visibility.Collapsed;
            RefreshStrips();
        }

        // The group is folded away to the strip at its edge (Auto Hide), or docked again
        internal void SetAutoHide(DockGroup group, bool value)
        {
            if (group.Area == null || group.AutoHide == value)
            {
                return;
            }
            if (flyoutGroup == group)
            {
                HideFlyout();
            }
            group.AutoHide = value;
            group.Area.Rebuild();
            ShowAreas();
            RaiseLayoutChanged();
        }

        // The tabs of the strips are those of the groups that are folded away
        internal void RefreshStrips()
        {
            if (leftStrip == null || rightStrip == null)
            {
                return;
            }
            leftStrip.Rebuild(leftArea.Groups, flyoutGroup);
            rightStrip.Rebuild(rightArea.Groups, flyoutGroup);
        }

        // The group has no panels left
        internal void GroupEmptied(DockGroup group)
        {
            if (flyoutGroup == group)
            {
                HideFlyout();
            }
            if (group.Area != null)
            {
                group.Area.Remove(group);
            }
            else
            {
                FloatingWindow window = group.Window;
                if (window != null)
                {
                    floating.Remove(window);
                    window.Closing -= window.OnClosing;
                    window.Close();
                }
            }
            ShowAreas();
        }

        // The area's width is that of its column; an area with no group takes none
        internal void ShowAreas()
        {
            SetArea(leftArea, leftSplitter, LeftAreaColumn, DockSide.Left);
            SetArea(rightArea, rightSplitter, RightAreaColumn, DockSide.Right);
        }

        // DockSite Private Methods

        // A press on the site that is not on the group shown over the film or on a strip folds the group away
        private void OnSitePressed(object sender, MouseButtonEventArgs e)
        {
            if (flyoutGroup == null)
            {
                return;
            }
            DependencyObject source = e.OriginalSource as DependencyObject;
            if (!IsWithin(source, flyout) && !IsWithin(source, leftStrip) && !IsWithin(source, rightStrip))
            {
                HideFlyout();
            }
        }

        private static bool IsWithin(DependencyObject source, DependencyObject container)
        {
            for (DependencyObject at = source; at != null; )
            {
                if (at == container)
                {
                    return true;
                }
                at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            }
            return false;
        }

        // A point of the screen in the device-independent units that the position of a window is in
        private Point ToDips(Point device)
        {
            PresentationSource source = PresentationSource.FromVisual(this);
            return source == null ? device : source.CompositionTarget.TransformFromDevice.Transform(device);
        }

        private static string F(double value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static double Parse(string text, double fallback)
        {
            double value;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static string IdList(DockGroup group)
        {
            StringBuilder ids = new StringBuilder();
            foreach (DockPanelItem item in group.Items)
            {
                if (ids.Length > 0)
                {
                    ids.Append(',');
                }
                ids.Append(item.Id);
            }
            return ids.ToString();
        }

        private DockPanelItem Find(string id)
        {
            foreach (DockPanelItem item in items)
            {
                if (item.Id == id)
                {
                    return item;
                }
            }
            return null;
        }

        private static Border MakeGutter(HorizontalAlignment side)
        {
            Border gutter = new Border();
            gutter.Width = EdgeMargin;
            gutter.HorizontalAlignment = side;
            gutter.Background = DockTheme.Splitter;
            return gutter;
        }

        private static GridSplitter MakeSplitter()
        {
            GridSplitter splitter = new GridSplitter();
            splitter.Width = SplitterWidth;
            splitter.HorizontalAlignment = HorizontalAlignment.Center;
            splitter.VerticalAlignment = VerticalAlignment.Stretch;
            splitter.ResizeDirection = GridResizeDirection.Columns;
            splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
            splitter.Background = DockTheme.Splitter;
            return splitter;
        }

        private void SetArea(DockArea area, GridSplitter splitter, int column, DockSide side)
        {
            bool has = area.VisibleCount > 0;
            area.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            splitter.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            (side == DockSide.Left ? leftGutter : rightGutter).Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            ColumnDefinition definition = ColumnDefinitions[column];
            if (!has)
            {
                if (definition.Width.Value > 0)
                {
                    areaWidths[side] = definition.Width.Value;
                }
                definition.MinWidth = 0;
                definition.Width = new GridLength(0);
            }
            else if (definition.Width.Value < 40)
            {
                double remembered;
                definition.MinWidth = 160;
                definition.Width = new GridLength(areaWidths.TryGetValue(side, out remembered) && remembered >= 160 ? remembered : 280);
            }
            else
            {
                definition.MinWidth = 160;
            }
        }

        // The panel at the side. A new group at the groupIndex (an index that is none puts it at the end), or, with joinGroup
        // false and an index that is that of a group, a tab of that group
        private void Place(DockPanelItem item, DockSide side, int groupIndex, bool raise, bool newGroup = false)
        {
            if (side == DockSide.Floating)
            {
                if (item.Side != DockSide.Floating || !item.IsOpen)
                {
                    Detach(item);
                    FloatAt(item, new Point(200, 200), new Size(300, 380), raise);
                }
                return;
            }
            DockArea area = side == DockSide.Left ? leftArea : rightArea;
            Detach(item);
            item.IsOpen = true;
            item.Side = side;
            item.DockedSide = side;
            if (!newGroup && groupIndex >= 0 && groupIndex < area.Groups.Count)
            {
                area.Groups[groupIndex].Add(item, -1);
            }
            else
            {
                DockGroup group = new DockGroup(this, area, null);
                group.Add(item, -1);
                area.Insert(group, groupIndex < 0 || groupIndex > area.Groups.Count ? area.Groups.Count : groupIndex);
            }
            ShowAreas();
            if (raise)
            {
                RaiseLayoutChanged();
            }
        }

        private void MoveInto(DockPanelItem item, DockGroup group)
        {
            Detach(item);
            item.IsOpen = true;
            if (group.Area != null)
            {
                item.Side = group.Area.Side;
                item.DockedSide = group.Area.Side;
            }
            else if (item.Side != DockSide.Floating)
            {
                item.DockedSide = item.Side;
                item.Side = DockSide.Floating;
            }
            group.Add(item, -1);
            ShowAreas();
            RaiseLayoutChanged();
        }

        private FloatingWindow FloatAt(DockPanelItem item, Point screen, Size size)
        {
            return FloatAt(item, screen, size, true);
        }

        private FloatingWindow FloatAt(DockPanelItem item, Point screen, Size size, bool raise)
        {
            Detach(item);
            if (item.Side != DockSide.Floating)
            {
                item.DockedSide = item.Side;
            }
            item.IsOpen = true;
            item.Side = DockSide.Floating;
            FloatingWindow window = new FloatingWindow(this);
            window.Left = screen.X;
            window.Top = screen.Y;
            window.Width = size.Width;
            window.Height = size.Height;
            window.Group.Add(item, -1);
            floating.Add(window);
            window.Show();
            ShowAreas();
            if (raise)
            {
                RaiseLayoutChanged();
            }
            return window;
        }

        // The panel leaves its group (and the group, if it has no more panels, leaves its area or window)
        private void Detach(DockPanelItem item)
        {
            if (item.Group != null)
            {
                item.Group.Remove(item);
            }
        }

        // What a point of the site (a dragged tab is at) would drop on
        private DropTarget Locate(Point p)
        {
            double width = ActualWidth, height = ActualHeight;
            if (p.X < 0 || p.Y < 0 || p.X > width || p.Y > height)
            {
                return new DropTarget { Kind = DropKind.Float, Highlight = Rect.Empty };
            }
            // The guides (the edges of the site, and the group under the cursor) come first
            if (guides.IsShown)
            {
                UpdateGuides(p);
                DockGuide guide = guides.Hit(p);
                if (guide != null)
                {
                    return TargetOf(guide);
                }
            }
            foreach (DockArea area in new DockArea[] { leftArea, rightArea })
            {
                if (area.VisibleCount == 0)
                {
                    continue;
                }
                Rect areaBox = BoundsOf(area);
                if (!areaBox.Contains(p))
                {
                    continue;
                }
                for (int i = 0; i < area.Groups.Count; ++i)
                {
                    DockGroup group = area.Groups[i];
                    if (group.AutoHide)
                    {
                        continue;
                    }
                    Rect box = BoundsOf(group);
                    if (!box.Contains(p))
                    {
                        continue;
                    }
                    if (p.Y - box.Y < DockGroup.HeaderHeight)
                    {
                        return new DropTarget { Kind = DropKind.IntoGroup, Group = group, Highlight = box };
                    }
                    bool above = p.Y < box.Y + 0.5 * box.Height;
                    return new DropTarget
                    {
                        Kind = DropKind.NewGroup,
                        Side = area.Side,
                        Index = above ? i : i + 1,
                        Highlight = new Rect(box.X, above ? box.Y : box.Bottom - 8, box.Width, 8)
                    };
                }
                return new DropTarget { Kind = DropKind.NewGroup, Side = area.Side, Index = area.Groups.Count, Highlight = new Rect(areaBox.X, areaBox.Bottom - 8, areaBox.Width, 8) };
            }
            // An edge of the window where there is no area (or at the outer edge of one)
            double edge = 36;
            if (leftArea.VisibleCount == 0 && p.X < edge)
            {
                return new DropTarget { Kind = DropKind.NewGroup, Side = DockSide.Left, Index = 0, Highlight = new Rect(0, 0, 90, height) };
            }
            if (rightArea.VisibleCount == 0 && p.X > width - edge)
            {
                return new DropTarget { Kind = DropKind.NewGroup, Side = DockSide.Right, Index = 0, Highlight = new Rect(width - 90, 0, 90, height) };
            }
            return new DropTarget { Kind = DropKind.None, Highlight = Rect.Empty };
        }

        // The guides follow the group that the cursor is over
        private void UpdateGuides(Point p)
        {
            DockGroup over = null;
            Rect box = Rect.Empty;
            foreach (DockArea area in new DockArea[] { leftArea, rightArea })
            {
                if (area.VisibleCount == 0)
                {
                    continue;
                }
                foreach (DockGroup group in area.Groups)
                {
                    if (group.AutoHide)
                    {
                        continue;
                    }
                    Rect groupBox = BoundsOf(group);
                    if (groupBox.Contains(p))
                    {
                        over = group;
                        box = groupBox;
                    }
                }
            }
            guides.SetGroup(over, box);
            guides.Hover(guides.Hit(p));
        }

        // What dropping on a guide does: the edge guides make a group at the top of that side, the compass of a group puts the panel in
        // the group (the middle) or in a group of its own above or below it
        private DropTarget TargetOf(DockGuide guide)
        {
            double height = ActualHeight;
            if (guide.Kind == GuideKind.EdgeLeft || guide.Kind == GuideKind.EdgeRight)
            {
                DockSide side = guide.Kind == GuideKind.EdgeLeft ? DockSide.Left : DockSide.Right;
                double width = Math.Max(90, ColumnDefinitions[side == DockSide.Left ? LeftAreaColumn : RightAreaColumn].Width.Value);
                return new DropTarget
                {
                    Kind = DropKind.NewGroup,
                    Side = side,
                    Index = 0,
                    Highlight = new Rect(side == DockSide.Left ? 0 : ActualWidth - width, 0, width, height)
                };
            }
            DockGroup group = guide.Group;
            Rect box = BoundsOf(group);
            if (guide.Kind == GuideKind.Center)
            {
                return new DropTarget { Kind = DropKind.IntoGroup, Group = group, Highlight = box };
            }
            bool above = guide.Kind == GuideKind.Top;
            int index = group.IndexInArea();
            return new DropTarget
            {
                Kind = DropKind.NewGroup,
                Side = group.Area.Side,
                Index = above ? index : index + 1,
                Highlight = new Rect(box.X, above ? box.Y : box.Y + 0.5 * box.Height, box.Width, 0.5 * box.Height)
            };
        }

        // The place of an element on the site
        private Rect BoundsOf(FrameworkElement element)
        {
            return element.TransformToAncestor(this).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }

        private enum DropKind
        {
            None,
            IntoGroup,
            NewGroup,
            Float
        }

        private sealed class DropTarget
        {
            public DropKind Kind;
            public DockGroup Group;
            public DockSide Side;
            public int Index;
            public Rect Highlight;
        }

        // DockSite Private Members
        private readonly List<DockPanelItem> items = new List<DockPanelItem>();
        private readonly List<FloatingWindow> floating = new List<FloatingWindow>();
        private readonly Dictionary<DockSide, double> areaWidths = new Dictionary<DockSide, double>();
        private readonly DockArea leftArea, rightArea;
        private readonly AutoHideStrip leftStrip, rightStrip;
        private readonly GridSplitter leftSplitter, rightSplitter;
        private readonly Border leftGutter, rightGutter;
        private readonly Border flyout;
        private readonly System.Windows.Threading.DispatcherTimer flyoutTimer;
        private DockGroup flyoutGroup;
        private readonly DockGuides guides;
        private const int LeftStripColumn = 0;
        private const int LeftAreaColumn = 1;
        private const double SplitterWidth = 5;

        // The margin at the edge of the window: as wide as a splitter, and a pixel more for the line that the window draws round itself, which takes
        // from it (the gap at the edge looks as wide as that at a splitter)
        private const double EdgeMargin = SplitterWidth + 1;
        private const int LeftSplitterColumn = 2;
        private const int CenterColumn = 3;
        private const int RightSplitterColumn = 4;
        private const int RightAreaColumn = 5;
        private const int RightStripColumn = 6;
        private readonly Border centerHost;
        private readonly Canvas dropLayer;
        private readonly Rectangle dropShape;
        private DockPanelItem dragItem;
        private UIElement dragTab;
        private DropTarget dropTarget;

        // FloatingWindow Definition: a window with the tabs of a group of one panel, or of those that were dropped on it
        internal sealed class FloatingWindow : Window
        {
            public FloatingWindow(DockSite site)
            {
                this.site = site;
                WindowStyle = WindowStyle.ToolWindow;
                ShowInTaskbar = false;
                Owner = Window.GetWindow(site);
                Background = DockTheme.PanelSolid;
                Group = new DockGroup(site, null, this);
                Content = Group;
                Closing += OnClosing;
                SourceInitialized += OnSourceInitialized;
            }

            // The window procedure is hooked for the move of the window by its title bar (as AvalonDock does for its floating windows)
            private void OnSourceInitialized(object sender, EventArgs e)
            {
                HwndSource source = (HwndSource)PresentationSource.FromVisual(this);
                source.AddHook(WindowProcedure);
                // The window has the backdrop of the system as the main window has, its panels translucent (before Windows 11 22H2 it is solid)
                WindowBackdropHelper.SetBackdrop(this, BackdropType.TransientWindow, false, null, 0.0);
                WindowBackdropHelper.SetCornerPreference(this, WindowCornerPreference.Round);
                WindowBackdropHelper.SetTitleBarColors(this, Colors.Transparent);
            }

            private IntPtr WindowProcedure(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                switch (message)
                {
                    case WM_NCLBUTTONDOWN:
                        // (a press on the title bar: the move that follows is one that may dock)
                        titlePressed = wParam.ToInt64() == HTCAPTION;
                        break;
                    case WM_ENTERSIZEMOVE:
                        moving = titlePressed;
                        break;
                    case WM_MOVING:
                        if (moving)
                        {
                            POINT cursor;
                            if (GetCursorPos(out cursor))
                            {
                                site.FloatMoving(this, new Point(cursor.X, cursor.Y), (Keyboard.Modifiers & ModifierKeys.Control) == 0);
                            }
                        }
                        break;
                    case WM_EXITSIZEMOVE:
                        if (moving)
                        {
                            moving = false;
                            titlePressed = false;
                            bool dockAllowed = (Keyboard.Modifiers & ModifierKeys.Control) == 0;
                            // (docking closes this window: after the message has been handled)
                            Dispatcher.BeginInvoke(new Action(() => { site.FloatMoved(this, dockAllowed); }));
                        }
                        break;
                }
                return IntPtr.Zero;
            }

            // The window follows the mouse (which is down) until it is let go, as if its title bar had been pressed
            public void BeginMove()
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                if (handle != IntPtr.Zero)
                {
                    ReleaseCapture();
                    SendMessage(handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                }
            }

            // The window is closed by its button: the panels are docked again where they were
            public void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
            {
                site.floating.Remove(this);
                Closing -= OnClosing;
                List<DockPanelItem> panels = new List<DockPanelItem>(Group.Items);
                Content = null;
                foreach (DockPanelItem item in panels)
                {
                    Group.Remove(item, false);
                    item.Group = null;
                    site.Place(item, item.DockedSide == DockSide.Floating ? DockSide.Right : item.DockedSide, -1, true);
                }
            }

            public DockGroup Group { get; private set; }
            private readonly DockSite site;
            private bool titlePressed, moving;

            private const int WM_NCLBUTTONDOWN = 0x00A1;
            private const int WM_MOVING = 0x0216;
            private const int WM_ENTERSIZEMOVE = 0x0231;
            private const int WM_EXITSIZEMOVE = 0x0232;
            private const int HTCAPTION = 2;

            [StructLayout(LayoutKind.Sequential)]
            private struct POINT
            {
                public int X;
                public int Y;
            }

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool GetCursorPos(out POINT point);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool ReleaseCapture();

            [DllImport("user32.dll")]
            private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        }
    }

    // DockArea Definition: the groups at a side, one above another
    internal sealed class DockArea : Grid
    {
        public DockArea(DockSite site, DockSide side)
        {
            Site = site;
            Side = side;
            Background = Brushes.Transparent;
        }

        public DockSite Site { get; private set; }
        public DockSide Side { get; private set; }

        public IList<DockGroup> Groups
        {
            get { return groups; }
        }

        public void Insert(DockGroup group, int index)
        {
            group.SetArea(this);
            groups.Insert(index, group);
            Rebuild();
        }

        public void Remove(DockGroup group)
        {
            groups.Remove(group);
            group.SetArea(null);
            Rebuild();
        }

        // The groups that are docked (not folded away to a strip)
        public int VisibleCount
        {
            get
            {
                int count = 0;
                foreach (DockGroup group in groups)
                {
                    if (!group.AutoHide)
                    {
                        ++count;
                    }
                }
                return count;
            }
        }

        // The groups with a splitter between each two; a collapsed group has the height of its tabs, the others share the rest. A group
        // that is folded away to a strip is not in the grid
        public void Rebuild()
        {
            Children.Clear();
            RowDefinitions.Clear();
            bool first = true;
            for (int i = 0; i < groups.Count; ++i)
            {
                if (groups[i].AutoHide)
                {
                    continue;
                }
                if (!first)
                {
                    RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    GridSplitter splitter = new GridSplitter();
                    splitter.Height = 4;
                    splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
                    splitter.VerticalAlignment = VerticalAlignment.Center;
                    splitter.ResizeDirection = GridResizeDirection.Rows;
                    splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
                    splitter.Background = DockTheme.Splitter;
                    SetRow(splitter, RowDefinitions.Count - 1);
                    Children.Add(splitter);
                }
                first = false;
                RowDefinitions.Add(new RowDefinition
                {
                    Height = groups[i].IsCollapsed ? GridLength.Auto : new GridLength(1, GridUnitType.Star),
                    MinHeight = DockGroup.HeaderHeight
                });
                SetRow(groups[i], RowDefinitions.Count - 1);
                Children.Add(groups[i]);
            }
            Site.RefreshStrips();
        }

        private readonly List<DockGroup> groups = new List<DockGroup>();
    }

    // DockGroup Definition: panels as tabs, one shown
    internal sealed class DockGroup : Border
    {
        public const double HeaderHeight = 28;

        public DockGroup(DockSite site, DockArea area, DockSite.FloatingWindow window)
        {
            this.site = site;
            Area = area;
            Window = window;
            // (the strip of tabs has the colour of the bars of the window and the body that of a panel, each over the backdrop alone)
            Background = Brushes.Transparent;
            // (a group below another stands at a fraction of a pixel, and the foot of its selected tab then does not meet the body: a seam. With
            // the layout rounded to whole pixels it does)
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            header = new DockPanel();
            header.Background = DockTheme.Strip;
            Grid.SetRow(header, 0);
            layout.Children.Add(header);
            // (under the body, in the colour of the bars and the splitters, so that the corners the body leaves round show that colour, not
            // the bare backdrop that is darker)
            bodyCorners = new Border();
            bodyCorners.Background = DockTheme.Bar;
            // (only the corners: the shape of the body is cut out of it)
            bodyCorners.SizeChanged += (object sender, SizeChangedEventArgs e) => ClipCorners();
            Grid.SetRow(bodyCorners, 1);
            layout.Children.Add(bodyCorners);
            bodyBack = new Border();
            bodyBack.Background = DockTheme.Panel;
            Grid.SetRow(bodyBack, 1);
            layout.Children.Add(bodyBack);
            body = new ContentPresenter();
            // (what a panel holds is cut by the rounded corners of the body, or its own colour shows square in them)
            body.SizeChanged += (object sender, SizeChangedEventArgs e) => ClipBody();
            Grid.SetRow(body, 1);
            layout.Children.Add(body);
            Child = layout;
            this.layout = layout;

            // The buttons of the strip, as Visual Studio has them: the menu of the window position, Auto Hide (the pin) and close. Auto Hide
            // of a docked group folds it away to the strip at its edge, from which it slides out over the film when its tab is pointed at;
            // the pin of a floating group keeps its window on top of the others
            menuButton = new IconButton(Icons.Chevron, "Window position", 20);
            menuButton.Margin = new Thickness(0, 4, 2, 4);
            menuButton.Click += OnMenu;
            DockPanel.SetDock(menuButton, Dock.Right);
            closeButton = new IconButton(Icons.Close, "Close", 20);
            closeButton.Margin = new Thickness(0, 4, 4, 4);
            closeButton.Click += (object sender, EventArgs e) =>
            {
                if (selected != null)
                {
                    site.Close(selected);
                }
            };
            DockPanel.SetDock(closeButton, Dock.Right);
            pinButton = new IconButton(Icons.Pin, "", 20);
            pinButton.Margin = new Thickness(0, 4, 2, 4);
            pinButton.Click += (object sender, EventArgs e) => TogglePin();
            DockPanel.SetDock(pinButton, Dock.Right);
            // (Shift+Esc closes the panel that is shown, as it does in Visual Studio)
            PreviewKeyDown += (object sender, KeyEventArgs e) =>
            {
                if (e.Key == Key.Escape && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 && selected != null)
                {
                    site.Close(selected);
                    e.Handled = true;
                }
            };
            tabs = new StackPanel();
            tabs.Orientation = Orientation.Horizontal;
            // (a double click on the strip beside the tabs collapses the group, as Photoshop's does)
            header.MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
            {
                if (e.ClickCount == 2 && e.OriginalSource == header)
                {
                    SetCollapsed(!collapsed);
                }
                else if (e.OriginalSource == header && Area != null)
                {
                    // (the strip beside the tabs is pulled to float all the panels of the group)
                    stripPressed = true;
                    stripPressedAt = e.GetPosition(header);
                    header.CaptureMouse();
                }
            };
            header.MouseMove += (object sender, MouseEventArgs e) =>
            {
                if (!stripPressed || e.LeftButton != MouseButtonState.Pressed)
                {
                    return;
                }
                Point at = e.GetPosition(header);
                if (Math.Abs(at.X - stripPressedAt.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(at.Y - stripPressedAt.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    stripPressed = false;
                    Point cursor = header.PointToScreen(at);
                    header.ReleaseMouseCapture();
                    site.FloatGroupLive(this, cursor);
                }
            };
            header.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
            {
                stripPressed = false;
                header.ReleaseMouseCapture();
            };
            header.Children.Add(closeButton);
            header.Children.Add(pinButton);
            header.Children.Add(menuButton);
            header.Children.Add(tabs);
            // (the shadow of the shown tab, over the length of the panel under the strip)
            // (in the cell of the strip, over the whole length of it: not in the strip itself, which the tabs and buttons share)
            TabShadow shadow = new TabShadow();
            shadow.Strips.Add(tabs);
            shadow.Body = bodyBack;
            Grid.SetRow(shadow, 0);
            layout.Children.Add(shadow);
            // (the tabs that do not fit with their names are narrowed to their icons, but for the shown one)
            header.SizeChanged += (object sender, SizeChangedEventArgs e) => FitTabs();
            ShowPin();
        }

        public DockArea Area { get; private set; }
        public DockSite.FloatingWindow Window { get; private set; }

        public IList<DockPanelItem> Items
        {
            get { return items; }
        }

        public DockPanelItem Selected
        {
            get { return selected; }
        }

        public bool IsCollapsed
        {
            get { return collapsed; }
        }

        public void SetArea(DockArea area)
        {
            Area = area;
            ShowPin();
        }

        // Auto Hide: a docked group that is folded away to the strip at the edge of the site, and shown over the film when its tab is
        // pointed at. For a floating group the pin is whether its window stays on top of the others
        public bool AutoHide
        {
            get { return autoHide; }
            set
            {
                autoHide = value;
                ShowPin();
                // (a group that slides out over the film has the first look: flared tabs and a square body)
                RebuildTabs();
            }
        }

        private void TogglePin()
        {
            if (Area == null)
            {
                if (Window != null)
                {
                    Window.Topmost = !Window.Topmost;
                }
            }
            else
            {
                site.SetAutoHide(this, !AutoHide);
            }
            ShowPin();
        }

        private void ShowPin()
        {
            bool docked = Area != null;
            bool lying = docked ? AutoHide : !(Window != null && Window.Topmost);
            pinButton.Turn(lying ? -90 : 0);
            pinButton.IsOn = false;
            if (docked)
            {
                pinButton.ToolTip = AutoHide ? "Dock (keep the window open)" : "Auto Hide (fold the window away to the edge)";
            }
            else
            {
                pinButton.ToolTip = lying ? "Keep the window on top of the others" : "Stop keeping the window on top";
            }
        }

        public int IndexInArea()
        {
            return Area == null ? -1 : Area.Groups.IndexOf(this);
        }

        public void Add(DockPanelItem item, int index)
        {
            if (index < 0 || index > items.Count)
            {
                items.Add(item);
            }
            else
            {
                items.Insert(index, item);
            }
            item.Group = this;
            Select(item);
            RebuildTabs();
        }

        public void Remove(DockPanelItem item)
        {
            Remove(item, true);
        }

        public void Remove(DockPanelItem item, bool cleanUp)
        {
            if (!items.Remove(item))
            {
                return;
            }
            // The panel's content has one parent at a time
            if (body.Content == item.Content)
            {
                body.Content = null;
            }
            item.Group = null;
            if (items.Count == 0)
            {
                selected = null;
                if (cleanUp)
                {
                    site.GroupEmptied(this);
                }
                return;
            }
            if (selected == item)
            {
                Select(items[0]);
            }
            RebuildTabs();
        }

        public void Select(DockPanelItem item)
        {
            if (!items.Contains(item))
            {
                return;
            }
            if (selected != null && body.Content == selected.Content)
            {
                body.Content = null;
            }
            selected = item;
            body.Content = item.Content;
            RebuildTabs();
        }

        public void SetCollapsed(bool value)
        {
            SetCollapsed(value, true);
        }

        // (a fold or an unfold by the pin is not a change of the layout that is kept)
        public void SetCollapsed(bool value, bool keep)
        {
            collapsed = value;
            body.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            bodyBack.Visibility = body.Visibility;
            bodyCorners.Visibility = body.Visibility;
            layout.RowDefinitions[1].Height = value ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            if (Area != null)
            {
                Area.Rebuild();
            }
            if (keep)
            {
                site.RaiseLayoutChanged();
            }
        }

        // The tabs of the panels: the title of each, the one that is shown lighter
        private void RebuildTabs()
        {
            tabs.Children.Clear();
            foreach (DockPanelItem item in items)
            {
                DockPanelItem tabItem = item;
                TabFrame tab = new TabFrame();
                tab.Padding = new Thickness(10, 4, 10, 4);
                // (the first tab is against the edge of the panel, so its side there is straight, as in Visual Studio)
                bool against = items[0] == item && !AutoHide;
                tab.FlatLeft = against;
                tab.Margin = new Thickness(against ? 0 : 6, 4, 0, 0);
                // (the selected tab is as light as the panel under it, with a line of the accent colour above; its bottom corners flare out
                // into the strip)
                tab.Radius = 5;
                // (a brush of its own: a tab that is not selected fades to the colour of a tab under the cursor and back)
                SolidColorBrush ground = HoverFade.Make(item == selected ? DockTheme.TabSelected : DockTheme.TabIdle);
                tab.Fill = ground;
                if (item != selected)
                {
                    tab.MouseEnter += (object sender, MouseEventArgs e) => HoverFade.To(ground, DockTheme.TabHover, true);
                    tab.MouseLeave += (object sender, MouseEventArgs e) => HoverFade.To(ground, DockTheme.TabIdle, false);
                }
                tab.TopLine = item == selected ? DockTheme.Accent : null;
                tab.TopLineThickness = 2;
                tab.IsRaised = item == selected;
                StackPanel content = new StackPanel();
                content.Orientation = Orientation.Horizontal;
                if (item.Icon != null)
                {
                    FrameworkElement icon = Icons.Draw(item.Icon, item == selected ? DockTheme.Accent : DockTheme.TextDim, 14);
                    icon.Margin = new Thickness(0, 0, 5, 0);
                    icon.VerticalAlignment = VerticalAlignment.Center;
                    content.Children.Add(icon);
                }
                TextBlock title = new TextBlock();
                title.Text = item.Title;
                title.Foreground = item == selected ? DockTheme.Text : DockTheme.TextDim;
                title.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(title);
                tab.Child = content;
                tab.Tag = new TabParts(item, title, content.Children.Count > 1 ? content.Children[0] as FrameworkElement : null);
                // A click selects; a drag beyond a few pixels takes the panel (the site shows where it would go)
                tab.MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
                {
                    if (e.ClickCount == 2)
                    {
                        // A double click floats a docked panel and docks a floating one
                        if (tabItem.Side == DockSide.Floating)
                        {
                            site.Dock(tabItem, tabItem.DockedSide == DockSide.Floating ? DockSide.Right : tabItem.DockedSide);
                        }
                        else
                        {
                            site.Float(tabItem);
                        }
                        e.Handled = true;
                        return;
                    }
                    Select(tabItem);
                    pressed = tabItem;
                    pressedAt = e.GetPosition(this);
                    dragging = false;
                    reordering = false;
                    // (the group has the mouse, not the tab: the tabs are made again when one is moved along the others)
                    CaptureMouse();
                    e.Handled = true;
                };
                tab.ContextMenu = MakeMenu(tabItem);
                tabs.Children.Add(tab);
            }
            // (the corners of the body that no tab meets are rounded a little; the top left one meets the first tab when it is the shown one)
            // (the top corners meet the strip of tabs, so they are straight; the bottom ones are round)
            bodyBack.CornerRadius = AutoHide ? new CornerRadius(0) : new CornerRadius(0, 0, 4, 4);
            ClipBody();
            FitTabs();
        }

        // The names of the tabs where they all fit; where they do not, the tabs that are not shown keep only their icons (their names are
        // in the tool tips), so that every tab can still be reached
        private void FitTabs()
        {
            if (tabs.Children.Count == 0 || header.ActualWidth <= 0)
            {
                return;
            }
            double buttons = 0;
            foreach (IconButton button in new IconButton[] { menuButton, closeButton, pinButton })
            {
                if (button.Visibility != Visibility.Collapsed)
                {
                    buttons += button.Width + button.Margin.Left + button.Margin.Right;
                }
            }
            double room = header.ActualWidth - buttons;
            ShowTitles(true);
            tabs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (tabs.DesiredSize.Width > room)
            {
                ShowTitles(false);
                tabs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }
            // (tabs still cut off at the right fade out there)
            tabs.OpacityMask = tabs.DesiredSize.Width > room + 0.5 ? CutOffMask(room) : null;
        }

        private static Brush CutOffMask(double room)
        {
            if (room <= 60)
            {
                return null;
            }
            Color opaque = Color.FromArgb(255, 0, 0, 0);
            Color clear = Color.FromArgb(0, 0, 0, 0);
            double fade = 28 / room;
            LinearGradientBrush mask = new LinearGradientBrush();
            mask.MappingMode = BrushMappingMode.Absolute;
            mask.StartPoint = new Point(0, 0);
            mask.EndPoint = new Point(room, 0);
            mask.GradientStops.Add(new GradientStop(opaque, 0));
            mask.GradientStops.Add(new GradientStop(opaque, 1 - fade));
            mask.GradientStops.Add(new GradientStop(clear, 1));
            mask.Freeze();
            return mask;
        }

        private void ShowTitles(bool all)
        {
            foreach (UIElement child in tabs.Children)
            {
                TabFrame tab = child as TabFrame;
                TabParts parts = tab == null ? null : tab.Tag as TabParts;
                if (parts == null)
                {
                    continue;
                }
                bool named = all || parts.Item == selected || parts.Icon == null;
                parts.Title.Visibility = named ? Visibility.Visible : Visibility.Collapsed;
                if (parts.Icon != null)
                {
                    parts.Icon.Margin = new Thickness(0, 0, named ? 5 : 0, 0);
                }
                tab.ToolTip = named ? null : parts.Item.Title;
            }
        }

        // What a tab shows, to narrow it
        private sealed class TabParts
        {
            public TabParts(DockPanelItem item, TextBlock title, FrameworkElement icon)
            {
                Item = item;
                Title = title;
                Icon = icon;
            }

            public readonly DockPanelItem Item;
            public readonly TextBlock Title;
            public readonly FrameworkElement Icon;
        }

        // The body cut to the shape of bodyBack, and the corners it leaves cut to what is outside that shape. Each is cut to its own size,
        // as it is when it changes (the two are not told in one order, and a size that is a step behind leaves a line down a side)
        private void ClipBody()
        {
            double width = body.ActualWidth;
            double height = body.ActualHeight;
            CornerRadius round = bodyBack.CornerRadius;
            if (width > 0 && height > 0 && (round.BottomLeft > 0 || round.BottomRight > 0))
            {
                // (the shape of the body, and the part above the bottom corners made wider than it, so that no side of it is cut at a soft edge)
                double low = Math.Max(round.BottomLeft, round.BottomRight);
                CombinedGeometry clip = new CombinedGeometry(GeometryCombineMode.Union, BodyShape(width, height),
                    new RectangleGeometry(new Rect(-2, -2, width + 4, Math.Max(0, height - low + 2))));
                clip.Freeze();
                body.Clip = clip;
            }
            else
            {
                body.Clip = null;
            }
            ClipCorners();
        }

        private void ClipCorners()
        {
            double width = bodyCorners.ActualWidth;
            double height = bodyCorners.ActualHeight;
            if (width <= 0 || height <= 0)
            {
                bodyCorners.Clip = new RectangleGeometry(new Rect(0, 0, 0, 0));
                return;
            }
            // (only the squares at the corners, not the whole of the body: the edge of a shape that is cut along the whole of a side is
            // soft where it does not fall on a pixel, and a line of this colour showed down the sides)
            CornerRadius round = bodyBack.CornerRadius;
            GeometryGroup squares = new GeometryGroup();
            squares.FillRule = FillRule.Nonzero;
            if (round.BottomLeft > 0)
            {
                squares.Children.Add(new RectangleGeometry(new Rect(0, height - round.BottomLeft, round.BottomLeft, round.BottomLeft)));
            }
            if (round.BottomRight > 0)
            {
                squares.Children.Add(new RectangleGeometry(new Rect(width - round.BottomRight, height - round.BottomRight, round.BottomRight, round.BottomRight)));
            }
            if (round.TopLeft > 0)
            {
                squares.Children.Add(new RectangleGeometry(new Rect(0, 0, round.TopLeft, round.TopLeft)));
            }
            if (round.TopRight > 0)
            {
                squares.Children.Add(new RectangleGeometry(new Rect(width - round.TopRight, 0, round.TopRight, round.TopRight)));
            }
            CombinedGeometry outside = new CombinedGeometry(GeometryCombineMode.Exclude, squares, BodyShape(width, height));
            outside.Freeze();
            bodyCorners.Clip = outside;
        }

        private StreamGeometry BodyShape(double width, double height)
        {
            CornerRadius corners = bodyBack.CornerRadius;
            StreamGeometry shape = new StreamGeometry();
            using (StreamGeometryContext path = shape.Open())
            {
                double tl = corners.TopLeft;
                double tr = corners.TopRight;
                double br = corners.BottomRight;
                double bl = corners.BottomLeft;
                path.BeginFigure(new Point(0, tl), true, true);
                if (tl > 0)
                {
                    path.ArcTo(new Point(tl, 0), new Size(tl, tl), 0, false, SweepDirection.Clockwise, true, false);
                }
                path.LineTo(new Point(width - tr, 0), true, false);
                if (tr > 0)
                {
                    path.ArcTo(new Point(width, tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
                }
                path.LineTo(new Point(width, height - br), true, false);
                if (br > 0)
                {
                    path.ArcTo(new Point(width - br, height), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
                }
                path.LineTo(new Point(bl, height), true, false);
                if (bl > 0)
                {
                    path.ArcTo(new Point(0, height - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, true, false);
                }
            }
            shape.Freeze();
            return shape;
        }

        // A tab that is pulled along the strip of its group changes its place among the others; one that is pulled away from the
        // strip (or any of a group of one) is dragged to a place in the window, or out of it
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pressed == null || e.LeftButton != MouseButtonState.Pressed || !IsMouseCaptured)
            {
                return;
            }
            Point at = e.GetPosition(this);
            if (!dragging && !reordering &&
                (Math.Abs(at.X - pressedAt.X) > SystemParameters.MinimumHorizontalDragDistance ||
                 Math.Abs(at.Y - pressedAt.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                if (items.Count > 1 && OverStrip(e))
                {
                    reordering = true;
                }
                else
                {
                    dragging = true;
                    site.BeginDrag(pressed, this, e);
                }
            }
            if (reordering)
            {
                if (OverStrip(e))
                {
                    MoveTab(pressed, e.GetPosition(tabs).X);
                }
                else
                {
                    reordering = false;
                    dragging = true;
                    site.BeginDrag(pressed, this, e);
                    site.ContinueDrag(e);
                }
            }
            else if (dragging)
            {
                site.ContinueDrag(e);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (pressed == null)
            {
                return;
            }
            pressed = null;
            if (dragging)
            {
                dragging = false;
                site.EndDrag(e, true);
            }
            else
            {
                bool moved = reordering;
                reordering = false;
                ReleaseMouseCapture();
                if (moved)
                {
                    site.RaiseLayoutChanged();
                }
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            pressed = null;
            dragging = false;
            reordering = false;
        }

        // Whether the cursor is over the strip of the tabs (a little below it too, so that a tab is not dropped out of it by a slip)
        private bool OverStrip(MouseEventArgs e)
        {
            Point at = e.GetPosition(header);
            return at.X >= 0 && at.X <= header.ActualWidth && at.Y >= -6 && at.Y <= header.ActualHeight + 6;
        }

        // The tab takes the place of the one that the cursor (x in the coordinates of the strip) is over
        private void MoveTab(DockPanelItem item, double x)
        {
            int from = items.IndexOf(item);
            for (int to = 0; to < tabs.Children.Count; ++to)
            {
                FrameworkElement child = (FrameworkElement)tabs.Children[to];
                double left = child.TranslatePoint(new Point(0, 0), tabs).X;
                if (x >= left && x < left + child.ActualWidth)
                {
                    if (to != from)
                    {
                        items.RemoveAt(from);
                        items.Insert(to, item);
                        RebuildTabs();
                    }
                    return;
                }
            }
        }

        private void OnMenu(object sender, EventArgs e)
        {
            if (selected == null)
            {
                return;
            }
            ContextMenu menu = MakeMenu(selected);
            menu.PlacementTarget = menuButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // The menu of a panel, as the tool windows of Visual Studio have it: Dock, Auto Hide, Move To New Window and Close (Shift+Esc)
        private ContextMenu MakeMenu(DockPanelItem item)
        {
            ContextMenu menu = ThemedMenu.Create();
            bool floating = Area == null;
            // (Dock puts a floating group in the window, or a folded one back; for one that is in the window it is already so)
            menu.Items.Add(ThemedMenu.Entry("Doc_k", Icons.Dock, "", floating || AutoHide, () =>
            {
                if (floating)
                {
                    site.Dock(item, item.DockedSide == DockSide.Floating ? DockSide.Right : item.DockedSide);
                }
                else
                {
                    site.SetAutoHide(this, false);
                }
            }));
            menu.Items.Add(ThemedMenu.Entry("_Auto Hide", Icons.Pin, "", !floating && !AutoHide, () => site.SetAutoHide(this, true)));
            menu.Items.Add(ThemedMenu.Entry("Move To _New Window", Icons.NewWindow, "", !floating, () => site.Float(item)));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("_Close", Icons.Close, "Shift+Esc", true, () => site.Close(item)));
            return menu;
        }

        private readonly DockSite site;
        private readonly Grid layout;
        private readonly DockPanel header;
        private bool stripPressed;
        private Point stripPressedAt;
        private readonly StackPanel tabs;
        private readonly ContentPresenter body;
        private readonly Border bodyBack;
        private readonly Border bodyCorners;
        private readonly IconButton menuButton, closeButton, pinButton;
        private bool autoHide;
        private readonly List<DockPanelItem> items = new List<DockPanelItem>();
        private DockPanelItem selected;
        private DockPanelItem pressed;
        private Point pressedAt;
        private bool dragging, reordering, collapsed;
    }
}

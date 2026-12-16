// (not in pbrt-v4) magiview2/PaneLayout.cs
//
// The panes of a page: a centre with a pane at its left, at its right and under it. Every pane can be hidden (the button in its header, the
// keys of its edge, or the Window menu), is then replaced by a thin strip at its edge that brings it back with one click, can be made larger
// or smaller by its splitter, and keeps its state between runs (LayoutStore).

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace magiview2
{
    public enum PaneEdge
    {
        Left,
        Right,
        Bottom
    }

    // PaneLayout Definition
    public sealed class PaneLayout : Grid
    {
        private sealed class Slot
        {
            public PaneEdge Edge;
            public string Key;
            public string Title;
            public double DefaultSize;
            public double MinimumSize;
            public double MaximumSize;
            public bool DefaultOpen;
            public bool Open;
            public double Size;
            public Border Frame;
            public Border Strip;
            public GridSplitter Splitter;
        }

        private readonly string page;
        private readonly Dictionary<PaneEdge, Slot> slots = new Dictionary<PaneEdge, Slot>();
        private readonly ColumnDefinition leftStripColumn = new ColumnDefinition { Width = GridLength.Auto };
        private readonly ColumnDefinition leftColumn = new ColumnDefinition { Width = new GridLength(0) };
        private readonly ColumnDefinition leftSplitColumn = new ColumnDefinition { Width = GridLength.Auto };
        private readonly ColumnDefinition rightSplitColumn = new ColumnDefinition { Width = GridLength.Auto };
        private readonly ColumnDefinition rightColumn = new ColumnDefinition { Width = new GridLength(0) };
        private readonly ColumnDefinition rightStripColumn = new ColumnDefinition { Width = GridLength.Auto };
        private readonly RowDefinition bottomSplitRow = new RowDefinition { Height = GridLength.Auto };
        private readonly RowDefinition bottomRow = new RowDefinition { Height = new GridLength(0) };
        private readonly RowDefinition bottomStripRow = new RowDefinition { Height = GridLength.Auto };
        private readonly Grid centre = new Grid();
        private Dictionary<PaneEdge, bool> remembered;
        private UIElement centreContent;

        public event EventHandler LayoutChanged;

        public PaneLayout(string page)
        {
            this.page = page;
            ColumnDefinitions.Add(leftStripColumn);
            ColumnDefinitions.Add(leftColumn);
            ColumnDefinitions.Add(leftSplitColumn);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(rightSplitColumn);
            ColumnDefinitions.Add(rightColumn);
            ColumnDefinitions.Add(rightStripColumn);
            centre.RowDefinitions.Add(new RowDefinition());
            centre.RowDefinitions.Add(bottomSplitRow);
            centre.RowDefinitions.Add(bottomRow);
            centre.RowDefinitions.Add(bottomStripRow);
            SetColumn(centre, 3);
            Children.Add(centre);
        }

        public UIElement Centre
        {
            set
            {
                if (centreContent != null)
                {
                    centre.Children.Remove(centreContent);
                }
                centreContent = value;
                SetRow(value, 0);
                centre.Children.Insert(0, value);
            }
        }

        // Gives a pane to an edge. `ownHeader`: the content has its own title line and its own hide button (it asks for the hiding with Toggle).
        // `stripContent`: what the strip shows in place of the title (the tabs of the dock, for one)
        public void Set(PaneEdge edge, UIElement content, string title, double size, bool defaultOpen, double minimum, double maximum, bool ownHeader, UIElement stripContent)
        {
            Slot slot = new Slot();
            slot.Edge = edge;
            slot.Key = page + "." + edge.ToString().ToLowerInvariant();
            slot.Title = title;
            slot.DefaultSize = size;
            slot.MinimumSize = minimum;
            slot.MaximumSize = maximum;
            slot.DefaultOpen = defaultOpen;
            PaneState state = LayoutStore.Get(slot.Key, defaultOpen, size);
            slot.Open = state.Open;
            slot.Size = LayoutStore.Clamp(state.Size, minimum, maximum);
            slots[edge] = slot;
            slot.Frame = MakeFrame(slot, content, ownHeader);
            slot.Strip = MakeStrip(slot, stripContent);
            slot.Splitter = MakeSplitter(slot);
            switch (edge)
            {
            case PaneEdge.Left:
                SetColumn(slot.Strip, 0);
                SetColumn(slot.Frame, 1);
                SetColumn(slot.Splitter, 2);
                break;
            case PaneEdge.Right:
                SetColumn(slot.Splitter, 4);
                SetColumn(slot.Frame, 5);
                SetColumn(slot.Strip, 6);
                break;
            default:
                SetRow(slot.Splitter, 1);
                SetRow(slot.Frame, 2);
                SetRow(slot.Strip, 3);
                break;
            }
            Grid host = edge == PaneEdge.Bottom ? centre : this;
            host.Children.Add(slot.Frame);
            host.Children.Add(slot.Strip);
            host.Children.Add(slot.Splitter);
            Apply(slot);
        }

        // A page that was built as three columns (its first and last become the panes at the sides, the middle the centre): the page is
        // given the layout in place of the columns. A pane's own border and background are taken off, as the layout draws them.
        public static PaneLayout FromColumns(Grid page, string key, string leftTitle, string rightTitle)
        {
            double leftSize = page.ColumnDefinitions[0].Width.Value;
            double rightSize = page.ColumnDefinitions[2].Width.Value;
            UIElement left = null;
            UIElement middle = null;
            UIElement right = null;
            List<UIElement> children = new List<UIElement>();
            foreach (UIElement child in page.Children)
            {
                children.Add(child);
            }
            foreach (UIElement child in children)
            {
                int column = Grid.GetColumn(child);
                Grid.SetColumn(child, 0);
                if (column == 0)
                {
                    left = child;
                }
                else if (column == 1)
                {
                    middle = child;
                }
                else
                {
                    right = child;
                }
            }
            page.Children.Clear();
            page.ColumnDefinitions.Clear();
            PaneLayout layout = new PaneLayout(key);
            layout.Set(PaneEdge.Left, Bare(left), leftTitle, leftSize, true, 220, 640, false, null);
            layout.Set(PaneEdge.Right, Bare(right), rightTitle, rightSize, true, 220, 640, false, null);
            layout.Centre = middle;
            page.Children.Add(layout);
            return layout;
        }

        private static UIElement Bare(UIElement pane)
        {
            Border border = pane as Border;
            if (border != null)
            {
                border.BorderThickness = new Thickness(0);
                border.Background = Theme.Transparent;
            }
            return pane;
        }

        public bool IsOpen(PaneEdge edge)
        {
            Slot slot;
            return slots.TryGetValue(edge, out slot) && slot.Open;
        }

        public string TitleOf(PaneEdge edge)
        {
            Slot slot;
            return slots.TryGetValue(edge, out slot) ? slot.Title : "";
        }

        public bool Has(PaneEdge edge)
        {
            return slots.ContainsKey(edge);
        }

        public void SetOpen(PaneEdge edge, bool open)
        {
            Slot slot;
            if (!slots.TryGetValue(edge, out slot) || slot.Open == open)
            {
                return;
            }
            if (!open)
            {
                Remember(slot);
            }
            slot.Open = open;
            Apply(slot);
            Save(slot);
            Raise();
        }

        public void Toggle(PaneEdge edge)
        {
            SetOpen(edge, !IsOpen(edge));
        }

        // Every pane away (the image alone), and every pane back as it was
        public void ToggleAll()
        {
            bool any = false;
            foreach (Slot slot in slots.Values)
            {
                any = any || slot.Open;
            }
            if (any)
            {
                remembered = new Dictionary<PaneEdge, bool>();
                foreach (Slot slot in slots.Values)
                {
                    remembered[slot.Edge] = slot.Open;
                    SetOpen(slot.Edge, false);
                }
            }
            else
            {
                foreach (Slot slot in slots.Values)
                {
                    bool open = remembered == null || !remembered.ContainsKey(slot.Edge) ? slot.DefaultOpen : remembered[slot.Edge];
                    SetOpen(slot.Edge, open);
                }
            }
        }

        public void Reset()
        {
            LayoutStore.Forget(page);
            foreach (Slot slot in slots.Values)
            {
                slot.Open = slot.DefaultOpen;
                slot.Size = slot.DefaultSize;
                Apply(slot);
                Save(slot);
            }
            Raise();
        }

        public static string KeysOf(PaneEdge edge)
        {
            return edge == PaneEdge.Left ? "Ctrl+B" : (edge == PaneEdge.Right ? "Ctrl+Alt+B" : "Ctrl+J");
        }

        // Private Methods
        private Border MakeFrame(Slot slot, UIElement content, bool ownHeader)
        {
            Border frame = new Border();
            frame.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            frame.BorderBrush = Theme.Stroke;
            frame.BorderThickness = slot.Edge == PaneEdge.Left ? new Thickness(0, 0, 1, 0) : (slot.Edge == PaneEdge.Right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0));
            if (ownHeader)
            {
                frame.Child = content;
                return frame;
            }
            Grid grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            grid.RowDefinitions.Add(new RowDefinition());
            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock name = Ui.Text(slot.Title, Theme.TitleSize, Theme.Text, FontWeights.SemiBold);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(14, 0, 0, 0);
            header.Children.Add(name);
            FluentButton hide = HideButton(slot.Edge, slot.Title);
            hide.Margin = new Thickness(0, 0, 6, 0);
            SetColumn(hide, 1);
            header.Children.Add(hide);
            grid.Children.Add(header);
            SetRow(content, 1);
            grid.Children.Add(content);
            frame.Child = grid;
            return frame;
        }

        // The button that hides a pane (the pane's own header may use it too)
        public FluentButton HideButton(PaneEdge edge, string title)
        {
            string glyph = edge == PaneEdge.Left ? "" : (edge == PaneEdge.Right ? "" : "");
            FluentButton button = new FluentButton(glyph, null, ButtonStyle.Quiet, 26);
            button.ToolTip = "Hide " + title + " (" + KeysOf(edge) + ")";
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Click += (object sender, EventArgs e) => SetOpen(edge, false);
            return button;
        }

        private Border MakeStrip(Slot slot, UIElement stripContent)
        {
            Border strip = new Border();
            strip.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            strip.BorderBrush = Theme.Stroke;
            strip.Cursor = Cursors.Hand;
            strip.ToolTip = "Show " + slot.Title + " (" + KeysOf(slot.Edge) + ")";
            bool side = slot.Edge != PaneEdge.Bottom;
            strip.BorderThickness = slot.Edge == PaneEdge.Left ? new Thickness(0, 0, 1, 0) : (slot.Edge == PaneEdge.Right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0));
            string glyph = slot.Edge == PaneEdge.Left ? "" : (slot.Edge == PaneEdge.Right ? "" : "");
            StackPanel content = new StackPanel();
            content.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
            TextBlock chevron = Ui.Icon(glyph, 11, Theme.TextSecondary);
            chevron.Margin = side ? new Thickness(0, 10, 0, 8) : new Thickness(12, 0, 8, 0);
            chevron.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(chevron);
            if (stripContent != null)
            {
                content.Children.Add(stripContent);
            }
            else
            {
                TextBlock label = Ui.Text(slot.Title, Theme.SmallSize, Theme.TextSecondary, FontWeights.SemiBold);
                label.VerticalAlignment = VerticalAlignment.Center;
                if (side)
                {
                    label.LayoutTransform = new RotateTransform(slot.Edge == PaneEdge.Left ? -90 : 90);
                    label.HorizontalAlignment = HorizontalAlignment.Center;
                }
                content.Children.Add(label);
            }
            if (side)
            {
                strip.Width = 28;
            }
            else
            {
                strip.Height = 30;
            }
            strip.Child = content;
            strip.MouseEnter += (object sender, MouseEventArgs e) => strip.Background = Theme.CardRaised;
            strip.MouseLeave += (object sender, MouseEventArgs e) => strip.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            strip.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => SetOpen(slot.Edge, true);
            return strip;
        }

        private GridSplitter MakeSplitter(Slot slot)
        {
            GridSplitter splitter = new GridSplitter();
            splitter.Background = Theme.Transparent;
            splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            splitter.VerticalAlignment = VerticalAlignment.Stretch;
            splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
            if (slot.Edge == PaneEdge.Bottom)
            {
                splitter.Height = 5;
                splitter.ResizeDirection = GridResizeDirection.Rows;
                splitter.Cursor = Cursors.SizeNS;
            }
            else
            {
                splitter.Width = 5;
                splitter.ResizeDirection = GridResizeDirection.Columns;
                splitter.Cursor = Cursors.SizeWE;
            }
            splitter.MouseEnter += (object sender, MouseEventArgs e) => splitter.Background = Theme.WithAlpha(Theme.AccentColor, 90);
            splitter.MouseLeave += (object sender, MouseEventArgs e) => splitter.Background = Theme.Transparent;
            splitter.DragCompleted += (object sender, DragCompletedEventArgs e) =>
            {
                double actual = slot.Edge == PaneEdge.Left ? slot.Frame.ActualWidth : (slot.Edge == PaneEdge.Right ? slot.Frame.ActualWidth : slot.Frame.ActualHeight);
                slot.Size = LayoutStore.Clamp(actual, slot.MinimumSize, slot.MaximumSize);
                Apply(slot);
                Save(slot);
                Raise();
            };
            return splitter;
        }

        // The pane is made as the slot says: the size of its column or row, and which of the pane, its strip and its splitter are seen
        private void Apply(Slot slot)
        {
            Visibility shown = slot.Open ? Visibility.Visible : Visibility.Collapsed;
            Visibility hidden = slot.Open ? Visibility.Collapsed : Visibility.Visible;
            slot.Frame.Visibility = shown;
            slot.Splitter.Visibility = shown;
            slot.Strip.Visibility = hidden;
            switch (slot.Edge)
            {
            case PaneEdge.Left:
                leftColumn.MinWidth = slot.Open ? slot.MinimumSize : 0;
                leftColumn.MaxWidth = slot.Open ? slot.MaximumSize : 0;
                leftColumn.Width = new GridLength(slot.Open ? slot.Size : 0);
                break;
            case PaneEdge.Right:
                rightColumn.MinWidth = slot.Open ? slot.MinimumSize : 0;
                rightColumn.MaxWidth = slot.Open ? slot.MaximumSize : 0;
                rightColumn.Width = new GridLength(slot.Open ? slot.Size : 0);
                break;
            default:
                bottomRow.MinHeight = slot.Open ? slot.MinimumSize : 0;
                bottomRow.MaxHeight = slot.Open ? slot.MaximumSize : 0;
                bottomRow.Height = new GridLength(slot.Open ? slot.Size : 0);
                break;
            }
        }

        // The size that the pane has now is kept for when it is shown again
        private void Remember(Slot slot)
        {
            double actual = slot.Edge == PaneEdge.Bottom ? slot.Frame.ActualHeight : slot.Frame.ActualWidth;
            if (actual > 0)
            {
                slot.Size = LayoutStore.Clamp(actual, slot.MinimumSize, slot.MaximumSize);
            }
        }

        private void Save(Slot slot)
        {
            LayoutStore.Set(slot.Key, slot.Open, slot.Size);
            LayoutStore.Save();
        }

        private void Raise()
        {
            if (LayoutChanged != null)
            {
                LayoutChanged(this, EventArgs.Empty);
            }
        }
    }
}

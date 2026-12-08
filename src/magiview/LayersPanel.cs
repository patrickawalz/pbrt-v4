// (not in pbrt-v4) magiview/LayersPanel.cs
//
// The Layers panel: the layers of the image (the colour, each light group, the polarisation outputs, each other arbitrary output
// variable) as rows with a small picture, and under each layer its channels. A double click on a layer (or a click on its arrow) opens
// its channels: the red, green and blue of a colour, the groups of the polarisation layer and the channels of each. A click on a row
// shows that layer or channel in the film. The panel holds no image: the window gives it the layers and the pictures.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using controls;

namespace magiview
{
    // LayersPanel Definition
    public sealed class LayersPanel : Grid
    {
        // LayersPanel Public Methods
        public LayersPanel()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            list = new ListBox();
            list.Background = Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            list.Foreground = DockTheme.Text;
            list.SelectionChanged += OnSelectionChanged;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            // (no scroll bar: the wheel scrolls)
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Hidden);
            SetRow(list, 0);
            Children.Add(list);
            info = new TextBlock();
            info.Foreground = DockTheme.TextDim;
            info.Margin = new Thickness(8, 4, 8, 4);
            info.TextWrapping = TextWrapping.Wrap;
            SetRow(info, 1);
            Children.Add(info);
        }

        // Raised when another row is chosen
        public event EventHandler SelectionChanged;

        // The group of the chosen row and the channel of it that is chosen (-1: the group whole; a layer row is its first group whole),
        // or null and -1 with no row
        public ChannelGroup SelectedGroup
        {
            get { return selectedRow >= 0 && selectedRow < rows.Count ? rows[selectedRow].group : null; }
        }

        public int SelectedComponent
        {
            get { return selectedRow >= 0 && selectedRow < rows.Count ? rows[selectedRow].component : -1; }
        }

        public int RowCount
        {
            get { return rows.Count; }
        }

        public ChannelGroup RowGroup(int row)
        {
            return rows[row].group;
        }

        public int RowComponent(int row)
        {
            return rows[row].component;
        }

        // Whether the panel already has rows for exactly these layers (the titles of the layers and of their groups are compared)
        public bool Has(IList<ChannelLayer> other)
        {
            if (other.Count != layers.Count)
            {
                return false;
            }
            for (int i = 0; i < other.Count; ++i)
            {
                if (other[i].Title != layers[i].Title || other[i].Groups.Count != layers[i].Groups.Count)
                {
                    return false;
                }
                for (int g = 0; g < other[i].Groups.Count; ++g)
                {
                    if (other[i].Groups[g].Title != layers[i].Groups[g].Title || other[i].Groups[g].Count != layers[i].Groups[g].Count)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        // Rows for the layers. The row that was chosen is chosen again if there is one like it, and otherwise the first is; the layers
        // that were open stay open. A layer of one group has the channels of the group under it (a group of two to four channels: a
        // colour, a normal, a uv); a layer of several groups has a row for each group, and the channels under that
        public void SetLayers(IList<ChannelLayer> other)
        {
            string chosen = selectedRow >= 0 && selectedRow < rows.Count ? rows[selectedRow].key : "L:RGB";
            layers = new List<ChannelLayer>(other);
            rows.Clear();
            suppress = true;
            list.Items.Clear();
            int choose = 0;
            foreach (ChannelLayer layer in layers)
            {
                Row head = AddRow(layer.Groups[0], -1, layer.Title, 0, null, "L:" + layer.Title);
                if (layer.Groups.Count == 1)
                {
                    AddChannels(head, layer.Groups[0], head.key);
                }
                else
                {
                    foreach (ChannelGroup group in layer.Groups)
                    {
                        // (the row of the Importance layer is its combined map: no row of its own under it)
                        if (group == layer.Groups[0] && group.Name == "mlt.importance")
                        {
                            continue;
                        }
                        Row child = AddRow(group, -1, ChannelModel.TitleInLayer(group), 18, head, head.key + "/" + group.Title);
                        AddChannels(child, group, child.key);
                    }
                }
            }
            for (int i = 0; i < rows.Count; ++i)
            {
                if (rows[i].key == chosen)
                {
                    choose = i;
                }
            }
            // (what is chosen is not hidden: the rows over it are open)
            if (choose >= 0 && choose < rows.Count)
            {
                for (Row up = rows[choose].parent; up != null; up = up.parent)
                {
                    expanded.Add(up.key);
                }
            }
            foreach (Row row in rows)
            {
                if (row.parent == null)
                {
                    Refresh(row, true);
                }
            }
            suppress = false;
            if (rows.Count > 0)
            {
                list.SelectedIndex = choose;
                selectedRow = choose;
            }
            else
            {
                selectedRow = -1;
            }
        }

        // Blank again: no rows (every render is closed, or the one shown has no image yet)
        public void Clear()
        {
            suppress = true;
            list.Items.Clear();
            suppress = false;
            rows.Clear();
            layers = new List<ChannelLayer>();
            selectedRow = -1;
            info.Text = "";
        }

        // The small picture of a row (B, G, R, 255 for each pixel)
        public void SetThumbnail(int row, int width, int height, byte[] bgra)
        {
            if (row < 0 || row >= rows.Count)
            {
                return;
            }
            Row target = rows[row];
            if (target.bitmap == null || target.bitmap.PixelWidth != width || target.bitmap.PixelHeight != height)
            {
                target.bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                target.picture.Source = target.bitmap;
            }
            target.bitmap.WritePixels(new Int32Rect(0, 0, width, height), bgra, 4 * width, 0);
        }

        // A line under the list: the range that a displayed channel was mapped from, say
        public void SetInfo(string text)
        {
            info.Text = text;
        }

        // LayersPanel Private Methods

        private static string ComponentTitle(string component)
        {
            switch (component)
            {
                case "R":
                    return "Red";
                case "G":
                    return "Green";
                case "B":
                    return "Blue";
                default:
                    return component;
            }
        }

        // The rows for the channels of a group of two to four channels, under the row
        private void AddChannels(Row under, ChannelGroup group, string key)
        {
            if (group.Count < 2 || group.Count > 4)
            {
                return;
            }
            for (int c = 0; c < group.Count; ++c)
            {
                AddRow(group, c, ComponentTitle(group.Components[c]), under.indent + 18, under, key + "." + c);
            }
        }

        private Row AddRow(ChannelGroup group, int component, string title, double indent, Row parent, string key)
        {
            Row row = new Row();
            row.group = group;
            row.component = component;
            row.parent = parent;
            row.key = key;
            row.indent = indent;
            if (parent != null)
            {
                parent.children.Add(row);
            }
            DockPanel line = new DockPanel();
            line.Margin = new Thickness(indent, 1, 0, 1);
            // The arrow of a row that has rows under it: it opens and folds them
            TextBlock arrow = new TextBlock();
            arrow.Width = 14;
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.TextAlignment = TextAlignment.Center;
            arrow.Foreground = DockTheme.TextDim;
            arrow.FontSize = 9;
            DockPanel.SetDock(arrow, Dock.Left);
            arrow.MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
            {
                if (row.children.Count > 0)
                {
                    Toggle(row);
                    e.Handled = true;
                }
            };
            row.arrow = arrow;
            line.Children.Add(arrow);
            row.picture = new System.Windows.Controls.Image();
            row.picture.Width = 56;
            row.picture.Height = 36;
            row.picture.Stretch = Stretch.Uniform;
            RenderOptions.SetBitmapScalingMode(row.picture, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(row.picture, Dock.Left);
            line.Children.Add(row.picture);
            TextBlock text = new TextBlock();
            text.Text = title;
            text.Margin = new Thickness(8, 0, 0, 0);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Foreground = DockTheme.Text;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(text);
            ListBoxItem item = new ListBoxItem();
            item.Content = line;
            item.ToolTip = group.IsComposite && component < 0 ? "The colour of the image (double click to open its channels)" :
                           (group.IsLightGroup && component < 0 ? "Light group " + group.Name : string.Join(", ", group.Channels));
            // A double click on a row that has rows under it opens or folds them
            item.MouseDoubleClick += (object sender, MouseButtonEventArgs e) =>
            {
                if (row.children.Count > 0)
                {
                    Toggle(row);
                    e.Handled = true;
                }
            };
            row.item = item;
            list.Items.Add(item);
            rows.Add(row);
            return row;
        }

        // The rows under a row shown or hidden (the ones under those as they are open or folded)
        private void Refresh(Row head, bool visible)
        {
            head.item.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            bool open = expanded.Contains(head.key);
            head.arrow.Text = head.children.Count == 0 ? "" : (open ? "▼" : "▶");
            foreach (Row child in head.children)
            {
                Refresh(child, visible && open);
            }
        }

        private static bool IsUnder(Row row, Row head)
        {
            for (Row up = row.parent; up != null; up = up.parent)
            {
                if (up == head)
                {
                    return true;
                }
            }
            return false;
        }

        private static Row Top(Row row)
        {
            while (row.parent != null)
            {
                row = row.parent;
            }
            return row;
        }

        private void Toggle(Row head)
        {
            bool open = !expanded.Contains(head.key);
            if (open)
            {
                expanded.Add(head.key);
            }
            else
            {
                expanded.Remove(head.key);
            }
            // (a row that is chosen goes with the row it is under when that is folded)
            bool moved = !open && selectedRow >= 0 && selectedRow < rows.Count && IsUnder(rows[selectedRow], head);
            Refresh(Top(head), true);
            if (moved)
            {
                suppress = true;
                list.SelectedIndex = rows.IndexOf(head);
                selectedRow = list.SelectedIndex;
                suppress = false;
                if (SelectionChanged != null)
                {
                    SelectionChanged(this, EventArgs.Empty);
                }
            }
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (suppress)
            {
                return;
            }
            selectedRow = list.SelectedIndex;
            if (SelectionChanged != null)
            {
                SelectionChanged(this, EventArgs.Empty);
            }
        }

        private sealed class Row
        {
            public ChannelGroup group;
            public int component;
            public System.Windows.Controls.Image picture;
            public WriteableBitmap bitmap;
            public ListBoxItem item;
            public TextBlock arrow;
            public Row parent;
            public string key;
            public double indent;
            public readonly List<Row> children = new List<Row>();
        }

        // LayersPanel Private Members
        private readonly ListBox list;
        private readonly TextBlock info;
        private readonly List<Row> rows = new List<Row>();
        private List<ChannelLayer> layers = new List<ChannelLayer>();
        private readonly HashSet<string> expanded = new HashSet<string>();
        private int selectedRow = -1;
        private bool suppress;
    }
}

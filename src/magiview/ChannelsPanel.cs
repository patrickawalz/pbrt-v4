// (not in pbrt-v4) magiview/ChannelsPanel.cs
//
// The Channels panel, as Photoshop has it: a row for the colour of the image (and one for each of its red, green and blue), one for
// each light group, and one for each arbitrary output variable that the render makes, each with a small picture. A click on a
// row shows that channel in the window. The panel holds no image: the window gives it the groups of the image and the pictures.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using controls;

namespace magiview
{
    // ChannelsPanel Definition
    public sealed class ChannelsPanel : Grid
    {
        // ChannelsPanel Public Methods
        public ChannelsPanel()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            list = new ListBox();
            list.Background = DockTheme.Panel;
            list.BorderThickness = new Thickness(0);
            list.Foreground = DockTheme.Text;
            list.SelectionChanged += OnSelectionChanged;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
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

        // The group of the chosen row and the channel of it that is chosen (-1: the group whole), or null and -1 with no row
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

        // Whether the panel already has rows for exactly these groups (the names of the channels are compared)
        public bool Has(IList<ChannelGroup> groups)
        {
            if (groups.Count != shown.Count)
            {
                return false;
            }
            for (int i = 0; i < groups.Count; ++i)
            {
                if (groups[i].Title != shown[i].Title || groups[i].Count != shown[i].Count)
                {
                    return false;
                }
            }
            return true;
        }

        // Rows for the groups. The row that was chosen is chosen again if there is one like it (the same name and channel), and
        // otherwise the colour is. A group of two to four channels (a colour, a normal, a uv) has a row for each channel under it, and
        // the polarisation outputs (the Stokes parameters, the degrees and the angle of polarisation) are under a row of their own
        public void SetGroups(IList<ChannelGroup> groups)
        {
            string name = SelectedGroup != null ? SelectedGroup.Title : "RGB";
            int component = SelectedComponent;
            shown = new List<ChannelGroup>(groups);
            rows.Clear();
            suppress = true;
            list.Items.Clear();
            int choose = 0;
            Row polarisation = null;
            foreach (ChannelGroup group in groups)
            {
                Row head;
                if (IsPolarisation(group))
                {
                    if (polarisation == null)
                    {
                        // (the row of the polarisation outputs shows the first of them)
                        polarisation = AddRow(group, -1, "Polarisation", 0, null, "polarisation");
                    }
                    head = AddRow(group, -1, PolarisationTitle(group), 18, polarisation, group.Title);
                }
                else
                {
                    head = AddRow(group, -1, group.Title, 0, null, group.Title);
                }
                if (group.Title == name && component < 0)
                {
                    choose = rows.Count - 1;
                }
                if (group.Count >= 2 && group.Count <= 4)
                {
                    for (int c = 0; c < group.Count; ++c)
                    {
                        Row child = AddRow(group, c, ComponentTitle(group.Components[c]), head.indent + 18, head, group.Title + "." + c);
                        if (group.Title == name && component == c)
                        {
                            choose = rows.Count - 1;
                        }
                    }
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

        // ChannelsPanel Private Methods

        private static bool IsPolarisation(ChannelGroup group)
        {
            return group.Name.StartsWith("stokes.") || group.Name == "dolp" || group.Name == "aolp" || group.Name == "docp";
        }

        private static string PolarisationTitle(ChannelGroup group)
        {
            return group.Name.StartsWith("stokes.") ? group.Name.Substring(7) : group.Name;
        }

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
            // The arrow of a row that has rows under it: it opens and folds them (a click on the row opens them too)
            TextBlock arrow = new TextBlock();
            arrow.Width = 14;
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.TextAlignment = TextAlignment.Center;
            arrow.Foreground = DockTheme.TextDim;
            arrow.FontSize = 9;
            DockPanel.SetDock(arrow, Dock.Left);
            arrow.MouseLeftButtonDown += (object sender, System.Windows.Input.MouseButtonEventArgs e) =>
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
            item.ToolTip = group.IsComposite ? "The colour of the image" : (group.IsLightGroup ? "Light group " + group.Name : string.Join(", ", group.Channels));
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
            if (head.children.Count > 0)
            {
                head.arrow.Text = open ? "\u25BC" : "\u25B6";
            }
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

        private Row Top(Row row)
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
            // A click on a colour opens its channels
            if (selectedRow >= 0 && selectedRow < rows.Count && rows[selectedRow].children.Count > 0 && !expanded.Contains(rows[selectedRow].key))
            {
                expanded.Add(rows[selectedRow].key);
                Refresh(Top(rows[selectedRow]), true);
            }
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

        // ChannelsPanel Private Members
        private readonly ListBox list;
        private readonly TextBlock info;
        private readonly List<Row> rows = new List<Row>();
        private List<ChannelGroup> shown = new List<ChannelGroup>();
        private readonly HashSet<string> expanded = new HashSet<string>();
        private int selectedRow = -1;
        private bool suppress;
    }
}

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
        // otherwise the colour is
        public void SetGroups(IList<ChannelGroup> groups)
        {
            string name = SelectedGroup != null ? SelectedGroup.Title : "RGB";
            int component = SelectedComponent;
            // (a colour that a channel of is chosen is open)
            if (component >= 0)
            {
                expanded.Add(name);
            }
            shown = new List<ChannelGroup>(groups);
            rows.Clear();
            suppress = true;
            list.Items.Clear();
            int choose = 0;
            foreach (ChannelGroup group in groups)
            {
                Row head = AddRow(group, -1, group.Title, 0);
                if (group.Title == name && component < 0)
                {
                    choose = rows.Count - 1;
                }
                if (group.IsComposite)
                {
                    string[] titles = new string[] { "Red", "Green", "Blue" };
                    for (int c = 0; c < group.Count && c < 3; ++c)
                    {
                        Row child = AddRow(group, c, titles[c], 18);
                        head.children.Add(child);
                        if (group.Title == name && component == c)
                        {
                            choose = rows.Count - 1;
                        }
                    }
                }
            }
            foreach (Row row in rows)
            {
                if (row.children.Count > 0)
                {
                    ShowChildren(row, expanded.Contains(row.group.Title));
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

        private Row AddRow(ChannelGroup group, int component, string title, double indent)
        {
            Row row = new Row();
            row.group = group;
            row.component = component;
            DockPanel line = new DockPanel();
            line.Margin = new Thickness(indent, 1, 0, 1);
            // The arrow of a colour that has channels: it opens and folds them (Photoshop's channels, but a click on the colour opens them)
            TextBlock arrow = new TextBlock();
            arrow.Width = 14;
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.TextAlignment = TextAlignment.Center;
            arrow.Foreground = DockTheme.TextDim;
            arrow.FontSize = 9;
            DockPanel.SetDock(arrow, Dock.Left);
            if (group.IsComposite && component < 0)
            {
                arrow.MouseLeftButtonDown += (object sender, System.Windows.Input.MouseButtonEventArgs e) =>
                {
                    Toggle(row);
                    e.Handled = true;
                };
                row.arrow = arrow;
            }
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

        // The channels of a colour shown or hidden
        private void ShowChildren(Row head, bool open)
        {
            foreach (Row child in head.children)
            {
                child.item.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            }
            if (head.arrow != null)
            {
                head.arrow.Text = open ? "\u25BC" : "\u25B6";
            }
            if (open)
            {
                expanded.Add(head.group.Title);
            }
            else
            {
                expanded.Remove(head.group.Title);
            }
        }

        private void Toggle(Row head)
        {
            bool open = !expanded.Contains(head.group.Title);
            // (a channel that is chosen goes with its colour when that is folded)
            if (!open && SelectedGroup == head.group && SelectedComponent >= 0)
            {
                suppress = true;
                list.SelectedIndex = rows.IndexOf(head);
                selectedRow = list.SelectedIndex;
                suppress = false;
                ShowChildren(head, false);
                if (SelectionChanged != null)
                {
                    SelectionChanged(this, EventArgs.Empty);
                }
                return;
            }
            ShowChildren(head, open);
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (suppress)
            {
                return;
            }
            selectedRow = list.SelectedIndex;
            // A click on a colour opens its channels
            if (selectedRow >= 0 && selectedRow < rows.Count && rows[selectedRow].children.Count > 0 && !expanded.Contains(rows[selectedRow].group.Title))
            {
                ShowChildren(rows[selectedRow], true);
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

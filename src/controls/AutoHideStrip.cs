// (not in pbrt-v4) AutoHideStrip.cs
//
// The strip at the edge of a DockSite that holds the tabs of the groups that are folded away (Auto Hide), as the strips at the edges of
// the window of Visual Studio do. The title of a tab is written up the strip. Pointing at a tab for a moment, or pressing it, shows its
// group over the film (DockSite.ShowFlyout); the group folds away again when the cursor leaves it.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace controls
{
    // AutoHideStrip Definition
    internal sealed class AutoHideStrip : Border
    {
        // AutoHideStrip Public Methods
        public AutoHideStrip(DockSite site, DockSide side)
        {
            this.site = site;
            this.side = side;
            Background = DockTheme.Strip;
            BorderBrush = DockTheme.Splitter;
            BorderThickness = side == DockSide.Left ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            Visibility = Visibility.Collapsed;
            column = new StackPanel();
            column.Margin = new Thickness(0, 6, 0, 0);
            Child = column;
            hoverTimer = new DispatcherTimer();
            hoverTimer.Interval = TimeSpan.FromMilliseconds(220);
            hoverTimer.Tick += (object sender, EventArgs e) =>
            {
                hoverTimer.Stop();
                if (pendingGroup != null)
                {
                    this.site.ShowFlyout(pendingGroup, pendingItem);
                }
            };
            MouseEnter += (object sender, MouseEventArgs e) => this.site.KeepFlyout(true);
            MouseLeave += (object sender, MouseEventArgs e) =>
            {
                hoverTimer.Stop();
                this.site.KeepFlyout(false);
            };
        }

        // The tabs of the groups that are folded away; the one of the group that is shown over the film is lit
        public void Rebuild(IList<DockGroup> groups, DockGroup shown)
        {
            column.Children.Clear();
            int count = 0;
            foreach (DockGroup group in groups)
            {
                if (!group.AutoHide)
                {
                    continue;
                }
                if (count > 0)
                {
                    Border gap = new Border();
                    gap.Height = 10;
                    column.Children.Add(gap);
                }
                ++count;
                foreach (DockPanelItem item in group.Items)
                {
                    column.Children.Add(MakeTab(group, item, group == shown && group.Selected == item));
                }
            }
            Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // AutoHideStrip Private Methods
        private Border MakeTab(DockGroup group, DockPanelItem item, bool on)
        {
            Border tab = new Border();
            tab.Padding = new Thickness(4, 8, 3, 8);
            tab.Margin = new Thickness(0, 0, 0, 2);
            // (a brush of its own, that fades to the colour of the tabs of the title bar under the cursor and back)
            SolidColorBrush ground = HoverFade.Make(on ? DockTheme.Panel : Brushes.Transparent);
            tab.Background = ground;
            tab.CornerRadius = new CornerRadius(3);
            StackPanel content = new StackPanel();
            content.Orientation = Orientation.Horizontal;
            if (item.Icon != null)
            {
                FrameworkElement icon = Icons.Draw(item.Icon, DockTheme.TextDim, 14);
                icon.Margin = new Thickness(0, 0, 5, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(icon);
            }
            TextBlock title = new TextBlock();
            title.Text = item.Title;
            title.Foreground = DockTheme.Text;
            title.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(title);
            // (the text is written up the strip: from the bottom to the top at the left, from the top to the bottom at the right)
            content.LayoutTransform = new RotateTransform(side == DockSide.Left ? -90 : 90);
            // (as in Visual Studio, a rounded bar runs the length of the tab at the edge of the window: grey, and of the accent colour
            // while the tab is under the cursor or its group is shown)
            SolidColorBrush bar = HoverFade.Make(on ? DockTheme.Accent : Idle);
            Border pill = new Border();
            pill.Width = 4;
            pill.CornerRadius = new CornerRadius(2);
            pill.Background = bar;
            pill.Margin = side == DockSide.Left ? new Thickness(0, 0, 5, 0) : new Thickness(5, 0, 0, 0);
            Grid cell = new Grid();
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = side == DockSide.Left ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = side == DockSide.Left ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(pill, side == DockSide.Left ? 0 : 1);
            Grid.SetColumn(content, side == DockSide.Left ? 1 : 0);
            cell.Children.Add(pill);
            cell.Children.Add(content);
            tab.Child = cell;
            tab.MouseEnter += (object sender, MouseEventArgs e) =>
            {
                if (!on)
                {
                    HoverFade.To(ground, DockTheme.TabHover, true);
                    HoverFade.To(bar, DockTheme.Accent, true);
                }
                pendingGroup = group;
                pendingItem = item;
                hoverTimer.Stop();
                hoverTimer.Start();
            };
            tab.MouseLeave += (object sender, MouseEventArgs e) =>
            {
                HoverFade.To(ground, on ? DockTheme.Panel : Brushes.Transparent, false);
                if (!on)
                {
                    HoverFade.To(bar, Idle, false);
                }
                hoverTimer.Stop();
            };
            tab.MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
            {
                hoverTimer.Stop();
                site.ShowFlyout(group, item);
                e.Handled = true;
            };
            return tab;
        }

        // The bar of a tab that is not lit
        private static readonly Brush Idle = new SolidColorBrush(Color.FromRgb(0x8A, 0x96, 0xA4));

        // AutoHideStrip Private Members
        private readonly DockSite site;
        private readonly DockSide side;
        private readonly StackPanel column;
        private readonly DispatcherTimer hoverTimer;
        private DockGroup pendingGroup;
        private DockPanelItem pendingItem;
    }
}

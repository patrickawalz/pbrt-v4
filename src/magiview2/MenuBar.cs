// (not in pbrt-v4) magiview2/MenuBar.cs
//
// The menus of the window (File, View, Render, Window, Help). A menu is made when it is opened, from the entries that its owner gives, so that
// the checks and the greyed entries are what they are at that moment.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace magiview2
{
    // MenuEntry Definition
    public sealed class MenuEntry
    {
        public string Title;
        public string Keys;
        public Action Run;
        public Func<bool> IsChecked;
        public Func<bool> IsEnabled;
        public bool IsLine;

        public static MenuEntry Item(string title, string keys, Action run, Func<bool> isChecked, Func<bool> isEnabled)
        {
            MenuEntry entry = new MenuEntry();
            entry.Title = title;
            entry.Keys = keys;
            entry.Run = run;
            entry.IsChecked = isChecked;
            entry.IsEnabled = isEnabled;
            return entry;
        }

        public static MenuEntry Line()
        {
            MenuEntry entry = new MenuEntry();
            entry.IsLine = true;
            return entry;
        }
    }

    // MenuButton Definition
    public sealed class MenuButton : Border
    {
        private readonly Func<List<MenuEntry>> entries;

        public MenuButton(string title, Func<List<MenuEntry>> entries)
        {
            this.entries = entries;
            Height = 28;
            Padding = new Thickness(10, 0, 10, 0);
            CornerRadius = new CornerRadius(Theme.ControlRadius);
            Background = Theme.Transparent;
            Cursor = Cursors.Hand;
            TextBlock text = Ui.Text(title, Theme.TextSize, Theme.Text);
            text.VerticalAlignment = VerticalAlignment.Center;
            Child = text;
            MouseEnter += (object sender, MouseEventArgs e) => Background = Theme.CardRaised;
            MouseLeave += (object sender, MouseEventArgs e) => Background = Theme.Transparent;
            MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => Open();
        }

        private void Open()
        {
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.MinWidth = 240;
            menu.Background = Theme.CardRaised;
            menu.BorderBrush = Theme.StrokeStrong;
            menu.Foreground = Theme.Text;
            foreach (MenuEntry entry in entries())
            {
                if (entry.IsLine)
                {
                    menu.Items.Add(new Separator());
                    continue;
                }
                MenuEntry captured = entry;
                MenuItem item = new MenuItem();
                item.Header = entry.Title;
                item.InputGestureText = entry.Keys ?? "";
                item.IsChecked = entry.IsChecked != null && entry.IsChecked();
                item.IsEnabled = entry.IsEnabled == null || entry.IsEnabled();
                item.Foreground = Theme.Text;
                item.Background = Theme.CardRaised;
                item.Click += (object sender, RoutedEventArgs e) => captured.Run();
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
    }
}

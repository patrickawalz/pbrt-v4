// (not in pbrt-v4) magiview2/CommandPalette.cs
//
// The box of Ctrl+K: a text box over the window with the commands that match what is typed; Enter runs the first, a click runs the one
// clicked, Escape closes it.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace magiview2
{
    // CommandPalette Definition
    public sealed class CommandPalette
    {
        private readonly MainWindow window;
        private Popup popup;
        private TextBox box;
        private StackPanel list;
        private List<KeyValuePair<string, Action>> commands;

        public CommandPalette(MainWindow window)
        {
            this.window = window;
        }

        public void Show()
        {
            commands = window.Commands();
            popup = new Popup();
            popup.PlacementTarget = window;
            popup.Placement = PlacementMode.Relative;
            popup.HorizontalOffset = Math.Max(0, window.ActualWidth / 2 - 240);
            popup.VerticalOffset = 70;
            popup.StaysOpen = false;
            popup.AllowsTransparency = true;
            Border frame = new Border();
            frame.Width = 480;
            frame.Background = Theme.CardRaised;
            frame.BorderBrush = Theme.StrokeStrong;
            frame.BorderThickness = new Thickness(1);
            frame.CornerRadius = new CornerRadius(8);
            frame.Padding = new Thickness(8);
            frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.4 };
            StackPanel panel = new StackPanel();
            box = new TextBox();
            box.Height = 32;
            box.FontSize = Theme.TextSize + 1;
            box.Background = Theme.Card;
            box.Foreground = Theme.Text;
            box.CaretBrush = Theme.Text;
            box.BorderBrush = Theme.Stroke;
            box.Padding = new Thickness(8, 6, 8, 4);
            box.TextChanged += (object sender, TextChangedEventArgs e) => Fill();
            box.KeyDown += (object sender, KeyEventArgs e) =>
            {
                if (e.Key == Key.Escape)
                {
                    popup.IsOpen = false;
                }
                else if (e.Key == Key.Enter)
                {
                    List<KeyValuePair<string, Action>> found = Matches();
                    popup.IsOpen = false;
                    if (found.Count > 0)
                    {
                        found[0].Value();
                    }
                }
            };
            list = new StackPanel();
            list.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(box);
            panel.Children.Add(list);
            frame.Child = panel;
            popup.Child = frame;
            Fill();
            popup.IsOpen = true;
            box.Focus();
        }

        private List<KeyValuePair<string, Action>> Matches()
        {
            string text = box.Text.Trim().ToLowerInvariant();
            List<KeyValuePair<string, Action>> found = new List<KeyValuePair<string, Action>>();
            foreach (KeyValuePair<string, Action> command in commands)
            {
                if (text.Length == 0 || command.Key.ToLowerInvariant().Contains(text))
                {
                    found.Add(command);
                }
            }
            return found;
        }

        private void Fill()
        {
            list.Children.Clear();
            int shown = 0;
            foreach (KeyValuePair<string, Action> command in Matches())
            {
                if (shown++ >= 9)
                {
                    break;
                }
                Action action = command.Value;
                FluentButton item = new FluentButton(null, command.Key, ButtonStyle.Quiet, 30);
                item.HorizontalAlignment = HorizontalAlignment.Stretch;
                item.Click += (object sender, EventArgs e) => { popup.IsOpen = false; action(); };
                list.Children.Add(item);
            }
        }
    }
}

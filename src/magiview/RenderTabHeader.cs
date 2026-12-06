// (not in pbrt-v4) magiview/RenderTabHeader.cs
//
// The tab of a render in the title bar: a dot for the state of the render, the name of the scene and a button that closes the tab. The
// selected tab has the colour of the bars below the title bar, so that it seems to be one with them.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using controls;
using pbrt;

namespace magiview
{
    // RenderTabHeader Definition
    public sealed class RenderTabHeader : Border
    {
        // RenderTabHeader Public Methods
        public RenderTabHeader(RenderTab tab)
        {
            this.tab = tab;
            Height = 30;
            MinWidth = 90;
            MaxWidth = 220;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 2, 0);
            CornerRadius = new CornerRadius(6, 6, 0, 0);
            Background = Brushes.Transparent;
            Cursor = Cursors.Arrow;
            dot = new Ellipse();
            dot.Width = 8;
            dot.Height = 8;
            dot.Margin = new Thickness(10, 0, 8, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            label = new TextBlock();
            label.Text = tab.Title;
            label.Foreground = DockTheme.Text;
            label.FontSize = 12.5;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.ToolTip = tab.SceneFile;
            close = new IconButton(Icons.Close, "Close", 20);
            close.Margin = new Thickness(6, 0, 6, 0);
            close.VerticalAlignment = VerticalAlignment.Center;
            close.Click += (object sender, EventArgs e) =>
            {
                if (CloseRequested != null)
                {
                    CloseRequested(this, EventArgs.Empty);
                }
            };
            DockPanel row = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left);
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(dot);
            row.Children.Add(close);
            row.Children.Add(label);
            Child = row;
            ShowState();
        }

        public RenderTab Tab
        {
            get { return tab; }
        }

        // Raised when the tab is pressed, and when its button (or the middle button of the mouse on it) closes it
        public event EventHandler Selected;

        public event EventHandler CloseRequested;

        public bool IsSelected
        {
            get { return selected; }
            set
            {
                selected = value;
                ShowBackground();
            }
        }

        // The dot has the colour of the state of the render: green while it runs, amber paused, grey when it has ended, red failed
        public void ShowState()
        {
            RenderState state = tab.State;
            Color colour;
            if (state == RenderState.Failed)
            {
                colour = Color.FromRgb(0xc4, 0x2b, 0x1c);
            }
            else if (state == RenderState.Paused)
            {
                colour = Color.FromRgb(0xd8, 0x9a, 0x14);
            }
            else if (tab.IsActive)
            {
                colour = Color.FromRgb(0x38, 0x8a, 0x34);
            }
            else
            {
                colour = Color.FromRgb(0x8a, 0x8c, 0x98);
            }
            dot.Fill = new SolidColorBrush(colour);
            dot.ToolTip = state == RenderState.Failed && tab.Failure != null ? tab.Failure : state.ToString();
        }

        // RenderTabHeader Protected Methods
        protected override void OnMouseEnter(MouseEventArgs e)
        {
            over = true;
            ShowBackground();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            over = false;
            ShowBackground();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Selected != null)
            {
                Selected(this, EventArgs.Empty);
            }
            e.Handled = true;
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle && CloseRequested != null)
            {
                CloseRequested(this, EventArgs.Empty);
                e.Handled = true;
            }
            base.OnMouseUp(e);
        }

        // RenderTabHeader Private Methods
        private void ShowBackground()
        {
            Background = selected ? DockTheme.Bar : (over ? DockTheme.TabHover : Brushes.Transparent);
        }

        // RenderTabHeader Private Members
        private readonly RenderTab tab;
        private readonly Ellipse dot;
        private readonly TextBlock label;
        private readonly IconButton close;
        private bool selected, over;
    }
}

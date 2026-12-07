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
    public sealed class RenderTabHeader : TabFrame
    {
        // RenderTabHeader Public Methods
        public RenderTabHeader(RenderTab tab)
        {
            this.tab = tab;
            Height = 34;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 4, 0);
            Radius = 8;
            fillBrush = HoverFade.Make(Brushes.Transparent);
            Fill = fillBrush;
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
            // (a pinned tab is only its dot and a small pin)
            pin = new Path();
            pin.Data = Geometry.Parse(Icons.Pin);
            pin.Stroke = DockTheme.TextDim;
            pin.StrokeThickness = 1.8;
            pin.StrokeLineJoin = PenLineJoin.Round;
            pin.StrokeStartLineCap = PenLineCap.Round;
            pin.StrokeEndLineCap = PenLineCap.Round;
            pin.Width = 24;
            pin.Height = 24;
            Viewbox pinBox = new Viewbox();
            pinBox.Width = 12;
            pinBox.Height = 12;
            pinBox.Margin = new Thickness(0, 0, 8, 0);
            pinBox.VerticalAlignment = VerticalAlignment.Center;
            pinBox.Child = pin;
            pinBox.Visibility = Visibility.Collapsed;
            pinMark = pinBox;
            DockPanel row = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left);
            DockPanel.SetDock(close, Dock.Right);
            DockPanel.SetDock(pinMark, Dock.Right);
            row.Children.Add(dot);
            row.Children.Add(close);
            row.Children.Add(pinMark);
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

        // Raised when a drag has moved the tab to another place among the tabs (the order of the tabs of the window is then the order
        // of its children)
        public event EventHandler Moved;

        // A pinned tab is kept at the left of the strip, narrow: its dot and a pin, and not its name or its button
        public bool IsPinned
        {
            get { return pinned; }
            set
            {
                pinned = value;
                label.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                close.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                pinMark.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                ToolTip = value ? tab.Title + (tab.SceneFile != null ? "\n" + tab.SceneFile : "") : null;
            }
        }

        // The colour of the dot, for the list of the tabs
        public Brush StateBrush
        {
            get { return dot.Fill; }
        }

        public bool IsSelected
        {
            get { return selected; }
            set
            {
                selected = value;
                IsRaised = value;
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

        // A tab is pressed to select it, and dragged along the tabs to put it elsewhere among them; it never leaves the title bar
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Selected != null)
            {
                Selected(this, EventArgs.Empty);
            }
            Panel strip = Parent as Panel;
            if (strip != null)
            {
                pressed = e.GetPosition(strip);
                pressing = true;
                dragging = false;
                CaptureMouse();
            }
            e.Handled = true;
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Panel strip = Parent as Panel;
            if (pressing && strip != null && e.LeftButton == MouseButtonState.Pressed)
            {
                Point at = e.GetPosition(strip);
                if (!dragging && Math.Abs(at.X - pressed.X) > SystemParameters.MinimumHorizontalDragDistance)
                {
                    dragging = true;
                }
                if (dragging)
                {
                    // The place of the tab is the number of the other tabs that have their middle before the cursor
                    int place = 0;
                    foreach (UIElement other in strip.Children)
                    {
                        FrameworkElement element = other as FrameworkElement;
                        if (element == null || element == this)
                        {
                            continue;
                        }
                        Point middle = element.TranslatePoint(new Point(element.ActualWidth / 2, 0), strip);
                        if (middle.X < at.X)
                        {
                            ++place;
                        }
                    }
                    int index = strip.Children.IndexOf(this);
                    if (place != index)
                    {
                        strip.Children.RemoveAt(index);
                        strip.Children.Insert(place, this);
                        if (Moved != null)
                        {
                            Moved(this, EventArgs.Empty);
                        }
                    }
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            pressing = false;
            dragging = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            base.OnMouseLeftButtonUp(e);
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
            HoverFade.To(fillBrush, selected ? DockTheme.Bar : (over ? DockTheme.TabHover : Brushes.Transparent), over || selected);
        }

        // RenderTabHeader Private Members
        private readonly RenderTab tab;
        private readonly SolidColorBrush fillBrush;
        private readonly Ellipse dot;
        private readonly TextBlock label;
        private readonly IconButton close;
        private readonly Path pin;
        private readonly FrameworkElement pinMark;
        private bool pinned;
        private bool selected, over, pressing, dragging;
        private Point pressed;
    }
}

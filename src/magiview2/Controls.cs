// (not in pbrt-v4) magiview2/Controls.cs
//
// The controls of the program, each drawn by itself in the colours of Theme so that all of them look and behave the same: a button
// (standard, accent or quiet, with an icon of Segoe Fluent Icons and/or text), a toggle, a slider, a dropdown, a stepper and a segmented
// switch; and the small builders of text, cards and rows that the panes are made of.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace magiview2
{
    public enum ButtonStyle
    {
        Standard,
        Accent,
        Quiet
    }

    // FluentButton Definition
    public sealed class FluentButton : Border
    {
        private readonly TextBlock iconBlock;
        private readonly TextBlock textBlock;
        private readonly StackPanel content;
        private bool hover;
        private bool pressed;
        private bool selected;
        private ButtonStyle style;
        private bool enabled = true;

        public event EventHandler Click;

        public FluentButton(string icon, string text, ButtonStyle style, double height = 32)
        {
            this.style = style;
            Height = height;
            CornerRadius = new CornerRadius(Theme.ControlRadius);
            BorderThickness = new Thickness(1);
            Cursor = Cursors.Hand;
            Focusable = false;
            content = new StackPanel();
            content.Orientation = Orientation.Horizontal;
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
            iconBlock = new TextBlock();
            iconBlock.FontFamily = Theme.Icons;
            iconBlock.FontSize = 14;
            iconBlock.VerticalAlignment = VerticalAlignment.Center;
            iconBlock.Text = icon ?? "";
            iconBlock.Visibility = string.IsNullOrEmpty(icon) ? Visibility.Collapsed : Visibility.Visible;
            textBlock = new TextBlock();
            textBlock.FontFamily = Theme.Font;
            textBlock.FontSize = Theme.TextSize;
            textBlock.VerticalAlignment = VerticalAlignment.Center;
            textBlock.Text = text ?? "";
            textBlock.Margin = string.IsNullOrEmpty(icon) ? new Thickness(0) : new Thickness(8, 0, 0, 0);
            textBlock.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            content.Children.Add(iconBlock);
            content.Children.Add(textBlock);
            Child = content;
            Padding = string.IsNullOrEmpty(text) ? new Thickness(0) : new Thickness(12, 0, 12, 0);
            if (string.IsNullOrEmpty(text))
            {
                Width = height;
            }
            MouseEnter += (object sender, MouseEventArgs e) => { hover = true; Paint(); };
            MouseLeave += (object sender, MouseEventArgs e) => { hover = false; pressed = false; Paint(); };
            MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) => { if (enabled) { pressed = true; CaptureMouse(); Paint(); } };
            MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
            {
                bool fire = pressed && enabled && IsMouseOver;
                pressed = false;
                ReleaseMouseCapture();
                Paint();
                if (fire && Click != null)
                {
                    Click(this, EventArgs.Empty);
                }
            };
            Paint();
        }

        public bool Selected
        {
            get { return selected; }
            set { selected = value; Paint(); }
        }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; Cursor = value ? Cursors.Hand : Cursors.Arrow; Paint(); }
        }

        public string Icon
        {
            get { return iconBlock.Text; }
            set
            {
                iconBlock.Text = value ?? "";
                iconBlock.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        public string Label
        {
            get { return textBlock.Text; }
            set { textBlock.Text = value ?? ""; textBlock.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public ButtonStyle Look
        {
            get { return style; }
            set { style = value; Paint(); }
        }

        private void Paint()
        {
            Brush foreground = Theme.Text;
            Brush fill = Theme.Transparent;
            Brush stroke = Theme.Transparent;
            if (style == ButtonStyle.Accent)
            {
                fill = pressed ? Theme.WithAlpha(Theme.AccentColor, 200) : (hover ? Theme.WithAlpha(Theme.AccentColor, 230) : Theme.Accent);
                foreground = Theme.AccentText;
            }
            else if (style == ButtonStyle.Standard)
            {
                fill = pressed ? Theme.Card : (hover ? Theme.CardHover : Theme.CardRaised);
                stroke = Theme.Stroke;
            }
            else
            {
                fill = selected ? Theme.AccentSoft : (pressed ? Theme.Card : (hover ? Theme.CardRaised : Theme.Transparent));
                if (selected)
                {
                    foreground = Theme.Accent;
                }
            }
            if (!enabled)
            {
                foreground = Theme.TextTertiary;
                if (style == ButtonStyle.Accent)
                {
                    fill = Theme.CardRaised;
                }
            }
            Background = fill;
            BorderBrush = stroke;
            iconBlock.Foreground = foreground;
            textBlock.Foreground = foreground;
            Opacity = enabled ? 1 : 0.6;
        }
    }

    // FluentToggle Definition
    public sealed class FluentToggle : FrameworkElement
    {
        private bool isOn;
        private bool enabled = true;

        public event EventHandler Toggled;

        public FluentToggle()
        {
            Width = 38;
            Height = 20;
            Cursor = Cursors.Hand;
        }

        public bool IsOn
        {
            get { return isOn; }
            set { isOn = value; InvalidateVisual(); }
        }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; Cursor = value ? Cursors.Hand : Cursors.Arrow; InvalidateVisual(); }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!enabled)
            {
                return;
            }
            isOn = !isOn;
            InvalidateVisual();
            if (Toggled != null)
            {
                Toggled(this, EventArgs.Empty);
            }
        }

        protected override void OnRender(DrawingContext context)
        {
            Rect track = new Rect(0.5, 0.5, 37, 19);
            Brush fill = isOn ? Theme.Accent : Theme.Transparent;
            Pen outline = isOn ? null : Theme.MakePen(Theme.TextTertiary, 1);
            context.PushOpacity(enabled ? 1 : 0.45);
            context.DrawRoundedRectangle(fill, outline, track, 10, 10);
            Brush knob = isOn ? Theme.AccentText : Theme.TextSecondary;
            double radius = isOn ? 6 : 5;
            context.DrawEllipse(knob, null, new Point(isOn ? 28 : 10, 10), radius, radius);
            context.Pop();
        }
    }

    // FluentSlider Definition
    public sealed class FluentSlider : FrameworkElement
    {
        private double minimum;
        private double maximum = 1;
        private double sliderValue;
        private bool dragging;
        private bool enabled = true;
        private Brush trackFill;

        public event EventHandler ValueChanged;
        public event EventHandler Released;

        public FluentSlider(double minimum, double maximum, double value)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            sliderValue = value;
            Height = 20;
            MinWidth = 40;
            Cursor = Cursors.Hand;
        }

        public double Minimum
        {
            get { return minimum; }
            set { minimum = value; InvalidateVisual(); }
        }

        public double Maximum
        {
            get { return maximum; }
            set { maximum = value; InvalidateVisual(); }
        }

        public double Value
        {
            get { return sliderValue; }
            set { sliderValue = Math.Max(minimum, Math.Min(maximum, value)); InvalidateVisual(); }
        }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; InvalidateVisual(); }
        }

        // A track that is not the accent (the colour sliders of the light mix have the colour that they are the amount of)
        public Brush TrackBrush
        {
            get { return trackFill; }
            set { trackFill = value; InvalidateVisual(); }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!enabled)
            {
                return;
            }
            dragging = true;
            CaptureMouse();
            Move(e.GetPosition(this).X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                Move(e.GetPosition(this).X);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (dragging)
            {
                dragging = false;
                ReleaseMouseCapture();
                if (Released != null)
                {
                    Released(this, EventArgs.Empty);
                }
            }
        }

        private void Move(double x)
        {
            double t = Math.Max(0, Math.Min(1, (x - 8) / Math.Max(1, ActualWidth - 16)));
            sliderValue = minimum + t * (maximum - minimum);
            InvalidateVisual();
            if (ValueChanged != null)
            {
                ValueChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnRender(DrawingContext context)
        {
            double width = ActualWidth;
            double t = maximum > minimum ? (sliderValue - minimum) / (maximum - minimum) : 0;
            double x = 8 + t * Math.Max(0, width - 16);
            context.PushOpacity(enabled ? 1 : 0.45);
            context.DrawRoundedRectangle(Theme.CardRaised, Theme.MakePen(Theme.Stroke, 1), new Rect(8, 8, Math.Max(0, width - 16), 4), 2, 2);
            Brush fill = trackFill ?? Theme.Accent;
            context.DrawRoundedRectangle(fill, null, new Rect(8, 8, Math.Max(0, x - 8), 4), 2, 2);
            context.DrawEllipse(Theme.TextSecondary, null, new Point(x, 10), 9, 9);
            context.DrawEllipse(trackFill ?? Theme.Accent, null, new Point(x, 10), 5, 5);
            context.Pop();
        }
    }

    // Dropdown Definition
    public sealed class Dropdown : Border
    {
        private readonly TextBlock label;
        private readonly TextBlock chevron;
        private readonly List<string> items = new List<string>();
        private int selectedIndex = -1;
        private bool hover;

        public event EventHandler SelectionChanged;

        public Dropdown(IEnumerable<string> entries, int selected)
        {
            items.AddRange(entries);
            Height = Theme.ControlHeight;
            CornerRadius = new CornerRadius(Theme.ControlRadius);
            BorderThickness = new Thickness(1);
            BorderBrush = Theme.Stroke;
            Background = Theme.CardRaised;
            Cursor = Cursors.Hand;
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            label = Ui.Text("", Theme.TextSize, Theme.Text);
            label.Margin = new Thickness(10, 0, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            chevron = new TextBlock();
            chevron.FontFamily = Theme.Icons;
            chevron.FontSize = 10;
            chevron.Text = "";
            chevron.Foreground = Theme.TextTertiary;
            chevron.Margin = new Thickness(6, 0, 10, 0);
            chevron.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(chevron, 1);
            grid.Children.Add(label);
            grid.Children.Add(chevron);
            Child = grid;
            MouseEnter += (object sender, MouseEventArgs e) => { hover = true; Background = Theme.CardHover; };
            MouseLeave += (object sender, MouseEventArgs e) => { hover = false; Background = Theme.CardRaised; };
            MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => { Open(); };
            SelectedIndex = selected;
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                selectedIndex = value;
                label.Text = value >= 0 && value < items.Count ? items[value] : "";
            }
        }

        public string SelectedText
        {
            get { return selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : ""; }
        }

        public void SetItems(IEnumerable<string> entries, int selected)
        {
            items.Clear();
            items.AddRange(entries);
            SelectedIndex = selected;
        }

        private void Open()
        {
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.MinWidth = ActualWidth;
            menu.Background = Theme.CardRaised;
            menu.BorderBrush = Theme.StrokeStrong;
            menu.Foreground = Theme.Text;
            for (int i = 0; i < items.Count; ++i)
            {
                int index = i;
                MenuItem item = new MenuItem();
                item.Header = items[i];
                item.IsChecked = i == selectedIndex;
                item.Foreground = Theme.Text;
                item.Background = Theme.CardRaised;
                item.Click += (object sender, RoutedEventArgs e) =>
                {
                    SelectedIndex = index;
                    if (SelectionChanged != null)
                    {
                        SelectionChanged(this, EventArgs.Empty);
                    }
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
    }

    // Stepper Definition (a number with a minus and a plus: the depth, the seed, the threads)
    public sealed class Stepper : Border
    {
        private readonly TextBlock valueText;
        private int number;
        private int minimum;
        private int maximum;
        private int step;

        public event EventHandler ValueChanged;

        public Stepper(int minimum, int maximum, int value, int step = 1)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            this.step = step;
            Height = Theme.ControlHeight;
            CornerRadius = new CornerRadius(Theme.ControlRadius);
            BorderThickness = new Thickness(1);
            BorderBrush = Theme.Stroke;
            Background = Theme.CardRaised;
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            FluentButton minus = new FluentButton("", null, ButtonStyle.Quiet, 30);
            FluentButton plus = new FluentButton("", null, ButtonStyle.Quiet, 30);
            minus.Click += (object sender, EventArgs e) => { Value = number - this.step; Raise(); };
            plus.Click += (object sender, EventArgs e) => { Value = number + this.step; Raise(); };
            valueText = Ui.Text("", Theme.TextSize, Theme.Text);
            valueText.HorizontalAlignment = HorizontalAlignment.Center;
            valueText.VerticalAlignment = VerticalAlignment.Center;
            valueText.FontFamily = Theme.Mono;
            Grid.SetColumn(valueText, 1);
            Grid.SetColumn(plus, 2);
            grid.Children.Add(minus);
            grid.Children.Add(valueText);
            grid.Children.Add(plus);
            Child = grid;
            MouseWheel += (object sender, MouseWheelEventArgs e) => { Value = number + (e.Delta > 0 ? this.step : -this.step); Raise(); };
            Value = value;
        }

        public int Value
        {
            get { return number; }
            set
            {
                number = Math.Max(minimum, Math.Min(maximum, value));
                valueText.Text = number.ToString(CultureInfo.InvariantCulture);
            }
        }

        public int Maximum
        {
            get { return maximum; }
            set { maximum = value; Value = number; }
        }

        private void Raise()
        {
            if (ValueChanged != null)
            {
                ValueChanged(this, EventArgs.Empty);
            }
        }
    }

    // Segmented Definition (the Render | Light mix | Compare | Mask switch)
    public sealed class Segmented : Border
    {
        private readonly List<FluentButton> buttons = new List<FluentButton>();
        private int selectedIndex;

        public event EventHandler SelectionChanged;

        public Segmented(IEnumerable<string> names, int selected, double height = 32)
        {
            Height = height;
            CornerRadius = new CornerRadius(Theme.ControlRadius + 2);
            Background = Theme.CardRaised;
            BorderBrush = Theme.Stroke;
            BorderThickness = new Thickness(1);
            Padding = new Thickness(2);
            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            int index = 0;
            foreach (string name in names)
            {
                int captured = index;
                FluentButton button = new FluentButton(null, name, ButtonStyle.Quiet, height - 6);
                button.Click += (object sender, EventArgs e) => { Select(captured, true); };
                buttons.Add(button);
                row.Children.Add(button);
                ++index;
            }
            Child = row;
            Select(selected, false);
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set { Select(value, false); }
        }

        public void SetEnabled(int index, bool enabled)
        {
            buttons[index].Enabled = enabled;
        }

        private void Select(int index, bool raise)
        {
            selectedIndex = index;
            for (int i = 0; i < buttons.Count; ++i)
            {
                buttons[i].Selected = i == index;
            }
            if (raise && SelectionChanged != null)
            {
                SelectionChanged(this, EventArgs.Empty);
            }
        }
    }

    // Ui Definition: builders
    public static class Ui
    {
        public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null)
        {
            TextBlock block = new TextBlock();
            block.Text = text;
            block.FontFamily = Theme.Font;
            block.FontSize = size;
            block.Foreground = brush;
            block.FontWeight = weight ?? FontWeights.Normal;
            block.TextWrapping = TextWrapping.NoWrap;
            return block;
        }

        public static TextBlock Icon(string glyph, double size, Brush brush)
        {
            TextBlock block = new TextBlock();
            block.Text = glyph;
            block.FontFamily = Theme.Icons;
            block.FontSize = size;
            block.Foreground = brush;
            block.VerticalAlignment = VerticalAlignment.Center;
            return block;
        }

        public static Border Card(UIElement content, double padding = 12)
        {
            Border card = new Border();
            card.Background = Theme.Card;
            card.BorderBrush = Theme.Stroke;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(Theme.CardRadius);
            card.Padding = new Thickness(padding);
            card.Child = content;
            return card;
        }

        public static Border Separator()
        {
            Border line = new Border();
            line.Height = 1;
            line.Background = Theme.Stroke;
            line.Margin = new Thickness(0, 6, 0, 6);
            return line;
        }

        // The title line of a card: the name on the left and what goes with it on the right
        public static Grid CardTitle(string title, UIElement right = null)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock text = Text(title, Theme.TitleSize, Theme.Text, FontWeights.SemiBold);
            text.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(text);
            if (right != null)
            {
                Grid.SetColumn(right, 1);
                grid.Children.Add(right);
            }
            grid.Margin = new Thickness(0, 0, 0, 8);
            return grid;
        }

        // A row of a card: the name (and the words under it), then the control at the right
        public static Grid Row(string name, string note, UIElement control, double controlWidth = 0)
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(0, 4, 0, 4);
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel words = new StackPanel();
            words.VerticalAlignment = VerticalAlignment.Center;
            words.Children.Add(Text(name, Theme.TextSize, Theme.Text));
            if (!string.IsNullOrEmpty(note))
            {
                TextBlock small = Text(note, Theme.SmallSize, Theme.TextTertiary);
                small.TextWrapping = TextWrapping.Wrap;
                words.Children.Add(small);
            }
            grid.Children.Add(words);
            FrameworkElement element = control as FrameworkElement;
            if (element != null)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
                element.HorizontalAlignment = HorizontalAlignment.Right;
                if (controlWidth > 0)
                {
                    element.Width = controlWidth;
                }
            }
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        // A labelled slider: the name and value on a line, the slider under it
        public static StackPanel SliderRow(string name, FluentSlider slider, TextBlock valueText)
        {
            StackPanel panel = new StackPanel();
            panel.Margin = new Thickness(0, 4, 0, 4);
            Grid line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(Text(name, Theme.TextSize, Theme.TextSecondary));
            Grid.SetColumn(valueText, 1);
            line.Children.Add(valueText);
            panel.Children.Add(line);
            panel.Children.Add(slider);
            return panel;
        }

        public static Border Chip(string text, Brush foreground, Brush background)
        {
            Border chip = new Border();
            chip.Background = background;
            chip.CornerRadius = new CornerRadius(10);
            chip.Padding = new Thickness(8, 2, 8, 2);
            chip.Child = Text(text, Theme.SmallSize, foreground);
            return chip;
        }

        public static StackPanel Vertical()
        {
            return new StackPanel();
        }

        public static StackPanel Horizontal()
        {
            StackPanel panel = new StackPanel();
            panel.Orientation = Orientation.Horizontal;
            return panel;
        }

        public static ScrollViewer Scroll(UIElement content)
        {
            ScrollViewer viewer = new ScrollViewer();
            viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            viewer.Content = content;
            return viewer;
        }

        public static string Duration(double seconds)
        {
            int total = (int)Math.Max(0, Math.Round(seconds));
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}", total / 60, total % 60);
        }

        public static string Number(double value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        public static Rectangle Dot(double size, Brush brush)
        {
            Rectangle dot = new Rectangle();
            dot.Width = size;
            dot.Height = size;
            dot.RadiusX = size / 2;
            dot.RadiusY = size / 2;
            dot.Fill = brush;
            return dot;
        }
    }
}

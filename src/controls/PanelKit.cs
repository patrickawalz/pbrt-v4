// (not in pbrt-v4) PanelKit.cs
//
// The parts of the Brush and Noise aware windows, made as their mockups are: sections of 8 by 10 pixels with a line under each, a header of 26 pixels
// with the name of the window and a menu of three dots, labels over thin blue sliders with their values at the right, check boxes of 12 pixels, and
// the icons as lines two pixels thick on a grid of 24 (Tabler's, drawn at the size of the text). The sizes are those of the mockups, in pixels.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace controls
{
    // PanelKit Definition
    public static class PanelKit
    {
        // PanelKit Public Methods
        // The tabler icons that the windows use
        public const string EyeIcon = "M10,12 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 M22,12 c-2.667,4.667 -6,7 -10,7 s-7.333,-2.333 -10,-7 c2.667,-4.667 6,-7 10,-7 s7.333,2.333 10,7";

        public const string FlameIcon = "M12,12 c2,-2.96 0,-7 -1,-8 c0,3.038 -1.773,4.741 -3,6 c-1.226,1.26 -2,3.24 -2,5 a6,6 0 1 0 12,0 c0,-1.532 -1.056,-3.94 -2,-5 c-1.786,3 -2.791,3 -4,2 z";

        public const string BrushIcon = "M3,21 v-4 a4,4 0 1 1 4,4 h-4 M21,3 a16,16 0 0 0 -12.8,10.2 M21,3 a16,16 0 0 1 -10.2,12.8 M10.6,9 a9,9 0 0 1 4.4,4.4";

        public const string DotsIcon = "M5,12 a1,1 0 1 0 2,0 a1,1 0 1 0 -2,0 M11,12 a1,1 0 1 0 2,0 a1,1 0 1 0 -2,0 M17,12 a1,1 0 1 0 2,0 a1,1 0 1 0 -2,0";

        public static readonly Brush Tint = new SolidColorBrush(Color.FromRgb(0xe9, 0xef, 0xf7));

        // The window: the font of the mockups is 12 pixels
        public static void Style(DependencyObject window)
        {
            System.Windows.Documents.TextElement.SetFontSize(window, 12);
            System.Windows.Documents.TextElement.SetForeground(window, DockTheme.Text);
        }

        // A section: 8 pixels over and under, 10 at the sides, a line under it (the last one has none)
        public static Border Section(UIElement content, Brush background, bool last)
        {
            Border section = new Border();
            section.Padding = new Thickness(10, 8, 10, 8);
            section.Background = background;
            section.BorderBrush = DockTheme.CardLine;
            section.BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1);
            section.Child = content;
            return section;
        }

        // The header: the name of the window at 13 pixels, and the menu of three dots at the right with the entries (name, action)
        public static UIElement Header(string name, out TextBlock title, params KeyValuePair<string, Action>[] entries)
        {
            Grid header = new Grid();
            header.Height = 26;
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            title = new TextBlock();
            title.Text = name;
            title.FontSize = 13;
            title.FontWeight = FontWeights.Medium;
            title.Foreground = DockTheme.Text;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(8, 0, 8, 0);
            header.Children.Add(title);
            Border dots = new Border();
            dots.Width = 24;
            dots.Height = 20;
            dots.Margin = new Thickness(0, 0, 4, 0);
            dots.CornerRadius = new CornerRadius(3);
            dots.Background = Brushes.Transparent;
            dots.Child = Glyph(DotsIcon, 14, DockTheme.Text);
            dots.MouseEnter += (object sender, MouseEventArgs e) => dots.Background = DockTheme.ButtonHover;
            dots.MouseLeave += (object sender, MouseEventArgs e) => dots.Background = Brushes.Transparent;
            dots.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
            {
                ContextMenu menu = ThemedMenu.Create();
                foreach (KeyValuePair<string, Action> entry in entries)
                {
                    menu.Items.Add(ThemedMenu.Entry(entry.Key, null, "", true, entry.Value));
                }
                menu.PlacementTarget = dots;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
                e.Handled = true;
            };
            Grid.SetColumn(dots, 1);
            header.Children.Add(dots);
            Border frame = new Border();
            frame.BorderBrush = DockTheme.CardLine;
            frame.BorderThickness = new Thickness(0, 0, 0, 1);
            frame.Child = header;
            return frame;
        }

        // An icon: a path of a grid of 24, drawn as a line of two, at the size
        public static FrameworkElement Glyph(string path, double size, Brush ink)
        {
            Path drawing = new Path();
            drawing.Data = Geometry.Parse(path);
            drawing.Stroke = ink;
            drawing.StrokeThickness = 2;
            drawing.StrokeLineJoin = PenLineJoin.Round;
            drawing.StrokeStartLineCap = PenLineCap.Round;
            drawing.StrokeEndLineCap = PenLineCap.Round;
            drawing.Width = 24;
            drawing.Height = 24;
            Viewbox box = new Viewbox();
            box.Width = size;
            box.Height = size;
            box.Child = drawing;
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = VerticalAlignment.Center;
            return box;
        }

        // The name at the left over a slider, and its value at the right
        public static Grid Label(string name, out TextBlock value)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 0, 0, 2);
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock text = new TextBlock();
            text.Text = name;
            text.Foreground = DockTheme.TextDim;
            value = new TextBlock();
            value.Foreground = DockTheme.Text;
            Grid.SetColumn(value, 1);
            row.Children.Add(text);
            row.Children.Add(value);
            return row;
        }

        // A slider under its label, in the panel: its value as the units write it
        public static Slider LabelledSlider(Panel parent, string name, double minimum, double maximum, double value, string units, Action changed)
        {
            TextBlock number;
            parent.Children.Add(Label(name, out number));
            Slider slider = ThemedSlider.Create(minimum, maximum, value);
            number.Text = Math.Round(value) + units;
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = Math.Round(slider.Value) + units;
                changed();
            };
            parent.Children.Add(slider);
            return slider;
        }

        // A row of the noise aware window: an icon of 14 pixels, the name in 84, the slider, and the value in 30, six pixels apart, 22 high
        public static Grid SliderRow(UIElement icon, string name, double nameWidth, Slider slider, TextBlock value, bool bold)
        {
            Grid row = new Grid();
            row.Height = 22;
            double[] widths = { 14, 6, nameWidth, 6, -1, 6, 30 };
            foreach (double width in widths)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
            }
            if (icon != null)
            {
                row.Children.Add(icon);
            }
            TextBlock text = new TextBlock();
            text.Text = name;
            text.Foreground = DockTheme.Text;
            text.FontWeight = bold ? FontWeights.Medium : FontWeights.Normal;
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 2);
            row.Children.Add(text);
            Grid.SetColumn(slider, 4);
            row.Children.Add(slider);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.Foreground = DockTheme.Text;
            Grid.SetColumn(value, 6);
            row.Children.Add(value);
            return row;
        }

        public static CheckBox Check(string text, bool on)
        {
            CheckBox box = ThemedSlider.Check(new CheckBox());
            box.Content = text;
            box.IsChecked = on;
            box.Foreground = DockTheme.Text;
            box.Margin = new Thickness(0, 3, 0, 3);
            return box;
        }

        public static TextBlock Caption(string text)
        {
            TextBlock caption = new TextBlock();
            caption.Text = text;
            caption.TextWrapping = TextWrapping.Wrap;
            caption.Foreground = DockTheme.TextDim;
            caption.FontSize = 11;
            caption.Margin = new Thickness(0, 2, 0, 0);
            return caption;
        }
    }
}

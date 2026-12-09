// (not in pbrt-v4) NoiseAwarePanel.cs
//
// The window of the noise aware importance of a render (the MLT integrator with progressive noise stages): what the importance is told while the render
// goes. It is over the film at its top right corner, and shows itself when the cursor comes there as the tools do at the left. The render reads what it
// is told at the end of its next epoch.
//
//   * Fireflies: how much more the pixels where the firefly mask has flagged fireflies (and the pixels around them) are visited, on top of what the
//     noise and the tail stages give them. The fireflies are one of the things that the importance is made of, and this asks for them besides.
//   * Your mask: the share of the importance that the mask painted on the film is (the rest is the importance as it is made, everywhere).
//   * Show the mask: the red of the mask over the film.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace controls
{
    // NoiseAwarePanel Definition
    public sealed class NoiseAwarePanel : Border
    {
        // NoiseAwarePanel Public Methods
        public NoiseAwarePanel()
        {
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(8);
            Width = 270;
            Background = DockTheme.Floating;
            BorderBrush = DockTheme.CardLine;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);

            StackPanel column = new StackPanel();
            TextBlock title = new TextBlock();
            title.Text = "Noise aware";
            title.Foreground = DockTheme.Text;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(8, 4, 8, 4);
            column.Children.Add(title);
            column.Children.Add(Line());

            StackPanel fireflies = new StackPanel();
            fireflies.Margin = new Thickness(8, 6, 8, 6);
            fireflies.Background = DockTheme.Checked;
            fireflyBoost = Row(fireflies, "Fireflies", 0, 100, 0, (double value) => value < 1 ? "as they are" : "x" + (1 + value / 10).ToString("0.0"));
            fireflyBoost.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => Raise(FireflyChanged);
            fireflies.Children.Add(Caption("How much more the pixels with fireflies are visited than the importance gives them."));
            grow = new CheckBox();
            grow.Content = "Grow the firefly areas by";
            grow.IsChecked = true;
            grow.Foreground = DockTheme.Text;
            grow.Margin = new Thickness(0, 4, 0, 0);
            grow.Checked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            grow.Unchecked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            fireflies.Children.Add(grow);
            growSlider = Row(fireflies, "", 1, 8, 2, (double value) => Math.Round(value) + " px");
            growSlider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => Raise(FireflyChanged);
            column.Children.Add(fireflies);
            column.Children.Add(Line());

            StackPanel mask = new StackPanel();
            mask.Margin = new Thickness(8, 6, 8, 6);
            blend = Row(mask, "Your mask", 0, 100, 50, (double value) => Math.Round(value) + " %");
            blend.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => Raise(BlendChanged);
            mask.Children.Add(Caption("0 keeps the importance as it is made, everywhere. 100 follows the mask only."));
            overlay = new CheckBox();
            overlay.Content = "Show the mask over the film";
            overlay.IsChecked = true;
            overlay.Foreground = DockTheme.Text;
            overlay.Margin = new Thickness(0, 6, 0, 0);
            overlay.Checked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            overlay.Unchecked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            mask.Children.Add(overlay);
            column.Children.Add(mask);
            Child = column;
        }

        // What the firefly pixels are given on top of the weight they have (0: nothing), and how many pixels around them take part
        public double FireflyBoost { get { return fireflyBoost.Value / 10; } }

        public int FireflyGrow { get { return grow.IsChecked == true ? (int)Math.Round(growSlider.Value) : 0; } }

        // The share of the importance that the mask is (0 to 1)
        public double Blend
        {
            get { return blend.Value / 100; }
            set { blend.Value = value * 100; }
        }

        public bool ShowsOverlay { get { return overlay.IsChecked == true; } }

        public event EventHandler FireflyChanged, BlendChanged, OverlayChanged;

        // The panel shows itself when the cursor is within CornerSize of the top right corner of the grid that it is in, or over it
        public void Attach(Grid host)
        {
            new EdgeReveal(this, host, (Point at) => at.X > host.ActualWidth - CornerSize && at.Y < CornerSize);
        }

        public const double CornerSize = 90;

        // NoiseAwarePanel Private Methods
        private static Border Line()
        {
            Border line = new Border();
            line.Height = 1;
            line.Background = DockTheme.CardLine;
            return line;
        }

        private static TextBlock Caption(string text)
        {
            TextBlock caption = new TextBlock();
            caption.Text = text;
            caption.TextWrapping = TextWrapping.Wrap;
            caption.Foreground = DockTheme.TextDim;
            caption.FontSize = 11;
            return caption;
        }

        // A slider with its name, and its value as the function writes it, over it
        private static Slider Row(Panel parent, string label, double minimum, double maximum, double value, Func<double, string> write)
        {
            Grid heading = new Grid();
            TextBlock text = new TextBlock();
            text.Text = label;
            text.Foreground = DockTheme.TextDim;
            text.FontSize = 11;
            TextBlock number = new TextBlock();
            number.Foreground = DockTheme.Text;
            number.FontSize = 11;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            number.Text = write(value);
            heading.Children.Add(text);
            heading.Children.Add(number);
            Slider slider = new Slider();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.Margin = new Thickness(0, 0, 0, 2);
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => number.Text = write(slider.Value);
            parent.Children.Add(heading);
            parent.Children.Add(slider);
            return slider;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        // NoiseAwarePanel Private Members
        private readonly Slider fireflyBoost, growSlider, blend;
        private readonly CheckBox grow, overlay;
    }
}

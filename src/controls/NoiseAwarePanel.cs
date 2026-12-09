// (not in pbrt-v4) NoiseAwarePanel.cs
//
// The window of the noise aware importance of a render (the MLT integrator with progressive noise stages): what the importance is told while the render
// goes. It is a panel of the dock (the Window menu opens it); it scrolls with the wheel, without a scroll bar, where the room is less than it needs.
// The render reads what it is told at the end of its next epoch.
//
//   * Where the samples go: the chains of an epoch are drawn from a mixture of three importances, and the bar shows their shares. Each has a slider
//     and an eye, which takes it out of the mixture (and puts it back):
//       Variance: the noise stage, which goes where the variance of the image (as the stages before measured it) is,
//       Tail: the tail stage, which goes to the dim paths as well,
//       Flat: the pilot, the same everywhere but for your mask.
//   * Fireflies: how much more the pixels where the firefly mask has flagged fireflies (and the pixels around them) are visited, on top of what the
//     noise and the tail stages give them. The fireflies are one of the things that the importance is made of, and this asks for them besides.
//   * Your mask: the share of the importance that the mask painted on the film is (the rest is the importance as it is made, everywhere).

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
            HorizontalAlignment = HorizontalAlignment.Stretch;

            StackPanel column = new StackPanel();

            // Where the samples go: the bar, and a slider for each part of it
            StackPanel where = new StackPanel();
            where.Margin = new Thickness(10, 10, 10, 8);
            where.Children.Add(Label("Where the samples go"));
            bar = new Grid();
            bar.Height = 8;
            bar.Margin = new Thickness(0, 5, 0, 3);
            Color[] colours =
            {
                Color.FromRgb(0x7f, 0x77, 0xdd), Color.FromRgb(0x1d, 0x9e, 0x75), Color.FromRgb(0xba, 0x75, 0x17), Color.FromRgb(0xd8, 0x5a, 0x30), Color.FromRgb(0x37, 0x8a, 0xdd)
            };
            for (int i = 0; i < colours.Length; ++i)
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition());
                Border part = new Border();
                part.Background = new SolidColorBrush(colours[i]);
                Grid.SetColumn(part, i);
                bar.Children.Add(part);
            }
            // (ClipToBounds clips to the rectangle, so the rounded ends are a clip of their own)
            bar.SizeChanged += (object sender, SizeChangedEventArgs e) => bar.Clip = new RectangleGeometry(new Rect(0, 0, bar.ActualWidth, bar.ActualHeight), 4, 4);
            Border barFrame = new Border();
            barFrame.Child = bar;
            where.Children.Add(barFrame);
            where.Children.Add(Caption("variance, noise, tail, fireflies, your mask"));
            column.Children.Add(where);
            column.Children.Add(Section(MixRow(out varianceEye, out varianceSlider, Icons.Eye, "Variance", 50), MixRow(out flatEye, out flatSlider, Icons.Eye, "Noise", 20),
                                        MixRow(out tailEye, out tailSlider, Icons.Eye, "Tail", 30)));

            // The fireflies
            StackPanel fireflies = new StackPanel();
            fireflies.Margin = new Thickness(10, 8, 10, 10);
            fireflyBoost = SliderRow(fireflies, Icons.NoiseAware, "Fireflies", 0, 100, 0, (double value) => Math.Round(value).ToString(), true);
            fireflyBoost.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                ShowShares();
                Raise(FireflyChanged);
            };
            Border caption = new Border();
            caption.Margin = new Thickness(22, 0, 0, 4);
            caption.Child = Caption("Share of the samples that goes to the pixels with fireflies, before the others are mixed in");
            fireflies.Children.Add(caption);
            grow = ThemedSlider.Check(new CheckBox());
            grow.Content = "Grow the firefly areas by";
            grow.IsChecked = true;
            grow.Foreground = DockTheme.Text;
            grow.Margin = new Thickness(22, 4, 0, 4);
            grow.Checked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            grow.Unchecked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            fireflies.Children.Add(grow);
            growSlider = SliderRow(fireflies, null, "", 1, 8, 2, (double value) => Math.Round(value) + " px", false);
            growSlider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => Raise(FireflyChanged);
            Border fireflySection = new Border();
            fireflySection.Background = new SolidColorBrush(Color.FromRgb(0xe8, 0xef, 0xf8));
            fireflySection.BorderBrush = DockTheme.CardLine;
            fireflySection.BorderThickness = new Thickness(0, 1, 0, 1);
            fireflySection.Child = fireflies;
            column.Children.Add(fireflySection);

            // Your mask
            StackPanel mask = new StackPanel();
            mask.Margin = new Thickness(10, 8, 10, 10);
            blend = SliderRow(mask, Icons.BrushTool, "Your mask", 0, 100, 50, (double value) => Math.Round(value).ToString(), false);
            blend.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                ShowShares();
                Raise(BlendChanged);
            };
            Border maskCaption = new Border();
            maskCaption.Margin = new Thickness(22, 0, 0, 0);
            maskCaption.Child = Caption("0 keeps the flat importance everywhere, 100 follows the mask only");
            mask.Children.Add(maskCaption);
            column.Children.Add(mask);
            column.Children.Add(Rule());

            StackPanel view = new StackPanel();
            view.Margin = new Thickness(10, 10, 10, 10);
            overlay = ThemedSlider.Check(new CheckBox());
            overlay.Content = "Show the mask over the film";
            overlay.IsChecked = true;
            overlay.Foreground = DockTheme.Text;
            overlay.Checked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            overlay.Unchecked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            view.Children.Add(overlay);
            column.Children.Add(view);

            ScrollViewer scroller = new ScrollViewer();
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.PanningMode = PanningMode.VerticalOnly;
            scroller.Content = column;
            Child = scroller;
            ShowShares();
        }

        // What the fireflies are given on top of the weight they have (0: nothing), and how many pixels around them take part
        public double FireflyBoost { get { return fireflyBoost.Value / 10; } }

        public int FireflyGrow { get { return grow.IsChecked == true ? (int)Math.Round(growSlider.Value) : 0; } }

        // The shares of the pilot (flat, with the mask), the noise (variance) and the tail stages in the mixture: what the sliders say, and 0 for a stage
        // that the eye has taken out (they do not add up to one: the render does that)
        public double PilotShare { get { return flatEye.IsOn ? flatSlider.Value / 100 : 0; } }

        public double NoiseShare { get { return varianceEye.IsOn ? varianceSlider.Value / 100 : 0; } }

        public double TailShare { get { return tailEye.IsOn ? tailSlider.Value / 100 : 0; } }

        // The share of the importance that the mask is (0 to 1)
        public double Blend
        {
            get { return blend.Value / 100; }
            set { blend.Value = value * 100; }
        }

        public bool ShowsOverlay { get { return overlay.IsChecked == true; } }

        public event EventHandler FireflyChanged, BlendChanged, OverlayChanged;

        // NoiseAwarePanel Private Methods
        private static TextBlock Label(string text)
        {
            TextBlock label = new TextBlock();
            label.Text = text;
            label.Foreground = DockTheme.TextDim;
            label.FontSize = 11;
            return label;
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

        // The rows of the mixture in a section with a line under it
        private Border Section(params UIElement[] rows)
        {
            StackPanel stack = new StackPanel();
            stack.Margin = new Thickness(10, 8, 10, 8);
            foreach (UIElement row in rows)
            {
                stack.Children.Add(row);
            }
            Border section = new Border();
            section.BorderBrush = DockTheme.CardLine;
            section.BorderThickness = new Thickness(0, 1, 0, 0);
            section.Child = stack;
            return section;
        }

        // A stage of the mixture: an eye that puts it in or takes it out, its name, a slider and its value
        private UIElement MixRow(out EyeToggle eye, out Slider slider, string icon, string name, double value)
        {
            Grid row = new Grid();
            row.Height = 28;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            EyeToggle button = new EyeToggle();
            button.Changed += (object sender, EventArgs e) =>
            {
                ShowShares();
                Raise(FireflyChanged);
            };
            TextBlock text = new TextBlock();
            text.Text = name;
            text.Foreground = DockTheme.Text;
            text.VerticalAlignment = VerticalAlignment.Center;
            Slider bar = ThemedSlider.Create(0, 100, value);
            TextBlock number = new TextBlock();
            number.Text = Math.Round(value).ToString();
            number.Foreground = DockTheme.Text;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            number.VerticalAlignment = VerticalAlignment.Center;
            bar.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = Math.Round(bar.Value).ToString();
                ShowShares();
                Raise(FireflyChanged);
            };
            Grid.SetColumn(button, 0);
            Grid.SetColumn(text, 1);
            Grid.SetColumn(bar, 2);
            Grid.SetColumn(number, 3);
            row.Children.Add(button);
            row.Children.Add(text);
            row.Children.Add(bar);
            row.Children.Add(number);
            eye = button;
            slider = bar;
            return row;
        }

        // A slider with an icon and its name at its left, and its value as the function writes it, at its right
        private static Slider SliderRow(Panel parent, string icon, string name, double minimum, double maximum, double value, Func<double, string> write, bool bold)
        {
            Grid row = new Grid();
            row.Height = 28;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            if (icon != null)
            {
                FrameworkElement drawing = Icons.Draw(icon, DockTheme.TextDim, 16);
                Viewbox box = new Viewbox();
                box.Width = 16;
                box.Height = 16;
                box.HorizontalAlignment = HorizontalAlignment.Left;
                box.Child = drawing;
                Grid.SetColumn(box, 0);
                row.Children.Add(box);
            }
            TextBlock text = new TextBlock();
            text.Text = name;
            text.Foreground = DockTheme.Text;
            text.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Slider slider = ThemedSlider.Create(minimum, maximum, value);
            Grid.SetColumn(slider, name.Length > 0 ? 2 : 1);
            Grid.SetColumnSpan(slider, name.Length > 0 ? 1 : 2);
            row.Children.Add(slider);
            TextBlock number = new TextBlock();
            number.Text = write(value);
            number.Foreground = DockTheme.Text;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            number.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(number, 3);
            row.Children.Add(number);
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => number.Text = write(slider.Value);
            parent.Children.Add(row);
            return slider;
        }

        // The widths of the parts of the bar: the mask is its share of the importance, the stages share the rest as the sliders say
        private void ShowShares()
        {
            double[] shares = { NoiseShare, PilotShare, TailShare };
            double sum = shares[0] + shares[1] + shares[2];
            double mask = blend != null ? blend.Value / 100 : 0;
            double fireflies = fireflyBoost != null ? fireflyBoost.Value / 200 : 0;
            double stages = (1 - mask) * (1 - fireflies);
            for (int i = 0; i < 3; ++i)
            {
                bar.ColumnDefinitions[i].Width = new GridLength(Math.Max(0, sum > 0 ? shares[i] / sum * stages : 0), GridUnitType.Star);
            }
            bar.ColumnDefinitions[3].Width = new GridLength(Math.Max(0, (1 - mask) * fireflies), GridUnitType.Star);
            bar.ColumnDefinitions[4].Width = new GridLength(Math.Max(0, mask), GridUnitType.Star);
        }

        private static Border Rule()
        {
            Border line = new Border();
            line.Height = 1;
            line.Background = DockTheme.CardLine;
            return line;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        // NoiseAwarePanel Private Members
        private readonly Grid bar;
        private readonly Slider fireflyBoost, growSlider, blend, flatSlider, varianceSlider, tailSlider;
        private readonly EyeToggle flatEye, varianceEye, tailEye;
        private readonly CheckBox grow, overlay;
    }

    // EyeToggle Definition: the eye of a stage of the mixture, a plain icon (not a framed button) that is crossed out and faint while the stage is out
    public sealed class EyeToggle : Border
    {
        public EyeToggle()
        {
            Width = 22;
            Height = 22;
            CornerRadius = new CornerRadius(3);
            Background = Brushes.Transparent;
            Cursor = System.Windows.Input.Cursors.Hand;
            Grid grid = new Grid();
            icon = new System.Windows.Shapes.Path();
            icon.Data = Geometry.Parse(Icons.Eye);
            icon.Stroke = DockTheme.TextDim;
            icon.StrokeThickness = 1.6;
            icon.StrokeLineJoin = PenLineJoin.Round;
            icon.Width = 24;
            icon.Height = 24;
            Viewbox box = new Viewbox();
            box.Width = 15;
            box.Height = 15;
            box.Child = icon;
            slash = new System.Windows.Shapes.Line();
            slash.X1 = 5;
            slash.Y1 = 17;
            slash.X2 = 17;
            slash.Y2 = 5;
            slash.Stroke = DockTheme.TextDim;
            slash.StrokeThickness = 1.5;
            slash.StrokeStartLineCap = PenLineCap.Round;
            slash.StrokeEndLineCap = PenLineCap.Round;
            grid.Children.Add(box);
            grid.Children.Add(slash);
            Child = grid;
                        MouseLeftButtonUp += (object sender, System.Windows.Input.MouseButtonEventArgs e) =>
            {
                IsOn = !IsOn;
                if (Changed != null)
                {
                    Changed(this, EventArgs.Empty);
                }
            };
            IsOn = true;
        }

        public bool IsOn
        {
            get { return on; }
            set
            {
                on = value;
                icon.Opacity = on ? 1 : 0.45;
                slash.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                ToolTip = on ? "In the mixture (click to take it out)" : "Out of the mixture (click to put it back)";
            }
        }

        public event EventHandler Changed;

        private bool on;
        private readonly System.Windows.Shapes.Path icon;
        private readonly System.Windows.Shapes.Line slash;
    }
}

// (not in pbrt-v4) NoiseAwarePanel.cs
//
// The window of the noise aware importance of a render (the MLT integrator with progressive noise stages), made as its mockup is. It is a panel of the
// dock (the Window menu opens it); it scrolls with the wheel, without a scroll bar, where the room is less than it needs. The render reads what it is
// told at the end of its next epoch.
//
//   * Where the samples go: the bar shows the shares of the five things that the importance is made of.
//   * Variance, Noise, Tail: the stages of the mixture that the chains of an epoch are drawn from, each with a slider and an eye that takes it out of the
//     mixture (and puts it back). Variance is the noise stage, which goes where the variance of the image is, Noise is the pilot (the same everywhere
//     but for your mask), and Tail is the tail stage, which goes to the dim paths as well.
//   * Fireflies: how much more the pixels where the firefly mask has flagged fireflies (and the pixels around them, as far as the grow says) are visited,
//     on top of what the noise and the tail stages give them.
//   * Your mask: the share of the importance that the mask painted on the film is.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
            TextBlock title;
            StackPanel column = new StackPanel();
            column.Children.Add(PanelKit.Header("Noise Aware", out title, new KeyValuePair<string, Action>("Reset to defaults", Reset)));

            // Where the samples go
            StackPanel where = new StackPanel();
            TextBlock whereLabel = new TextBlock();
            whereLabel.Text = "Where the samples go";
            whereLabel.Foreground = DockTheme.TextDim;
            whereLabel.Margin = new Thickness(0, 0, 0, 2);
            where.Children.Add(whereLabel);
            bar = new Grid();
            bar.Height = 8;
            bar.Margin = new Thickness(0, 4, 0, 2);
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
            // (ClipToBounds clips to the rectangle, so the rounded corners are a clip of their own)
            bar.SizeChanged += (object sender, SizeChangedEventArgs e) => bar.Clip = new RectangleGeometry(new Rect(0, 0, bar.ActualWidth, bar.ActualHeight), 2, 2);
            where.Children.Add(bar);
            TextBlock barCaption = PanelKit.Caption("variance, noise, tail, fireflies, your mask");
            where.Children.Add(barCaption);
            column.Children.Add(PanelKit.Section(where, null, false));

            // The stages of the mixture
            StackPanel stages = new StackPanel();
            stages.Children.Add(Stage(out varianceEye, out varianceSlider, "Variance", 50));
            stages.Children.Add(Stage(out flatEye, out flatSlider, "Noise", 20));
            stages.Children.Add(Stage(out tailEye, out tailSlider, "Tail", 30));
            column.Children.Add(PanelKit.Section(stages, null, false));

            // The fireflies
            StackPanel fireflies = new StackPanel();
            TextBlock boostValue = new TextBlock();
            fireflyBoost = ThemedSlider.Create(0, 100, 0);
            boostValue.Text = "0";
            fireflyBoost.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                boostValue.Text = Math.Round(fireflyBoost.Value).ToString();
                ShowShares();
                Raise(FireflyChanged);
            };
            fireflies.Children.Add(PanelKit.SliderRow(Icon(PanelKit.FlameIcon), "Fireflies", 84, fireflyBoost, boostValue, true));
            TextBlock fireflyCaption = PanelKit.Caption("Share of the samples that goes to the pixels with fireflies, before the others are mixed in");
            fireflyCaption.Margin = new Thickness(20, 0, 0, 4);
            fireflies.Children.Add(fireflyCaption);
            grow = PanelKit.Check("Grow the firefly areas by", true);
            grow.Margin = new Thickness(20, 3, 0, 3);
            grow.Checked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            grow.Unchecked += (object sender, RoutedEventArgs e) => Raise(FireflyChanged);
            fireflies.Children.Add(grow);
            TextBlock growValue = new TextBlock();
            growSlider = ThemedSlider.Create(1, 8, 2);
            growValue.Text = "2 px";
            growSlider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                growValue.Text = Math.Round(growSlider.Value) + " px";
                Raise(FireflyChanged);
            };
            Grid growRow = PanelKit.SliderRow(null, "", 60, growSlider, growValue, false);
            growRow.Margin = new Thickness(20, 0, 0, 0);
            fireflies.Children.Add(growRow);
            column.Children.Add(PanelKit.Section(fireflies, PanelKit.Tint, false));

            // Your mask
            StackPanel mask = new StackPanel();
            TextBlock blendValue = new TextBlock();
            blend = ThemedSlider.Create(0, 100, 50);
            blendValue.Text = "50";
            blend.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                blendValue.Text = Math.Round(blend.Value).ToString();
                ShowShares();
                Raise(BlendChanged);
            };
            mask.Children.Add(PanelKit.SliderRow(Icon(PanelKit.BrushIcon), "Your mask", 84, blend, blendValue, false));
            TextBlock maskCaption = PanelKit.Caption("0 keeps the flat importance everywhere, 100 follows the mask only");
            maskCaption.Margin = new Thickness(20, 2, 0, 0);
            mask.Children.Add(maskCaption);
            column.Children.Add(PanelKit.Section(mask, null, false));

            // What is shown
            StackPanel view = new StackPanel();
            layers = PanelKit.Check("Show the importance layers in the Layers panel", true);
            layers.Checked += (object sender, RoutedEventArgs e) => Raise(LayersChanged);
            layers.Unchecked += (object sender, RoutedEventArgs e) => Raise(LayersChanged);
            view.Children.Add(layers);
            overlay = PanelKit.Check("Show the mask over the film", true);
            overlay.Checked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            overlay.Unchecked += (object sender, RoutedEventArgs e) => Raise(OverlayChanged);
            view.Children.Add(overlay);
            column.Children.Add(PanelKit.Section(view, null, true));

            PanelKit.Style(this);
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

        // The shares of the pilot (Noise), the noise (Variance) and the tail stages in the mixture: what the sliders say, and 0 for a stage that the eye
        // has taken out (they do not add up to one: the render does that)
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

        // Whether the importance layers are listed in the Layers panel
        public bool ShowsLayers { get { return layers.IsChecked == true; } }

        public event EventHandler FireflyChanged, BlendChanged, OverlayChanged, LayersChanged;

        // NoiseAwarePanel Private Methods
        // The icon of a row: 14 pixels wide, dim
        private static UIElement Icon(string path)
        {
            FrameworkElement icon = PanelKit.Glyph(path, 13, DockTheme.TextDim);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            return icon;
        }

        // A stage of the mixture: an eye that puts it in or takes it out, its name, a slider and its value
        private UIElement Stage(out EyeToggle eye, out Slider slider, string name, double value)
        {
            EyeToggle toggle = new EyeToggle();
            toggle.Changed += (object sender, EventArgs e) =>
            {
                ShowShares();
                Raise(FireflyChanged);
            };
            TextBlock number = new TextBlock();
            number.Text = Math.Round(value).ToString();
            Slider bar = ThemedSlider.Create(0, 100, value);
            bar.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = Math.Round(bar.Value).ToString();
                ShowShares();
                Raise(FireflyChanged);
            };
            Grid row = PanelKit.SliderRow(toggle, name, 84, bar, number, false);
            eye = toggle;
            slider = bar;
            return row;
        }

        // The sliders and the eyes are what they were made as
        private void Reset()
        {
            varianceSlider.Value = 50;
            flatSlider.Value = 20;
            tailSlider.Value = 30;
            varianceEye.IsOn = true;
            flatEye.IsOn = true;
            tailEye.IsOn = true;
            fireflyBoost.Value = 0;
            grow.IsChecked = true;
            growSlider.Value = 2;
            blend.Value = 50;
            ShowShares();
            Raise(FireflyChanged);
        }

        // The widths of the parts of the bar: the mask is its share of the importance, the fireflies take what their slider says of the rest, and the
        // stages share what is left as their sliders say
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
        private readonly CheckBox grow, overlay, layers;
    }

    // EyeToggle Definition: the eye of a stage of the mixture, an icon of 13 pixels in 14 that is crossed out and fainter while the stage is out
    public sealed class EyeToggle : Border
    {
        public EyeToggle()
        {
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            Width = 14;
            HorizontalAlignment = HorizontalAlignment.Left;
            Grid grid = new Grid();
            icon = PanelKit.Glyph(PanelKit.EyeIcon, 13, DockTheme.TextDim);
            slash = new System.Windows.Shapes.Line();
            slash.X1 = 1.5;
            slash.Y1 = 11.5;
            slash.X2 = 11.5;
            slash.Y2 = 1.5;
            slash.Stroke = DockTheme.TextDim;
            slash.StrokeThickness = 1.2;
            slash.StrokeStartLineCap = PenLineCap.Round;
            slash.StrokeEndLineCap = PenLineCap.Round;
            slash.Width = 13;
            slash.Height = 13;
            slash.HorizontalAlignment = HorizontalAlignment.Center;
            slash.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);
            grid.Children.Add(slash);
            Child = grid;
            MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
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
                ToolTip = on ? OnTip : OffTip;
            }
        }

        // What the tooltip says (the eyes of the stages of the mixture, by default)
        public string OnTip
        {
            get { return onTip; }
            set
            {
                onTip = value;
                IsOn = on;
            }
        }

        public string OffTip
        {
            get { return offTip; }
            set
            {
                offTip = value;
                IsOn = on;
            }
        }

        public event EventHandler Changed;

        private string onTip = "In the mixture (click to take it out)", offTip = "Out of the mixture (click to put it back)";
        private bool on;
        private readonly FrameworkElement icon;
        private readonly System.Windows.Shapes.Line slash;
    }
}

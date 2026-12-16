// (not in pbrt-v4) magiview2/LightMixView.cs
//
// The Light mix page: each light group of the render as a card (visibility, solo, scale, temperature, tint), the image with a Before | After
// switch, the picture of what each group adds, the bar of the shares, and presets. A change is written to the light layers of the render,
// which the film applies to the image without rendering again.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using magiview;

namespace magiview2
{
    // LightMixView Definition
    public sealed class LightMixView : ViewBase
    {
        private readonly Viewport surface = new Viewport();
        private readonly StackPanel cards = new StackPanel();
        private readonly WrapPanel contributions = new WrapPanel();
        private readonly ContributionBar bar = new ContributionBar();
        private readonly StackPanel shares = new StackPanel();
        private readonly HistogramView histogram = new HistogramView();
        private readonly Segmented beforeAfter;
        private readonly Color[] palette = new Color[]
        {
            Color.FromRgb(0x60, 0xcd, 0xff), Color.FromRgb(0xff, 0xb9, 0x00), Color.FromRgb(0x6c, 0xcb, 0x5f), Color.FromRgb(0xe7, 0x48, 0x56),
            Color.FromRgb(0xc2, 0x9d, 0xff), Color.FromRgb(0x00, 0xcc, 0xbb)
        };
        private RenderDocument attached;
        private string cardKey = "";
        private List<float[]> savedMix;
        private int tickCount;

        public LightMixView(MainWindow owner) : base(owner)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(328) });
            Border left = new Border();
            left.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            left.BorderBrush = Theme.Stroke;
            left.BorderThickness = new Thickness(0, 0, 1, 0);
            StackPanel leftStack = new StackPanel();
            leftStack.Margin = new Thickness(12);
            cards.Margin = new Thickness(0, 10, 0, 0);
            leftStack.Children.Add(cards);
            left.Child = Ui.Scroll(leftStack);
            Children.Add(left);
            Grid middle = new Grid();
            middle.Children.Add(surface);
            beforeAfter = new Segmented(new string[] { "Before", "After" }, 1);
            beforeAfter.HorizontalAlignment = HorizontalAlignment.Center;
            beforeAfter.VerticalAlignment = VerticalAlignment.Top;
            beforeAfter.Margin = new Thickness(0, 10, 0, 0);
            beforeAfter.SelectionChanged += (object sender, EventArgs e) => ApplyBeforeAfter();
            middle.Children.Add(beforeAfter);
            Grid.SetColumn(middle, 1);
            Children.Add(middle);
            Border right = new Border();
            right.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            right.BorderBrush = Theme.Stroke;
            right.BorderThickness = new Thickness(1, 0, 0, 0);
            StackPanel rightStack = new StackPanel();
            rightStack.Margin = new Thickness(12);
            StackPanel contribution = new StackPanel();
            contribution.Children.Add(Ui.CardTitle("Contribution"));
            contribution.Children.Add(contributions);
            bar.Margin = new Thickness(0, 6, 0, 6);
            contribution.Children.Add(bar);
            contribution.Children.Add(shares);
            rightStack.Children.Add(Section(contribution));
            StackPanel histogramBox = new StackPanel();
            histogramBox.Children.Add(Ui.CardTitle("Histogram"));
            histogramBox.Children.Add(histogram);
            rightStack.Children.Add(Section(histogramBox));
            StackPanel presets = new StackPanel();
            presets.Children.Add(Ui.CardTitle("Presets"));
            StackPanel presetRow = Ui.Horizontal();
            FluentButton reset = new FluentButton("", "Reset", ButtonStyle.Standard, 30);
            reset.Click += (object sender, EventArgs e) => Reset();
            FluentButton equalise = new FluentButton("", "Equalise", ButtonStyle.Standard, 30);
            equalise.Margin = new Thickness(6, 0, 0, 0);
            equalise.Click += (object sender, EventArgs e) => Equalise();
            presetRow.Children.Add(reset);
            presetRow.Children.Add(equalise);
            presets.Children.Add(presetRow);
            rightStack.Children.Add(Section(presets));
            right.Child = Ui.Scroll(rightStack);
            Grid.SetColumn(right, 2);
            Children.Add(right);
            Panes = PaneLayout.FromColumns(this, "lightmix", "Light groups", "Contribution");
        }

        public override Viewport ActiveViewport
        {
            get { return surface; }
        }

        public override void Shown()
        {
            cardKey = "";
            beforeAfter.SelectedIndex = 1;
            savedMix = null;
            Refresh();
        }

        public override void DocumentChanged()
        {
            if (Owner.Document != attached)
            {
                attached = Owner.Document;
                cardKey = "";
                savedMix = null;
                beforeAfter.SelectedIndex = 1;
            }
            Refresh();
        }

        public override void ImageChanged()
        {
            if (Owner.Pipeline.Bitmap != null)
            {
                surface.SetPicture(Owner.Pipeline.Bitmap);
                histogram.SetPixels(Owner.Pipeline.Pixels, Owner.Pipeline.Width, Owner.Pipeline.Height);
            }
            RefreshContributions();
        }

        public override void Tick()
        {
            ++tickCount;
            if (tickCount % 10 == 0)
            {
                Refresh();
            }
        }

        private pbrt.LightLayers Layers
        {
            get { return Owner.Document != null && Owner.Document.Tab != null ? Owner.Document.Tab.Layers : null; }
        }

        private void Refresh()
        {
            pbrt.LightLayers layers = Layers;
            string key = "";
            if (layers != null)
            {
                for (int i = 0; i < layers.Count; ++i)
                {
                    key += layers[i].name + layers[i].lights + "|";
                }
            }
            if (key == cardKey)
            {
                return;
            }
            cardKey = key;
            BuildCards();
        }

        private void BuildCards()
        {
            cards.Children.Clear();
            pbrt.LightLayers layers = Layers;
            if (layers == null || layers.Count == 0)
            {
                cards.Children.Add(Ui.Text("The light groups appear once the render has started.", Theme.TextSize, Theme.TextTertiary));
                return;
            }
            for (int i = 0; i < layers.Count; ++i)
            {
                pbrt.LightLayer layer = layers[i];
                if (layer.lights == 0)
                {
                    continue;
                }
                cards.Children.Add(GroupCard(layer, i));
            }
            AddExposure();
        }

        private UIElement GroupCard(pbrt.LightLayer layer, int index)
        {
            StackPanel card = new StackPanel();
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FluentButton eye = new FluentButton(layer.enabled ? "" : "", null, ButtonStyle.Quiet, 26);
            eye.Click += (object sender, EventArgs e) => { layer.enabled = !layer.enabled; Changed(); eye.Icon = layer.enabled ? "" : ""; };
            head.Children.Add(eye);
            Border dot = new Border();
            dot.Width = 10;
            dot.Height = 10;
            dot.CornerRadius = new CornerRadius(5);
            dot.Background = new SolidColorBrush(palette[index % palette.Length]);
            Grid.SetColumn(dot, 1);
            head.Children.Add(dot);
            TextBlock name = Ui.Text(layer.name.Length > 0 ? layer.name : "lights", Theme.TitleSize, Theme.Text, FontWeights.SemiBold);
            name.Margin = new Thickness(8, 0, 0, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 2);
            head.Children.Add(name);
            FluentButton solo = new FluentButton(null, "Solo", ButtonStyle.Standard, 24);
            solo.Click += (object sender, EventArgs e) => Solo(layer);
            Grid.SetColumn(solo, 3);
            head.Children.Add(solo);
            card.Children.Add(head);
            card.Children.Add(Slider("Scale", 0, 4, layer.scale, "F2", (double value) => layer.scale = (float)value));
            card.Children.Add(Slider("Temperature (K, 0 = none)", 0, 12000, layer.temperature, "F0", (double value) => layer.temperature = (float)Math.Round(value / 100) * 100));
            card.Children.Add(Slider("Tint red", 0, 2, layer.tint.r, "F2", (double value) => layer.tint = new pbrt.RGB((float)value, layer.tint.g, layer.tint.b), Brushes.IndianRed));
            card.Children.Add(Slider("Tint green", 0, 2, layer.tint.g, "F2", (double value) => layer.tint = new pbrt.RGB(layer.tint.r, (float)value, layer.tint.b), Brushes.MediumSeaGreen));
            card.Children.Add(Slider("Tint blue", 0, 2, layer.tint.b, "F2", (double value) => layer.tint = new pbrt.RGB(layer.tint.r, layer.tint.g, (float)value), Brushes.CornflowerBlue));
            Border border = Ui.Card(card, 12);
            border.Margin = new Thickness(0, 0, 0, 8);
            return border;
        }

        private UIElement Slider(string name, double minimum, double maximum, double value, string format, Action<double> set, Brush track = null)
        {
            FluentSlider slider = new FluentSlider(minimum, maximum, value);
            if (track != null)
            {
                slider.TrackBrush = track;
            }
            TextBlock text = Ui.Text(Ui.Number(value, format), Theme.SmallSize, Theme.TextSecondary);
            slider.ValueChanged += (object sender, EventArgs e) =>
            {
                set(slider.Value);
                text.Text = Ui.Number(slider.Value, format);
            };
            slider.Released += (object sender, EventArgs e) => Changed();
            return Ui.SliderRow(name, slider, text);
        }

        private void AddExposure()
        {
            FluentSlider exposure = new FluentSlider(-6, 6, Owner.Pipeline.ExposureStops);
            TextBlock text = Ui.Text("EV " + Ui.Number(Owner.Pipeline.ExposureStops, "+0.0;-0.0;0.0"), Theme.SmallSize, Theme.TextSecondary);
            exposure.ValueChanged += (object sender, EventArgs e) =>
            {
                Owner.Pipeline.ExposureStops = Math.Round(exposure.Value * 10) / 10;
                text.Text = "EV " + Ui.Number(Owner.Pipeline.ExposureStops, "+0.0;-0.0;0.0");
            };
            exposure.Released += (object sender, EventArgs e) => Owner.RefreshImage();
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Global exposure"));
            card.Children.Add(Ui.SliderRow("Exposure", exposure, text));
            cards.Children.Add(Ui.Card(card, 12));
        }

        // The settings were changed: the render process applies them to the image
        private void Changed()
        {
            if (Owner.Document != null && Owner.Document.Tab != null)
            {
                Owner.Document.Tab.LayersChanged();
            }
        }

        private void Solo(pbrt.LightLayer chosen)
        {
            pbrt.LightLayers layers = Layers;
            if (layers == null)
            {
                return;
            }
            for (int i = 0; i < layers.Count; ++i)
            {
                layers[i].enabled = layers[i] == chosen;
            }
            Changed();
            cardKey = "";
            Refresh();
        }

        private void Reset()
        {
            pbrt.LightLayers layers = Layers;
            if (layers == null)
            {
                return;
            }
            for (int i = 0; i < layers.Count; ++i)
            {
                layers[i].enabled = true;
                layers[i].scale = 1;
                layers[i].temperature = 0;
                layers[i].tint = new pbrt.RGB(1, 1, 1);
            }
            Changed();
            cardKey = "";
            Refresh();
        }

        // Each group is scaled so that all of them add as much as the mean of the groups does
        private void Equalise()
        {
            pbrt.LightLayers layers = Layers;
            if (layers == null || contributionMeans.Count == 0)
            {
                return;
            }
            double total = 0;
            int counted = 0;
            foreach (KeyValuePair<string, double> mean in contributionMeans)
            {
                total += mean.Value;
                ++counted;
            }
            double target = total / Math.Max(1, counted);
            for (int i = 0; i < layers.Count; ++i)
            {
                double current;
                if (contributionMeans.TryGetValue(layers[i].name, out current) && current > 1e-9 && layers[i].scale > 1e-6)
                {
                    layers[i].scale = (float)Math.Max(0, Math.Min(4, layers[i].scale * target / current));
                }
            }
            Changed();
            cardKey = "";
            Refresh();
        }

        // Before: every group as the scene made it; After: the mix of the cards
        private void ApplyBeforeAfter()
        {
            pbrt.LightLayers layers = Layers;
            if (layers == null)
            {
                return;
            }
            if (beforeAfter.SelectedIndex == 0)
            {
                savedMix = new List<float[]>();
                for (int i = 0; i < layers.Count; ++i)
                {
                    pbrt.LightLayer layer = layers[i];
                    savedMix.Add(new float[] { layer.enabled ? 1 : 0, layer.scale, layer.temperature, layer.tint.r, layer.tint.g, layer.tint.b });
                    layer.enabled = true;
                    layer.scale = 1;
                    layer.temperature = 0;
                    layer.tint = new pbrt.RGB(1, 1, 1);
                }
            }
            else if (savedMix != null)
            {
                for (int i = 0; i < layers.Count && i < savedMix.Count; ++i)
                {
                    pbrt.LightLayer layer = layers[i];
                    float[] saved = savedMix[i];
                    layer.enabled = saved[0] > 0;
                    layer.scale = saved[1];
                    layer.temperature = saved[2];
                    layer.tint = new pbrt.RGB(saved[3], saved[4], saved[5]);
                }
                savedMix = null;
            }
            Changed();
        }

        private readonly Dictionary<string, double> contributionMeans = new Dictionary<string, double>();

        private void RefreshContributions()
        {
            RenderDocument document = Owner.Document;
            pbrt.LightLayers layers = Layers;
            contributions.Children.Clear();
            shares.Children.Clear();
            bar.Parts.Clear();
            bar.Colours.Clear();
            contributionMeans.Clear();
            if (document == null || layers == null || layers.Count < 2)
            {
                bar.InvalidateVisual();
                return;
            }
            double total = 0;
            List<KeyValuePair<string, double>> parts = new List<KeyValuePair<string, double>>();
            for (int i = 0; i < layers.Count; ++i)
            {
                ChannelGroup group = Owner.Pipeline.Find(layers[i].name);
                if (group == null)
                {
                    continue;
                }
                int width, height;
                byte[] small = Owner.Pipeline.Thumbnail(document, group, 120, out width, out height);
                if (small == null)
                {
                    continue;
                }
                double sum = 0;
                for (int p = 0; p < width * height; ++p)
                {
                    sum += 0.0722 * small[4 * p] + 0.7152 * small[4 * p + 1] + 0.2126 * small[4 * p + 2];
                }
                double mean = sum / Math.Max(1, width * height) / 255;
                contributionMeans[layers[i].name] = mean;
                parts.Add(new KeyValuePair<string, double>(layers[i].name, mean));
                total += mean;
                System.Windows.Controls.Image picture = new System.Windows.Controls.Image();
                System.Windows.Media.Imaging.WriteableBitmap bitmap = new System.Windows.Media.Imaging.WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                bitmap.WritePixels(new Int32Rect(0, 0, width, height), small, 4 * width, 0);
                picture.Source = bitmap;
                picture.Width = 130;
                picture.Height = 130.0 * height / Math.Max(1, width);
                StackPanel tile = new StackPanel();
                tile.Margin = new Thickness(0, 0, 8, 8);
                tile.Children.Add(picture);
                tile.Children.Add(Ui.Text(layers[i].name, Theme.SmallSize, Theme.TextSecondary));
                contributions.Children.Add(tile);
            }
            for (int i = 0; i < parts.Count; ++i)
            {
                bar.Parts.Add(parts[i]);
                bar.Colours.Add(palette[i % palette.Length]);
                StackPanel line = Ui.Horizontal();
                line.Children.Add(Ui.Text(parts[i].Key + "  ", Theme.SmallSize, Theme.TextSecondary));
                line.Children.Add(Ui.Text(Ui.Number(total > 0 ? 100 * parts[i].Value / total : 0, "F1") + " %", Theme.SmallSize, Theme.Text));
                shares.Children.Add(line);
            }
            bar.InvalidateVisual();
        }

        private static UIElement Section(UIElement content)
        {
            Border card = Ui.Card(content, 12);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }
    }
}

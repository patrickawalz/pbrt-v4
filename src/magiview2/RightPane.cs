// (not in pbrt-v4) magiview2/RightPane.cs
//
// The pane at the right of the Render page: the light groups (visibility, scale, tint), the layers of the image to choose what is shown,
// the histogram of the picture, the polarisation at the probe, and the navigator.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using magiview;

namespace magiview2
{
    // RightPane Definition
    public sealed class RightPane : Border
    {
        private readonly MainWindow window;
        private readonly Viewport surface;
        private readonly StackPanel stack = new StackPanel();
        private readonly StackPanel lightBox = new StackPanel();
        private readonly StackPanel layerBox = new StackPanel();
        private readonly HistogramView histogram = new HistogramView();
        private readonly PolarisationEllipse ellipse = new PolarisationEllipse();
        private readonly TextBlock polarisationWords = Ui.Text("", Theme.SmallSize, Theme.TextSecondary);
        private readonly Navigator navigator = new Navigator();
        private string layerKey = "";
        private string lightKey = "";

        public RightPane(MainWindow window, Viewport surface)
        {
            this.window = window;
            this.surface = surface;
            stack.Margin = new Thickness(12);
            stack.Children.Add(Section("Layers", layerBox, true));
            stack.Children.Add(Section("Light groups", lightBox, true));
            stack.Children.Add(Section("Histogram", histogram, false));
            StackPanel polarisation = Ui.Horizontal();
            polarisation.Children.Add(ellipse);
            polarisationWords.Margin = new Thickness(12, 0, 0, 0);
            polarisationWords.VerticalAlignment = VerticalAlignment.Center;
            polarisationWords.FontFamily = Theme.Mono;
            polarisation.Children.Add(polarisationWords);
            stack.Children.Add(Section("Polarisation at cursor", polarisation, false));
            navigator.Target = surface;
            stack.Children.Add(Section("Navigator", navigator, false));
            Child = Ui.Scroll(stack);
            surface.ViewChanged += (object sender, EventArgs e) => navigator.InvalidateVisual();
        }

        public void Refresh()
        {
            RenderDocument document = window.Document;
            ImagePipeline pipeline = window.Pipeline;
            RefreshLights(document);
            RefreshLayers(document, pipeline);
            if (pipeline.Pixels != null && pipeline.Width > 0)
            {
                histogram.SetPixels(pipeline.Pixels, pipeline.Width, pipeline.Height);
            }
            navigator.Picture = pipeline.Bitmap;
            navigator.InvalidateVisual();
        }

        public void ShowProbe(ProbeValues values)
        {
            if (values == null || !values.HasStokes)
            {
                ellipse.Set(0, 0, 0, 0, false);
                polarisationWords.Text = values == null ? "Use the Probe tool\nto read a pixel" : "No Stokes channels\nin this image";
                return;
            }
            ellipse.Set(values.S0, values.S1, values.S2, values.S3, true);
            polarisationWords.Text = "S0 " + Ui.Number(values.S0, "G4") + "\nS1 " + Ui.Number(values.S1, "G4") + "\nS2 " + Ui.Number(values.S2, "G4") + "\nS3 " + Ui.Number(values.S3, "G4")
                + "\nDoP " + Ui.Number(values.Dop * 100, "F1") + " %\nAoLP " + Ui.Number(values.Aolp, "F1") + "°";
        }

        private void RefreshLights(RenderDocument document)
        {
            pbrt.LightLayers layers = document != null && document.Tab != null ? document.Tab.Layers : null;
            string key = "";
            if (layers != null)
            {
                for (int i = 0; i < layers.Count; ++i)
                {
                    key += layers[i].name + layers[i].enabled + layers[i].scale + layers[i].lights + "|";
                }
            }
            if (key == lightKey)
            {
                return;
            }
            lightKey = key;
            lightBox.Children.Clear();
            if (layers == null || layers.Count < 2)
            {
                lightBox.Children.Add(Ui.Text(layers == null || layers.Count == 0 ? "None until the render starts" : "One light group", Theme.SmallSize, Theme.TextTertiary));
                return;
            }
            for (int i = 0; i < layers.Count; ++i)
            {
                pbrt.LightLayer layer = layers[i];
                if (layer.lights == 0)
                {
                    continue;
                }
                Grid row = new Grid();
                row.Margin = new Thickness(0, 3, 0, 3);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                FluentButton eye = new FluentButton(layer.enabled ? "" : "", null, ButtonStyle.Quiet, 26);
                eye.Click += (object sender, EventArgs e) =>
                {
                    layer.enabled = !layer.enabled;
                    document.Tab.LayersChanged();
                    lightKey = "";
                    Refresh();
                };
                row.Children.Add(eye);
                Border swatch = new Border();
                swatch.Width = 12;
                swatch.Height = 12;
                swatch.CornerRadius = new CornerRadius(6);
                swatch.Background = new SolidColorBrush(Color.FromRgb(Byte(layer.tint.r), Byte(layer.tint.g), Byte(layer.tint.b)));
                Grid.SetColumn(swatch, 1);
                row.Children.Add(swatch);
                TextBlock name = Ui.Text(layer.name, Theme.TextSize, layer.enabled ? Theme.Text : Theme.TextTertiary);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(name, 2);
                row.Children.Add(name);
                FluentSlider scale = new FluentSlider(0, 4, layer.scale);
                scale.ValueChanged += (object sender, EventArgs e) => { layer.scale = (float)scale.Value; document.Tab.LayersChanged(); };
                Grid.SetColumn(scale, 3);
                row.Children.Add(scale);
                if (layer.temperature != 0)
                {
                    Border kelvin = Ui.Chip(Ui.Number(layer.temperature, "F0") + " K", Theme.TextSecondary, Theme.CardRaised);
                    Grid.SetColumn(kelvin, 4);
                    row.Children.Add(kelvin);
                }
                lightBox.Children.Add(row);
            }
        }

        private void RefreshLayers(RenderDocument document, ImagePipeline pipeline)
        {
            string key = pipeline.ShownGroup + "/" + pipeline.ShownComponent + "/";
            foreach (ChannelGroup group in pipeline.Groups)
            {
                key += group.Name + ",";
            }
            if (key == layerKey)
            {
                return;
            }
            layerKey = key;
            layerBox.Children.Clear();
            foreach (ChannelLayer layer in pipeline.Layers)
            {
                foreach (ChannelGroup group in layer.Groups)
                {
                    ChannelGroup captured = group;
                    bool shown = pipeline.ShownGroup == group.Name;
                    string title = layer.Groups.Count > 1 ? layer.Title + " · " + ChannelModel.TitleInLayer(group) : (group.IsComposite ? "Beauty (RGB)" : group.Title);
                    FluentButton item = new FluentButton(null, title, ButtonStyle.Quiet, 28);
                    item.Selected = shown;
                    item.HorizontalAlignment = HorizontalAlignment.Stretch;
                    item.Click += (object sender, EventArgs e) =>
                    {
                        pipeline.ShownGroup = captured.Name;
                        pipeline.ShownComponent = -1;
                        window.RefreshImage();
                    };
                    layerBox.Children.Add(item);
                }
            }
        }

        private static byte Byte(float value)
        {
            return (byte)Math.Max(0, Math.Min(255, Math.Round(255 * Math.Pow(Math.Max(0, Math.Min(1, value)), 1 / 2.2))));
        }

        // A card with a title that folds it away (a click on the title line), and keeps whether it is folded
        private static UIElement Section(string title, UIElement content, bool defaultOpen)
        {
            string key = "render.section." + title.ToLowerInvariant().Replace(' ', '-');
            bool open = LayoutStore.Get(key, defaultOpen, 1).Open;
            StackPanel panel = new StackPanel();
            Grid header = Ui.CardTitle(title);
            header.Margin = new Thickness(0);
            header.Cursor = System.Windows.Input.Cursors.Hand;
            header.Background = Theme.Transparent;
            TextBlock chevron = Ui.Icon(open ? "\uE70D" : "\uE76C", 10, Theme.TextTertiary);
            chevron.Margin = new Thickness(0, 0, 4, 0);
            Grid.SetColumn(chevron, 1);
            header.Children.Add(chevron);
            content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            FrameworkElement body = content as FrameworkElement;
            if (body != null)
            {
                body.Margin = new Thickness(0, 8, 0, 0);
            }
            header.MouseLeftButtonUp += (object sender, System.Windows.Input.MouseButtonEventArgs e) =>
            {
                open = !open;
                content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Text = open ? "\uE70D" : "\uE76C";
                LayoutStore.Set(key, open, 1);
                LayoutStore.Save();
            };
            panel.Children.Add(header);
            panel.Children.Add(content);
            Border card = Ui.Card(panel, 12);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }
    }
}

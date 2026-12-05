// (not in pbrt-v4) magiview/LightGroupsPanel.cs
//
// The Light groups panel: a section for each light group (layer) of the scene with its small picture, whether it is shown, and its
// scale, colour temperature and tint. A change is written to the group (a LightLayer, which the film reads when it makes an
// image) and raises Changed, for the window to ask for a new image. The buttons of a section solo the group (every other one is
// turned off; again, and they are turned on) and put its settings back.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using controls;
using pbrt;

namespace magiview
{
    // LightGroupsPanel Definition
    public sealed class LightGroupsPanel : ScrollViewer
    {
        // LightGroupsPanel Public Methods
        public LightGroupsPanel()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Background = DockTheme.Panel;
            panel = new StackPanel();
            panel.Margin = new Thickness(8);
            Content = panel;
            empty = new TextBlock();
            empty.Text = "No scene.";
            empty.Foreground = DockTheme.TextDim;
            panel.Children.Add(empty);
        }

        // Raised when a setting of a group has changed
        public event EventHandler Changed;

        public int Count
        {
            get { return sections.Count; }
        }

        // The sections of the groups of the scene (made again if the groups are not those that there are sections of)
        public void SetLayers(LightLayers layers)
        {
            bool same = layers.Count == sections.Count;
            for (int i = 0; same && i < layers.Count; ++i)
            {
                same = sections[i].layer == layers[i];
            }
            if (same)
            {
                return;
            }
            panel.Children.Clear();
            sections.Clear();
            for (int i = 0; i < layers.Count; ++i)
            {
                panel.Children.Add(MakeSection(layers, i));
            }
            if (layers.Count == 0)
            {
                panel.Children.Add(empty);
            }
        }

        // The small picture of a group (B, G, R, 255 for each pixel)
        public void SetThumbnail(int index, int width, int height, byte[] bgra)
        {
            if (index < 0 || index >= sections.Count)
            {
                return;
            }
            Section section = sections[index];
            if (section.bitmap == null || section.bitmap.PixelWidth != width || section.bitmap.PixelHeight != height)
            {
                section.bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                section.picture.Source = section.bitmap;
            }
            section.bitmap.WritePixels(new Int32Rect(0, 0, width, height), bgra, 4 * width, 0);
        }

        // LightGroupsPanel Private Methods

        private UIElement MakeSection(LightLayers layers, int index)
        {
            LightLayer layer = layers[index];
            Section section = new Section();
            section.layer = layer;
            sections.Add(section);
            // A card for each group, as a panel of its own: the name with its switch and buttons, the picture in the middle, the settings
            Border card = new Border();
            card.Background = DockTheme.Card;
            card.BorderBrush = DockTheme.CardLine;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(3);
            card.Margin = new Thickness(0, 0, 0, 8);
            card.Padding = new Thickness(8, 6, 8, 8);
            StackPanel box = new StackPanel();
            card.Child = box;
            // (a group that no light was made in, "default" when every light has a group of its own, has nothing to set)
            card.Visibility = layers.Count > 1 && layer.lights == 0 ? Visibility.Collapsed : Visibility.Visible;

            DockPanel title = new DockPanel();
            section.enabled = new CheckBox();
            section.enabled.Content = layer.name;
            section.enabled.IsChecked = layer.enabled;
            section.enabled.Foreground = DockTheme.Text;
            section.enabled.FontWeight = FontWeights.SemiBold;
            section.enabled.VerticalAlignment = VerticalAlignment.Center;
            section.enabled.Checked += (object sender, RoutedEventArgs e) => { layer.enabled = true; RaiseChanged(); };
            section.enabled.Unchecked += (object sender, RoutedEventArgs e) => { layer.enabled = false; RaiseChanged(); };
            IconButton reset = new IconButton("Reset", "Scale 1, no temperature, tint white", 22, true);
            reset.Width = 44;
            reset.Margin = new Thickness(2, 0, 0, 0);
            DockPanel.SetDock(reset, Dock.Right);
            IconButton solo = new IconButton("Solo", "Show this group alone; again, all of them", 22, true);
            solo.Width = 38;
            DockPanel.SetDock(solo, Dock.Right);
            title.Children.Add(reset);
            title.Children.Add(solo);
            title.Children.Add(section.enabled);
            box.Children.Add(title);

            // The picture of the group is the size of those of the channels (the width of the small picture that the window makes), in the
            // middle
            section.picture = new System.Windows.Controls.Image();
            section.picture.Width = 96;
            section.picture.Stretch = Stretch.Uniform;
            section.picture.HorizontalAlignment = HorizontalAlignment.Center;
            section.picture.Margin = new Thickness(0, 6, 0, 6);
            RenderOptions.SetBitmapScalingMode(section.picture, BitmapScalingMode.HighQuality);
            box.Children.Add(section.picture);

            section.scale = Slider("scale", 0, 8, layer.scale, (double value) => { layer.scale = (float)value; });
            section.temperature = Slider("temperature (K, 0: none)", 0, 12000, layer.temperature, (double value) =>
            {
                // (below 1000 K is none)
                layer.temperature = value < 1000 ? 0 : (float)value;
            });
            section.red = Slider("red", 0, 2, layer.tint.r, (double value) => { layer.tint = new RGB((float)value, layer.tint.g, layer.tint.b); });
            section.green = Slider("green", 0, 2, layer.tint.g, (double value) => { layer.tint = new RGB(layer.tint.r, (float)value, layer.tint.b); });
            section.blue = Slider("blue", 0, 2, layer.tint.b, (double value) => { layer.tint = new RGB(layer.tint.r, layer.tint.g, (float)value); });
            box.Children.Add(section.scale.row);
            box.Children.Add(section.temperature.row);
            box.Children.Add(section.red.row);
            box.Children.Add(section.green.row);
            box.Children.Add(section.blue.row);

            reset.Click += (object sender, EventArgs e) =>
            {
                layer.enabled = true;
                layer.scale = 1;
                layer.temperature = 0;
                layer.tint = new RGB(1, 1, 1);
                ShowSettings(section);
                RaiseChanged();
            };
            solo.Click += (object sender, EventArgs e) => { Solo(layers, section); };
            return card;
        }

        // This group alone, or, if it is that already, every group
        private void Solo(LightLayers layers, Section chosen)
        {
            bool alone = true;
            foreach (Section section in sections)
            {
                if (section.layer.enabled != (section == chosen))
                {
                    alone = false;
                }
            }
            foreach (Section section in sections)
            {
                section.layer.enabled = alone ? true : section == chosen;
                section.enabled.IsChecked = section.layer.enabled;
            }
            RaiseChanged();
        }

        // The controls of a section as the settings of its group are
        private void ShowSettings(Section section)
        {
            section.enabled.IsChecked = section.layer.enabled;
            section.scale.Set(section.layer.scale);
            section.temperature.Set(section.layer.temperature);
            section.red.Set(section.layer.tint.r);
            section.green.Set(section.layer.tint.g);
            section.blue.Set(section.layer.tint.b);
        }

        private void RaiseChanged()
        {
            if (Changed != null)
            {
                Changed(this, EventArgs.Empty);
            }
        }

        private SliderRow Slider(string name, double minimum, double maximum, double value, Action<double> set)
        {
            SliderRow result = new SliderRow();
            DockPanel line = new DockPanel();
            line.Margin = new Thickness(0, 2, 0, 0);
            TextBlock label = new TextBlock();
            label.Text = name;
            label.Width = 120;
            label.Foreground = DockTheme.TextDim;
            DockPanel.SetDock(label, Dock.Left);
            line.Children.Add(label);
            TextBlock number = new TextBlock();
            number.Text = value.ToString("G4", CultureInfo.InvariantCulture);
            number.Width = 46;
            number.TextAlignment = TextAlignment.Right;
            number.Foreground = DockTheme.Text;
            DockPanel.SetDock(number, Dock.Right);
            line.Children.Add(number);
            Slider slider = new Slider();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = e.NewValue.ToString("G4", CultureInfo.InvariantCulture);
                if (!result.setting)
                {
                    set(e.NewValue);
                    RaiseChanged();
                }
            };
            line.Children.Add(slider);
            result.row = line;
            result.slider = slider;
            return result;
        }

        // A slider with its line; Set changes it without it being a change of the group
        private sealed class SliderRow
        {
            public UIElement row;
            public Slider slider;
            public bool setting;

            public void Set(double value)
            {
                setting = true;
                slider.Value = value;
                setting = false;
            }
        }

        private sealed class Section
        {
            public LightLayer layer;
            public CheckBox enabled;
            public System.Windows.Controls.Image picture;
            public WriteableBitmap bitmap;
            public SliderRow scale, temperature, red, green, blue;
        }

        // LightGroupsPanel Private Members
        private readonly StackPanel panel;
        private readonly TextBlock empty;
        private readonly List<Section> sections = new List<Section>();
    }
}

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
            // (no scroll bar: the wheel scrolls)
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Background = Brushes.Transparent;
            panel = new StackPanel();
            Content = panel;
            // (blank until there are groups: the card of all the groups is shown with the first of them)
            combined = MakeCombined();
            combined.Visibility = Visibility.Collapsed;
            panel.Children.Add(combined);
        }

        // Raised when a setting of a group has changed
        public event EventHandler Changed;

        // Raised when a setting of the combined image has changed (the exposure, the temperature, the colours: the image is only shown
        // differently, it is not rendered again)
        public event EventHandler ViewChanged;

        // The exposure of the image, in stops
        public double Exposure
        {
            get { return exposure.Value; }
        }

        // What the colours of the image are multiplied by (the colours and the temperature of the combined image)
        public float[] Gain
        {
            get
            {
                float[] gain = new float[] { (float)combinedRed, (float)combinedGreen, (float)combinedBlue };
                if (combinedTemperature >= 1000)
                {
                    RGB colour = LightLayers.TemperatureColour((float)combinedTemperature, RGBColorSpace.sRGB);
                    gain[0] *= colour.r;
                    gain[1] *= colour.g;
                    gain[2] *= colour.b;
                }
                return gain;
            }
        }

        // The settings of the combined image (exposure in stops, temperature, red, green, blue): of the render that is shown, so a render
        // keeps its own when another is shown and shown again. A null (a render that has none yet) is the settings that the panel starts with
        public double[] ViewSettings
        {
            get { return new double[] { exposure.Value, temperatureSlider.Value, redSlider.Value, greenSlider.Value, blueSlider.Value }; }
            set
            {
                double[] settings = value ?? new double[] { 0, 0, 1, 1, 1 };
                settingView = true;
                try
                {
                    exposure.Value = settings[0];
                    temperatureSlider.Value = settings[1];
                    redSlider.Value = settings[2];
                    greenSlider.Value = settings[3];
                    blueSlider.Value = settings[4];
                }
                finally
                {
                    settingView = false;
                }
            }
        }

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
            // (the first child is the card of all the groups combined)
            while (panel.Children.Count > 1)
            {
                panel.Children.RemoveAt(1);
            }
            sections.Clear();
            for (int i = 0; i < layers.Count; ++i)
            {
                panel.Children.Add(MakeSection(layers, i));
            }
            combined.Visibility = layers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Blank again: no sections and no card of the groups combined (every render is closed)
        public void Clear()
        {
            while (panel.Children.Count > 1)
            {
                panel.Children.RemoveAt(1);
            }
            sections.Clear();
            combined.Visibility = Visibility.Collapsed;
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

        // The card of all the groups combined: the exposure of the image
        private UIElement MakeCombined()
        {
            Border card = new Border();
            // (no card: a flat section on the panel, with a line under it, as the rows of the Layers panel are)
            card.Background = Brushes.Transparent;
            card.BorderBrush = DockTheme.CardLine;
            card.BorderThickness = new Thickness(0, 0, 0, 1);
            card.Padding = new Thickness(6, 8, 6, 12);
            StackPanel box = new StackPanel();
            card.Child = box;
            DockPanel title = new DockPanel();
            IconButton reset = new IconButton("Reset", "Exposure 0", 22, true);
            reset.Width = 44;
            DockPanel.SetDock(reset, Dock.Right);
            title.Children.Add(reset);
            TextBlock name = new TextBlock();
            name.Text = "Global";
            name.FontWeight = FontWeights.SemiBold;
            name.Foreground = DockTheme.Text;
            name.VerticalAlignment = VerticalAlignment.Center;
            title.Children.Add(name);
            box.Children.Add(title);
            SliderRow exposureRow = Slider("exposure (EV)", -6, 6, 0, (double value) => { }, RaiseViewChanged, null, "G3");
            exposure = exposureRow.slider;
            SliderRow temperatureRow = Slider("temperature (K)", 0, 12000, 0, (double value) => { combinedTemperature = value < 1000 ? 0 : value; }, RaiseViewChanged, TemperatureBar(), "G4");
            SliderRow redRow = Slider("red", 0, 2, 1, (double value) => { combinedRed = value; }, RaiseViewChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(255, 0, 0)), "G4");
            SliderRow greenRow = Slider("green", 0, 2, 1, (double value) => { combinedGreen = value; }, RaiseViewChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(0, 255, 0)), "G4");
            SliderRow blueRow = Slider("blue", 0, 2, 1, (double value) => { combinedBlue = value; }, RaiseViewChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(0, 0, 255)), "G4");
            temperatureSlider = temperatureRow.slider;
            redSlider = redRow.slider;
            greenSlider = greenRow.slider;
            blueSlider = blueRow.slider;
            box.Children.Add(exposureRow.row);
            box.Children.Add(temperatureRow.row);
            box.Children.Add(redRow.row);
            box.Children.Add(greenRow.row);
            box.Children.Add(blueRow.row);
            reset.Click += (object sender, EventArgs e) =>
            {
                exposureRow.slider.Value = 0;
                temperatureRow.slider.Value = 0;
                redRow.slider.Value = 1;
                greenRow.slider.Value = 1;
                blueRow.slider.Value = 1;
            };
            return card;
        }

        private void RaiseViewChanged()
        {
            if (!settingView && ViewChanged != null)
            {
                ViewChanged(this, EventArgs.Empty);
            }
        }

        // The colours of a black body from cool (1000 K) to warm (12000 K) as the bar of a temperature; the start of the bar, where there is
        // none, is white
        private static Brush TemperatureBar()
        {
            const int stops = 12;
            Color[] colours = new Color[stops + 1];
            colours[0] = Colors.White;
            for (int i = 1; i <= stops; ++i)
            {
                RGB colour = LightLayers.TemperatureColour(1000 + (12000 - 1000) * (i - 1) / (float)(stops - 1), RGBColorSpace.sRGB);
                float largest = Math.Max(colour.r, Math.Max(colour.g, Math.Max(colour.b, 1e-6f)));
                colours[i] = Color.FromRgb(Encode(colour.r / largest), Encode(colour.g / largest), Encode(colour.b / largest));
            }
            // (the first stop is at 0 K, the second at 1000 K: the bar is evenly spread over 0 to 12000 K, so the stops are by temperature)
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = new Point(0, 0.5);
            brush.EndPoint = new Point(1, 0.5);
            brush.GradientStops.Add(new GradientStop(colours[0], 0));
            for (int i = 1; i <= stops; ++i)
            {
                brush.GradientStops.Add(new GradientStop(colours[i], (1000 + (12000 - 1000) * (i - 1) / (double)(stops - 1)) / 12000));
            }
            brush.Freeze();
            return brush;
        }

        private static byte Encode(float linear)
        {
            double v = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
            return (byte)Math.Max(0, Math.Min(255, Math.Round(255 * v)));
        }

        private UIElement MakeSection(LightLayers layers, int index)
        {
            LightLayer layer = layers[index];
            Section section = new Section();
            section.layer = layer;
            sections.Add(section);
            // A card for each group, as a panel of its own: the name with its switch and buttons, the picture in the middle, the settings
            Border card = new Border();
            // (no card: a flat section on the panel, with a line under it, as the rows of the Layers panel are)
            card.Background = Brushes.Transparent;
            card.BorderBrush = DockTheme.CardLine;
            card.BorderThickness = new Thickness(0, 0, 0, 1);
            card.Padding = new Thickness(6, 8, 6, 12);
            StackPanel box = new StackPanel();
            card.Child = box;
            // (a group that no light was made in, "default" when every light has a group of its own, has nothing to set)
            card.Visibility = layers.Count > 1 && layer.lights == 0 ? Visibility.Collapsed : Visibility.Visible;

            DockPanel title = new DockPanel();
            // The eye that shows the group or hides it (the one of the stages of the Noise Aware window), and its name
            EyeToggle eye = new EyeToggle();
            eye.OnTip = "Shown (click to hide this group)";
            eye.OffTip = "Hidden (click to show this group)";
            eye.IsOn = layer.enabled;
            eye.VerticalAlignment = VerticalAlignment.Center;
            eye.Margin = new Thickness(0, 0, 6, 0);
            eye.Changed += (object sender, EventArgs e) => { layer.enabled = eye.IsOn; RaiseChanged(); };
            section.enabled = eye;
            TextBlock groupName = new TextBlock();
            groupName.Text = ChannelModel.CamelCase(layer.name);
            groupName.Foreground = DockTheme.Text;
            groupName.FontWeight = FontWeights.Medium;
            groupName.VerticalAlignment = VerticalAlignment.Center;
            IconButton reset = new IconButton("Reset", "Scale 1, no temperature, tint white", 22, true);
            reset.Width = 44;
            reset.Margin = new Thickness(2, 0, 0, 0);
            DockPanel.SetDock(reset, Dock.Right);
            IconButton solo = new IconButton("Solo", "Show this group alone; again, all of them", 22, true);
            solo.Width = 38;
            DockPanel.SetDock(solo, Dock.Right);
            title.Children.Add(reset);
            title.Children.Add(solo);
            // The picture of the group at the left of its name, the size of those of the rows of the Layers panel
            section.picture = new System.Windows.Controls.Image();
            section.picture.Width = 56;
            section.picture.Height = 36;
            section.picture.Stretch = Stretch.Uniform;
            section.picture.Margin = new Thickness(0, 0, 8, 0);
            RenderOptions.SetBitmapScalingMode(section.picture, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(section.picture, Dock.Left);
            title.Children.Add(section.picture);
            DockPanel.SetDock(eye, Dock.Left);
            title.Children.Add(eye);
            title.Children.Add(groupName);
            title.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(title);

            section.scale = Slider("scale", 0, 8, layer.scale, (double value) => { layer.scale = (float)value; });
            section.temperature = Slider("temperature (K)", 0, 12000, layer.temperature, (double value) =>
            {
                // (below 1000 K is none)
                layer.temperature = value < 1000 ? 0 : (float)value;
            }, RaiseChanged, TemperatureBar(), "G4");
            section.red = Slider("red", 0, 2, layer.tint.r, (double value) => { layer.tint = new RGB((float)value, layer.tint.g, layer.tint.b); }, RaiseChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(255, 0, 0)), "G4");
            section.green = Slider("green", 0, 2, layer.tint.g, (double value) => { layer.tint = new RGB(layer.tint.r, (float)value, layer.tint.b); }, RaiseChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(0, 255, 0)), "G4");
            section.blue = Slider("blue", 0, 2, layer.tint.b, (double value) => { layer.tint = new RGB(layer.tint.r, layer.tint.g, (float)value); }, RaiseChanged, ColourSlider.Between(Colors.Black, Color.FromRgb(0, 0, 255)), "G4");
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
                section.enabled.IsOn = section.layer.enabled;
            }
            RaiseChanged();
        }

        // The controls of a section as the settings of its group are
        private void ShowSettings(Section section)
        {
            section.enabled.IsOn = section.layer.enabled;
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
            return Slider(name, minimum, maximum, value, set, RaiseChanged, null, "G4");
        }

        // The first letter of each word a capital ("temperature (K)" is "Temperature (K)")
        private static string Capitalised(string text)
        {
            char[] letters = text.ToCharArray();
            bool start = true;
            for (int i = 0; i < letters.Length; ++i)
            {
                if (letters[i] == ' ' || letters[i] == '(')
                {
                    start = true;
                }
                else
                {
                    if (start)
                    {
                        letters[i] = char.ToUpperInvariant(letters[i]);
                    }
                    start = false;
                }
            }
            return new string(letters);
        }

        private SliderRow Slider(string name, double minimum, double maximum, double value, Action<double> set, Action changed, Brush bar, string format)
        {
            SliderRow result = new SliderRow();
            DockPanel line = new DockPanel();
            line.Margin = new Thickness(0, 4, 0, 0);
            TextBlock label = new TextBlock();
            label.Text = Capitalised(name);
            label.Width = 120;
            label.TextTrimming = TextTrimming.None;
            if (name == "temperature (K)")
            {
                label.ToolTip = "Colour temperature of a black body (below 1000 K: none)";
            }
            label.Foreground = DockTheme.TextDim;
            DockPanel.SetDock(label, Dock.Left);
            line.Children.Add(label);
            TextBlock number = new TextBlock();
            number.Text = value.ToString(format, CultureInfo.InvariantCulture);
            number.Width = 40;
            number.TextAlignment = TextAlignment.Right;
            number.Foreground = DockTheme.Text;
            DockPanel.SetDock(number, Dock.Right);
            line.Children.Add(number);
            // (the sliders that have no colours are those of the Brush, Navigator and Noise Aware windows)
            Slider slider = bar == null ? ThemedSlider.Create(minimum, maximum, value) : new ColourSlider(bar);
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                number.Text = e.NewValue.ToString(format, CultureInfo.InvariantCulture);
                if (!result.setting)
                {
                    set(e.NewValue);
                    changed();
                }
            };
            slider.Margin = new Thickness(0, 0, -4, 0);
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
            public EyeToggle enabled;
            public System.Windows.Controls.Image picture;
            public WriteableBitmap bitmap;
            public SliderRow scale, temperature, red, green, blue;
        }

        // LightGroupsPanel Private Members
        private readonly StackPanel panel;
        private UIElement combined;
        private Slider exposure, temperatureSlider, redSlider, greenSlider, blueSlider;
        private bool settingView;
        private double combinedTemperature, combinedRed = 1, combinedGreen = 1, combinedBlue = 1;
        private readonly List<Section> sections = new List<Section>();
    }
}

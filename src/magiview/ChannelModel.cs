// (not in pbrt-v4) magiview/ChannelModel.cs
//
// What the viewer can show of an image of the renderer: the image is the colour (R, G and B), a light group each (name.R,
// name.G, name.B) and the arbitrary output variables (group.component, as "depth.Z" and "lux.direct_diffuse.R"). The channels
// that belong together are a ChannelGroup, and each kind of group has a way to be turned into a picture: a colour at the
// exposure of the viewer, a normal as its direction, a depth over its range, and so on. There is nothing of WPF in this file.

using System;
using System.Collections.Generic;
using System.Globalization;
using pbrt;

namespace magiview
{
    // ChannelDisplay Definition: how the numbers of a group become a picture
    public enum ChannelDisplay
    {
        // Radiance: times the exposure, then the sRGB curve
        Colour,
        // 0 to 1, with the sRGB curve (an albedo)
        Colour01,
        // -1 to 1 as 0 to 1 (a direction)
        Normal,
        // Both signs: zero is grey, and the largest absolute value is the ends (a Stokes parameter)
        Signed,
        // The range that the values have, from black to white (a depth, a position, a sample count)
        Range,
        // 0 to 1 as they are (an alpha, a degree of polarisation, a uv)
        Unit,
        // An angle from -pi/2 to pi/2 (the angle of linear polarisation)
        Angle,
        // A whole number, each one a colour of its own
        Identifier
    }

    // ChannelGroup Definition: the channels of the image that make one picture
    public sealed class ChannelGroup
    {
        public ChannelGroup(string name, string title, string[] channels, string[] components, ChannelDisplay display, bool composite, bool lightGroup)
        {
            Name = name;
            Title = title;
            Channels = channels;
            Components = components;
            Display = display;
            IsComposite = composite;
            IsLightGroup = lightGroup;
        }

        // The group as the image names it ("" for the colour)
        public string Name { get; private set; }

        // What a list shows
        public string Title { get; private set; }

        // The channels of the image, and the component of each (R, G, B, X, Y, Z, ...)
        public string[] Channels { get; private set; }
        public string[] Components { get; private set; }
        public ChannelDisplay Display { get; private set; }

        // The colour of the image
        public bool IsComposite { get; private set; }

        // A light group
        public bool IsLightGroup { get; private set; }

        public int Count
        {
            get { return Channels.Length; }
        }
    }

    // ChannelLayer Definition: what the Layers panel lists, and what the Channels panel shows the channels of: the colour, a light group,
    // the polarisation outputs together, or any other output variable
    public sealed class ChannelLayer
    {
        public ChannelLayer(string title)
        {
            Title = title;
            Groups = new List<ChannelGroup>();
        }

        public string Title { get; private set; }
        public List<ChannelGroup> Groups { get; private set; }
    }

    // ChannelModel Definition
    public static class ChannelModel
    {
        // The layers of the groups of an image: each light group and each output variable is one, but for the polarisation outputs (the
        // Stokes parameters, the degrees and the angle of polarisation), which are one layer with a group each
        public static List<ChannelLayer> Layers(IList<ChannelGroup> groups)
        {
            List<ChannelLayer> layers = new List<ChannelLayer>();
            ChannelLayer polarisation = null;
            ChannelLayer importance = null;
            foreach (ChannelGroup group in groups)
            {
                if (IsImportance(group))
                {
                    // (the maps of the noise-aware mlt: the variance, the firefly mask, the importance of the noise and of the tail stages,
                    // and the mask that the user painted)
                    if (importance == null)
                    {
                        importance = new ChannelLayer("Importance");
                        layers.Add(importance);
                    }
                    importance.Groups.Add(group);
                }
                else if (IsPolarisation(group))
                {
                    if (polarisation == null)
                    {
                        polarisation = new ChannelLayer("Polarisation");
                        layers.Add(polarisation);
                    }
                    polarisation.Groups.Add(group);
                }
                else
                {
                    ChannelLayer layer = new ChannelLayer(group.Title);
                    layer.Groups.Add(group);
                    layers.Add(layer);
                }
            }
            if (polarisation != null)
            {
                // (the Stokes parameters in their order, then the degrees and the angle)
                string[] order = new string[] { "stokes.S0", "stokes.S1", "stokes.S2", "stokes.S3", "dolp", "docp", "aolp" };
                polarisation.Groups.Sort((ChannelGroup a, ChannelGroup b) => Array.IndexOf(order, a.Name).CompareTo(Array.IndexOf(order, b.Name)));
            }
            if (importance != null)
            {
                string[] importanceOrder = new string[] { "importance", "target_importance", "variance", "firefly", "noise_importance", "tail_importance", "user_mask", "painted_mask" };
                importance.Groups.Sort((ChannelGroup a, ChannelGroup b) => Array.IndexOf(importanceOrder, a.Name).CompareTo(Array.IndexOf(importanceOrder, b.Name)));
            }
            return layers;
        }

        // The maps of the noise aware sampling (and of the importance of mlt, jrlt and their epoch variants), by the names they have in the film
        private static readonly string[] importanceNames = new string[] { "importance", "target_importance", "variance", "firefly", "noise_importance", "tail_importance", "user_mask", "painted_mask" };

        public static bool IsImportance(ChannelGroup group)
        {
            return Array.IndexOf(importanceNames, group.Name) >= 0;
        }

        public static bool IsPolarisation(ChannelGroup group)
        {
            return group.Name.StartsWith("stokes.") || group.Name == "dolp" || group.Name == "aolp" || group.Name == "docp";
        }

        // The name of a group in its layer (the Stokes parameters without "stokes.")
        public static string TitleInLayer(ChannelGroup group)
        {
            if (IsImportance(group))
            {
                // (the three maps together, which the row of the layer shows too)
                return group.Name == "importance" ? "Combined" : CamelCase(group.Name);
            }
            return group.Name.StartsWith("stokes.") ? group.Name.Substring(7) : group.Title;
        }

        // The groups of the image: its colour, then the light groups (in the order given, those that the image has channels of),
        // then the arbitrary output variables in the order of the image
        public static List<ChannelGroup> Groups(pbrt.Image image, IEnumerable<string> lightGroups)
        {
            List<string> names = image.ChannelNames();
            List<string> order = new List<string>();
            Dictionary<string, List<string>> channelsOf = new Dictionary<string, List<string>>();
            foreach (string channel in names)
            {
                int dot = channel.LastIndexOf('.');
                string group = dot < 0 ? "" : channel.Substring(0, dot);
                if (!channelsOf.ContainsKey(group))
                {
                    channelsOf[group] = new List<string>();
                    order.Add(group);
                }
                channelsOf[group].Add(channel);
            }
            HashSet<string> lights = new HashSet<string>();
            List<ChannelGroup> groups = new List<ChannelGroup>();
            List<string> lightOrder = new List<string>(lightGroups);
            if (channelsOf.ContainsKey(""))
            {
                groups.Add(Make("", channelsOf[""], false));
            }
            foreach (string light in lightOrder)
            {
                if (light.Length > 0 && channelsOf.ContainsKey(light) && channelsOf[light].Count == 3)
                {
                    groups.Add(Make(light, channelsOf[light], true));
                    lights.Add(light);
                }
            }
            foreach (string group in order)
            {
                if (group.Length > 0 && !lights.Contains(group))
                {
                    groups.Add(Make(group, channelsOf[group], false));
                }
            }
            return groups;
        }

        // The order of the components of a group (a file lists its channels by name: B, G, R)
        private static int Rank(string channel)
        {
            int dot = channel.LastIndexOf('.');
            string component = dot < 0 ? channel : channel.Substring(dot + 1);
            switch (component)
            {
                case "R":
                case "X":
                case "U":
                    return 0;
                case "G":
                case "Y":
                case "V":
                    return 1;
                case "B":
                case "Z":
                    return 2;
                default:
                    return 3;
            }
        }

        // The name of a variable of the image as a title: the words of "direct_diffuse" run together with a capital each
        // ("DirectDiffuse"), and each part of a name with dots the same ("lux.direct_diffuse" is "Lux.DirectDiffuse")
        public static string CamelCase(string name)
        {
            switch (name)
            {
                case "dolp":
                    return "DoLP";
                case "aolp":
                    return "AoLP";
                case "docp":
                    return "DoCP";
            }
            System.Text.StringBuilder result = new System.Text.StringBuilder();
            bool capital = true;
            foreach (char c in name)
            {
                if (c == '_' || c == ' ')
                {
                    capital = true;
                }
                else if (c == '.')
                {
                    result.Append(c);
                    capital = true;
                }
                else
                {
                    result.Append(capital ? char.ToUpperInvariant(c) : c);
                    capital = false;
                }
            }
            return result.ToString();
        }

        private static ChannelGroup Make(string name, List<string> channels, bool lightGroup)
        {
            channels = new List<string>(channels);
            channels.Sort((string a, string b) => Rank(a).CompareTo(Rank(b)));
            string[] components = new string[channels.Count];
            for (int i = 0; i < components.Length; ++i)
            {
                int dot = channels[i].LastIndexOf('.');
                components[i] = dot < 0 ? channels[i] : channels[i].Substring(dot + 1);
            }
            bool composite = name.Length == 0;
            string title = composite ? "RGB" : CamelCase(name);
            return new ChannelGroup(name, title, channels.ToArray(), components, DisplayOf(name, composite, lightGroup, channels.Count), composite, lightGroup);
        }

        private static ChannelDisplay DisplayOf(string name, bool composite, bool lightGroup, int count)
        {
            if (composite || lightGroup)
            {
                return ChannelDisplay.Colour;
            }
            if (name == "material_id")
            {
                return ChannelDisplay.Identifier;
            }
            if (name.Contains("normal"))
            {
                return ChannelDisplay.Normal;
            }
            if (name == "stokes.S1" || name == "stokes.S2" || name == "stokes.S3")
            {
                return ChannelDisplay.Signed;
            }
            if (name == "aolp")
            {
                return ChannelDisplay.Angle;
            }
            if (name == "dolp" || name == "docp" || name == "alpha" || name == "uv" || name == "sample_heat" || Array.IndexOf(importanceNames, name) >= 0)
            {
                return ChannelDisplay.Unit;
            }
            if (name == "albedo")
            {
                return ChannelDisplay.Colour01;
            }
            if (name == "depth" || name == "position" || name == "sample_count")
            {
                return ChannelDisplay.Range;
            }
            // (lux:, lpe:, stokes.S0, and the outputs of a shader that are colours: radiance; a number or two: its range)
            return count == 3 ? ChannelDisplay.Colour : ChannelDisplay.Range;
        }

        // The values of the group at the pixels of the image taken every step pixels each way (1: all of them), one pixel
        // after another with the group's channels together; the size of what is taken is returned
        public static float[] Gather(pbrt.Image image, ChannelGroup group, int step, out int width, out int height)
        {
            Point2i resolution = image.Resolution();
            step = Math.Max(1, step);
            width = (resolution.x + step - 1) / step;
            height = (resolution.y + step - 1) / step;
            ImageChannelDesc desc = image.GetChannelDesc(group.Channels);
            float[] values = new float[width * height * group.Count];
            if (!desc)
            {
                return values;
            }
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    ImageChannelValues pixel = image.GetChannels(new Point2i(Math.Min(resolution.x - 1, x * step), Math.Min(resolution.y - 1, y * step)), desc);
                    int at = (y * width + x) * group.Count;
                    for (int c = 0; c < group.Count; ++c)
                    {
                        values[at + c] = pixel[c];
                    }
                }
            }
            return values;
        }

        // The picture of the values (B, G, R, 255 for each pixel: the Bgr32 of a bitmap). With component -1 the group is shown
        // whole; with the number of a channel of the group, that channel is shown as grey. For the displays that follow the
        // values (Range, Signed) the range they were mapped from is returned.
        public static void Map(float[] values, int pixelCount, ChannelGroup group, int component, float exposure, byte[] bgra, out float low, out float high, float[] gain = null)
        {
            int count = group.Count;
            low = 0;
            high = 1;
            // The channels that are used, and the range of their finite values for the displays that need it
            int first = component < 0 ? 0 : component, last = component < 0 ? count - 1 : component;
            float minimum = float.MaxValue, maximum = float.MinValue, largest = 0;
            if (group.Display == ChannelDisplay.Range || group.Display == ChannelDisplay.Signed)
            {
                for (int i = 0; i < pixelCount; ++i)
                {
                    for (int c = first; c <= last; ++c)
                    {
                        float v = values[i * count + c];
                        if (float.IsFinite(v))
                        {
                            minimum = Math.Min(minimum, v);
                            maximum = Math.Max(maximum, v);
                            largest = Math.Max(largest, Math.Abs(v));
                        }
                    }
                }
                if (minimum > maximum)
                {
                    minimum = 0;
                    maximum = 1;
                }
                if (maximum - minimum < 1e-30f)
                {
                    // (one value all over, such as the sample count of every pixel: shown against zero, not as black)
                    if (group.Display == ChannelDisplay.Range && minimum > 0)
                    {
                        minimum = 0;
                    }
                    else
                    {
                        maximum = minimum + 1;
                    }
                }
                if (largest < 1e-30f)
                {
                    largest = 1;
                }
                low = group.Display == ChannelDisplay.Signed ? -largest : minimum;
                high = group.Display == ChannelDisplay.Signed ? largest : maximum;
            }
            float[] rgb = new float[3];
            for (int i = 0; i < pixelCount; ++i)
            {
                int source = i * count;
                if (group.Display == ChannelDisplay.Identifier)
                {
                    IdentifierColour(values[source + first], rgb);
                }
                else if (component >= 0 || count == 1)
                {
                    float grey = Display(group.Display, values[source + first], exposure * (gain != null && first < 3 ? gain[first] : 1), low, high);
                    rgb[0] = grey;
                    rgb[1] = grey;
                    rgb[2] = grey;
                }
                else
                {
                    for (int c = 0; c < 3; ++c)
                    {
                        rgb[c] = c < count ? Display(group.Display, values[source + c], exposure * (gain != null ? gain[c] : 1), low, high) : 0;
                    }
                }
                int at = 4 * i;
                bgra[at] = Byte(rgb[2]);
                bgra[at + 1] = Byte(rgb[1]);
                bgra[at + 2] = Byte(rgb[0]);
                bgra[at + 3] = 255;
            }
        }

        // One number as a value from 0 to 1 of the picture
        private static float Display(ChannelDisplay display, float v, float exposure, float low, float high)
        {
            if (float.IsNaN(v))
            {
                return 0;
            }
            switch (display)
            {
                case ChannelDisplay.Colour:
                    return Srgb(exposure * v);
                case ChannelDisplay.Colour01:
                    return Srgb(v);
                case ChannelDisplay.Normal:
                    return 0.5f + 0.5f * Math.Max(-1, Math.Min(1, v));
                case ChannelDisplay.Signed:
                    return 0.5f + 0.5f * Math.Max(-1, Math.Min(1, v / high));
                case ChannelDisplay.Range:
                    return float.IsFinite(v) ? (v - low) / (high - low) : 0;
                case ChannelDisplay.Angle:
                    return v / (float)Math.PI + 0.5f;
                default:
                    return v;
            }
        }

        // The sRGB curve of a linear number (a number that is not above 0 is black, one that is above 1 is white)
        private static float Srgb(float linear)
        {
            if (!(linear > 0))
            {
                return 0;
            }
            if (linear >= 1)
            {
                return 1;
            }
            return (float)(linear <= 0.0031308f ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055);
        }

        private static byte Byte(float unit)
        {
            if (!(unit > 0))
            {
                return 0;
            }
            if (unit >= 1)
            {
                return 255;
            }
            return (byte)(255 * unit + 0.5f);
        }

        // A colour for a whole number: the golden ratio goes round the hues, so that numbers next to each other differ; below 1
        // (no material) is black
        private static void IdentifierColour(float id, float[] rgb)
        {
            if (!(id >= 1) || !float.IsFinite(id))
            {
                rgb[0] = 0;
                rgb[1] = 0;
                rgb[2] = 0;
                return;
            }
            double hue = (Math.Round(id) * 0.6180339887498949) % 1.0;
            double h = hue * 6;
            int sector = (int)h;
            double f = h - sector;
            double value = 0.9, saturation = 0.6;
            double p = value * (1 - saturation), q = value * (1 - saturation * f), t = value * (1 - saturation * (1 - f));
            double r, g, b;
            switch (sector % 6)
            {
                case 0:
                    r = value;
                    g = t;
                    b = p;
                    break;
                case 1:
                    r = q;
                    g = value;
                    b = p;
                    break;
                case 2:
                    r = p;
                    g = value;
                    b = t;
                    break;
                case 3:
                    r = p;
                    g = q;
                    b = value;
                    break;
                case 4:
                    r = t;
                    g = p;
                    b = value;
                    break;
                default:
                    r = value;
                    g = p;
                    b = q;
                    break;
            }
            rgb[0] = (float)r;
            rgb[1] = (float)g;
            rgb[2] = (float)b;
        }
    }
}

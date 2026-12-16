// (not in pbrt-v4) magiview2/ImagePipeline.cs
//
// From the image that the render process has made to the picture on the screen: the groups of channels of the image (the colour, the light
// groups, the output variables, the polarisation), the one that is shown and its exposure, the bitmap, small pictures of a group, and the
// numbers at one pixel for the probe.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using magiview;

namespace magiview2
{
    // ProbeValues Definition
    public sealed class ProbeValues
    {
        public int X;
        public int Y;
        public float R, G, B;
        public bool HasStokes;
        public double S0, S1, S2, S3;
        public double Dop;
        public double Aolp;
        public double Spp;
    }

    // ImagePipeline Definition
    public sealed class ImagePipeline
    {
        public WriteableBitmap Bitmap;
        public byte[] Pixels;
        public List<ChannelGroup> Groups = new List<ChannelGroup>();
        public List<ChannelLayer> Layers = new List<ChannelLayer>();
        // The group that is shown (its Name: "" is the colour) and the component of it (-1: the whole group)
        public string ShownGroup = "";
        public int ShownComponent = -1;
        public double ExposureStops;
        public string Info = "";
        public int Width;
        public int Height;

        // Makes the groups and the picture of the latest image of the document; false if there is none
        public bool Update(RenderDocument document)
        {
            if (document == null || document.Tab == null || document.Tab.LatestImage == null)
            {
                return false;
            }
            pbrt.Image image = document.Tab.LatestImage;
            pbrt.LightLayers layers = document.Tab.Layers;
            List<string> lightNames = new List<string>();
            if (layers.Count > 1)
            {
                for (int i = 0; i < layers.Count; ++i)
                {
                    lightNames.Add(layers[i].name);
                }
            }
            Groups = ChannelModel.Groups(image, lightNames);
            for (int i = Groups.Count - 1; i >= 0; --i)
            {
                if (Groups[i].IsLightGroup && layers[layers.Index(Groups[i].Name)].lights == 0)
                {
                    Groups.RemoveAt(i);
                }
            }
            Layers = ChannelModel.Layers(Groups);
            ChannelGroup chosen = Find(ShownGroup);
            if (chosen == null)
            {
                ShownGroup = "";
                ShownComponent = -1;
                chosen = Find("");
            }
            if (chosen == null)
            {
                return false;
            }
            int width, height;
            float[] values = ChannelModel.Gather(image, chosen, 1, out width, out height);
            if (Bitmap == null || Bitmap.PixelWidth != width || Bitmap.PixelHeight != height)
            {
                Bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                Pixels = new byte[4 * width * height];
            }
            Width = width;
            Height = height;
            float low, high;
            ChannelModel.Map(values, width * height, chosen, ShownComponent, (float)Math.Pow(2, ExposureStops), Pixels, out low, out high);
            Bitmap.WritePixels(new Int32Rect(0, 0, width, height), Pixels, 4 * width, 0);
            if (chosen.Display == ChannelDisplay.Range || chosen.Display == ChannelDisplay.Signed)
            {
                Info = string.Format(CultureInfo.InvariantCulture, "{0}: black {1:G4}, white {2:G4}", chosen.Title, low, high);
            }
            else
            {
                Info = chosen.Title;
            }
            return true;
        }

        public ChannelGroup Find(string name)
        {
            foreach (ChannelGroup group in Groups)
            {
                if (group.Name == name)
                {
                    return group;
                }
            }
            return null;
        }

        // A small picture of a group (B, G, R, 255), taken every step pixels each way
        public byte[] Thumbnail(RenderDocument document, ChannelGroup group, int targetWidth, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (document == null || document.Tab == null || document.Tab.LatestImage == null)
            {
                return null;
            }
            pbrt.Image image = document.Tab.LatestImage;
            int step = Math.Max(1, image.Resolution().x / Math.Max(1, targetWidth));
            float[] values = ChannelModel.Gather(image, group, step, out width, out height);
            byte[] small = new byte[4 * width * height];
            float low, high;
            ChannelModel.Map(values, width * height, group, -1, (float)Math.Pow(2, ExposureStops), small, out low, out high);
            return small;
        }

        // The numbers at a pixel of the image: the colour, the Stokes vector and the degree and angle of polarisation where the image has them
        public static ProbeValues Probe(RenderDocument document, int x, int y)
        {
            if (document == null || document.Tab == null || document.Tab.LatestImage == null)
            {
                return null;
            }
            pbrt.Image image = document.Tab.LatestImage;
            pbrt.Point2i resolution = image.Resolution();
            if (x < 0 || y < 0 || x >= resolution.x || y >= resolution.y)
            {
                return null;
            }
            ProbeValues values = new ProbeValues();
            values.X = x;
            values.Y = y;
            values.Spp = document.LastSpp;
            if (document.LatestRgb != null && document.Width == resolution.x)
            {
                int at = 3 * (y * document.Width + x);
                values.R = document.LatestRgb[at];
                values.G = document.LatestRgb[at + 1];
                values.B = document.LatestRgb[at + 2];
            }
            pbrt.ImageChannelDesc stokes = image.GetChannelDesc(new string[] { "stokes.S0", "stokes.S1", "stokes.S2", "stokes.S3" });
            if (stokes)
            {
                pbrt.ImageChannelValues pixel = image.GetChannels(new pbrt.Point2i(x, y), stokes);
                values.HasStokes = true;
                values.S0 = pixel[0];
                values.S1 = pixel[1];
                values.S2 = pixel[2];
                values.S3 = pixel[3];
                double polarised = Math.Sqrt(values.S1 * values.S1 + values.S2 * values.S2 + values.S3 * values.S3);
                values.Dop = values.S0 > 1e-12 ? Math.Min(1, polarised / values.S0) : 0;
                values.Aolp = 0.5 * Math.Atan2(values.S2, values.S1) * 180 / Math.PI;
            }
            return values;
        }
    }
}

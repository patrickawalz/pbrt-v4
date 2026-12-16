// (not in pbrt-v4) magiview2/Logic/RunRecord.cs
//
// A render that has been kept: what it was (the scene, the setup, the samples per pixel, the seed, the seconds) and its image (linear
// colour, three floats a pixel). The Compare and Queue views list these; the statistics are those of the image.

using System;
using System.Globalization;

namespace magiview2
{
    // NoisePoint Definition
    public struct NoisePoint
    {
        public double Seconds;
        public double Noise;
        public double Spp;
    }

    // RunRecord Definition
    public sealed class RunRecord
    {
        public string Scene = "";
        public string Setup = "";
        public double Spp;
        public int Seed;
        public double Seconds;
        public DateTime Finished = DateTime.Now;
        public int Width;
        public int Height;
        // Width * Height * 3 floats, linear
        public float[] Rgb;
        public double Mean;
        public double Noise;
        public System.Collections.Generic.List<NoisePoint> History = new System.Collections.Generic.List<NoisePoint>();

        public string Title
        {
            get { return Scene + " · " + Setup; }
        }

        public string SamplesLine
        {
            get { return string.Format(CultureInfo.InvariantCulture, "{0:F0} spp, seed {1}", Spp, Seed); }
        }

        public string TimeLine
        {
            get { return string.Format(CultureInfo.InvariantCulture, "render time {0:F1} s", Seconds); }
        }

        public static RunRecord Make(string scene, string setup, double spp, int seed, double seconds, int width, int height, float[] rgb)
        {
            RunRecord record = new RunRecord();
            record.Scene = scene;
            record.Setup = setup;
            record.Spp = spp;
            record.Seed = seed;
            record.Seconds = seconds;
            record.Width = width;
            record.Height = height;
            record.Rgb = rgb;
            record.Mean = ImageStatistics.Mean(rgb, width * height);
            record.Noise = ImageStatistics.Noise(rgb, width, height);
            return record;
        }
    }
}

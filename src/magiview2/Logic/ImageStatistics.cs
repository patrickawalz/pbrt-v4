// (not in pbrt-v4) magiview2/Logic/ImageStatistics.cs
//
// What the Compare view says of an image: its mean, and the noise of one render, found as the root mean square of what a pixel
// differs from the median of the 3 by 3 pixels around it, over the mean of the image (the estimate that the equal-time comparisons of
// the renderer's own tests use). Noise squared times time is the cost of a technique: the one with the smaller number is the faster
// to a given noise.

using System;

namespace magiview2
{
    // ImageStatistics Definition
    public static class ImageStatistics
    {
        public static float Luminance(float[] rgb, int pixel)
        {
            return 0.2126f * rgb[3 * pixel] + 0.7152f * rgb[3 * pixel + 1] + 0.0722f * rgb[3 * pixel + 2];
        }

        public static double Mean(float[] rgb, int pixelCount)
        {
            double sum = 0;
            int counted = 0;
            for (int i = 0; i < pixelCount; ++i)
            {
                float value = Luminance(rgb, i);
                if (float.IsFinite(value))
                {
                    sum += value;
                    ++counted;
                }
            }
            return counted > 0 ? sum / counted : 0;
        }

        public static double Noise(float[] rgb, int width, int height)
        {
            if (width < 3 || height < 3)
            {
                return 0;
            }
            float[] luminance = new float[width * height];
            for (int i = 0; i < width * height; ++i)
            {
                float value = Luminance(rgb, i);
                luminance[i] = float.IsFinite(value) ? value : 0;
            }
            double sumSquares = 0;
            double sum = 0;
            int counted = 0;
            float[] window = new float[9];
            for (int y = 1; y < height - 1; ++y)
            {
                for (int x = 1; x < width - 1; ++x)
                {
                    int k = 0;
                    for (int dy = -1; dy <= 1; ++dy)
                    {
                        for (int dx = -1; dx <= 1; ++dx)
                        {
                            window[k] = luminance[(y + dy) * width + (x + dx)];
                            ++k;
                        }
                    }
                    Array.Sort(window);
                    double difference = luminance[y * width + x] - window[4];
                    sumSquares += difference * difference;
                    sum += luminance[y * width + x];
                    ++counted;
                }
            }
            if (counted == 0 || sum <= 0)
            {
                return 0;
            }
            double mean = sum / counted;
            return Math.Sqrt(sumSquares / counted) / mean;
        }

        // How many times cheaper A is than B to the same noise: (noise B squared times time B) over (noise A squared times time A); more than
        // one means A is the better. Zero where it cannot be told.
        public static double Efficiency(RunRecord a, RunRecord b)
        {
            double costA = a.Noise * a.Noise * a.Seconds;
            double costB = b.Noise * b.Noise * b.Seconds;
            return costA > 0 && costB > 0 ? costB / costA : 0;
        }

        // The relative difference of the means of two images, in percent
        public static double MeanDifferencePercent(RunRecord a, RunRecord b)
        {
            double mean = 0.5 * (a.Mean + b.Mean);
            return mean > 0 ? 100 * Math.Abs(a.Mean - b.Mean) / mean : 0;
        }

        // The absolute difference of two images of the same size as a grey picture (B, G, R, 255 for each pixel), scaled so that the
        // largest difference is white; sizes that differ give nothing
        public static byte[] DifferencePicture(RunRecord a, RunRecord b, out double largest)
        {
            largest = 0;
            if (a.Width != b.Width || a.Height != b.Height)
            {
                return null;
            }
            int count = a.Width * a.Height;
            float[] difference = new float[count];
            for (int i = 0; i < count; ++i)
            {
                float d = Math.Abs(Luminance(a.Rgb, i) - Luminance(b.Rgb, i));
                difference[i] = float.IsFinite(d) ? d : 0;
                largest = Math.Max(largest, difference[i]);
            }
            byte[] bgra = new byte[4 * count];
            for (int i = 0; i < count; ++i)
            {
                float t = largest > 0 ? difference[i] / (float)largest : 0;
                byte grey = (byte)Math.Round(255 * Math.Sqrt(t));
                bgra[4 * i] = grey;
                bgra[4 * i + 1] = grey;
                bgra[4 * i + 2] = grey;
                bgra[4 * i + 3] = 255;
            }
            return bgra;
        }
    }
}

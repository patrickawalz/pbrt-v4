// (not in pbrt-v4) magiview2/Logic/ZoomModel.cs
//
// The zoom of the viewport as a person reads it: a percentage where 100% is one image pixel on one pixel of the screen (the viewport itself
// draws in device independent pixels, so the two differ by the scale of the display: 150% scaling makes one device independent pixel 1.5
// pixels of the screen). The steps are those of the usual image editors.

using System;
using System.Globalization;

namespace magiview2
{
    // ZoomModel Definition
    public static class ZoomModel
    {
        public const double MinimumPercent = 1;
        public const double MaximumPercent = 6400;

        public static readonly double[] Steps = new double[]
        {
            1, 2, 3.125, 6.25, 12.5, 16.67, 25, 33.33, 50, 66.67, 100, 150, 200, 300, 400, 600, 800, 1200, 1600, 3200, 6400
        };

        // The scale of the viewport (device independent pixels for one image pixel) for a percentage of the screen's pixels
        public static double ToScale(double percent, double pixelsPerDip)
        {
            return percent / 100.0 / Math.Max(0.1, pixelsPerDip);
        }

        // The percentage of the screen's pixels for a scale of the viewport
        public static double ToPercent(double scale, double pixelsPerDip)
        {
            return scale * Math.Max(0.1, pixelsPerDip) * 100.0;
        }

        // The first step above a percentage
        public static double Next(double percent)
        {
            for (int i = 0; i < Steps.Length; ++i)
            {
                if (Steps[i] > percent * 1.005)
                {
                    return Steps[i];
                }
            }
            return MaximumPercent;
        }

        // The last step below a percentage
        public static double Previous(double percent)
        {
            for (int i = Steps.Length - 1; i >= 0; --i)
            {
                if (Steps[i] < percent / 1.005)
                {
                    return Steps[i];
                }
            }
            return MinimumPercent;
        }

        public static double Clamp(double percent)
        {
            return Math.Max(MinimumPercent, Math.Min(MaximumPercent, percent));
        }

        public static string Format(double percent)
        {
            if (percent >= 100 || Math.Abs(percent - Math.Round(percent)) < 0.05)
            {
                return Math.Round(percent).ToString("F0", CultureInfo.InvariantCulture) + "%";
            }
            return percent.ToString("F1", CultureInfo.InvariantCulture) + "%";
        }

        // What was typed into the zoom box: "150", "150%", "1:2" (a half), "2:1" (twice)
        public static bool TryParse(string text, out double percent)
        {
            percent = 0;
            if (text == null)
            {
                return false;
            }
            text = text.Trim().TrimEnd('%').Trim();
            int colon = text.IndexOf(':');
            if (colon > 0)
            {
                double left;
                double right;
                if (double.TryParse(text.Substring(0, colon), NumberStyles.Float, CultureInfo.InvariantCulture, out left) &&
                    double.TryParse(text.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out right) && left > 0 && right > 0)
                {
                    percent = Clamp(100.0 * left / right);
                    return true;
                }
                return false;
            }
            double value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0)
            {
                percent = Clamp(value);
                return true;
            }
            return false;
        }
    }
}

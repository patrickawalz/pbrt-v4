// The axial structure of a glow discharge tube: the regions at its electrodes (the dark spaces and the negative glow at
// the cathode, the dark space and the glow at the anode) and the striations of the positive column. The paper models the
// column alone; these are options of "glowdischarge" ("string electrodes" and the lengths below, "striationperiod").

using System;

namespace pbrt
{
    // The factor on the emission of the column at a length along the centre line. From the cathode, at the start of the centre
    // line: the Aston and cathode dark spaces together (`darkSpace`, at the level `darkLevel`), the negative glow
    // (`negativeGlow` long, fading from `glowGain` times the column), the Faraday dark space (`faradaySpace` long, at the
    // level `faradayLevel` where it starts) and then the column. At the anode, at the end of the centre line: a dark space
    // (`anodeDark`, at `anodeDarkLevel`) and a glow of `anodeGlow` long, fading from `anodeGain`. The striations are a
    // cosine of the period `striationPeriod` and of the relative depth `striationDepth` along the column. The factor is
    // normalised to a mean of one over the tube, so the power of the tube is unchanged.
    public sealed class ElectrodeProfile
    {
        public bool cathode, anode;
        public double darkSpace, darkLevel = 0.05, negativeGlow, glowGain = 4, faradaySpace, faradayLevel = 0.1;
        public double anodeDark, anodeDarkLevel = 0.2, anodeGlow, anodeGain = 2;
        public double striationPeriod, striationDepth, striationPhase;

        // The factor along a tube of a length `length`, before the normalisation
        public double Factor(double along, double length)
        {
            double factor = 1;
            if (cathode)
            {
                factor *= Region(along, darkSpace, darkLevel, negativeGlow, glowGain, faradaySpace, faradayLevel);
            }
            if (anode)
            {
                // (the anode: no Faraday space, a dark space and a short glow)
                factor *= Region(length - along, anodeDark, anodeDarkLevel, anodeGlow, anodeGain, 0, 1);
            }
            if (striationPeriod > 0 && striationDepth > 0)
            {
                factor *= 1 + striationDepth * Math.Cos(2 * Math.PI * along / striationPeriod + striationPhase);
            }
            return factor;
        }

        // From an electrode at distance `x`: the dark space rising to the column over a quarter of its length, the glow
        // fading with the length `glow`, and the Faraday space after it
        private static double Region(double x, double dark, double darkLevel, double glow, double gain, double faraday, double faradayLevel)
        {
            if (x < 0)
            {
                return darkLevel;
            }
            double edge = Math.Max(0.25 * dark, 1e-12);
            double rise = darkLevel + (1 - darkLevel) * SmoothStep((x - dark + edge) / (2 * edge));
            double bright = 1;
            double dip = 1;
            if (glow > 0)
            {
                // (the glow from the end of the dark space)
                bright += (gain - 1) * Math.Exp(-Math.Max(0, x - dark) / glow);
                if (faraday > 0)
                {
                    // (the Faraday space from the end of the glow, set in smoothly and recovering over its length)
                    double set = SmoothStep((x - dark - glow) / Math.Max(0.5 * glow, 1e-12) + 0.5);
                    dip = 1 - (1 - faradayLevel) * set * Math.Exp(-Math.Max(0, x - dark - glow) / faraday);
                }
            }
            return rise * bright * dip;
        }

        private static double SmoothStep(double t)
        {
            t = Math.Min(Math.Max(t, 0), 1);
            return t * t * (3 - 2 * t);
        }

        // The mean and the largest factor along a tube, from a fine tabulation
        public void Prepare(double length, out double mean, out double largest)
        {
            const int Steps = 20000;
            double sum = 0;
            largest = 0;
            for (int i = 0; i < Steps; ++i)
            {
                double f = Factor((i + 0.5) * length / Steps, length);
                sum += f;
                largest = Math.Max(largest, f);
            }
            mean = sum / Steps;
            // (the bound is that of the tabulation, with a margin for the cusps between its points)
            largest *= 1.02;
        }
    }
}

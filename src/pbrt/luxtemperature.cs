// (not in pbrt-v4) The temperature of a light as LuxRender has it: the light is the spectrum of a blackbody, Planck's law (pbrt.Blackbody, the
// formula and not a table), scaled so that its largest value in the visible window of LuxRender (380 to 720 nm) is one. LuxRender
// 0.7 and 0.8 do not normalise that spectrum photometrically: its luminance, 683 times the sum of its product with the CIE y, is the luminance
// of the light, which is thousands of nits, except where the light has a power (an area light always does) and the luminance of the
// whole spectrum, the blackbody included, is then divided out (lightunits.cs). SuperLuxCore's "temperature.normalize" divides the
// unnormalised value by 89159.6 so that the colour is about one.

using System;

namespace pbrt
{
    public static class LuxBlackbody
    {
        public const double NormalizedMaximum = 89159.6;
        private const double WindowStart = 380;
        private const double WindowEnd = 720;
        private const double WienDisplacement = 2.8977721e6; // nm K

        // The factor from the spectrum of pbrt.BlackbodySpectrum (its largest value, at the peak of Planck's law, is one) to the spectrum of
        // LuxRender (its largest value in 380 to 720 nm is one): Planck's law has a single maximum, so the largest value in the window is
        // at the peak or at the end of the window that is nearest to it
        public static double WindowPeakFactor(double temperature)
        {
            double peak = WienDisplacement / temperature;
            double windowed = Math.Min(Math.Max(peak, WindowStart), WindowEnd);
            return pbrt.Blackbody((Float)peak, (Float)temperature) / pbrt.Blackbody((Float)windowed, (Float)temperature);
        }
    }
}

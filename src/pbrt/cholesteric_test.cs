// (not in pbrt-v4) Tests of the cholesteric reflector (cholesteric.cs): the 4 x 4 matrix method against the thin film terms of the renderer for
// isotropic layers, the band of the helix (its place, its width, its handedness) and its shift with the angle.

using System;
using System.Numerics;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class CholestericTests
    {
        // Layers with one index (no birefringence) must give the Fresnel terms of the stack that the renderer has (FrThinFilmPolarised), with the same signs and phases
        [TEST("Cholesteric", "IsotropicLayersAreTheThinFilmOfTheRenderer")]
        public static void IsotropicLayersAreTheThinFilmOfTheRenderer()
        {
            Float[] eta = { 1.7f, 1.35f, 2.1f };
            Float[] thickness = { 90, 140, 60 };
            foreach (double cosTheta in new double[] { 1.0, 0.9, 0.6, 0.3 })
            {
                foreach (double wavelength in new double[] { 450, 530, 620 })
                {
                    double xi = Math.Sqrt(1 - cosTheta * cosTheta);
                    Complex[] P = BerremanStack.Identity();
                    for (int i = 0; i < eta.Length; ++i)
                    {
                        double e = (double)eta[i] * eta[i];
                        P = BerremanStack.Multiply(BerremanStack.Layer(e, 0, e, e, xi, thickness[i], wavelength), P);
                    }
                    Complex rss, rsp, rps, rpp;
                    BerremanStack.Reflection(P, 1.0, cosTheta, 1.5, out rss, out rsp, out rps, out rpp);
                    Float Fs, Fp, Ds, Dp;
                    FrThinFilmPolarised((Float)cosTheta, 1f, eta, thickness, (Float)wavelength, new pstd.complex(1.5f, 0f), out Fs, out Fp, out Ds, out Dp);
                    Check(Math.Abs(rss.Magnitude * rss.Magnitude - Fs) < 2e-4, "Fs " + Fs + " " + rss.Magnitude * rss.Magnitude + " at " + cosTheta + " " + wavelength);
                    Check(Math.Abs(rpp.Magnitude * rpp.Magnitude - Fp) < 2e-4, "Fp " + Fp + " " + rpp.Magnitude * rpp.Magnitude);
                    Check(rsp.Magnitude < 1e-9 && rps.Magnitude < 1e-9, "no coupling of the polarisations");
                    Check(Math.Abs(Math.Cos(rss.Phase) - Math.Cos(Ds)) < 2e-3 && Math.Abs(Math.Sin(rss.Phase) - Math.Sin(Ds)) < 2e-3, "Ds " + Ds + " " + rss.Phase);
                    Check(Math.Abs(Math.Cos(rpp.Phase) - Math.Cos(Dp)) < 2e-3 && Math.Abs(Math.Sin(rpp.Phase) - Math.Sin(Dp)) < 2e-3, "Dp " + Dp + " " + rpp.Phase);
                }
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                Console.WriteLine("FAILED: " + message);
            }
            EXPECT_TRUE(condition);
        }

        private static void Reflectances(CholestericStack stack, double cosTheta, double wavelength, out double plus, out double minus, out double unpolarised)
        {
            double[] m = new double[16];
            stack.Mueller(cosTheta, wavelength, m);
            unpolarised = m[0];
            // (incident Stokes vectors (1, 0, 0, +1) and (1, 0, 0, -1))
            plus = m[0] + m[3];
            minus = m[0] - m[3];
        }

        private static CholestericStack Beetle(double handedness)
        {
            CholestericStack stack = new CholestericStack();
            stack.pitch = 355;
            stack.pitches = 16;
            stack.ordinary = 1.5;
            stack.extraordinary = 1.6;
            stack.handedness = handedness;
            return stack;
        }

        // At normal incidence the helix reflects one circular polarisation in the band around the mean index times the pitch, and nothing of the other
        [TEST("Cholesteric", "BandAndHandedness")]
        public static void BandAndHandedness()
        {
            CholestericStack right = Beetle(1), left = Beetle(-1);
            double bestWavelength = 0, best = 0, other = 0;
            for (double wavelength = 450; wavelength <= 700; wavelength += 1)
            {
                Reflectances(right, 1.0, wavelength, out double plus, out double minus, out double u);
                double reflected = Math.Max(plus, minus);
                if (reflected > best)
                {
                    best = reflected;
                    bestWavelength = wavelength;
                    other = Math.Min(plus, minus);
                }
            }
            double centre = 0.5 * (1.5 + 1.6) * 355;
            Console.WriteLine("peak " + best + " at " + bestWavelength + " nm (mean index times pitch: " + centre + "), the other handedness: " + other);
            Check(best > 0.9, "the band reflects nearly all of one circular polarisation: " + best);
            Check(Math.Abs(bestWavelength - centre) < 25, "the band is where n p is");
            Check(other < 0.1, "the other handedness is not reflected: " + other);
            Reflectances(right, 1.0, bestWavelength, out double rp, out double rm, out double ru);
            Reflectances(left, 1.0, bestWavelength, out double lp, out double lm, out double lu);
            Console.WriteLine("right helix: V=+1 " + rp + " V=-1 " + rm + "; left helix: V=+1 " + lp + " V=-1 " + lm);
            Check(Math.Abs(rp - lm) < 1e-6 && Math.Abs(rm - lp) < 1e-6, "the mirror image helix reflects the other handedness");
            // (a right-handed helix reflects the right circular light, whose Stokes V of the renderer is negative: the light that turns clockwise as seen by the observer who faces the source)
            Check(rm > rp, "right helix reflects the V = -1 light");
        }

        // The band is as wide as the birefringence times the pitch
        [TEST("Cholesteric", "BandWidth")]
        public static void BandWidth()
        {
            CholestericStack stack = Beetle(1);
            double first = 0, last = 0;
            for (double wavelength = 450; wavelength <= 700; wavelength += 0.5)
            {
                Reflectances(stack, 1.0, wavelength, out double plus, out double minus, out double u);
                if (Math.Max(plus, minus) > 0.5)
                {
                    if (first == 0)
                    {
                        first = wavelength;
                    }
                    last = wavelength;
                }
            }
            double width = last - first, expected = 0.1 * 355;
            Console.WriteLine("band " + first + " to " + last + " (" + width + " nm; (ne - no) p = " + expected + ")");
            Check(Math.Abs(width - expected) < 10, "the width of the band is the birefringence times the pitch");
        }

        // Seen at an angle the band moves to the blue, by about the cosine of the angle in the layers
        [TEST("Cholesteric", "BandMovesToTheBlue")]
        public static void BandMovesToTheBlue()
        {
            CholestericStack stack = Beetle(1);
            double[] peaks = new double[3];
            double[] cosines = { 1.0, Math.Cos(30 * Math.PI / 180), Math.Cos(55 * Math.PI / 180) };
            for (int a = 0; a < 3; ++a)
            {
                double best = 0;
                for (double wavelength = 380; wavelength <= 700; wavelength += 1)
                {
                    Reflectances(stack, cosines[a], wavelength, out double plus, out double minus, out double u);
                    double v = Math.Max(plus, minus);
                    if (v > best)
                    {
                        best = v;
                        peaks[a] = wavelength;
                    }
                }
            }
            Console.WriteLine("peaks at 0, 30 and 55 degrees: " + peaks[0] + " " + peaks[1] + " " + peaks[2]);
            double n = 1.55;
            for (int a = 1; a < 3; ++a)
            {
                double inside = Math.Sqrt(1 - (1 - cosines[a] * cosines[a]) / (n * n));
                Check(peaks[a] < peaks[a - 1], "the band goes to the blue");
                Check(Math.Abs(peaks[a] - peaks[0] * inside) < 18, "the band follows the cosine of the angle in the layers: " + peaks[a] + " against " + peaks[0] * inside);
            }
        }

        // No reflection can have more energy than it gets, and the matrix is a physical one
        [TEST("Cholesteric", "TheMatrixIsPhysical")]
        public static void TheMatrixIsPhysical()
        {
            CholestericStack stack = Beetle(1);
            stack.gradient = 0.3;
            double[] m = new double[16];
            foreach (double cosTheta in new double[] { 1.0, 0.7, 0.4, 0.15 })
            {
                for (double wavelength = 400; wavelength <= 760; wavelength += 20)
                {
                    stack.Mueller(cosTheta, wavelength, m);
                    Check(m[0] >= -1e-9 && m[0] <= 1 + 1e-6, "reflectance " + m[0]);
                    double v = Math.Sqrt(m[1] * m[1] + m[2] * m[2] + m[3] * m[3]);
                    Check(v <= m[0] + 1e-6, "the polarised part of the matrix is within the reflectance");
                }
            }
        }
    }
}

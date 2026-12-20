// (not in pbrt-v4) fabricnoise.cs
//
// The wave optics noise functions of section 6.2 and the supplemental section 5: tiles of N = (r^2 + i^2) / 2 over the sphere of the
// directions of a ply (r and i independent Gaussian fields with a Gaussian power spectrum whose correlation length comes from the
// wave simulations of the fiber, see fabricwave.cs), made at 400 nm and rescaled in angle for the other wavelengths; two kinds of tiles,
// for the surface reflection and for the higher-order scattering; the half vector remap of the memory effect (equation S.40).

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace pbrt
{
    // FabricNoise Definition
    public sealed class FabricNoise
    {
        public const int InstanceCount = 4;
        // The tile covers phi in [0, 2 pi * WavelengthRatio): the pattern of a wavelength is the 400 nm pattern with its angles scaled
        public const double WavelengthRatio = 1.75;
        private const int PhiSize = 2048, ThetaSize = 1024;

        // FabricNoise Public Methods
        public FabricNoise(double fiberRadius, double eta, Action<string> log)
        {
            // (the solver needs a fiber of at least 20 wavelengths of size parameter)
            double radius = Math.Max(fiberRadius, 3.4);
            double reflectionAngle = FiberWave.RoughReflectionAngle(radius, 0.4, YarnConstants.BeamWaist, 2048, 200, 11, 0.3, 1.0);
            double highAngle = FiberWave.SpeckleAngle(radius, 0.4, new Complex(eta, 0), YarnConstants.BeamWaist, true, new Complex(eta, 1.0), 2048, 200, 17);
            if (log != null)
            {
                log(string.Format("noise: correlation angles {0:F4} rad (reflection), {1:F4} rad (higher order)", reflectionAngle, highAngle));
            }
            reflection = new float[InstanceCount][];
            high = new float[InstanceCount][];
            Parallel.For(0, 2 * InstanceCount, delegate (int index)
            {
                bool isReflection = index < InstanceCount;
                float[] tile = Tile(isReflection ? reflectionAngle : highAngle, 1000 + index);
                if (isReflection)
                {
                    reflection[index] = tile;
                }
                else
                {
                    high[index - InstanceCount] = tile;
                }
            });
        }

        // The noise of the surface reflection of the instance for the direction (theta, phi) of a ply (the elevation from the plane
        // across its axis, and the azimuth around the axis), at the wavelength in nanometers
        public double Reflection(uint key, double wavelengthNanometers, double theta, double phi)
        {
            return Query(reflection, key, wavelengthNanometers, theta, phi);
        }

        public double High(uint key, double wavelengthNanometers, double theta, double phi)
        {
            return Query(high, key, wavelengthNanometers, theta, phi);
        }

        public static uint Hash(uint a, uint b)
        {
            uint h = a * 747796405u + b * 2891336453u + 12345u;
            h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
            return (h >> 22) ^ h;
        }

        // FabricNoise Private Methods
        private static double Query(float[][] tiles, uint key, double wavelengthNanometers, double theta, double phi)
        {
            uint instance = Hash(key, 1) % InstanceCount;
            double shift = (Hash(key, 2) & 0xffffff) / (double)0x1000000;
            double scale = 400.0 / Math.Max(400.0, wavelengthNanometers);
            double width = 2 * Math.PI * WavelengthRatio, step = width / PhiSize;
            double u = (phi < 0 ? phi + 2 * Math.PI : phi) * scale / step + shift * PhiSize;
            int rows = RowCount();
            double v = (theta * scale + Math.PI / 2) / step;
            v = Math.Max(0, Math.Min(rows - 1.001, v));
            int row = (int)v;
            double fy = v - row;
            double ux = u - Math.Floor(u / PhiSize) * PhiSize;
            int x0 = (int)ux, x1 = (x0 + 1) % PhiSize;
            double fx = ux - x0;
            float[] tile = tiles[instance];
            double a = tile[row * PhiSize + x0] * (1 - fx) + tile[row * PhiSize + x1] * fx;
            double b = tile[(row + 1) * PhiSize + x0] * (1 - fx) + tile[(row + 1) * PhiSize + x1] * fx;
            return a * (1 - fy) + b * fy;
        }

        private static int RowCount()
        {
            double step = 2 * Math.PI * WavelengthRatio / PhiSize;
            return (int)Math.Ceiling(Math.PI / step) + 2;
        }

        // A tile: the two fields from white noise through the Gaussian spectrum of the correlation angle, the quadratic form, and the
        // filter along phi of the width 1 / cos(theta) (in tile cells)
        private static float[] Tile(double correlationAngle, int seed)
        {
            double step = 2 * Math.PI * WavelengthRatio / PhiSize;
            Random random = new Random(seed);
            double[] re = new double[PhiSize * ThetaSize], im = new double[PhiSize * ThetaSize];
            for (int i = 0; i < re.Length; ++i)
            {
                re[i] = FiberWave.RandomNormal(random);
                im[i] = FiberWave.RandomNormal(random);
            }
            Transform2D(re, im, false);
            for (int t = 0; t < ThetaSize; ++t)
            {
                double ft = (t <= ThetaSize / 2 ? t : t - ThetaSize) / (ThetaSize * step);
                for (int p = 0; p < PhiSize; ++p)
                {
                    double fp = (p <= PhiSize / 2 ? p : p - PhiSize) / (PhiSize * step);
                    double g = Math.Exp(-Math.PI * Math.PI * correlationAngle * correlationAngle * (ft * ft + fp * fp));
                    re[t * PhiSize + p] *= g;
                    im[t * PhiSize + p] *= g;
                }
            }
            Transform2D(re, im, true);
            double sumSquares = 0;
            for (int i = 0; i < re.Length; ++i)
            {
                sumSquares += re[i] * re[i] + im[i] * im[i];
            }
            double norm = Math.Sqrt(sumSquares / (2.0 * re.Length));
            int rows = RowCount();
            float[] result = new float[rows * PhiSize];
            double[] line = new double[PhiSize];
            for (int row = 0; row < rows; ++row)
            {
                double theta = Math.Max(-Math.PI / 2, Math.Min(Math.PI / 2, -Math.PI / 2 + row * step));
                int source = row % ThetaSize;
                for (int p = 0; p < PhiSize; ++p)
                {
                    double r = re[source * PhiSize + p] / norm, i = im[source * PhiSize + p] / norm;
                    line[p] = 0.5 * (r * r + i * i);
                }
                int width = Math.Max(1, (int)Math.Round(1 / Math.Max(0.1, Math.Cos(theta))));
                for (int p = 0; p < PhiSize; ++p)
                {
                    double sum = 0;
                    for (int d = -(width / 2); d <= width / 2 - (width % 2 == 0 ? 1 : 0); ++d)
                    {
                        sum += line[(p + d + PhiSize) % PhiSize];
                    }
                    result[row * PhiSize + p] = (float)(sum / width);
                }
            }
            return result;
        }

        private static void Transform2D(double[] re, double[] im, bool inverse)
        {
            double[] rowRe = new double[PhiSize], rowIm = new double[PhiSize];
            for (int t = 0; t < ThetaSize; ++t)
            {
                Array.Copy(re, t * PhiSize, rowRe, 0, PhiSize);
                Array.Copy(im, t * PhiSize, rowIm, 0, PhiSize);
                FabricFft.Transform(rowRe, rowIm, inverse);
                Array.Copy(rowRe, 0, re, t * PhiSize, PhiSize);
                Array.Copy(rowIm, 0, im, t * PhiSize, PhiSize);
            }
            double[] columnRe = new double[ThetaSize], columnIm = new double[ThetaSize];
            for (int p = 0; p < PhiSize; ++p)
            {
                for (int t = 0; t < ThetaSize; ++t)
                {
                    columnRe[t] = re[t * PhiSize + p];
                    columnIm[t] = im[t * PhiSize + p];
                }
                FabricFft.Transform(columnRe, columnIm, inverse);
                for (int t = 0; t < ThetaSize; ++t)
                {
                    re[t * PhiSize + p] = columnRe[t];
                    im[t * PhiSize + p] = columnIm[t];
                }
            }
            if (inverse)
            {
                double scale = 1.0 / (PhiSize * (double)ThetaSize);
                for (int i = 0; i < re.Length; ++i)
                {
                    re[i] *= scale;
                    im[i] *= scale;
                }
            }
        }

        // The cache of the noise of a fiber: tiles are made once for each radius and index
        public static FabricNoise Get(double fiberRadius, double eta, Action<string> log)
        {
            string key = fiberRadius.ToString("R") + "/" + eta.ToString("R");
            lock (cache)
            {
                if (!cache.TryGetValue(key, out FabricNoise noise))
                {
                    noise = new FabricNoise(fiberRadius, eta, log);
                    cache[key] = noise;
                }
                return noise;
            }
        }

        // The direction at which the reflection noise is queried: the half vector between the incident direction (0, cos theta_i, sin
        // theta_i) and the outgoing one of the ply is the one between the nominal incident direction (0, 1, 0) and the queried one
        // (equation S.40)
        public static void MemoryEffect(double thetaI, double ox, double oy, double oz, out double theta, out double phi)
        {
            double ix = 0, iy = Math.Cos(thetaI), iz = Math.Sin(thetaI);
            double hx = ix + ox, hy = iy + oy, hz = iz + oz;
            double length = Math.Sqrt(hx * hx + hy * hy + hz * hz);
            double qx, qy, qz;
            if (length < 1e-6)
            {
                qx = ox;
                qy = oy;
                qz = oz;
            }
            else
            {
                hx /= length;
                hy /= length;
                hz /= length;
                // (2 (h . n) h - n of the nominal direction n = (0, 1, 0))
                qx = 2 * hy * hx;
                qy = 2 * hy * hy - 1;
                qz = 2 * hy * hz;
            }
            theta = Math.Asin(Math.Max(-1, Math.Min(1, qz)));
            phi = Math.Atan2(qy, qx);
        }

        private static readonly Dictionary<string, FabricNoise> cache = new Dictionary<string, FabricNoise>();
        private readonly float[][] reflection, high;
    }

    internal static class YarnConstants
    {
        public const double BeamWaist = 10;
    }
}

// (not in pbrt-v4) fabricwave.cs
//
// The scattering of a Gaussian beam by a circular fiber, from the exact solution of the wave equation for a cylinder (the Lorenz-Mie
// series for the electric field along the axis, summed over the partial waves of the beam), and the statistics of the speckle of
// its far field: the power spectral density of the noise functions of the wave optics augmentation (section 6.2 of the paper).

using System;
using System.Numerics;

namespace pbrt
{
    // FabricBessel Definition
    public static class FabricBessel
    {
        // J_n(z) for n = 0..count - 1, by the downward recurrence of Miller, normalized by J_0 + 2 sum J_2k = 1
        public static Complex[] J(int count, Complex z)
        {
            int start = Math.Max(count, (int)Complex.Abs(z)) + 40;
            if ((start & 1) == 1)
            {
                ++start;
            }
            Complex[] values = new Complex[count];
            Complex next = Complex.Zero, current = new Complex(1e-30, 0);
            Complex sum = Complex.Zero;
            for (int k = start; k >= 1; --k)
            {
                // current = J_k (unnormalized), next = J_{k+1}
                if (k < count)
                {
                    values[k] = current;
                }
                if ((k & 1) == 0)
                {
                    sum += 2 * current;
                }
                Complex previous = 2.0 * k / z * current - next;
                next = current;
                current = previous;
                if (Complex.Abs(current) > 1e200)
                {
                    current *= 1e-200;
                    next *= 1e-200;
                    sum *= 1e-200;
                    for (int j = k; j < count; ++j)
                    {
                        values[j] *= 1e-200;
                    }
                }
            }
            // current = J_0 (unnormalized)
            values[0] = current;
            sum += current;
            for (int k = 0; k < count; ++k)
            {
                values[k] /= sum;
            }
            return values;
        }

        // J_n(x) and Y_n(x) for n = 0..count - 1 of a real x >= 20 (the Hankel expansions for orders 0 and 1, then the upward recurrence of Y)
        public static void JY(int count, double x, out double[] j, out double[] y)
        {
            if (x < 20)
            {
                throw new ArgumentException("The size of the fiber relative to the wavelength is too small for the wave solver.");
            }
            Complex[] jc = J(count, x);
            j = new double[count];
            for (int n = 0; n < count; ++n)
            {
                j[n] = jc[n].Real;
            }
            y = new double[count];
            y[0] = HankelY(0, x);
            if (count > 1)
            {
                y[1] = HankelY(1, x);
            }
            for (int n = 1; n + 1 < count; ++n)
            {
                y[n + 1] = 2.0 * n / x * y[n] - y[n - 1];
            }
        }

        private static double HankelY(int order, double x)
        {
            double mu = 4.0 * order * order;
            double p = 1, q = 0;
            double term = 1;
            double eightX = 8 * x;
            double previousMagnitude = double.MaxValue;
            for (int k = 1; k < 60; ++k)
            {
                // term_k = term_{k-1} * (mu - (2k-1)^2) / (k * 8x)
                term *= (mu - (2.0 * k - 1) * (2.0 * k - 1)) / (k * eightX);
                double magnitude = Math.Abs(term);
                if (magnitude > previousMagnitude || magnitude < 1e-17)
                {
                    break;
                }
                previousMagnitude = magnitude;
                int phase = k & 3;
                // k odd: Q gets +term (k = 1), -term (k = 3); k even: P gets -term (k = 2), +term (k = 4)
                if (phase == 1)
                {
                    q += term;
                }
                else if (phase == 2)
                {
                    p -= term;
                }
                else if (phase == 3)
                {
                    q -= term;
                }
                else
                {
                    p += term;
                }
            }
            double chi = x - (order / 2.0 + 0.25) * Math.PI;
            return Math.Sqrt(2 / (Math.PI * x)) * (p * Math.Sin(chi) + q * Math.Cos(chi));
        }
    }

    // FiberWave Definition
    public static class FiberWave
    {
        // The Lorenz-Mie coefficients b_n of an infinite cylinder (radius in micrometers, wavelength in micrometers, relative index m)
        // for light polarized along its axis, n = 0 .. count - 1
        public static Complex[] Coefficients(double radius, double wavelength, Complex m, out int count)
        {
            double x = 2 * Math.PI * radius / wavelength;
            count = (int)Math.Ceiling(x + 4 * Math.Pow(x, 1.0 / 3.0) + 12);
            FabricBessel.JY(count + 1, x, out double[] j, out double[] y);
            Complex[] jm = FabricBessel.J(count + 1, m * x);
            Complex[] b = new Complex[count];
            for (int n = 0; n < count; ++n)
            {
                // J_n' = J_{n-1} - n/z J_n, with J_{-1} = -J_1 for n = 0
                double jPrime = n == 0 ? -j[1] : j[n - 1] - n / x * j[n];
                double yPrime = n == 0 ? -y[1] : y[n - 1] - n / x * y[n];
                Complex jmPrime = n == 0 ? -jm[1] : jm[n - 1] - n / (m * x) * jm[n];
                Complex h = new Complex(j[n], y[n]), hPrime = new Complex(jPrime, yPrime);
                b[n] = (m * jmPrime * j[n] - jm[n] * jPrime) / (m * jmPrime * h - jm[n] * hPrime);
            }
            return b;
        }

        // The intensity of the far field of the beam of the waist w0 (micrometers) whose center is the distance h (micrometers) from the
        // axis of the fiber, to the directions phi (radians from the direction of the beam, pi is backward)
        public static double[] Intensity(Complex[] b, int count, double wavelength, double waist, double h, double[] phi)
        {
            double k = 2 * Math.PI / wavelength;
            double[] beam = new double[2 * count - 1];
            for (int n = -(count - 1); n <= count - 1; ++n)
            {
                double s = (n + k * h) / (k * waist);
                beam[n + count - 1] = Math.Exp(-s * s);
            }
            double[] result = new double[phi.Length];
            for (int i = 0; i < phi.Length; ++i)
            {
                Complex sum = b[0] * beam[count - 1];
                for (int n = 1; n < count; ++n)
                {
                    sum += b[n] * (beam[count - 1 + n] * Complex.FromPolarCoordinates(1, n * phi[i]) + beam[count - 1 - n] * Complex.FromPolarCoordinates(1, -n * phi[i]));
                }
                result[i] = sum.Real * sum.Real + sum.Imaginary * sum.Imaginary;
            }
            return result;
        }

        public static double RandomNormal(Random random)
        {
            double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        // The power spectral density of the speckle of the intensity of a set of fibers: the intensities of 200 instances (the beam center
        // uniform across the fiber, the radius varied by 3%) are divided by their mean at each angle; the correlation of that ratio at two
        // angles of the same instance is 1 + |rho|^2 for a Gaussian field of correlation rho, which gives |rho| and its spectrum. The result
        // is the correlation length L (radians) of the Gaussian correlation exp(-angle^2 / (2 L^2)) with the same decay.
        public static double SpeckleAngle(double radius, double wavelength, Complex index, double waist, bool subtractBlack, Complex blackIndex, int samples, int instances, int seed)
        {
            Random random = new Random(seed);
            double[] phi = new double[samples];
            for (int i = 0; i < samples; ++i)
            {
                phi[i] = 2 * Math.PI * i / samples;
            }
            double[][] intensity = new double[instances][];
            for (int n = 0; n < instances; ++n)
            {
                double[] white = null;
                for (int attempt = 0; attempt < 50 && white == null; ++attempt)
                {
                    double r = radius * (1 + 0.03 * RandomNormal(random));
                    double h = (2 * random.NextDouble() - 1) * radius * 1.1;
                    Complex[] b = Coefficients(r, wavelength, index, out int count);
                    double[] candidate = Intensity(b, count, wavelength, waist, h, phi);
                    if (subtractBlack)
                    {
                        Complex[] bb = Coefficients(r, wavelength, blackIndex, out int countBlack);
                        double[] black = Intensity(bb, countBlack, wavelength, waist, h, phi);
                        for (int i = 0; i < samples; ++i)
                        {
                            candidate[i] = Math.Max(0, candidate[i] - black[i]);
                        }
                    }
                    bool finite = true;
                    for (int i = 0; i < samples && finite; ++i)
                    {
                        finite = !double.IsNaN(candidate[i]) && !double.IsInfinity(candidate[i]);
                    }
                    if (finite)
                    {
                        white = candidate;
                    }
                }
                intensity[n] = white;
            }
            if (Environment.GetEnvironmentVariable("FABRIC_WAVE_DEBUG") != null)
            {
                int bad = 0;
                double total = 0;
                for (int n = 0; n < instances; ++n)
                {
                    for (int i = 0; i < samples; ++i)
                    {
                        if (double.IsNaN(intensity[n][i]) || double.IsInfinity(intensity[n][i]))
                        {
                            ++bad;
                        }
                        else
                        {
                            total += intensity[n][i];
                        }
                    }
                }
                Console.Error.WriteLine("speckle instances: nonfinite " + bad + " mean intensity " + total / (instances * samples));
            }
            return SpectrumOfInstances(intensity, 0.08 / (2 * Math.PI / samples)) * (2 * Math.PI / samples);
        }

        // The correlation of the instances of the intensity at the samples of the angle and its spectrum (the lags 0 .. samples / 2 in
        // cycles per sample), as described above. windowRadians is the width of the window of the local mean, in samples of 2 pi / count
        // for the sampling of the full circle (windowSamples = windowRadians / step).
        public static double SpectrumOfInstances(double[][] intensity, double windowSamples)
        {
            int instances = intensity.Length, samples = intensity[0].Length;
            double[] mean = new double[samples];
            for (int n = 0; n < instances; ++n)
            {
                for (int i = 0; i < samples; ++i)
                {
                    mean[i] += intensity[n][i] / instances;
                }
            }
            // The autocorrelation of the ratio of each instance to its own local mean (a Gaussian window of 0.08 radians, wide compared
            // with the speckle): the slow variations of the envelope are those of the scattering function, which the noise multiplies
            double[] correlation = new double[samples];
            double[] re = new double[samples], im = new double[samples];
            double[] ratioMean = new double[1];
            for (int n = 0; n < instances; ++n)
            {
                for (int i = 0; i < samples; ++i)
                {
                    re[i] = intensity[n][i];
                    im[i] = 0;
                }
                FabricFft.Transform(re, im, false);
                for (int i = 0; i < samples; ++i)
                {
                    double f = (i <= samples / 2 ? i : i - samples) / (double)samples;
                    double g = Math.Exp(-2 * Math.PI * Math.PI * windowSamples * windowSamples * f * f);
                    re[i] *= g;
                    im[i] *= g;
                }
                FabricFft.Transform(re, im, true);
                double[] ratio = new double[samples];
                double ratioSum = 0;
                for (int i = 0; i < samples; ++i)
                {
                    double smooth = re[i] / samples;
                    ratio[i] = smooth > 1e-12 * (1 + mean[i]) ? intensity[n][i] / smooth : 1;
                    ratio[i] = Math.Min(ratio[i], 50);
                    ratioSum += ratio[i] / samples;
                }
                ratioMean[0] += ratioSum / instances;
                for (int i = 0; i < samples; ++i)
                {
                    re[i] = ratio[i];
                    im[i] = 0;
                }
                FabricFft.Transform(re, im, false);
                for (int i = 0; i < samples; ++i)
                {
                    re[i] = re[i] * re[i] + im[i] * im[i];
                    im[i] = 0;
                }
                FabricFft.Transform(re, im, true);
                for (int i = 0; i < samples; ++i)
                {
                    correlation[i] += re[i] / samples / samples / instances;
                }
            }
            double meanSquare = ratioMean[0] * ratioMean[0];
            for (int i = 0; i < samples; ++i)
            {
                correlation[i] = correlation[i] / meanSquare;
            }
            if (Environment.GetEnvironmentVariable("FABRIC_WAVE_DEBUG") != null)
            {
                Console.Error.WriteLine("correlation lags 0 1 2 4 8 16 64 512: " + correlation[0] + " " + correlation[1] + " " + correlation[2] + " " + correlation[4] + " " + correlation[8] + " " + correlation[16] + " " + correlation[64] + " " + correlation[512]);
            }
            // |rho(lag)| = sqrt(C(lag) / C(0)) with C = autocorrelation - 1 (the mean of the ratio is one); the Gaussian field whose
            // correlation exp(-lag^2 / (2 L^2)) first reaches the value of rho at the lag where rho falls to exp(-1/2) has the length L
            double c0 = correlation[0] - 1;
            double previousRho = 1;
            double length = samples;
            for (int i = 1; i < samples / 2; ++i)
            {
                double rho = c0 > 0 ? Math.Sqrt(Math.Max(0, (correlation[i] - 1) / c0)) : 0;
                // (a slowly varying rho: the average over three lags removes the noise of the estimate)
                double rhoNext = c0 > 0 ? Math.Sqrt(Math.Max(0, (correlation[i + 1] - 1) / c0)) : 0;
                double smooth = (previousRho + rho + rhoNext) / 3;
                if (smooth < Math.Exp(-0.5))
                {
                    double t = (previousRho - Math.Exp(-0.5)) / Math.Max(1e-12, previousRho - smooth);
                    length = i - 1 + Math.Max(0, Math.Min(1, t));
                    break;
                }
                previousRho = smooth;
            }
            return length;
        }

        // The spectrum of the speckle of the reflection of a rough fiber, in the physical optics approximation (the reflected field is the
        // integral over the lit part of the surface of the local reflection with the phase of its height, for a Gaussian beam), for the
        // directions of the backward half (samples of 0.5 pi / ... the same angular step as the full circle of fullSamples samples)
        public static double RoughReflectionAngle(double radius, double wavelength, double waist, int fullSamples, int instances, int seed, double roughness, double correlationLength)
        {
            Random random = new Random(seed);
            int samples = fullSamples / 2;
            double step = 2 * Math.PI / fullSamples;
            double k = 2 * Math.PI / wavelength;
            int surfaceCount = 4096;
            double[][] intensity = new double[instances][];
            double[] heightRe = new double[surfaceCount], heightIm = new double[surfaceCount];
            double arcStep = 2 * Math.PI * radius / surfaceCount;
            for (int n = 0; n < instances; ++n)
            {
                // The random heights: white noise through a Gaussian correlation, normalized to the roughness (a periodic curve)
                for (int i = 0; i < surfaceCount; ++i)
                {
                    heightRe[i] = RandomNormal(random);
                    heightIm[i] = 0;
                }
                FabricFft.Transform(heightRe, heightIm, false);
                for (int i = 0; i < surfaceCount; ++i)
                {
                    double f = (i <= surfaceCount / 2 ? i : i - surfaceCount) / (surfaceCount * arcStep);
                    double g = Math.Exp(-Math.PI * Math.PI * correlationLength * correlationLength * f * f);
                    heightRe[i] *= g;
                    heightIm[i] *= g;
                }
                FabricFft.Transform(heightRe, heightIm, true);
                double variance = 0;
                for (int i = 0; i < surfaceCount; ++i)
                {
                    variance += heightRe[i] * heightRe[i] / surfaceCount;
                }
                double scale = roughness / Math.Sqrt(variance);
                double h = (2 * random.NextDouble() - 1) * radius * 1.1;
                // The lit points: weight, position
                int lit = 0;
                double[] px = new double[surfaceCount], py = new double[surfaceCount], weight = new double[surfaceCount];
                for (int i = 0; i < surfaceCount; ++i)
                {
                    double theta = 2 * Math.PI * i / surfaceCount;
                    double c = Math.Cos(theta), sn = Math.Sin(theta);
                    if (c >= -0.02)
                    {
                        continue;
                    }
                    double r = radius + heightRe[i] * scale;
                    px[lit] = r * c;
                    py[lit] = r * sn;
                    double beam = Math.Exp(-(r * sn - h) * (r * sn - h) / (waist * waist));
                    weight[lit] = -c * beam * arcStep;
                    ++lit;
                }
                double[] result = new double[samples];
                for (int j = 0; j < samples; ++j)
                {
                    double phi = Math.PI / 2 + (j + 0.5) * step;
                    double ox = Math.Cos(phi), oy = Math.Sin(phi);
                    double re = 0, im = 0;
                    for (int i = 0; i < lit; ++i)
                    {
                        double phase = k * ((1 - ox) * px[i] - oy * py[i]);
                        re += weight[i] * Math.Cos(phase);
                        im += weight[i] * Math.Sin(phase);
                    }
                    result[j] = re * re + im * im;
                }
                intensity[n] = result;
            }
            return SpectrumOfInstances(intensity, 0.08 / step) * step;
        }
    }

    // FabricFft Definition
    public static class FabricFft
    {
        // In-place radix-2 transform (the inverse without the division by the length)
        public static void Transform(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; ++i)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1)
                {
                    j ^= bit;
                }
                j ^= bit;
                if (i < j)
                {
                    double t = re[i];
                    re[i] = re[j];
                    re[j] = t;
                    t = im[i];
                    im[i] = im[j];
                    im[j] = t;
                }
            }
            for (int length = 2; length <= n; length <<= 1)
            {
                double angle = 2 * Math.PI / length * (inverse ? 1 : -1);
                double wr = Math.Cos(angle), wi = Math.Sin(angle);
                for (int i = 0; i < n; i += length)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < length / 2; ++k)
                    {
                        int a = i + k, b = i + k + length / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr;
                        im[b] = im[a] - xi;
                        re[a] += xr;
                        im[a] += xi;
                        double nr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = nr;
                    }
                }
            }
        }
    }
}

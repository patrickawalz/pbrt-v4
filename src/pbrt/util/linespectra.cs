// (not in pbrt-v4) linespectra.cs

using System;

namespace pbrt
{
    // The Faddeeva function w(z) = exp(-z^2) erfc(-i z) of the upper half plane, by the rational approximation of Weideman (1994,
    // "Computation of the complex error function", SIAM J. Numer. Anal. 31) with 32 terms: the error is about 1e-13 and it is the
    // function behind the Voigt profile
    public static class Faddeeva
    {
        private const int Terms = 32;
        private static readonly double length = Math.Sqrt(Terms / Math.Sqrt(2.0));
        private static readonly double[] coefficients = ComputeCoefficients();

        // The coefficients of the polynomial (highest degree first), from the DFT of the samples of exp(-t^2) (L^2 + t^2) at the
        // tangent map of the angles of the unit circle
        private static double[] ComputeCoefficients()
        {
            int m = 2 * Terms;
            int m2 = 2 * m;
            double[] f = new double[m2];
            for (int j = 1; j < m2; ++j)
            {
                int k = j - m;
                double theta = k * Math.PI / m;
                double t = length * Math.Tan(theta / 2);
                f[j] = Math.Exp(-t * t) * (length * length + t * t);
            }
            // fftshift of the samples, and the real part of the DFT of them
            double[] raw = new double[Terms + 1];
            for (int q = 1; q <= Terms; ++q)
            {
                double sum = 0;
                for (int s = 0; s < m2; ++s)
                {
                    double g = f[(s + m) % m2];
                    sum += g * Math.Cos(2 * Math.PI * q * s / m2);
                }
                raw[q] = sum / m2;
            }
            double[] a = new double[Terms];
            for (int i = 0; i < Terms; ++i)
            {
                a[i] = raw[Terms - i];
            }
            return a;
        }

        // Re and Im of w(x + i y) for y >= 0
        public static void Evaluate(double x, double y, out double re, out double im)
        {
            // Z = (L + i z) / (L - i z) with z = x + i y: i z = -y + i x
            double numeratorRe = length - y, numeratorIm = x;
            double denominatorRe = length + y, denominatorIm = -x;
            double d2 = denominatorRe * denominatorRe + denominatorIm * denominatorIm;
            double zRe = (numeratorRe * denominatorRe + numeratorIm * denominatorIm) / d2;
            double zIm = (numeratorIm * denominatorRe - numeratorRe * denominatorIm) / d2;
            // The polynomial of Z by Horner's rule
            double pRe = coefficients[0], pIm = 0;
            for (int i = 1; i < Terms; ++i)
            {
                double nRe = pRe * zRe - pIm * zIm + coefficients[i];
                double nIm = pRe * zIm + pIm * zRe;
                pRe = nRe;
                pIm = nIm;
            }
            // w = 2 p / (L - i z)^2 + (1 / sqrt(pi)) / (L - i z); L - i z = denominator
            double inv2Re = (denominatorRe * denominatorRe - denominatorIm * denominatorIm) / (d2 * d2);
            double inv2Im = (-2 * denominatorRe * denominatorIm) / (d2 * d2);
            double invRe = denominatorRe / d2, invIm = -denominatorIm / d2;
            re = 2 * (pRe * inv2Re - pIm * inv2Im) + invRe / Math.Sqrt(Math.PI);
            im = 2 * (pRe * inv2Im + pIm * inv2Re) + invIm / Math.Sqrt(Math.PI);
        }
    }

    // scale gamma^2 / ((lambda - center)^2 + gamma^2), with gamma = fwhm / 2: the profile of a spectral line that the lifetime or the
    // pressure of a gas broadens, with the tails that fall slowly, as 1 / (lambda - center)^2. The peak is the scale.
    public sealed class LorentzianSpectrum : Spectrum
    {
        public LorentzianSpectrum(Float center, Float fwhm, Float scale)
        {
            this.center = center;
            this.halfWidth = std.max<Float>(fwhm * 0.5f, 1e-6f);
            this.scale = scale;
        }

        public override Float Evaluate(Float lambda)
        {
            double x = (double)lambda - center;
            double g2 = (double)halfWidth * halfWidth;
            return (Float)(scale * g2 / (x * x + g2));
        }

        public override Float MaxValue()
        {
            return std.max<Float>(scale, 0);
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum();
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        // Exact: scale gamma (atan((b - center) / gamma) - atan((a - center) / gamma))
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            double g = halfWidth;
            return scale * g * (Math.Atan((lambdaMax - center) / g) - Math.Atan((lambdaMin - center) / g));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LorentzianSpectrum center: %f fwhm: %f scale: %f ]", center, 2 * halfWidth, scale);
        }

        private readonly Float center, halfWidth, scale;
    }

    // The Voigt profile, the convolution of a Gaussian (the standard deviation sigma: the motion of the atoms) and a Lorentzian (the half
    // width gamma: the pressure and the lifetime), as a peak value of the scale: the real part of the Faddeeva function w((x + i gamma) /
    // (sigma sqrt 2)) over its value at x = 0. For sigma = 0 it is the Lorentzian and for gamma = 0 the Gaussian. It has no closed
    // form of the integral: the default is used.
    public sealed class VoigtSpectrum : Spectrum
    {
        public VoigtSpectrum(Float center, Float sigma, Float gamma, Float scale)
        {
            this.center = center;
            this.sigma = std.max<Float>(sigma, 0);
            this.gamma = std.max<Float>(gamma, 0);
            this.scale = scale;
            if (this.sigma < 1e-6f && this.gamma < 1e-6f)
            {
                this.gamma = 1e-6f;
            }
            peak = Profile(0);
        }

        public override Float Evaluate(Float lambda)
        {
            return (Float)(scale * Profile((double)lambda - center) / peak);
        }

        // The maximum is at the center
        public override Float MaxValue()
        {
            return std.max<Float>(scale, 0);
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum();
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ VoigtSpectrum center: %f sigma: %f gamma: %f scale: %f ]", center, sigma, gamma, scale);
        }

        // The profile with an area of 1 (not the peak value of the scale)
        private double Profile(double x)
        {
            if (sigma < 1e-6f)
            {
                return gamma / (Math.PI * (x * x + (double)gamma * gamma));
            }
            double s = sigma * Math.Sqrt(2);
            double re, im;
            Faddeeva.Evaluate(x / s, gamma / s, out re, out im);
            return re / (sigma * Math.Sqrt(2 * Math.PI));
        }

        private readonly Float center, sigma, gamma, scale;
        private readonly double peak;
    }
}

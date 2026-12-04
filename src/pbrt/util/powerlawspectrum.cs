// (not in pbrt-v4) powerlawspectrum.cs

using System;

namespace pbrt
{
    // scale (lambda / reference)^-exponent, lambda in nm: Rayleigh scattering is the exponent 4, the aerosols of the Angstrom law have
    // the exponent of 1 and near it, and 0 is a constant. The value at the reference wavelength is the scale.
    public sealed class PowerLawSpectrum : Spectrum
    {
        public PowerLawSpectrum(Float scale, Float exponent, Float reference)
        {
            if (!(reference > 0))
            {
                throw new ArgumentException("The reference wavelength of a power law must be above zero.");
            }
            this.scale = scale;
            this.exponent = exponent;
            this.reference = reference;
        }

        public override Float Evaluate(Float lambda)
        {
            if (!(lambda > 0))
            {
                return 0;
            }
            return (Float)(scale * Math.Pow(lambda / reference, -(double)exponent));
        }

        // The maximum over the wavelengths of pbrt: at the short end for a falling curve, at the long end for a rising one
        public override Float MaxValue()
        {
            Float atShort = Evaluate(pbrt.Lambda_min), atLong = Evaluate(pbrt.Lambda_max);
            return std.max(std.max(atShort, atLong), 0);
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

        // Exact: the integral of scale (l / r)^-a is scale r^a l^(1 - a) / (1 - a), and scale r ln(l) for a = 1
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            // The curve is not defined at 0 and below: the integral is of the positive wavelengths
            double a = Math.Max(lambdaMin, 0), b = lambdaMax;
            double e = exponent;
            if (Math.Abs(e - 1) < 1e-9)
            {
                return a > 0 ? scale * reference * (Math.Log(b) - Math.Log(a)) : double.PositiveInfinity;
            }
            double k = scale * Math.Pow(reference, e) / (1 - e);
            if (e > 1 && a == 0)
            {
                return double.PositiveInfinity;
            }
            return k * (Math.Pow(b, 1 - e) - Math.Pow(a, 1 - e));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ PowerLawSpectrum scale: %f exponent: %f reference: %f ]", scale, exponent, reference);
        }

        private readonly Float scale, exponent, reference;
    }
}

// (not in pbrt-v4) spectrum_composite.cs

using System;
using System.Collections.Generic;

namespace pbrt
{
    // A spectrum multiplied by a number
    public sealed class ScaledSpectrum : Spectrum
    {
        public ScaledSpectrum(Spectrum spectrum, Float scale)
        {
            this.spectrum = spectrum;
            this.scale = scale;
        }

        public override Float Evaluate(Float lambda)
        {
            return scale * spectrum.Evaluate(lambda);
        }

        public override Float MaxValue()
        {
            return std.abs(scale) * spectrum.MaxValue();
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            return scale * spectrum.Sample(lambda);
        }

        // Exact if the spectrum has a closed form: the integral is linear
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            return scale * spectrum.Integral(lambdaMin, lambdaMax);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ScaledSpectrum scale: %f spectrum: %s ]", scale, spectrum.ToString());
        }

        private readonly Spectrum spectrum;
        private readonly Float scale;
    }

    // The weighted sum of spectra: an LED as the blue Gaussian of the chip and the broad bump of the phosphor, a mixture of pigments
    public sealed class SumSpectrum : Spectrum
    {
        public SumSpectrum(Spectrum[] terms, Float[] weights)
        {
            this.terms = terms;
            this.weights = weights;
        }

        public override Float Evaluate(Float lambda)
        {
            Float sum = 0;
            for (int i = 0; i < terms.Length; ++i)
            {
                sum += weights[i] * terms[i].Evaluate(lambda);
            }
            return sum;
        }

        // The bound of the sum: the sum of the bounds of the terms
        public override Float MaxValue()
        {
            Float sum = 0;
            for (int i = 0; i < terms.Length; ++i)
            {
                sum += std.abs(weights[i]) * terms[i].MaxValue();
            }
            return sum;
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum sum = new SampledSpectrum(0f);
            for (int i = 0; i < terms.Length; ++i)
            {
                sum += weights[i] * terms[i].Sample(lambda);
            }
            return sum;
        }

        // The sum of the integrals of the terms, exact for the terms that have a closed form
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            double sum = 0;
            for (int i = 0; i < terms.Length; ++i)
            {
                sum += weights[i] * terms[i].Integral(lambdaMin, lambdaMax);
            }
            return sum;
        }

        public override string ToString()
        {
            string s = "[ SumSpectrum";
            for (int i = 0; i < terms.Length; ++i)
            {
                s += pbrt.StringPrintf(" %f * %s", weights[i], terms[i].ToString());
            }
            return s + " ]";
        }

        private readonly Spectrum[] terms;
        private readonly Float[] weights;
    }

    // The product of two spectra: a filter in front of a light, the reflectance of a surface under a tinted coating. It has no closed
    // form of the integral, which is integrated numerically.
    public sealed class ProductSpectrum : Spectrum
    {
        public ProductSpectrum(Spectrum first, Spectrum second)
        {
            this.first = first;
            this.second = second;
        }

        public override Float Evaluate(Float lambda)
        {
            return first.Evaluate(lambda) * second.Evaluate(lambda);
        }

        public override Float MaxValue()
        {
            return first.MaxValue() * second.MaxValue();
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            return first.Sample(lambda) * second.Sample(lambda);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ProductSpectrum %s * %s ]", first.ToString(), second.ToString());
        }

        private readonly Spectrum first, second;
    }

    // (1 - t) first + t second
    public sealed class LerpSpectrum : Spectrum
    {
        public LerpSpectrum(Spectrum first, Spectrum second, Float t)
        {
            this.first = first;
            this.second = second;
            this.t = t;
        }

        public override Float Evaluate(Float lambda)
        {
            return (1 - t) * first.Evaluate(lambda) + t * second.Evaluate(lambda);
        }

        public override Float MaxValue()
        {
            return std.abs(1 - t) * first.MaxValue() + std.abs(t) * second.MaxValue();
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            return (1 - t) * first.Sample(lambda) + t * second.Sample(lambda);
        }

        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            return (1 - t) * first.Integral(lambdaMin, lambdaMax) + t * second.Integral(lambdaMin, lambdaMax);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LerpSpectrum t: %f %s %s ]", t, first.ToString(), second.ToString());
        }

        private readonly Spectrum first, second;
        private readonly Float t;
    }

    // The scene parameter types that combine the spectra of other parameters of the same shape or material, by name. The values are the
    // names (strings), and the numbers are the float parameter of the name of the combination and a suffix:
    //   "sum <name>"     [ "a" "b" ... ]  with "float <name>weights" [ wa wb ... ] (one weight for each name, or 1 for all if absent)
    //   "scaled <name>"  [ "a" ]          with "float <name>scale"
    //   "product <name>" [ "a" "b" ]
    //   "lerp <name>"    [ "a" "b" ]      with "float <name>t"   ((1 - t) a + t b)
    public static class CompositeSpectra
    {
        public static readonly string[] Types = new string[] { "sum", "scaled", "product", "lerp" };

        public static bool IsType(string type)
        {
            foreach (string t in Types)
            {
                if (t == type)
                {
                    return true;
                }
            }
            return false;
        }

        public static Spectrum Create(string type, string name, List<string> names, List<Float> numbers, Func<string, Spectrum> resolve, FileLoc loc)
        {
            if (type == "sum")
            {
                if (names.Count < 1 || (numbers.Count != 0 && numbers.Count != names.Count))
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("\"sum %s\" needs the names of the spectra, and a number of weights that is zero or the number of names.", name));
                }
                Spectrum[] terms = new Spectrum[names.Count];
                Float[] weights = new Float[names.Count];
                for (int i = 0; i < terms.Length; ++i)
                {
                    terms[i] = resolve(names[i]);
                    weights[i] = numbers.Count == 0 ? 1 : numbers[i];
                }
                return new SumSpectrum(terms, weights);
            }
            if (type == "scaled")
            {
                if (names.Count != 1 || numbers.Count != 1)
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("\"scaled %s\" needs one name and one number.", name));
                }
                return new ScaledSpectrum(resolve(names[0]), numbers[0]);
            }
            if (names.Count != 2)
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("\"%s %s\" needs the names of two spectra.", type, name));
            }
            if (type == "product")
            {
                return new ProductSpectrum(resolve(names[0]), resolve(names[1]));
            }
            if (numbers.Count != 1)
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("\"lerp %s\" needs one number, t.", name));
            }
            return new LerpSpectrum(resolve(names[0]), resolve(names[1]), numbers[0]);
        }
    }
}

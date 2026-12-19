// (not in pbrt-v4) emitterwavelengths.cs
//
// The wavelengths of the film by what the lights of the scene emit: West, Georgiev, Gruson and Hachisuka, "Continuous Multiple
// Importance Sampling", SIGGRAPH 2020, section 5. The four wavelengths of a path follow a mixture of two densities: one in proportion to
// the response of the sensor times the spectrum of the power of all the lights, and the density of before. The four are stratified over
// the mixture as a whole (one table, inverted), so that a spectrum of a few bands has a wavelength in each of them. The mixture is
// positive wherever the density of before is, so this is importance sampling of the wavelength and nothing more: unbiased for everything
// in the scene. The estimate of a path is the one that the film already forms from its four
// wavelengths (the sum of f(x, lambda_i) / p(lambda_i) over them), which is the stochastic estimator of the paper whenever the path
// does not depend on the wavelength.
//
// What it is for: lights whose spectrum has narrow bands (fluorescent tubes, coloured diodes). With smooth spectra the gain is mixed.
//
// Parameters of every integrator: "bool emitterwavelengths" (false), "float emitterwavelengthfraction" (0.5: the weight in the mixture
// of the density that follows the lights).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public static class EmitterWavelengthSampling
    {
        // The width of a bin of the table, in nanometres (the fluorescent illuminants of the CIE are tabulated at this spacing)
        private const double BinWidth = 5;

        public static bool Active
        {
            get
            {
                return state != null;
            }
        }

        // Reads the parameters and builds the density from the lights; a scene whose lights have no power in the range of the film is
        // rendered as before
        public static void Configure(ParameterDictionary parameters, Camera camera, List<Light> lights, FileLoc loc)
        {
            bool enabled = parameters.GetOneBool("emitterwavelengths", false);
            Float fraction = parameters.GetOneFloat("emitterwavelengthfraction", 0.5f);
            state = null;
            if (!enabled || camera == null)
            {
                return;
            }
            if (!(fraction > 0) || fraction > 0.95f)
            {
                ErrorExit(loc, "\"emitterwavelengthfraction\" must be above 0 and at most 0.95.");
                return;
            }
            Film film = camera.GetFilm();
            SpectralFilm spectralFilm = film as SpectralFilm;
            double lambdaMin = Lambda_min;
            double lambdaMax = Lambda_max;
            if (spectralFilm != null)
            {
                lambdaMin = spectralFilm.LambdaMin;
                lambdaMax = spectralFilm.LambdaMax;
            }
            PixelSensor sensor = spectralFilm != null ? null : film.GetPixelSensor();
            int binCount = Math.Max(1, (int)Math.Ceiling((lambdaMax - lambdaMin) / BinWidth));
            double width = (lambdaMax - lambdaMin) / binCount;
            double[] power = new double[binCount];
            Span<Float> lambda = stackalloc Float[NSpectrumSamples];
            Span<Float> pdf = stackalloc Float[NSpectrumSamples];
            foreach (Light light in lights)
            {
                for (int first = 0; first < binCount; first += NSpectrumSamples)
                {
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        int bin = Math.Min(first + i, binCount - 1);
                        lambda[i] = (Float)(lambdaMin + (bin + 0.5) * width);
                        pdf[i] = 1;
                    }
                    SampledSpectrum phi = light.Phi(SampledWavelengths.FromSamples(lambda, pdf));
                    for (int i = 0; i < NSpectrumSamples && first + i < binCount; ++i)
                    {
                        double value = phi[i];
                        if (value > 0 && !double.IsInfinity(value))
                        {
                            power[first + i] += value;
                        }
                    }
                }
            }
            double total = 0;
            double[] density = new double[binCount];
            for (int bin = 0; bin < binCount; ++bin)
            {
                Float centre = (Float)(lambdaMin + (bin + 0.5) * width);
                double response = sensor != null ? sensor.ResponseSum(centre) : 1;
                density[bin] = Math.Max(0, response) * power[bin];
                total += density[bin] * width;
            }
            if (!(total > 0) || double.IsInfinity(total))
            {
                Warning(loc, "\"emitterwavelengths\": the lights have no power that the film can see; the wavelengths are sampled as before.");
                return;
            }
            // The mixture, as one table: the density of the lights, and the density of before at the centre of each bin
            double[] before = new double[binCount];
            double beforeTotal = 0;
            for (int bin = 0; bin < binCount; ++bin)
            {
                Float centre = (Float)(lambdaMin + (bin + 0.5) * width);
                before[bin] = spectralFilm != null ? 1 : VisibleWavelengthsPDF(centre);
                beforeTotal += before[bin] * width;
            }
            State built = new State();
            built.lambdaMin = lambdaMin;
            built.lambdaMax = lambdaMax;
            built.width = width;
            built.density = new double[binCount];
            built.cumulative = new double[binCount + 1];
            for (int bin = 0; bin < binCount; ++bin)
            {
                built.density[bin] = fraction * density[bin] / total + (1 - fraction) * before[bin] / beforeTotal;
                built.cumulative[bin + 1] = built.cumulative[bin] + built.density[bin] * width;
            }
            for (int bin = 0; bin < binCount; ++bin)
            {
                built.density[bin] /= built.cumulative[binCount];
            }
            for (int bin = 1; bin <= binCount; ++bin)
            {
                built.cumulative[bin] /= built.cumulative[binCount];
            }
            state = built;
        }

        // Forgets the density, for tests that build several scenes in one process
        public static void Clear()
        {
            state = null;
        }

        // The density of the mixture at a wavelength, per nanometre
        private static double MixtureDensity(State current, double lambda)
        {
            if (lambda < current.lambdaMin || lambda >= current.lambdaMax)
            {
                return 0;
            }
            int bin = Math.Min(current.density.Length - 1, (int)((lambda - current.lambdaMin) / current.width));
            return current.density[bin];
        }

        // The wavelength of the mixture for a uniform number: the bin by its share, uniform within it
        private static double SampleMixture(State current, double u)
        {
            int low = 0;
            int high = current.density.Length;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (current.cumulative[middle] <= u)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            double share = current.cumulative[low + 1] - current.cumulative[low];
            double inside = share > 0 ? (u - current.cumulative[low]) / share : 0.5;
            inside = Math.Min(Math.Max(inside, 0), 0.99999994);
            return current.lambdaMin + (low + inside) * current.width;
        }

        // One wavelength of a film that samples the visible wavelengths, for a uniform number: SampleVisibleWavelengths() while this is off
        public static Float SampleVisibleWavelength(double u)
        {
            State current = state;
            if (current == null)
            {
                return SampleVisibleWavelengths((Float)Math.Min(u, 0.99999994));
            }
            return (Float)SampleMixture(current, u);
        }

        // The density of SampleVisibleWavelength() at a wavelength: VisibleWavelengthsPDF() while this is off
        public static double VisibleWavelengthPDF(Float lambda)
        {
            State current = state;
            if (current == null)
            {
                return VisibleWavelengthsPDF(lambda);
            }
            return MixtureDensity(current, lambda);
        }

        // One wavelength of a film that samples a range uniformly, for a uniform number: the linear interpolation while this is off
        public static Float SampleUniformWavelength(double u, Float lambdaMin, Float lambdaMax)
        {
            State current = state;
            if (current == null)
            {
                return Lerp((Float)u, lambdaMin, lambdaMax);
            }
            return (Float)SampleMixture(current, u);
        }

        // The density of SampleUniformWavelength() at a wavelength
        public static double UniformWavelengthPDF(Float lambda, Float lambdaMin, Float lambdaMax)
        {
            double uniform = lambda >= lambdaMin && lambda <= lambdaMax ? 1.0 / (lambdaMax - lambdaMin) : 0.0;
            State current = state;
            if (current == null)
            {
                return uniform;
            }
            return MixtureDensity(current, lambda);
        }

        // The four wavelengths of a film that samples the visible wavelengths, stratified like SampledWavelengths.SampleVisible()
        public static SampledWavelengths SampleVisible(Float u)
        {
            Span<Float> lambda = stackalloc Float[NSpectrumSamples];
            Span<Float> pdf = stackalloc Float[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double up = u + (double)i / NSpectrumSamples;
                if (up >= 1)
                {
                    up -= 1;
                }
                lambda[i] = SampleVisibleWavelength(up);
                pdf[i] = (Float)VisibleWavelengthPDF(lambda[i]);
            }
            return SampledWavelengths.FromSamples(lambda, pdf);
        }

        // The four wavelengths of a film that samples a range uniformly
        public static SampledWavelengths SampleUniform(Float u, Float lambdaMin, Float lambdaMax)
        {
            Span<Float> lambda = stackalloc Float[NSpectrumSamples];
            Span<Float> pdf = stackalloc Float[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double up = u + (double)i / NSpectrumSamples;
                if (up >= 1)
                {
                    up -= 1;
                }
                lambda[i] = SampleUniformWavelength(up, lambdaMin, lambdaMax);
                pdf[i] = (Float)UniformWavelengthPDF(lambda[i], lambdaMin, lambdaMax);
            }
            return SampledWavelengths.FromSamples(lambda, pdf);
        }

        private sealed class State
        {
            public double lambdaMin;
            public double lambdaMax;
            public double width;
            public double[] density;
            public double[] cumulative;
        }

        private static volatile State state;
    }
}

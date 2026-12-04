// (not in pbrt-v4) drudelorentz.cs

using System;

namespace pbrt
{
    // The refractive index n or the extinction coefficient k of a metal of the Lorentz-Drude model of Rakic et al. (Applied Optics 37,
    // 1998): with the photon energy E = h c / lambda in eV, the permittivity is
    //   eps(E) = epsInf - f0 wp^2 / (E (E + i G0)) + sum over j of fj wp^2 / (Ej^2 - E^2 - i E Gj),
    // the free electrons by the Drude term and the bound ones by the Lorentz oscillators of the strength fj, the energy Ej and the width Gj
    // (all in eV, wp the plasma energy), and n + i k = sqrt(eps). Both of n and k of one metal use the same parameters: one
    // spectrum of each Component is given to the conductor, as "eta" and "k".
    // The model needs no table, and it is smooth where a table is sampled: it is the one that this renderer can change by a parameter.
    public sealed class DrudeLorentzSpectrum : Spectrum
    {
        public enum Component
        {
            N,
            K
        }

        // The photon energy in eV of a wavelength in nm: h c / e
        private const double ElectronVoltNanometres = 1239.8419843320026;

        // The oscillators are the triples (f, E, G) one after another, after the Drude term (f0, G0)
        public DrudeLorentzSpectrum(Component component, Float epsilonInfinity, Float plasmaEnergy, Float drudeStrength, Float drudeWidth, Float[] oscillators)
        {
            if (oscillators.Length % 3 != 0)
            {
                throw new ArgumentException("The oscillators of a Lorentz-Drude metal are triples of the strength, the energy and the width.");
            }
            this.component = component;
            this.epsilonInfinity = epsilonInfinity;
            this.plasmaEnergy = plasmaEnergy;
            this.drudeStrength = drudeStrength;
            this.drudeWidth = drudeWidth;
            this.oscillators = (Float[])oscillators.Clone();

            // The bound on the values over the wavelengths of pbrt: the resonances are broad in the visible, so a fine scan with a margin
            double most = 0;
            for (double lambda = pbrt.Lambda_min; lambda <= pbrt.Lambda_max; lambda += 0.25)
            {
                most = Math.Max(most, Value(lambda));
            }
            maximum = (Float)(most * 1.01);
        }

        public override Float Evaluate(Float lambda)
        {
            return (Float)Value(lambda);
        }

        public override Float MaxValue()
        {
            return maximum;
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
            return pbrt.StringPrintf("[ DrudeLorentzSpectrum %s epsInf: %f wp: %f eV oscillators: %d ]", component.ToString(), epsilonInfinity, plasmaEnergy,
                                     oscillators.Length / 3);
        }

        // The permittivity, its real and imaginary part, at a wavelength
        public void Permittivity(double lambda, out double real, out double imaginary)
        {
            double e = ElectronVoltNanometres / lambda;
            double wp2 = (double)plasmaEnergy * plasmaEnergy;
            // The Drude term: -f0 wp^2 / (E (E + i G0)) = -f0 wp^2 (E - i G0) / (E (E^2 + G0^2))
            double g0 = drudeWidth;
            double drude = drudeStrength * wp2 / (e * (e * e + g0 * g0));
            real = epsilonInfinity - drude * e;
            imaginary = drude * g0;
            // The Lorentz terms: f wp^2 / (Ej^2 - E^2 - i E G) = f wp^2 (Ej^2 - E^2 + i E G) / ((Ej^2 - E^2)^2 + (E G)^2)
            for (int j = 0; j < oscillators.Length; j += 3)
            {
                double f = oscillators[j], ej = oscillators[j + 1], g = oscillators[j + 2];
                double d = ej * ej - e * e;
                double denominator = d * d + e * e * g * g;
                real += f * wp2 * d / denominator;
                imaginary += f * wp2 * e * g / denominator;
            }
        }

        private double Value(double lambda)
        {
            if (!(lambda > 0))
            {
                return 0;
            }
            double real, imaginary;
            Permittivity(lambda, out real, out imaginary);
            double magnitude = Math.Sqrt(real * real + imaginary * imaginary);
            // n + i k = sqrt(eps)
            if (component == Component.N)
            {
                return Math.Sqrt(Math.Max((magnitude + real) / 2, 0));
            }
            return Math.Sqrt(Math.Max((magnitude - real) / 2, 0));
        }

        private readonly Component component;
        private readonly Float epsilonInfinity, plasmaEnergy, drudeStrength, drudeWidth, maximum;
        private readonly Float[] oscillators;
    }
}

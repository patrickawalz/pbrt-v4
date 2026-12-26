// (not in pbrt-v4) Tests of the dichroic plate (dichroic.cs): the energy of the plate, the complementary colours of the reflection and the transmission, the shift of the
// band with the angle, the tint of the glass.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class DichroicTests
    {
        private static SampledWavelengths Wavelengths(Float a)
        {
            return SampledWavelengths.SampleUniform(0.1f, a, a + 3);
        }

        // a quarter wave stack for 550 nm: 2.35 and 1.46, 8 cells
        private static DichroicBxDF Plate(bool coatBoth, Float absorption, SampledWavelengths lambda)
        {
            return new DichroicBxDF(lambda, new Float[] { 2.35f, 1.46f }, new Float[] { 58.5f, 94.2f }, 8, 1.52f, 3f, new SampledSpectrum(absorption), coatBoth);
        }

        // Reflectance and transmittance of a wavelength (the first of a path of a narrow range)
        private static void At(Float wavelength, Float cosine, bool coatBoth, Float absorption, bool front, out Float R, out Float T)
        {
            SampledWavelengths lambda = Wavelengths(wavelength);
            DichroicBxDF plate = Plate(coatBoth, absorption, lambda);
            plate.Spectra(cosine, front, out SampledSpectrum r, out SampledSpectrum t);
            R = r[0];
            T = t[0];
        }

        [TEST("Dichroic", "ClearPlateKeepsTheEnergy")]
        public static void ClearPlateKeepsTheEnergy()
        {
            foreach (bool both in new bool[] { false, true })
            {
                foreach (bool front in new bool[] { true, false })
                {
                    foreach (Float cosine in new Float[] { 1f, 0.8f, 0.5f, 0.2f })
                    {
                        for (Float wavelength = 400; wavelength < 700; wavelength += 13)
                        {
                            At(wavelength, cosine, both, 0f, front, out Float R, out Float T);
                            EXPECT_NEAR(R + T, 1f, 2e-4f);
                        }
                    }
                }
            }
        }

        [TEST("Dichroic", "ReflectionAndTransmissionAreComplementary")]
        public static void ReflectionAndTransmissionAreComplementary()
        {
            At(550, 1f, false, 0f, true, out Float rBand, out Float tBand);
            At(780, 1f, false, 0f, true, out Float rOut, out Float tOut);
            Console.WriteLine("band 550 nm: R " + rBand + " T " + tBand + "; 780 nm: R " + rOut + " T " + tOut);
            EXPECT_GT(rBand, 0.85f);
            EXPECT_LT(tBand, 0.15f);
            EXPECT_GT(tOut, 0.75f);
            EXPECT_LT(rOut, 0.25f);
        }

        [TEST("Dichroic", "BandMovesToTheBlueAtAnAngle")]
        public static void BandMovesToTheBlueAtAnAngle()
        {
            Float[] peaks = new Float[2];
            Float[] cosines = { 1f, 0.6f };
            for (int a = 0; a < 2; ++a)
            {
                Float best = 0;
                for (Float wavelength = 400; wavelength <= 700; wavelength += 2)
                {
                    At(wavelength, cosines[a], false, 0f, true, out Float R, out Float T);
                    if (R > best)
                    {
                        best = R;
                        peaks[a] = wavelength;
                    }
                }
            }
            Console.WriteLine("peak at 0 and 53 degrees: " + peaks[0] + " " + peaks[1]);
            EXPECT_LT(peaks[1], peaks[0] - 30f);
        }

        [TEST("Dichroic", "TintedGlassAbsorbs")]
        public static void TintedGlassAbsorbs()
        {
            At(700, 1f, false, 0f, true, out Float r0, out Float t0);
            At(700, 1f, false, 0.1f, true, out Float r1, out Float t1);
            // (3 mm of 0.1 per mm: the glass keeps exp(-0.3) of what goes through)
            EXPECT_NEAR(t1 / t0, (Float)Math.Exp(-0.3), 0.01f);
            EXPECT_LT(r1 + t1, r0 + t0);
        }
    }
}

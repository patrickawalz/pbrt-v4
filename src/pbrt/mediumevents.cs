// (not in pbrt-v4) mediumevents.cs
//
// The decisions about a medium collision and the ratio-tracking updates that VolPathIntegrator, SimpleVolPathIntegrator, the
// BDPT random walks and the shadow-ray transmittance all take the same way. PolarisedUPBP (Scene/Media.hxx) and
// LuxCoreRender keep them in one place so that the path tracer and the bidirectional tracer cannot drift apart; the
// functions below are the code that was written out in each of those places in pbrt-v4.

namespace pbrt
{

    // MediumEventType Definition
    public enum MediumEventType
    {
        Absorb = 0,
        Scatter = 1,
        Null = 2
    }

    // MediumEvents Definition
    public static unsafe class MediumEvents
    {
        // The null coefficient at a point of the majorant: sigma_maj minus the extinction. It is signed where the medium says that
        // its density may exceed the majorant (MediumProperties.signedNull: progressive null-tracking), and zero where the density
        // exceeds it otherwise (the clamped medium).
        public static SampledSpectrum NullCoefficient(MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum sigma_a,
                                                      SampledSpectrum sigma_s)
        {
            SampledSpectrum sigma_n = sigma_maj - sigma_a - sigma_s;
            return mp.signedNull ? sigma_n : pbrt.ClampZero(sigma_n);
        }

        // The factor sigma_maj / (sigma_a + sigma_s + |sigma_n|) of each wavelength: the probability of an event of the collision
        // is its coefficient over the majorant times this factor. One where the majorant bounds the extinction.
        public static SampledSpectrum EventFactor(MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum sigma_t)
        {
            SampledSpectrum factor = new SampledSpectrum(1f);
            if (!mp.signedNull)
            {
                return factor;
            }
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                if (sigma_t[i] > sigma_maj[i] && sigma_maj[i] > 0)
                {
                    factor[i] = sigma_maj[i] / (2 * sigma_t[i] - sigma_maj[i]);
                }
            }
            return factor;
        }

        // Chooses the kind of collision at a point of the majorant. The probabilities come from the first wavelength, which
        // is the one that steers the path. With a signed null coefficient (weighted delta tracking, Cramer 1978 and Galtier et al.
        // 2013) they are the coefficients over sigma_a + sigma_s + |sigma_n|.
        public static MediumEventType SampleEvent(MediumProperties mp, SampledSpectrum sigma_maj, Float u)
        {
            Float pAbsorb, pScatter, pNull;
            if (mp.signedNull)
            {
                Float sigma_t = mp.sigma_a[0] + mp.sigma_s[0];
                Float sigma_c = sigma_t + std.abs(sigma_maj[0] - sigma_t);
                pAbsorb = mp.sigma_a[0] / sigma_c;
                pScatter = mp.sigma_s[0] / sigma_c;
                pNull = std.abs(sigma_maj[0] - sigma_t) / sigma_c;
            }
            else
            {
                pAbsorb = mp.sigma_a[0] / sigma_maj[0];
                pScatter = mp.sigma_s[0] / sigma_maj[0];
                pNull = std.max<Float>(0, 1 - pAbsorb - pScatter);
            }
            return (MediumEventType)pbrt.SampleDiscrete(new Float[] { pAbsorb, pScatter, pNull }, u);
        }

        // Ratio-tracking update at a null collision for a transmittance that is combined with the light and unidirectional
        // strategies through the rescaled path probabilities r_l and r_u
        public static void RatioTrackingStep(ref SampledSpectrum T_ray, ref SampledSpectrum r_l, ref SampledSpectrum r_u,
                                             SampledSpectrum T_maj, SampledSpectrum sigma_maj, SampledSpectrum sigma_n)
        {
            Float pdf = T_maj[0] * sigma_maj[0];
            T_ray *= T_maj * sigma_n / pdf;
            r_l *= T_maj * sigma_maj / pdf;
            // (the density that a walk with the same majorant gives the null collision: |sigma_n| over the whole of
            // sigma_a + sigma_s + |sigma_n| when the coefficient is negative, which is sigma_n itself when it is not)
            r_u *= T_maj * NullDensity(sigma_maj, sigma_n) / pdf;
        }

        // The density of the null collisions of a majorant sigma_maj at a point whose null coefficient is sigma_n, in the units of
        // sigma_n: sigma_n where it is not negative, sigma_maj |sigma_n| / (sigma_maj + 2 |sigma_n|) where it is
        public static SampledSpectrum NullDensity(SampledSpectrum sigma_maj, SampledSpectrum sigma_n)
        {
            SampledSpectrum density = sigma_n;
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                if (sigma_n[i] < 0)
                {
                    density[i] = sigma_maj[i] * -sigma_n[i] / (sigma_maj[i] - 2 * sigma_n[i]);
                }
            }
            return density;
        }

        // The last segment of a ray, from the last collision to the end of the segment
        public static void FinishSegment(ref SampledSpectrum T_ray, ref SampledSpectrum r_l, ref SampledSpectrum r_u,
                                         SampledSpectrum T_maj)
        {
            T_ray *= T_maj / T_maj[0];
            r_l *= T_maj / T_maj[0];
            r_u *= T_maj / T_maj[0];
        }
    }

}  // namespace pbrt

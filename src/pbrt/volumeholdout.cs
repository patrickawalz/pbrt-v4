// (not in pbrt-v4) volumeholdout.cs
//
// Holdouts of volumes (Kulla, "Volume Rendering Techniques at Imageworks", SIGGRAPH 2017). A volume with "float holdout" has the
// holdout coefficient sigma_h = holdout * sigma_t, in the units of the extinction. Along a camera ray the amount that is held out
// is the background visibility
//     bgvis = integral of T(t) sigma_h(t) dt,
// which the deck accumulates by the steps of its ray march (bgvis += T_i sigma_h_i / sigma_t_i (1 - exp(-sigma_t_i d_i))), and
// the alpha of the pixel is one minus it. The estimate here is unbiased and needs no step size: the tentative collisions of the
// majorant of the first wavelength are a Poisson process, so a collision at x that adds Tr(x) sigma_h(x) / sigma_maj(x) to the
// sum, with Tr the ratio tracking estimate of the transmittance up to x, has the expected value of the integral.

using System;

namespace pbrt
{

    // VolumeHoldout Definition
    public static class VolumeHoldout
    {
        // The amount of the ray (direction unit, length tMax) that the volume holds out, for the first wavelength. The estimate is
        // not changed by how the volume is integrated for the picture.
        public static Float BackgroundVisibility(Ray unit, Medium medium, Float tMax, ref RNG rng, Float u, SampledWavelengths lambda)
        {
            if (medium == null || !medium.HasHoldout())
                return 0;
            Float bgvis = 0;
            Float tr = 1;
            Float time = unit.time;
            Vector3f direction = unit.d;
            pbrt.SampleT_maj(unit, medium, tMax, u, ref rng, lambda,
                (Point3f p, MediumProperties properties, SampledSpectrum sigmaMaj, SampledSpectrum transmittanceMaj) =>
                {
                    Float majorant = sigmaMaj[0];
                    if (!(majorant > 0))
                    {
                        return true;
                    }
                    Float held = medium.HoldoutCoefficient(p, direction, lambda, time)[0];
                    Float extinction = (properties.sigma_a + properties.sigma_s)[0];
                    bgvis += tr * held / majorant;
                    tr *= Math.Max(0, 1 - extinction / majorant);
                    return tr > 0;
                });
            return bgvis;
        }
    }

}  // namespace pbrt

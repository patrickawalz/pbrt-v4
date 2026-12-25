// The analytic multiple scattering of SuperLuxCore for the rough GGX conductors and dielectrics: the single scattering lobe,
// scaled by a closed form (a fit and a table) of the energy that its microsurface loses to the second and later bounces.
//   conductor   the compensation of Turquin: f (1 + Favg (1 - Ess) / Ess), with Ess the fitted single scattering directional
//               albedo of the lobe and Favg the mean Fresnel of the conductor (roughglass.cpp and metal2.cpp of SuperLuxCore)
//   dielectric  the "multiscatter GGX" glass of Cycles: the reflection and the transmission of the interface are scaled by 1 / E,
//               E the tabulated directional albedo of the interface (openpbr.cpp of SuperLuxCore, ggxglass_energy_table.h)
// The sampling is the one of the single scattering lobe, whose density is exact, so the lobe is a lobe like the others for the
// mixtures and for MIS. The scale is that of the direction of the eye (wo in Radiance mode, wi in Importance mode), as in LuxCore.
// The walk of Heitz et al. 2016 (MultiScatterConductorBxDF and MultiScatterDielectricBxDF) is the reference that these fits
// approximate: they are a model of its energy, not its exact shape.

using System;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    // LuxMsCompensation Definition
    public static class LuxMsCompensation
    {
        // 1 / E of a dielectric interface seen from the cosine mu, with the relative index of the side it is entered from
        public static Float GlassEnergyScale(Float alphaX, Float alphaY, Float mu, Float relativeEta)
        {
            if (!(relativeEta > 0f) || MathF.Abs(relativeEta - 1f) < 1e-4f)
            {
                return 1f;
            }
            bool exiting = relativeEta < 1f;
            Float ior = exiting ? 1f / relativeEta : relativeEta;
            Float z = MathF.Sqrt((ior - 1f) / (ior + 1f));
            Float rough = MathF.Sqrt(MathF.Sqrt(alphaX * alphaY));
            Float energy = GlassEnergyLookup(exiting ? 1 : 0, rough, mu, z);
            return 1f / MathF.Max(energy, 0.05f);
        }

        private static Float GlassEnergyLookup(int side, Float rough, Float mu, Float z)
        {
            int size = LuxGgxGlassEnergyTable.Size;
            Float fr = pbrt.Clamp(rough, 0f, 1f) * (size - 1);
            Float fm = pbrt.Clamp(mu, 0f, 1f) * (size - 1);
            Float fz = pbrt.Clamp(z, 0f, 1f) * (size - 1);
            int r0 = Math.Min((int)fr, size - 2);
            int m0 = Math.Min((int)fm, size - 2);
            int z0 = Math.Min((int)fz, size - 2);
            Float tr = fr - r0;
            Float tm = fm - m0;
            Float tz = fz - z0;
            Float value = 0f;
            for (int dz = 0; dz < 2; ++dz)
            {
                for (int dm = 0; dm < 2; ++dm)
                {
                    for (int dr = 0; dr < 2; ++dr)
                    {
                        Float weight = (dz != 0 ? tz : 1f - tz) * (dm != 0 ? tm : 1f - tm) * (dr != 0 ? tr : 1f - tr);
                        value += weight * LuxGgxGlassEnergyTable.Values[side * size * size * size + ((z0 + dz) * size + (m0 + dm)) * size + (r0 + dr)];
                    }
                }
            }
            return value;
        }
    }

    // LuxCompensatedBxDF Definition
    public sealed unsafe class LuxCompensatedBxDF : BxDF
    {
        // LuxCompensatedBxDF Public Methods
        public LuxCompensatedBxDF() { }

        // A rough conductor
        public LuxCompensatedBxDF(ConductorBxDF conductor, Float alphaX, Float alphaY)
        {
            inner = conductor;
            this.alphaX = alphaX;
            this.alphaY = alphaY;
            SampledSpectrum eta = conductor.Eta();
            SampledSpectrum k = conductor.K();
            SampledSpectrum numerator = (eta - new SampledSpectrum(1f)) * (eta - new SampledSpectrum(1f)) + k * k;
            SampledSpectrum denominator = (eta + new SampledSpectrum(1f)) * (eta + new SampledSpectrum(1f)) + k * k;
            normalIncidence = numerator / denominator;
        }

        // A rough dielectric interface
        public LuxCompensatedBxDF(DielectricBxDF dielectric, Float alphaX, Float alphaY)
        {
            inner = dielectric;
            this.alphaX = alphaX;
            this.alphaY = alphaY;
            dielectricEta = dielectric.Eta();
            isDielectric = true;
        }

        // The scale of the lobe for the direction of the eye
        private SampledSpectrum Scale(Vector3f eye)
        {
            Float mu = MathF.Abs(eye.z);
            if (isDielectric)
            {
                return new SampledSpectrum(LuxMsCompensation.GlassEnergyScale(alphaX, alphaY, mu, eye.z > 0f ? dielectricEta : 1f / dielectricEta));
            }
            Float alpha = 0.5f * (alphaX + alphaY);
            Float ess = LuxGgx.Ess(mu, alpha);
            if (ess <= 1e-4f)
            {
                return new SampledSpectrum(1f);
            }
            SampledSpectrum average = LuxGgx.FresnelAverage(normalIncidence, new SampledSpectrum(1f));
            return new SampledSpectrum(1f) + average * ((1f - ess) / ess);
        }

        private static Vector3f Eye(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return mode == TransportMode.Radiance ? wo : wi;
        }

        public override BxDFFlags Flags()
        {
            return inner.Flags();
        }

        public override bool HasMuellerMatrix()
        {
            return LobeMatrices.Has(inner);
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            SampledSpectrum value = inner.f(wo, wi, mode);
            if (!(bool)value)
            {
                return value;
            }
            return value * Scale(Eye(wo, wi, mode));
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            pstd.optional<BSDFSample> sampled = inner.Sample_f(wo, uc, u, mode, sampleFlags);
            if (!(bool)sampled)
            {
                return sampled;
            }
            BSDFSample sample = sampled.value();
            sample.f = sample.f * Scale(Eye(wo, sample.wi, mode));
            return sample;
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return inner.PDF(wo, wi, mode, sampleFlags);
        }

        public override SampledSpectrum DiffusePart(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum f)
        {
            return new SampledSpectrum(0f);
        }

        // The Mueller matrix of the single scattering event, with the scale on its scalar weight: the bounces that the scale adds
        // are taken to keep the polarisation of the first
        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            SampledSpectrum value = LobeMatrices.f(inner, bsdf, wo, wi, mode, out polarised, out matrix);
            if (!(bool)value)
            {
                return value;
            }
            return value * Scale(Eye(wo, wi, mode));
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            pstd.optional<BSDFSample> sampled = LobeMatrices.Sample_f(inner, bsdf, wo, uc, u, mode, sampleFlags, out polarised, out matrix);
            if (!(bool)sampled)
            {
                return sampled;
            }
            BSDFSample sample = sampled.value();
            sample.f = sample.f * Scale(Eye(wo, sample.wi, mode));
            return sample;
        }

        public override void Regularize()
        {
            inner.Regularize();
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxCompensatedBxDF of: %s alphaX: %f alphaY: %f ]", inner, alphaX, alphaY);
        }

        // LuxCompensatedBxDF Private Members
        private BxDF inner;
        private Float alphaX, alphaY;
        private SampledSpectrum normalIncidence;
        private Float dielectricEta = 1f;
        private bool isDielectric = false;
    }
}

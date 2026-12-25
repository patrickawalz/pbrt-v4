// (not in pbrt-v4) luxmicrofacet.cs
//
// The GGX functions of the microfacet library of SuperLuxCore (include/slg/materials/microfacet.h) that its ported materials use:
// the anisotropic NDF, the height-correlated Smith masking, the visible-normal sampling of Dupuy and Benyoub (2023, spherical
// caps) and its densities, and the fits of the directional albedo of a GGX lobe with the multiple scattering compensation of
// Kulla and Conty (2017) and Turquin (2019) (the coefficients of the MaterialX implementation). Everything is in the local frame
// of the material (+z the shading normal), alphaX and alphaY the squared perceptual roughnesses along x and y.

using System;

namespace pbrt
{
    // LuxGgx Definition
    public static class LuxGgx
    {
        // The anisotropic GGX (Trowbridge and Reitz) NDF
        public static Float D(Vector3f wh, Float alphaX, Float alphaY)
        {
            Float hx = wh.x / alphaX;
            Float hy = wh.y / alphaY;
            Float d = hx * hx + hy * hy + wh.z * wh.z;
            return 1f / (MathF.PI * alphaX * alphaY * d * d);
        }

        // The Smith lambda of GGX (anisotropic, per direction)
        public static Float Lambda(Vector3f w, Float alphaX, Float alphaY)
        {
            Float a2 = alphaX * alphaX * w.x * w.x + alphaY * alphaY * w.y * w.y;
            Float cos2 = w.z * w.z;
            if (cos2 <= 0f)
            {
                return 0f;
            }
            return (-1f + MathF.Sqrt(1f + a2 / cos2)) * 0.5f;
        }

        public static Float G1(Vector3f w, Float alphaX, Float alphaY)
        {
            return 1f / (1f + Lambda(w, alphaX, alphaY));
        }

        // The height-correlated Smith masking and shadowing (Heitz 2014, equation 99)
        public static Float G2(Vector3f wi, Vector3f wo, Float alphaX, Float alphaY)
        {
            return 1f / (1f + Lambda(wi, alphaX, alphaY) + Lambda(wo, alphaX, alphaY));
        }

        // The visible normals by the spherical caps; GGX is symmetric under the flip of the whole frame, so a wo below the horizon is
        // sampled flipped and the half vector is flipped back
        public static Vector3f SampleVNDF(Vector3f wo, Float alphaX, Float alphaY, Float u0, Float u1)
        {
            bool belowHorizon = wo.z < 0f;
            Vector3f v = pbrt.Normalize(new Vector3f((belowHorizon ? -wo.x : wo.x) * alphaX, (belowHorizon ? -wo.y : wo.y) * alphaY,
                                                     belowHorizon ? -wo.z : wo.z));
            Float phi = 2f * MathF.PI * u0;
            Float z = (1f - u1) * (1f + v.z) - v.z;
            Float sinTheta = MathF.Sqrt(pbrt.Clamp(1f - z * z, 0f, 1f));
            Float x = sinTheta * MathF.Cos(phi);
            Float y = sinTheta * MathF.Sin(phi);
            Vector3f c = new Vector3f(x, y, z);
            Vector3f h = c + v;
            h = pbrt.Normalize(new Vector3f(h.x * alphaX, h.y * alphaY, Math.Max(h.z, 0f)));
            return belowHorizon ? -h : h;
        }

        // The density of the reflection direction wi sampled by the visible normals: D(wh) G1(wo) / (4 |wo.z|)
        public static Float VNDFReflectionPdf(Vector3f wo, Vector3f wh, Float alphaX, Float alphaY)
        {
            Float nDotV = MathF.Abs(wo.z);
            if (nDotV < 1e-6f)
            {
                return 0f;
            }
            return D(wh, alphaX, alphaY) * G1(wo, alphaX, alphaY) / (4f * nDotV);
        }

        // The fitted (A, B) of the single scattering directional albedo of an isotropic GGX lobe with a Schlick like Fresnel: E = F0 A + F90 B
        public static void DirAlbedoAB(Float mu, Float alpha, out Float A, out Float B)
        {
            Float x = mu;
            Float y = alpha;
            Float x2 = x * x;
            Float y2 = y * y;
            Float r0 = 0.1003f + (-0.6303f) * x + 9.748f * y + (-2.038f) * x * y + 29.34f * x2 + (-8.245f) * y2 + (-26.44f) * x2 * y +
                       19.99f * x * y2 + (-5.448f) * x2 * y2;
            Float r1 = 0.9345f + (-2.323f) * x + 2.229f * y + (-3.748f) * x * y + 1.424f * x2 + (-0.7684f) * y2 + 1.436f * x2 * y +
                       0.2913f * x * y2 + 0.6286f * x2 * y2;
            Float r2 = 1f + (-1.765f) * x + 8.263f * y + 11.53f * x * y + 28.96f * x2 + (-7.507f) * y2 + (-36.11f) * x2 * y +
                       15.86f * x * y2 + 33.37f * x2 * y2;
            Float r3 = 1f + 0.2281f * x + 15.94f * y + (-55.83f) * x * y + 13.08f * x2 + 41.26f * y2 + 54.9f * x2 * y + 300.2f * x * y2 +
                       (-285.1f) * x2 * y2;
            A = pbrt.Clamp(r0 / r2, 0f, 1f);
            B = pbrt.Clamp(r1 / r3, 0f, 1f);
        }

        // The directional albedo of the single scattering lobe with F0 = F90 = 1
        public static Float Ess(Float mu, Float alpha)
        {
            Float A, B;
            DirAlbedoAB(mu, alpha, out A, out B);
            return A + B;
        }

        // The cosine weighted hemisphere average of a Schlick Fresnel of exponent 5 between F0 and F90
        public static SampledSpectrum FresnelAverage(SampledSpectrum F0, SampledSpectrum F90)
        {
            return F0 + (F90 - F0) * (1f / 21f);
        }

        // The multiple scattering compensation (Turquin) of a lobe of the mean Fresnel Favg
        public static Float MSCompensation(Float mu, Float alpha, Float Favg)
        {
            Float ess = Ess(mu, alpha);
            if (ess <= 1e-4f)
            {
                return 1f;
            }
            return 1f + Favg * (1f - ess) / ess;
        }
    }
}

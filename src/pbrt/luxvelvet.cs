// (not in pbrt-v4) luxvelvet.cs
//
// The velvet material of SuperLuxCore (src/slg/materials/velvet.cpp, charlie:: of microfacet.h), with its two models:
//
//   "legacy"   the velvet of Lux (after Neyret's asperity scattering, "Modeling, Animating, and Rendering Complex Scenes Using
//              Volumetric Textures"): a diffuse lobe of the phase function of a layer of fibers, p = (1 + A1 c + A2 (3 c^2 - 1) / 2 +
//              A3 (5 c^3 - 3 c) / 2) / 4 pi, c the cosine of the angle between the two directions (the light's direction turned
//              round), times the thickness over the cosine at the eye, clamped to 0..1 (page 7 of the paper)
//   "charlie"  the sheen of Estevez and Kulla ("Production Friendly Microfacet Sheen BRDF", SIGGRAPH 2017 course notes): the NDF
//              of microfibers along the normal, D = (2 + 1/r) sin^(1/r) / 2 pi, with the correlated Smith masking fitted by the
//              Imageworks supplemental, and no Fresnel
//
// LuxCore returns f cos(light) from its Evaluate(), and the eye is the fixed direction of a path from the camera and the
// direction that is sampled for a path from a light. Here f is without the cosine, and the roles of the two directions follow
// the transport mode (a Radiance path: the eye is wo; an Importance path: the eye is wi).
//
// Scattering is depolarising, as the other BxDFs here that have no Mueller matrix.

using System;

namespace pbrt
{
    // LuxCharlie Definition: namespace charlie of microfacet.h
    public static class LuxCharlie
    {
        // NDF: the density of microfacet normals at the cosine of the polar angle of the half vector
        public static Float NDF(Float cosThetaH, Float rough)
        {
            Float r = pbrt.Clamp(rough, 0.05f, 1f);
            Float invR = 1f / r;
            Float sin2 = Math.Max(1f - cosThetaH * cosThetaH, 1e-4f);
            return (2f + invR) * MathF.Pow(sin2, invR * 0.5f) * (0.5f * pbrt.InvPi);
        }

        // Lambda of the correlated Smith masking, the rational fit to the numerically integrated function (valid on [0, 0.5], mirrored)
        public static Float Lambda(Float cosTheta, Float rough)
        {
            Float alphaG = Math.Max(rough * rough, 1e-3f);
            Float omas = (1f - alphaG) * (1f - alphaG);
            Float a = 21.5473f * (1f - omas);
            Float b = 3.82987f * (1f - omas);
            Float c = 0.19824f * (1f - omas);
            Float d = -1.97760f * (1f - omas);
            Float e = -4.32054f * (1f - omas);
            Float x = MathF.Abs(cosTheta);
            if (x < 0.5f)
            {
                return MathF.Exp(Fit(x, a, b, c, d, e));
            }
            return MathF.Exp(2f * Fit(0.5f, a, b, c, d, e) - Fit(1f - x, a, b, c, d, e));
        }

        private static Float Fit(Float x, Float a, Float b, Float c, Float d, Float e)
        {
            return a / (1f + b * MathF.Pow(Math.Max(x, 1e-6f), c)) + d * x + e;
        }

        // V = G / (4 nDotL nDotV)
        public static Float Visibility(Float nDotV, Float nDotL, Float rough)
        {
            return 1f / ((1f + Lambda(nDotV, rough) + Lambda(nDotL, rough)) * 4f * nDotV * nDotL);
        }

        // The BRDF D(wh) V(wo, wi), the two directions in the upper hemisphere
        public static Float Eval(Vector3f wo, Vector3f wi, Float rough)
        {
            if (wo.z <= 0f || wi.z <= 0f)
            {
                return 0f;
            }
            Vector3f wh = pbrt.Normalize(wo + wi);
            return NDF(wh.z, rough) * Visibility(wo.z, wi.z, rough);
        }

        // The density of wi when the half vector is sampled from D cos and wo is reflected about it
        public static Float PDF(Vector3f wo, Vector3f wi, Float rough)
        {
            if (wo.z <= 0f || wi.z <= 0f)
            {
                return 0f;
            }
            Vector3f wh = pbrt.Normalize(wo + wi);
            Float voH = pbrt.Dot(wo, wh);
            if (voH <= 0f)
            {
                return 0f;
            }
            return NDF(wh.z, rough) * wh.z / (4f * voH);
        }

        // The half vector by the inverse of the CDF sin^(1/r + 2) and wo reflected about it; a pdf of 0 for wi below the horizon
        public static Vector3f Sample(Vector3f wo, Float rough, Float u0, Float u1, out Float pdf)
        {
            Float r = pbrt.Clamp(rough, 0.05f, 1f);
            Float sinThetaH = MathF.Pow(u0, r / (2f * r + 1f));
            Float cosThetaH = MathF.Sqrt(Math.Max(0f, 1f - sinThetaH * sinThetaH));
            Float phi = 2f * MathF.PI * u1;
            Vector3f wh = new Vector3f(sinThetaH * MathF.Cos(phi), sinThetaH * MathF.Sin(phi), cosThetaH);
            Float voH = pbrt.Dot(wo, wh);
            if (voH <= 0f)
            {
                pdf = 0f;
                return new Vector3f(0f, 0f, -1f);
            }
            Vector3f wi = 2f * voH * wh - wo;
            if (wi.z <= 0f)
            {
                pdf = 0f;
                return wi;
            }
            pdf = NDF(wh.z, r) * wh.z / (4f * voH);
            return wi;
        }
    }

    // LuxVelvetBxDF Definition
    public sealed unsafe class LuxVelvetBxDF : BxDF
    {
        // LuxVelvetBxDF Public Methods
        public LuxVelvetBxDF() { }

        public LuxVelvetBxDF(SampledSpectrum kd, Float p1, Float p2, Float p3, Float thickness, Float sheenRoughness, bool useCharlie)
        {
            this.kd = kd;
            this.p1 = p1;
            this.p2 = p2;
            this.p3 = p3;
            this.thickness = thickness;
            this.sheenRoughness = sheenRoughness;
            this.useCharlie = useCharlie;
        }

        public override BxDFFlags Flags()
        {
            return useCharlie ? BxDFFlags.GlossyReflection : BxDFFlags.DiffuseReflection;
        }

        // The legacy lobe times the cosine of the light, for the eye and the light of a path from the camera
        private Float LegacyTimesCosLight(Vector3f eye, Vector3f light)
        {
            Float cosv = -pbrt.Dot(light, eye);
            Float B = 3f * cosv;
            Float p = 1f + p1 * cosv + p2 * 0.5f * (B * cosv - 1f) + p3 * 0.5f * (5f * cosv * cosv * cosv - B);
            p = p / (4f * MathF.PI);
            p = (p * thickness) / MathF.Abs(eye.z);
            if (p > 1f)
            {
                p = 1f;
            }
            else if (p < 0f)
            {
                p = 0f;
            }
            return p;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!SameHemisphere(wo, wi) || wo.z == 0 || wi.z == 0)
            {
                return default;
            }
            if (useCharlie)
            {
                // (the lobe lives in the upper hemisphere of the local frame: a hit on the back face is mirrored)
                Float sign = wo.z < 0 ? -1f : 1f;
                Vector3f o = new Vector3f(wo.x, wo.y, wo.z * sign);
                Vector3f i = new Vector3f(wi.x, wi.y, wi.z * sign);
                return kd * LuxCharlie.Eval(o, i, sheenRoughness);
            }
            Vector3f eye = mode == TransportMode.Radiance ? wo : wi;
            Vector3f light = mode == TransportMode.Radiance ? wi : wo;
            return kd * (LegacyTimesCosLight(eye, light) / MathF.Abs(wi.z));
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || MathF.Abs(wo.z) < 1e-5f)
            {
                return default;
            }
            if (useCharlie)
            {
                Float sign = wo.z < 0 ? -1f : 1f;
                Vector3f o = new Vector3f(wo.x, wo.y, wo.z * sign);
                Float charliePdf;
                Vector3f sampled = LuxCharlie.Sample(o, sheenRoughness, u.x, u.y, out charliePdf);
                if (!(charliePdf > 0f) || sampled.z <= 0f)
                {
                    return default;
                }
                Vector3f wiCharlie = new Vector3f(sampled.x, sampled.y, sampled.z * sign);
                SampledSpectrum value = kd * LuxCharlie.Eval(o, sampled, sheenRoughness);
                if (!(bool)value)
                {
                    return default;
                }
                return new BSDFSample(value, wiCharlie, charliePdf, BxDFFlags.GlossyReflection);
            }
            Vector3f wi = SampleCosineHemisphere(u);
            if (wo.z < 0)
            {
                wi.z = -wi.z;
            }
            Float pdf = AbsCosTheta(wi) * InvPi;
            if (MathF.Abs(wi.z) < 1e-5f || pdf == 0)
            {
                return default;
            }
            return new BSDFSample(f(wo, wi, mode), wi, pdf, BxDFFlags.DiffuseReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !SameHemisphere(wo, wi))
            {
                return 0;
            }
            if (useCharlie)
            {
                Float sign = wo.z < 0 ? -1f : 1f;
                return LuxCharlie.PDF(new Vector3f(wo.x, wo.y, wo.z * sign), new Vector3f(wi.x, wi.y, wi.z * sign), sheenRoughness);
            }
            return AbsCosTheta(wi) * InvPi;
        }

        public static string Name() { return "LuxVelvetBxDF"; }

        public override void Regularize() { }

        public override string ToString()
        {
            return StringPrintf("[ LuxVelvetBxDF kd: %s p: %f %f %f thickness: %f sheenRoughness: %f charlie: %s ]", kd, p1, p2, p3, thickness,
                                sheenRoughness, useCharlie);
        }

        // LuxVelvetBxDF Private Members
        private SampledSpectrum kd;
        private Float p1, p2, p3, thickness, sheenRoughness;
        private bool useCharlie;
    }

    // LuxVelvetMaterial Definition: the velvet material of LuxCore
    public sealed unsafe class LuxVelvetMaterial : LuxMaterial
    {
        // LuxVelvetMaterial Public Methods
        public LuxVelvetMaterial(SpectrumTexture kd, FloatTexture p1, FloatTexture p2, FloatTexture p3, FloatTexture thickness,
                                 FloatTexture sheenRoughness, bool useCharlie, FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.kd = kd;
            this.p1 = p1;
            this.p2 = p2;
            this.p3 = p3;
            this.thickness = thickness;
            this.sheenRoughness = sheenRoughness;
            this.useCharlie = useCharlie;
        }

        public static string Name() { return "LuxVelvetMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { p1, p2, p3, thickness, sheenRoughness }, new SpectrumTexture[] { kd });
        }

        public LuxVelvetBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            SampledSpectrum color = pbrt.Clamp(texEval.Apply(kd, ctx, lambda), 0, 1);
            return new LuxVelvetBxDF(color, texEval.Apply(p1, ctx), texEval.Apply(p2, ctx), texEval.Apply(p3, ctx), texEval.Apply(thickness, ctx),
                                     texEval.Apply(sheenRoughness, ctx), useCharlie);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            LuxVelvetBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxVelvetMaterial charlie: %s displacement: %s ]", useCharlie, displacement);
        }

        // The parameters of LuxCore: kd (0.5), p1 (-2), p2 (20), p3 (2), thickness (0.1), "model" legacy or charlie, sheenroughness (0.5)
        public static LuxVelvetMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            string model = parameters.GetOneString("model", "legacy");
            if (model != "legacy" && model != "charlie")
            {
                pbrt.Warning(loc, pbrt.StringPrintf("%s: unknown velvet model, using \"legacy\"", model));
                model = "legacy";
            }
            return new LuxVelvetMaterial(SpectrumParameter(parameters, "kd", 0.5f, alloc), parameters.GetFloatTexture("p1", -2f, alloc),
                                         parameters.GetFloatTexture("p2", 20f, alloc), parameters.GetFloatTexture("p3", 2f, alloc),
                                         parameters.GetFloatTexture("thickness", 0.1f, alloc),
                                         parameters.GetFloatTexture("sheenroughness", 0.5f, alloc), model == "charlie",
                                         parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxVelvetMaterial Private Data
        private SpectrumTexture kd;
        private FloatTexture p1, p2, p3, thickness, sheenRoughness;
        private bool useCharlie;
    }
}

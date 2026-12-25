// (not in pbrt-v4) luxglossycoating.cs
//
// The glossycoating material of SuperLuxCore (src/slg/materials/glossycoating.cpp): a Schlick (or, with "distribution" "ggx",
// GGX) coating on any other material, the "base". The coating takes a share of the light by its Fresnel term and the base gets
// the rest, filtered by the absorption of the layer between them:
//
//   reflection, front face    f = coating(wo, wi) + absorption (1 - S) base(wo, wi),     S the Schlick Fresnel at the half vector
//   reflection, back face     f = base(wo, wi)                                           (no coating)
//   transmission              f = absorption sqrt(1 - S) base(wo, wi)                    (the coating is only a filter)
//
// Sampling takes the coating with the probability 0.5 (1 + the mean Fresnel at wo) on the front face and the base otherwise;
// the density of a direction is the mixture of the two. A specular direction of the base gets no coating term, so its f is the
// filtered base alone. The base has its own shading frame, as a bump or normal map of the base material turns it, and the
// directions are taken from the frame of the coating to it through the render space, as LuxCore does. The base can be any
// material (a mix or a twosided material is resolved at the point, as the interaction does for its own material), and with no
// volume of its own the coating takes the volume of the base.
//
// "distribution" "ggx" (SuperLuxCore only) is the anisotropic GGX NDF with the height correlated Smith masking and the sampling of
// the visible normals, with the multiple scattering compensation of Turquin when "multibounce" is on; alphaT = max(u^2, 1e-4)
// for the u roughness and alphaB the same for v.
//
// Where LuxCore passes the arguments of the density of the coating in the order (light, eye) the density here is that of the
// direction sampled for the fixed one, wo (the two are the same for Schlick's lobe, which is symmetric, and for the GGX lobe
// the one that follows from the sampling).
//
// Scattering is depolarising: the coating is a mix of lobes of a model that has no Mueller matrix.
//
//   MakeNamedMaterial "coated" "string type" "glossycoating" "string base" "name" "rgb ks" [...] "float uroughness" 0.1 ...

using System;

namespace pbrt
{
    // LuxGlossyCoatingBxDF Definition
    public sealed unsafe class LuxGlossyCoatingBxDF : BxDF
    {
        // LuxGlossyCoatingBxDF Public Methods
        public LuxGlossyCoatingBxDF() { }

        public LuxGlossyCoatingBxDF(BxDF baseBxDF, BSDF baseBsdf, Frame coatingFrame, LuxFace face, bool useGgx)
        {
            this.baseBxDF = baseBxDF;
            this.baseBsdf = baseBsdf;
            this.coatingFrame = coatingFrame;
            this.face = face;
            this.useGgx = useGgx;
            alphaT = Math.Max(face.u * face.u, 1e-4f);
            alphaB = Math.Max(face.v * face.v, 1e-4f);
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = baseBxDF.Flags() | BxDFFlags.GlossyReflection;
            if (pbrt.IsTransmissive(baseBxDF.Flags()))
            {
                flags |= BxDFFlags.GlossyTransmission;
            }
            return flags;
        }

        // The directions of the frame of the coating in the frame of the base, through the render space
        private Vector3f ToBase(Vector3f w)
        {
            return baseBsdf.RenderToLocal(coatingFrame.FromLocal(w));
        }

        private Vector3f FromBase(Vector3f w)
        {
            return coatingFrame.ToLocal(baseBsdf.LocalToRender(w));
        }

        private SampledSpectrum CoatingF(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!useGgx)
            {
                return LuxSchlick.CoatingF(face, wo, wi);
            }
            Vector3f eye = mode == TransportMode.Radiance ? wo : wi;
            if (MathF.Abs(eye.z) < 1e-6f || wi.z == 0f || wo.z == 0f)
            {
                return default;
            }
            Vector3f wh = pbrt.Normalize(wo + wi);
            SampledSpectrum S = LuxSchlick.Fresnel(face.ks, pbrt.Clamp(pbrt.AbsDot(wi, wh), 0f, 1f));
            Float factor = LuxGgx.D(wh, alphaT, alphaB) * LuxGgx.G2(wi, wo, alphaT, alphaB) / (4f * MathF.Abs(eye.z) * MathF.Abs(wo.z + wi.z - eye.z));
            if (face.multibounce)
            {
                // (Turquin's compensation of the multiple scattering)
                Float alpha = 0.5f * (alphaT + alphaB);
                factor *= LuxGgx.MSCompensation(MathF.Abs(eye.z), alpha, LuxGgx.FresnelAverage(face.ks, new SampledSpectrum(1f)).Average());
            }
            return S * factor;
        }

        private Float CoatingPdf(Vector3f wo, Vector3f wi)
        {
            if (!useGgx)
            {
                return LuxSchlick.CoatingPdf(face, wo, wi);
            }
            Vector3f wh = pbrt.Normalize(wo + wi);
            return LuxGgx.VNDFReflectionPdf(wo, wh, alphaT, alphaB);
        }

        // The Fresnel factor S of the coating for a pair of directions: at the half vector for a reflection, at the half vector of the
        // refraction (the sum of the light and the eye with the z of their difference) for a transmission
        private SampledSpectrum CoatingFresnel(Vector3f wo, Vector3f wi, TransportMode mode, bool reflection)
        {
            if (reflection)
            {
                Vector3f h = pbrt.Normalize(wo + wi);
                return LuxSchlick.Fresnel(face.ks, pbrt.AbsDot(wo, h));
            }
            Vector3f eye = mode == TransportMode.Radiance ? wo : wi;
            Vector3f light = mode == TransportMode.Radiance ? wi : wo;
            Vector3f sum = new Vector3f(light.x + eye.x, light.y + eye.y, light.z - eye.z);
            Float length = pbrt.Length(sum);
            if (length < 1e-5f)
            {
                return default;
            }
            return LuxSchlick.Fresnel(face.ks, pbrt.AbsDot(eye, sum / length));
        }

        private SampledSpectrum Combine(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum coatingF, SampledSpectrum baseF)
        {
            bool reflection = wo.z * wi.z > 0f;
            if (reflection)
            {
                if (!(wo.z > 0f))
                {
                    // The back face: no coating
                    return baseF;
                }
                SampledSpectrum absorption = LuxSchlick.Absorption(MathF.Abs(wo.z), MathF.Abs(wi.z), face.alpha, face.depth);
                SampledSpectrum S = CoatingFresnel(wo, wi, mode, true);
                return coatingF + absorption * (new SampledSpectrum(1f) - S) * baseF;
            }
            SampledSpectrum absorptionT = LuxSchlick.Absorption(MathF.Abs(wo.z), MathF.Abs(wi.z), face.alpha, face.depth);
            SampledSpectrum ST = CoatingFresnel(wo, wi, mode, false);
            // (the square root is a heuristic, so that a sheet coated on both faces filters by 1 - S as a reflection does)
            return absorptionT * pbrt.Sqrt(new SampledSpectrum(1f) - ST) * baseF;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (MathF.Abs(wo.z) < 1e-4f || MathF.Abs(wi.z) < 1e-4f)
            {
                return default;
            }
            bool reflection = wo.z * wi.z > 0f;
            SampledSpectrum baseF = baseBxDF.f(ToBase(wo), ToBase(wi), mode);
            SampledSpectrum coatingF = reflection && wo.z > 0f ? CoatingF(wo, wi, mode) : default;
            if (!(bool)baseF && !(bool)coatingF)
            {
                return default;
            }
            return Combine(wo, wi, mode, coatingF, baseF);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (MathF.Abs(wo.z) < 1e-4f || MathF.Abs(wi.z) < 1e-4f)
            {
                return 0;
            }
            Float basePdf = baseBxDF.PDF(ToBase(wo), ToBase(wi), mode, sampleFlags);
            bool reflection = wo.z * wi.z > 0f;
            if (reflection)
            {
                if (!(wo.z > 0f) || (sampleFlags & BxDFReflTransFlags.Reflection) == 0)
                {
                    return basePdf;
                }
                Float wCoating = LuxSchlick.CoatingWeight(face.ks, wo);
                return (1f - wCoating) * basePdf + wCoating * CoatingPdf(wo, wi);
            }
            Float wCoatingT = wo.z > 1e-4f ? LuxSchlick.CoatingWeight(face.ks, wo) : 0f;
            return (1f - wCoatingT) * basePdf;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (MathF.Abs(wo.z) < 1e-4f)
            {
                return default;
            }
            Float wCoating = wo.z > 1e-4f && (sampleFlags & BxDFReflTransFlags.Reflection) != 0 ? LuxSchlick.CoatingWeight(face.ks, wo) : 0f;
            Float wBase = 1f - wCoating;

            Vector3f wi;
            SampledSpectrum baseF = default;
            SampledSpectrum coatingF = default;
            Float basePdf = 0f;
            Float coatingPdf = 0f;
            BxDFFlags flags;
            Float eta = 1f;
            bool proportional = false;
            if (uc < wBase)
            {
                // Sample the base layer
                pstd.optional<BSDFSample> baseSample = baseBxDF.Sample_f(ToBase(wo), uc / wBase, u, mode, sampleFlags);
                if (!baseSample || !(bool)baseSample.value().f || baseSample.value().pdf == 0f)
                {
                    return default;
                }
                BSDFSample bs = baseSample.value();
                wi = FromBase(bs.wi);
                baseF = bs.f;
                basePdf = bs.pdf;
                flags = bs.flags;
                eta = bs.eta;
                proportional = bs.pdfIsProportional;
                if (MathF.Abs(wi.z) < 1e-4f)
                {
                    return default;
                }
                // No coating term for a specular direction of the base
                if (!pbrt.IsSpecular(flags) && wo.z * wi.z > 0f && wo.z > 0f)
                {
                    coatingF = CoatingF(wo, wi, mode);
                    coatingPdf = CoatingPdf(wo, wi);
                }
            }
            else
            {
                // Sample the coating
                if (useGgx)
                {
                    Vector3f wh = LuxGgx.SampleVNDF(wo, alphaT, alphaB, u.x, u.y);
                    Float cosWH = pbrt.Dot(wo, wh);
                    wi = new Vector3f(2f * cosWH * wh.x - wo.x, 2f * cosWH * wh.y - wo.y, 2f * cosWH * wh.z - wo.z);
                    if (MathF.Abs(wi.z) < 1e-4f || wo.z * wi.z < 0f)
                    {
                        return default;
                    }
                    coatingPdf = LuxGgx.VNDFReflectionPdf(wo, wh, alphaT, alphaB);
                }
                else
                {
                    if (!LuxSchlick.SampleCoating(face, wo, u.x, u.y, out wi))
                    {
                        return default;
                    }
                    coatingPdf = LuxSchlick.CoatingPdf(face, wo, wi);
                }
                if (!(coatingPdf > 0f))
                {
                    return default;
                }
                coatingF = CoatingF(wo, wi, mode);
                if (!(bool)coatingF)
                {
                    return default;
                }
                baseF = baseBxDF.f(ToBase(wo), ToBase(wi), mode);
                basePdf = baseBxDF.PDF(ToBase(wo), ToBase(wi), mode, sampleFlags);
                flags = BxDFFlags.GlossyReflection;
            }

            SampledSpectrum value = Combine(wo, wi, mode, coatingF, baseF);
            if (!(bool)value)
            {
                return default;
            }
            Float pdf = coatingPdf * wCoating + basePdf * wBase;
            if (!(pdf > 0f))
            {
                return default;
            }
            return new BSDFSample(value, wi, pdf, flags, eta, proportional);
        }

        public static string Name() { return "LuxGlossyCoatingBxDF"; }

        public override void Regularize()
        {
            face.Regularize();
            alphaT = Math.Max(face.u * face.u, 1e-4f);
            alphaB = Math.Max(face.v * face.v, 1e-4f);
            baseBxDF.Regularize();
        }

        public override string ToString() { return StringPrintf("[ LuxGlossyCoatingBxDF ggx: %s base: %s ]", useGgx, baseBxDF); }

        // LuxGlossyCoatingBxDF Private Members
        private BxDF baseBxDF;
        private BSDF baseBsdf;
        private Frame coatingFrame;
        private LuxFace face;
        private bool useGgx;
        private Float alphaT, alphaB;
    }

    // LuxBaseMaterial Definition: the base of a material that wraps another one, as the interaction resolves its own
    public static unsafe class LuxBaseMaterial
    {
        // The material that scatters at the point: a mix or a twosided material is resolved as the interaction does
        public static Material Resolve<TextureEvaluator>(Material material, TextureEvaluator texEval, MaterialEvalContext ctx)
            where TextureEvaluator : ITextureEvaluator
        {
            while (material is MixMaterial || material is LuxTwoSidedMaterial)
            {
                if (material is LuxTwoSidedMaterial)
                {
                    material = ((LuxTwoSidedMaterial)material).ChooseMaterial(ctx.n, ctx.wo);
                }
                else
                {
                    material = ((MixMaterial)material).ChooseMaterial(texEval, ctx);
                }
            }
            return material;
        }

        // The BSDF of the base at the point, with the frame that its own bump or normal map gives (as Bump() of the base does in LuxCore)
        public static BSDF GetBSDF<TextureEvaluator>(Material baseMaterial, TextureEvaluator texEval, MaterialEvalContext ctx,
                                                     ref SampledWavelengths lambda, ScratchBuffer buf)
            where TextureEvaluator : ITextureEvaluator
        {
            Material material = Resolve(baseMaterial, texEval, ctx);
            if (material == null)
            {
                return default;
            }
            MaterialEvalContext baseCtx = ctx;
            FloatTexture displacement = material.GetDisplacement();
            Image normalMap = material.GetNormalMap();
            if ((displacement != null || normalMap != null) && ctx.si != null)
            {
                Vector3f dpdu = default;
                Vector3f dpdv = default;
                if (normalMap != null)
                {
                    pbrt.NormalMap(normalMap, new NormalBumpEvalContext(ctx.si), &dpdu, &dpdv);
                }
                else
                {
                    pbrt.BumpMap(texEval, displacement, new NormalBumpEvalContext(ctx.si), &dpdu, &dpdv);
                }
                Normal3f ns = (Normal3f)pbrt.Normalize(pbrt.Cross(dpdu, dpdv));
                // (the shading normal on the side of the geometric one, as SetShadingGeometry leaves it)
                ns = pbrt.FaceForward(ns, ctx.n);
                baseCtx.ns = ns;
                baseCtx.dpdus = dpdu;
            }
            return material.GetBSDF(texEval, baseCtx, ref lambda, buf);
        }
    }

    // LuxGlossyCoatingMaterial Definition: the glossycoating material of LuxCore
    public sealed unsafe class LuxGlossyCoatingMaterial : LuxMaterial
    {
        // LuxGlossyCoatingMaterial Public Methods
        public LuxGlossyCoatingMaterial(Material baseMaterial, SpectrumTexture ks, FloatTexture uRoughness, FloatTexture vRoughness,
                                        SpectrumTexture ka, FloatTexture depth, FloatTexture index, bool multibounce, bool useGgx,
                                        FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.baseMaterial = baseMaterial;
            this.ks = ks;
            this.uRoughness = uRoughness;
            this.vRoughness = vRoughness;
            this.ka = ka;
            this.depth = depth;
            this.index = index;
            this.multibounce = multibounce;
            this.useGgx = useGgx;
        }

        public static string Name() { return "LuxGlossyCoatingMaterial"; }

        protected override Material VolumeSource() { return baseMaterial; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { uRoughness, vRoughness, depth, index }, new SpectrumTexture[] { ks, ka });
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            SampledSpectrum specular = texEval.Apply(ks, ctx, lambda);
            Float i = texEval.Apply(index, ctx);
            if (i > 0f)
            {
                Float ti = (i - 1f) / (i + 1f);
                specular = specular * (ti * ti);
            }
            specular = pbrt.Clamp(specular, 0, 1);
            SampledSpectrum alpha = pbrt.Clamp(texEval.Apply(ka, ctx, lambda), 0, 1);
            Float u = pbrt.Clamp(texEval.Apply(uRoughness, ctx), 1e-9f, 1f);
            Float v = pbrt.Clamp(texEval.Apply(vRoughness, ctx), 1e-9f, 1f);
            LuxFace face = new LuxFace(specular, alpha, texEval.Apply(depth, ctx), u, v, multibounce);

            BSDF baseBsdf = LuxBaseMaterial.GetBSDF(baseMaterial, texEval, ctx, ref lambda, buf);
            if (!baseBsdf)
            {
                return default;
            }
            Frame coatingFrame = Frame.FromXZ(pbrt.Normalize(ctx.dpdus), (Vector3f)ctx.ns);
            LuxGlossyCoatingBxDF bxdf = new LuxGlossyCoatingBxDF(baseBsdf.GetBxDF(), baseBsdf, coatingFrame, face, useGgx);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxGlossyCoatingMaterial base: %s ggx: %s displacement: %s ]", baseMaterial, useGgx, displacement);
        }

        // The parameters of LuxCore: "base" (the name of a material), ks (0.5), uroughness and vroughness (0.1), ka (0), d (0), index (0),
        // multibounce (false) and "distribution" ("schlick" or "ggx")
        public static LuxGlossyCoatingMaterial Create(System.Collections.Generic.IDictionary<string, Material> namedMaterials,
                                                      TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            string baseName = parameters.GetOneString("base", "");
            Material baseMaterial;
            if (baseName.Length == 0 || !namedMaterials.TryGetValue(baseName, out baseMaterial))
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: the \"base\" of the glossycoating material is not a named material.", baseName));
                return null;
            }
            if (baseMaterial == null)
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: an \"interface\" material cannot be the base of the glossycoating material.", baseName));
            }
            string distribution = parameters.GetOneString("distribution", "schlick");
            if (distribution != "schlick" && distribution != "ggx")
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown \"distribution\"; use \"schlick\" or \"ggx\".", distribution));
            }
            return new LuxGlossyCoatingMaterial(baseMaterial, SpectrumParameter(parameters, "ks", 0.5f, alloc),
                                                parameters.GetFloatTexture("uroughness", 0.1f, alloc), parameters.GetFloatTexture("vroughness", 0.1f, alloc),
                                                SpectrumParameter(parameters, "ka", 0f, alloc), parameters.GetFloatTexture("d", 0f, alloc),
                                                parameters.GetFloatTexture("index", 0f, alloc), parameters.GetOneBool("multibounce", false),
                                                distribution == "ggx", parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxGlossyCoatingMaterial Private Data
        private Material baseMaterial;
        private SpectrumTexture ks, ka;
        private FloatTexture uRoughness, vRoughness, depth, index;
        private bool multibounce, useGgx;
    }
}

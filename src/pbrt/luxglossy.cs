// (not in pbrt-v4) luxglossy.cs
//
// LuxCore's glossy2 and glossytranslucent materials, ported from the SuperLuxCore sources (src/slg/materials/glossy2.cpp,
// glossytranslucent.cpp, material.cpp: SchlickBSDF_*, SchlickDistribution_*, CoatingAbsorption). The material is a Schlick
// coating (a Fresnel weighted microfacet lobe with LuxCore's Schlick distribution, anisotropy and multibounce term) over a
// Lambertian base that the coating takes the energy from by (1 - Fresnel), with an absorbing layer between; glossytranslucent
// adds a diffuse transmission, kt (1 - kd) times the Fresnel transmission of both faces and the absorption, and has the
// parameters of the back face (_bf) of its own. The "distribution" ggx option of the SuperLuxCore fork is not ported: the
// distribution is LuxCore's Schlick one.
//
// LuxCore returns f cos(light) from its Evaluate(); f here is without the cosine. Both materials are reciprocal, so the
// transport mode does not change f. Scattering is depolarising, as the other BxDFs here that have no Mueller matrix.

using System;

namespace pbrt
{

    // LuxFresnel Definition: LuxCore's (eta, k) of a conductor from its reflectance at normal incidence (FresnelTexture::ApproxN and
    // ApproxK of fresneltexture.cpp). The Fresnel of those two is not exactly the reflectance: it is higher (copper: 0.68 0.42 0.17 for
    // 0.66 0.36 0.12), which is the colour that LuxCore renders.
    public static class LuxFresnel
    {
        public static void ApproximateEtaAndK(SampledSpectrum reflectance, out SampledSpectrum eta, out SampledSpectrum k)
        {
            SampledSpectrum clamped = pbrt.Clamp(reflectance, 0, 0.999f);
            SampledSpectrum root = pbrt.Sqrt(clamped);
            SampledSpectrum one = new SampledSpectrum(1f);
            eta = (one + root) / (one - root);
            k = 2 * pbrt.Sqrt(clamped / (one - clamped));
        }

        // The "ggx" metal2 of SuperLuxCore (metal2.cpp): u = Clamp(roughness, 1e-9, 1), alpha = Max(u * u, 1e-4)
        public static Float GgxAlpha(Float roughness)
        {
            Float u = pbrt.Clamp(roughness, 1e-9f, 1f);
            return (u * u > 1e-4f) ? u * u : 1e-4f;
        }
    }

    // LuxMath Definition: the functions of System.Math with the result as a Float
    public static class LuxMath
    {
        public const Float Pi = (Float)System.Math.PI;
        public static Float Sqrt(Float x) { return (Float)System.Math.Sqrt(x); }
        public static Float Pow(Float x, Float y) { return (Float)System.Math.Pow(x, y); }
        public static Float Abs(Float x) { return System.Math.Abs(x); }
        public static Float Cos(Float x) { return (Float)System.Math.Cos(x); }
        public static Float Sin(Float x) { return (Float)System.Math.Sin(x); }
        public static Float Max(Float a, Float b) { return a > b ? a : b; }
        public static Float Atan2(Float y, Float x) { return (Float)System.Math.Atan2(y, x); }
        public static Float Floor(Float x) { return (Float)System.Math.Floor(x); }
    }

    // LuxFace Definition: the parameters of the coating of one face
    public sealed class LuxFace
    {
        public LuxFace(SampledSpectrum ks, SampledSpectrum alpha, Float depth, Float u, Float v, bool multibounce)
        {
            this.ks = ks;
            this.alpha = alpha;
            this.depth = depth;
            this.u = u;
            this.v = v;
            this.multibounce = multibounce;
            Update();
        }

        // The widths of the lobe as the coating of PSR (the regularization of the BxDF interface) widens them
        public void Regularize()
        {
            Float u2 = u * u;
            if (u2 < 0.3f)
            {
                u = LuxMath.Sqrt(pbrt.Clamp(2 * u2, 0.1f, 0.3f));
            }
            Float v2 = v * v;
            if (v2 < 0.3f)
            {
                v = LuxMath.Sqrt(pbrt.Clamp(2 * v2, 0.1f, 0.3f));
            }
            Update();
        }

        private void Update()
        {
            Float u2 = u * u;
            Float v2 = v * v;
            anisotropy = (u2 < v2) ? (1 - u2 / v2) : (u2 > 0 ? (v2 / u2 - 1) : 0);
            roughness = u * v;
        }

        public SampledSpectrum ks;
        public SampledSpectrum alpha;
        public Float depth;
        public Float u, v;
        public bool multibounce;
        public Float anisotropy;
        public Float roughness;
    }

    // LuxSchlick Definition: SchlickDistribution_* and SchlickBSDF_* of LuxCore. The F functions are f (LuxCore's divided by the
    // cosine of the light direction), the direction the fixed one wo and the other wi.
    public static class LuxSchlick
    {
        public const Float CosineEpsilon = 1e-4f;

        public static SampledSpectrum Fresnel(SampledSpectrum ks, Float cosine)
        {
            return ks + (1 - ks) * LuxMath.Pow(1 - cosine, 5);
        }

        public static SampledSpectrum Absorption(Float cosi, Float coso, SampledSpectrum alpha, Float depth)
        {
            if (depth > 0)
            {
                Float depthFactor = depth * (cosi + coso) / (cosi * coso);
                return pbrt.Exp(alpha * -depthFactor);
            }
            return new SampledSpectrum(1);
        }

        private static Float SchlickZ(Float roughness, Float cosNH)
        {
            if (roughness > 0)
            {
                Float cosNH2 = cosNH * cosNH;
                Float d = cosNH2 * roughness + (1 - cosNH2);
                return (roughness / d) / d;
            }
            return 0;
        }

        private static Float SchlickA(Vector3f h, Float anisotropy)
        {
            Float length = LuxMath.Sqrt(h.x * h.x + h.y * h.y);
            if (length > 0)
            {
                Float w = (anisotropy > 0 ? h.x : h.y) / length;
                Float p = 1 - LuxMath.Abs(anisotropy);
                return LuxMath.Sqrt(p / (p * p + w * w * (1 - p * p)));
            }
            return 1;
        }

        private static Float D(Float roughness, Vector3f wh, Float anisotropy)
        {
            return SchlickZ(roughness, LuxMath.Abs(wh.z)) * SchlickA(wh, anisotropy) * pbrt.InvPi;
        }

        private static Float SchlickG(Float roughness, Float cosTheta)
        {
            return cosTheta / (cosTheta * (1 - roughness) + roughness);
        }

        private static Float G(Float roughness, Vector3f wo, Vector3f wi)
        {
            return SchlickG(roughness, LuxMath.Abs(wo.z)) * SchlickG(roughness, LuxMath.Abs(wi.z));
        }

        private static Float GetPhi(Float a, Float b)
        {
            return LuxMath.Pi * 0.5f * LuxMath.Sqrt(a * b / (1 - a * (1 - b)));
        }

        // The half vector of the lobe, with the density D cos of it and D (the pdf of the SuperLuxCore sources: D cosTheta)
        private static Vector3f SampleH(Float roughness, Float anisotropy, Float u0, Float u1, out Float d, out Float pdf)
        {
            Float u1x4 = u1 * 4;
            Float cos2Theta = u0 / (roughness * (1 - u0) + u0);
            Float cosTheta = LuxMath.Sqrt(cos2Theta);
            Float sinTheta = LuxMath.Sqrt(LuxMath.Max(0, 1 - cos2Theta));
            Float p = 1 - LuxMath.Abs(anisotropy);
            Float phi;
            if (u1x4 < 1)
            {
                phi = GetPhi(u1x4 * u1x4, p * p);
            }
            else if (u1x4 < 2)
            {
                u1x4 = 2 - u1x4;
                phi = LuxMath.Pi - GetPhi(u1x4 * u1x4, p * p);
            }
            else if (u1x4 < 3)
            {
                u1x4 -= 2;
                phi = LuxMath.Pi + GetPhi(u1x4 * u1x4, p * p);
            }
            else
            {
                u1x4 = 4 - u1x4;
                phi = LuxMath.Pi * 2 - GetPhi(u1x4 * u1x4, p * p);
            }
            if (anisotropy > 0)
            {
                phi += LuxMath.Pi * 0.5f;
            }
            Vector3f wh = new Vector3f(sinTheta * LuxMath.Cos(phi), sinTheta * LuxMath.Sin(phi), cosTheta);
            d = SchlickZ(roughness, cosTheta) * SchlickA(wh, anisotropy) * pbrt.InvPi;
            pdf = HalfVectorPdf(roughness, wh, anisotropy);
            return wh;
        }

        // The density of SampleH of the half vector, in solid angle. The cosine of the half vector comes from the distribution of
        // the roughness and the azimuth from the inverse of GetPhi() (the sampling of Schlick's anisotropy): with the density of the
        // azimuth that the sampling makes the densities of the samples and of PDF are the same. (LuxCore takes D cos of the
        // half vector, which is the density of the samples only without anisotropy: the azimuth of GetPhi() is not the one of the
        // factor A of D, so the pdf of LuxCore is not the one of its samples when the roughness differs in u and v.)
        private static Float HalfVectorPdf(Float roughness, Vector3f wh, Float anisotropy)
        {
            Float cosTheta = LuxMath.Abs(wh.z);
            Float phi = LuxMath.Atan2(wh.y, wh.x);
            if (anisotropy > 0)
            {
                phi -= LuxMath.Pi * 0.5f;
            }
            Float twoPi = 2 * LuxMath.Pi;
            phi = phi - twoPi * LuxMath.Floor(phi / twoPi);
            Float quarter = LuxMath.Pi * 0.5f;
            Float phi0 = phi < quarter ? phi : (phi < LuxMath.Pi ? LuxMath.Pi - phi : (phi < 3 * quarter ? phi - LuxMath.Pi : twoPi - phi));
            Float p = 1 - LuxMath.Abs(anisotropy);
            Float b = p * p;
            Float s = (2 * phi0 / LuxMath.Pi) * (2 * phi0 / LuxMath.Pi);
            Float denominator = b + s * (1 - b);
            Float phiDensity;
            if (phi0 < 1e-9f)
            {
                // the limit of the density at an azimuth of 0, where sqrt(a) = 2 phi0 / (pi sqrt(b))
                phiDensity = 1 / (2 * LuxMath.Pi * LuxMath.Sqrt(b));
            }
            else
            {
                Float rootA = LuxMath.Sqrt(s / denominator);
                phiDensity = 0.25f * (1 / (2 * rootA)) * (b / (denominator * denominator)) * (8 * phi0 / (LuxMath.Pi * LuxMath.Pi));
            }
            return SchlickZ(roughness, cosTheta) * cosTheta * 2 * phiDensity;
        }

        // The probability of the coating over the base: never less than a half
        public static Float CoatingWeight(SampledSpectrum ks, Vector3f wo)
        {
            SampledSpectrum S = Fresnel(ks, LuxMath.Abs(wo.z));
            return 0.5f * (1 + S.Average());
        }

        public static SampledSpectrum CoatingF(LuxFace face, Vector3f wo, Vector3f wi)
        {
            Float coso = LuxMath.Abs(wo.z);
            Float cosi = LuxMath.Abs(wi.z);
            Vector3f wh = pbrt.Normalize(wo + wi);
            Float cosine = pbrt.Clamp(pbrt.AbsDot(wi, wh), 0, 1);
            SampledSpectrum S = Fresnel(face.ks, cosine);
            Float g = G(face.roughness, wo, wi);
            Float factor = D(face.roughness, wh, face.anisotropy) * g / (4 * coso * cosi);
            if (face.multibounce)
            {
                factor += pbrt.Clamp((1 - g) / (4 * coso * cosi), 0, 1);
            }
            return S * factor;
        }

        public static Float CoatingPdf(LuxFace face, Vector3f wo, Vector3f wi)
        {
            Vector3f wh = pbrt.Normalize(wo + wi);
            return HalfVectorPdf(face.roughness, wh, face.anisotropy) / (4 * pbrt.AbsDot(wo, wh));
        }

        // The direction of the coating, false when it is not on the side of wo
        public static bool SampleCoating(LuxFace face, Vector3f wo, Float u0, Float u1, out Vector3f wi)
        {
            Float d, specPdf;
            Vector3f wh = SampleH(face.roughness, face.anisotropy, u0, u1, out d, out specPdf);
            Float cosWH = pbrt.Dot(wo, wh);
            wi = new Vector3f(2 * cosWH * wh.x - wo.x, 2 * cosWH * wh.y - wo.y, 2 * cosWH * wh.z - wo.z);
            if (LuxMath.Abs(wi.z) < CosineEpsilon || wo.z * wi.z < 0)
            {
                return false;
            }
            return specPdf > 0;
        }
    }

    // LuxGlossyBxDF Definition: glossy2 (translucent false) and glossytranslucent (true)
    public sealed unsafe class LuxGlossyBxDF : BxDF
    {
        // LuxGlossyBxDF Public Methods
        public LuxGlossyBxDF() { }
        public LuxGlossyBxDF(SampledSpectrum kd, SampledSpectrum kt, LuxFace front, LuxFace back, bool translucent, bool doubleSided)
        {
            this.kd = kd;
            this.kt = kt;
            this.front = front;
            this.back = back;
            this.translucent = translucent;
            this.doubleSided = doubleSided;
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = BxDFFlags.GlossyReflection | BxDFFlags.DiffuseReflection;
            if (translucent)
            {
                flags |= BxDFFlags.DiffuseTransmission;
            }
            return flags;
        }

        // glossy2 has the coating on the front face only (doublesided: on both, with the parameters of the front one)
        private bool IsPlainBackFace(Vector3f wo)
        {
            return !translucent && !doubleSided && wo.z <= 0;
        }

        private LuxFace FaceOf(Vector3f wo)
        {
            return (translucent && wo.z < 0) ? back : front;
        }

        // The chances of reflection and transmission: a half each for the translucent material (LuxCore passThroughEvent < 0.5f)
        private void LobeChances(BxDFReflTransFlags sampleFlags, out Float pr, out Float pt)
        {
            pr = (sampleFlags & BxDFReflTransFlags.Reflection) != 0 ? 1 : 0;
            pt = (translucent && (sampleFlags & BxDFReflTransFlags.Transmission) != 0) ? 1 : 0;
            Float sum = pr + pt;
            if (sum > 0)
            {
                pr /= sum;
                pt /= sum;
            }
        }

        // The base layer under the coating: the Lambertian kd with what the coating let through, (1 - S) and the absorption
        private SampledSpectrum BaseReflection(LuxFace face, Vector3f wo, Vector3f wi)
        {
            Vector3f wh = pbrt.Normalize(wo + wi);
            SampledSpectrum S = LuxSchlick.Fresnel(face.ks, pbrt.AbsDot(wi, wh));
            SampledSpectrum absorption = LuxSchlick.Absorption(LuxMath.Abs(wi.z), LuxMath.Abs(wo.z), face.alpha, face.depth);
            return absorption * (1 - S) * kd * pbrt.InvPi;
        }

        private SampledSpectrum ReflectionF(Vector3f wo, Vector3f wi)
        {
            if (IsPlainBackFace(wo))
            {
                return kd * pbrt.InvPi;
            }
            LuxFace face = FaceOf(wo);
            return LuxSchlick.CoatingF(face, wo, wi) + BaseReflection(face, wo, wi);
        }

        private SampledSpectrum TransmissionF(Vector3f wo, Vector3f wi)
        {
            Float cosi = LuxMath.Abs(wi.z);
            Float coso = LuxMath.Abs(wo.z);

            // The half vector of the transmission: the one of the light and the eye flipped to its side
            Vector3f h = pbrt.Normalize(new Vector3f(wi.x + wo.x, wi.y + wo.y, wi.z - wo.z));
            Float u = pbrt.AbsDot(wi, h);
            SampledSpectrum S1 = LuxSchlick.Fresnel(front.ks, u);
            SampledSpectrum S2 = LuxSchlick.Fresnel(back.ks, u);
            SampledSpectrum S = pbrt.Sqrt((1 - S1) * (1 - S2));
            SampledSpectrum depthFront = front.alpha * -(front.depth / (wi.z > 0 ? cosi : coso));
            SampledSpectrum depthBack = back.alpha * -(back.depth / (wi.z > 0 ? coso : cosi));
            S = S * pbrt.Exp(depthFront + depthBack);
            return S * kt * (1 - kd) * pbrt.InvPi;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (wo.z == 0 || wi.z == 0)
            {
                return new SampledSpectrum(0);
            }
            if (wo.z * wi.z > 0)
            {
                return ReflectionF(wo, wi);
            }
            return translucent ? TransmissionF(wo, wi) : new SampledSpectrum(0);
        }

        // The part of f that the Lambertian base makes: the diffuse light for the AOVs
        public override SampledSpectrum DiffusePart(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum f)
        {
            if (wo.z == 0 || wi.z == 0)
            {
                return new SampledSpectrum(0);
            }
            if (wo.z * wi.z < 0)
            {
                return f;
            }
            if (IsPlainBackFace(wo))
            {
                return f;
            }
            return BaseReflection(FaceOf(wo), wo, wi);
        }

        // The density of wi for the reflection, from the lobes of the coating and of the base
        private Float ReflectionPdf(Vector3f wo, Vector3f wi)
        {
            Float basePdf = LuxMath.Abs(wi.z) * pbrt.InvPi;
            if (IsPlainBackFace(wo))
            {
                return basePdf;
            }
            LuxFace face = FaceOf(wo);
            Float wCoating = LuxSchlick.CoatingWeight(face.ks, wo);
            Float wBase = 1 - wCoating;
            return wBase * basePdf + wCoating * LuxSchlick.CoatingPdf(face, wo, wi);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            Float pr, pt;
            LobeChances(sampleFlags, out pr, out pt);
            if (wo.z == 0 || wi.z == 0)
            {
                return 0;
            }
            if (wo.z * wi.z > 0)
            {
                return pr > 0 ? pr * ReflectionPdf(wo, wi) : 0;
            }
            return pt > 0 ? pt * LuxMath.Abs(wi.z) * pbrt.InvPi : 0;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode,
                                                           BxDFReflTransFlags sampleFlags)
        {
            if (LuxMath.Abs(wo.z) < LuxSchlick.CosineEpsilon)
            {
                return default;
            }
            Float pr, pt;
            LobeChances(sampleFlags, out pr, out pt);
            if (pr == 0 && pt == 0)
            {
                return default;
            }
            Float sign = wo.z >= 0 ? 1 : -1;

            if (uc < pr)
            {
                // Reflection: the base for the chance the coating lets through, otherwise the coating
                Vector3f wi;
                if (IsPlainBackFace(wo))
                {
                    wi = SampleCosineHemisphere(u);
                    wi.z = -LuxMath.Abs(wi.z);
                }
                else
                {
                    LuxFace face = FaceOf(wo);
                    Float wBase = 1 - LuxSchlick.CoatingWeight(face.ks, wo);
                    Float selector = uc / pr;
                    if (selector < wBase)
                    {
                        wi = SampleCosineHemisphere(u);
                        wi.z *= sign;
                    }
                    else if (!LuxSchlick.SampleCoating(face, wo, u.x, u.y, out wi))
                    {
                        return default;
                    }
                }
                if (LuxMath.Abs(wi.z) < LuxSchlick.CosineEpsilon || wo.z * wi.z < 0)
                {
                    return default;
                }
                Float pdf = pr * ReflectionPdf(wo, wi);
                if (!(pdf > 0))
                {
                    return default;
                }
                SampledSpectrum value = ReflectionF(wo, wi);
                if (!(bool)value)
                {
                    return default;
                }
                return new BSDFSample(value, wi, pdf, IsPlainBackFace(wo) ? BxDFFlags.DiffuseReflection : BxDFFlags.GlossyReflection);
            }

            // Transmission: the cosine density to the other side
            Vector3f wiT = SampleCosineHemisphere(u);
            wiT.z *= -sign;
            if (LuxMath.Abs(wiT.z) < LuxSchlick.CosineEpsilon)
            {
                return default;
            }
            SampledSpectrum valueT = TransmissionF(wo, wiT);
            Float pdfT = pt * LuxMath.Abs(wiT.z) * pbrt.InvPi;
            if (!(pdfT > 0) || !(bool)valueT)
            {
                return default;
            }
            return new BSDFSample(valueT, wiT, pdfT, BxDFFlags.DiffuseTransmission);
        }

        public override void Regularize()
        {
            front.Regularize();
            back.Regularize();
        }

        public static string Name() { return "LuxGlossyBxDF"; }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxGlossyBxDF translucent: %s kd: %s kt: %s ]", translucent, kd, kt);
        }

        // LuxGlossyBxDF Private Members
        private SampledSpectrum kd, kt;
        private LuxFace front, back;
        private bool translucent, doubleSided;
    }

    // LuxGlossyMaterial Definition: the glossy2 and glossytranslucent materials of LuxCore
    public sealed unsafe class LuxGlossyMaterial : Material
    {
        // LuxGlossyMaterial Public Methods
        public LuxGlossyMaterial(bool translucent, bool doubleSided, SpectrumTexture kd, SpectrumTexture kt, SpectrumTexture[] ks,
                                 FloatTexture[] uRoughness, FloatTexture[] vRoughness, SpectrumTexture[] ka, FloatTexture[] depth,
                                 FloatTexture[] index, bool[] multibounce, FloatTexture displacement, Image normalMap)
        {
            this.translucent = translucent;
            this.doubleSided = doubleSided;
            this.kd = kd;
            this.kt = kt;
            this.ks = ks;
            this.uRoughness = uRoughness;
            this.vRoughness = vRoughness;
            this.ka = ka;
            this.depth = depth;
            this.index = index;
            this.multibounce = multibounce;
            this.displacement = displacement;
            this.normalMap = normalMap;
        }

        public static string Name() { return "LuxGlossyMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            System.Collections.Generic.List<FloatTexture> floats = new System.Collections.Generic.List<FloatTexture>();
            floats.AddRange(uRoughness);
            floats.AddRange(vRoughness);
            floats.AddRange(depth);
            floats.AddRange(index);
            System.Collections.Generic.List<SpectrumTexture> spectra = new System.Collections.Generic.List<SpectrumTexture>();
            spectra.Add(kd);
            if (kt != null)
            {
                spectra.Add(kt);
            }
            spectra.AddRange(ks);
            spectra.AddRange(ka);
            return texEval.CanEvaluate(floats.ToArray(), spectra.ToArray());
        }

        private LuxFace MakeFace<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, int face)
            where TextureEvaluator : ITextureEvaluator
        {
            SampledSpectrum specular = texEval.Apply(ks[face], ctx, lambda);
            Float i = texEval.Apply(index[face], ctx);
            if (i > 0)
            {
                Float ti = (i - 1) / (i + 1);
                specular = specular * (ti * ti);
            }
            specular = pbrt.Clamp(specular, 0, 1);
            SampledSpectrum alpha = pbrt.Clamp(texEval.Apply(ka[face], ctx, lambda), 0, 1);
            Float u = pbrt.Clamp(texEval.Apply(uRoughness[face], ctx), 1e-9f, 1);
            Float v = pbrt.Clamp(texEval.Apply(vRoughness[face], ctx), 1e-9f, 1);
            return new LuxFace(specular, alpha, texEval.Apply(depth[face], ctx), u, v, multibounce[face]);
        }

        public LuxGlossyBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            SampledSpectrum diffuse = pbrt.Clamp(texEval.Apply(kd, ctx, lambda), 0, 1);
            SampledSpectrum transmittance = translucent ? pbrt.Clamp(texEval.Apply(kt, ctx, lambda), 0, 1) : new SampledSpectrum(0);
            LuxFace frontFace = MakeFace(texEval, ctx, ref lambda, 0);
            LuxFace backFace = translucent ? MakeFace(texEval, ctx, ref lambda, 1) : frontFace;
            return new LuxGlossyBxDF(diffuse, transmittance, frontFace, backFace, translucent, doubleSided);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                       ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            LuxGlossyBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                           ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxGlossyMaterial translucent: %s doublesided: %s displacement: %s ]", translucent, doubleSided,
                                     displacement);
        }

        private static SpectrumTexture SpectrumParameter(TextureParameterDictionary parameters, string name, Float value, Allocator alloc)
        {
            SpectrumTexture texture = parameters.GetSpectrumTexture(name, null, SpectrumType.Albedo, alloc);
            return texture != null ? texture : new SpectrumConstantTexture(new ConstantSpectrum(value));
        }

        // The parameters of LuxCore: kd, kt, ks, uroughness, vroughness, ka, d, index, multibounce (and doublesided for the
        // glossy2), with the back face of the glossytranslucent as ks_bf, uroughness_bf, ... Their defaults are LuxCore's.
        public static LuxGlossyMaterial Create(bool translucent, TextureParameterDictionary parameters, Image normalMap, FileLoc loc,
                                               Allocator alloc)
        {
            if (parameters.GetOneString("distribution", "schlick") != "schlick")
            {
                pbrt.ErrorExit(loc, "\"distribution\" \"ggx\" of the SuperLuxCore fork is not ported: the distribution is LuxCore's Schlick one");
            }
            int faces = translucent ? 2 : 1;
            SpectrumTexture[] ks = new SpectrumTexture[faces];
            FloatTexture[] uRoughness = new FloatTexture[faces];
            FloatTexture[] vRoughness = new FloatTexture[faces];
            SpectrumTexture[] ka = new SpectrumTexture[faces];
            FloatTexture[] depth = new FloatTexture[faces];
            FloatTexture[] index = new FloatTexture[faces];
            bool[] multibounce = new bool[faces];
            for (int face = 0; face < faces; ++face)
            {
                string suffix = face == 0 ? "" : "_bf";
                ks[face] = SpectrumParameter(parameters, "ks" + suffix, 0.5f, alloc);
                uRoughness[face] = parameters.GetFloatTexture("uroughness" + suffix, 0.1f, alloc);
                vRoughness[face] = parameters.GetFloatTexture("vroughness" + suffix, 0.1f, alloc);
                ka[face] = SpectrumParameter(parameters, "ka" + suffix, 0, alloc);
                depth[face] = parameters.GetFloatTexture("d" + suffix, 0, alloc);
                index[face] = parameters.GetFloatTexture("index" + suffix, 0, alloc);
                multibounce[face] = parameters.GetOneBool("multibounce" + suffix, false);
            }
            SpectrumTexture kd = SpectrumParameter(parameters, "kd", 0.5f, alloc);
            SpectrumTexture kt = translucent ? SpectrumParameter(parameters, "kt", 0.5f, alloc) : null;
            bool doubleSided = !translucent && parameters.GetOneBool("doublesided", false);
            FloatTexture displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            return new LuxGlossyMaterial(translucent, doubleSided, kd, kt, ks, uRoughness, vRoughness, ka, depth, index, multibounce,
                                         displacement, normalMap);
        }

        // LuxGlossyMaterial Private Data
        private bool translucent, doubleSided;
        private SpectrumTexture kd, kt;
        private SpectrumTexture[] ks, ka;
        private FloatTexture[] uRoughness, vRoughness, depth, index;
        private bool[] multibounce;
        private FloatTexture displacement;
        private Image normalMap;
    }

    // (not in pbrt-v4) The "transparency" of a LuxCore material: a ray that arrives at a point with the opacity weight below one
    // goes through the surface when its random number is above the weight, whatever material the surface has. The ray goes
    // through as it goes through a null surface, so it crosses the media of the interface (the interior volume of a
    // translucent cheese is entered this way), and the shadow rays pass with the same probability. The choice is made by a hash
    // of the point and the direction, as for ThinCoatMaterial, so a path and a shadow ray along the same line agree.
    public abstract unsafe partial class Material
    {
        // 1 for an opaque surface, the "luxopacity" of the scene file otherwise
        public Float luxOpacity = 1;

        public bool LuxPassesThrough(SurfaceInteraction intr, Vector3f w)
        {
            w = pbrt.Normalize(w);
            RNG rng = new RNG(pbrt.Hash(intr.p()), pbrt.Hash(w));
            return rng.Uniform<Float>() >= luxOpacity;
        }
    }

}  // namespace pbrt

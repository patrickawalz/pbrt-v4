// (not in pbrt-v4) luxdiffraction.cs
//
// The diffraction material of SuperLuxCore (src/slg/materials/diffraction.cpp): a one dimensional reflective diffraction grating, as on a CD
// or a holographic foil. It is a specular material that sends the light of a wavelength lambda into one of the orders m of the grating
//
//   (light direction) . s = -(wo . s) + m lambda / d,        (light direction) . t = -(wo . t)
//
// (s the direction across the grooves, t along them, d the spacing in nanometres), taking the order with the probability of its share of
// the sinc^2 envelope of the groove of the fill factor (the width of a groove in spacings), centred on the direction of the mirror
// reflection of the facets of a blaze angle. The shares add up to one, so the grating does not lose energy that it has sent to an order
// that exists; an incoming direction with no order at all is mirrored.
//
// Spectrally (Magi renders by wavelength) the hero wavelength of the path is the one that is diffracted, and the other three are
// terminated (the way of pbrt-v4 for dispersion): the rainbow of a CD comes from the film summing the paths of the many wavelengths. LuxCore
// does the same in its spectral mode; in its RGB mode it draws a wavelength at random and tints with its colour, which the spectral
// path makes unnecessary. "roughness" jitters the order direction by a gaussian of the standard deviation 0.25 roughness in the direction
// cosines (a jitter that would leave the hemisphere is dropped).
//
// orientation: "u" (grooves along u, the direction across is v), "v", "radialuv" (grooves around the centre "centeru" "centerv" of the
// uv domain, as of a CD) and "radial" (around the point "center", in the world space of the scene file; in LuxCore the object space).
// Where Lux would reflect into the half space of +z even for a wo on the back side, the back side is mirrored: the same grating is seen
// from the other side.
//
//   Material "diffraction" "rgb kr" [1 1 1] "float spacing" 1600 "float roughness" 0 "float fillfactor" .5 "string orientation" "radialuv"
//            "float blaze" 0 "integer orders" 8

using System;

namespace pbrt
{
    // LuxDiffractionOrientation Definition
    public enum LuxDiffractionOrientation
    {
        U,
        V,
        RadialUV,
        Radial
    }

    // LuxDiffractionBxDF Definition
    public sealed unsafe class LuxDiffractionBxDF : BxDF
    {
        // LuxDiffractionBxDF Public Methods
        public LuxDiffractionBxDF() { }

        public LuxDiffractionBxDF(SampledSpectrum kr, Float wavelength, Float spacing, Float fillFactor, Float roughness, Float blaze, int maxOrder,
                                  Float sx, Float sy)
        {
            this.kr = kr;
            this.wavelength = wavelength;
            this.spacing = spacing;
            this.fillFactor = fillFactor;
            this.roughness = roughness;
            this.blaze = blaze;
            this.maxOrder = maxOrder;
            this.sx = sx;
            this.sy = sy;
        }

        public override BxDFFlags Flags() { return BxDFFlags.SpecularReflection; }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode) { return new SampledSpectrum(0f); }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags) { return 0; }

        private static Float Sinc2(Float x)
        {
            Float s = MathF.Abs(x) < 1e-6f ? 1f : MathF.Sin(x) / x;
            return s * s;
        }

        // The hash of three floats of LuxCore, as a number of [0, 1) (the jitter of the roughness)
        private static Float Hash01(Float a, Float b, Float c)
        {
            uint h = pbrt.FloatToBits(a) ^ (pbrt.FloatToBits(b) << 1) ^ pbrt.FloatToBits(c);
            h = (h ^ 61u) ^ (h >> 16);
            h += h << 3;
            h ^= h >> 4;
            h *= 0x27d4eb2du;
            h ^= h >> 15;
            return (h >> 8) * (1f / 16777216f);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z == 0f || !(bool)kr)
            {
                return default;
            }
            // The back side is the same grating seen from the other side
            Float zSign = wo.z < 0f ? -1f : 1f;
            Vector3f fixedDir = new Vector3f(wo.x, wo.y, wo.z * zSign);
            Float tx = -sy;
            Float ty = sx;
            Float aF = fixedDir.x * sx + fixedDir.y * sy;
            Float bF = -fixedDir.x * tx - fixedDir.y * ty;
            Float cF = fixedDir.z;
            Float lOverD = wavelength / spacing;

            Float sb2 = Math.Max(0f, 1f - bF * bF);
            Float sb = MathF.Sqrt(sb2);
            int maxO = Math.Min(maxOrder, 32);
            int mMin = Math.Max(-maxO, (int)MathF.Ceiling((aF - sb) / lOverD - 1e-4f));
            int mMax = Math.Min(maxO, (int)MathF.Floor((aF + sb) / lOverD + 1e-4f));

            Vector3f sampled;
            if (mMin > mMax)
            {
                // No order exists: the mirror
                sampled = new Vector3f(-fixedDir.x, -fixedDir.y, fixedDir.z);
            }
            else
            {
                Float aSpec = -aF * MathF.Cos(2f * blaze) + cF * MathF.Sin(2f * blaze);
                Float envScale = MathF.PI * fillFactor / lOverD;
                Float[] w = new Float[65];
                Float wSum = 0f;
                for (int m = mMin; m <= mMax; ++m)
                {
                    Float am = -aF + m * lOverD;
                    w[m - mMin] = Sinc2(envScale * (am - aSpec));
                    wSum += w[m - mMin];
                }
                int mPick = 0;
                if (wSum > 1e-8f)
                {
                    Float target = uc * wSum;
                    Float acc = 0f;
                    for (int m = mMin; m <= mMax; ++m)
                    {
                        acc += w[m - mMin];
                        if (target <= acc)
                        {
                            mPick = m;
                            break;
                        }
                    }
                    if (mPick == 0 && mMin == mMax)
                    {
                        mPick = mMin;
                    }
                }
                else
                {
                    Float best = Single.PositiveInfinity;
                    for (int m = mMin; m <= mMax; ++m)
                    {
                        Float am = -aF + m * lOverD;
                        Float e = MathF.Abs(am - aSpec);
                        if (e < best)
                        {
                            best = e;
                            mPick = m;
                        }
                    }
                }
                Float aM = -aF + mPick * lOverD;
                Float bM = -bF;
                if (roughness > 0f)
                {
                    Float sigma = roughness * 0.25f;
                    Float uj2 = Hash01(uc, u.x, u.y);
                    Float r = MathF.Sqrt(-2f * MathF.Log(Math.Max(1e-30f, 1f - u.y)));
                    Float ga = r * MathF.Cos(2f * MathF.PI * uj2) * sigma;
                    Float gb = r * MathF.Sin(2f * MathF.PI * uj2) * sigma;
                    Float aj = aM + ga;
                    Float bj = bM + gb;
                    if (aj * aj + bj * bj < 1f)
                    {
                        aM = aj;
                        bM = bj;
                    }
                }
                Float cM = MathF.Sqrt(Math.Max(0f, 1f - aM * aM - bM * bM));
                sampled = new Vector3f(aM * sx + bM * tx, aM * sy + bM * ty, cM);
            }
            Vector3f wi = new Vector3f(sampled.x, sampled.y, sampled.z * zSign);
            if (wi.z == 0f)
            {
                return default;
            }
            return new BSDFSample(kr / MathF.Abs(wi.z), wi, 1f, BxDFFlags.SpecularReflection);
        }

        public static string Name() { return "LuxDiffractionBxDF"; }

        public override void Regularize() { }

        public override string ToString() { return StringPrintf("[ LuxDiffractionBxDF spacing: %f wavelength: %f ]", spacing, wavelength); }

        // LuxDiffractionBxDF Private Members
        private SampledSpectrum kr;
        private Float wavelength, spacing, fillFactor, roughness, blaze;
        private int maxOrder;
        private Float sx, sy;
    }

    // LuxDiffractionMaterial Definition
    public sealed unsafe class LuxDiffractionMaterial : LuxMaterial
    {
        // LuxDiffractionMaterial Public Methods
        public LuxDiffractionMaterial(SpectrumTexture kr, FloatTexture spacing, FloatTexture roughness, FloatTexture fillFactor,
                                      LuxDiffractionOrientation orientation, Point3f center, Float centerU, Float centerV, Float blaze,
                                      int maxOrder, FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.kr = kr;
            this.spacing = spacing;
            this.roughness = roughness;
            this.fillFactor = fillFactor;
            this.orientation = orientation;
            this.center = center;
            this.centerU = centerU;
            this.centerV = centerV;
            this.blaze = blaze;
            this.maxOrder = maxOrder;
        }

        public static string Name() { return "LuxDiffractionMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { spacing, roughness, fillFactor }, new SpectrumTexture[] { kr });
        }

        // The direction of the grooves across, in the shading frame of the hit
        private void Across(MaterialEvalContext ctx, out Float sx, out Float sy)
        {
            switch (orientation)
            {
            case LuxDiffractionOrientation.U:
                sx = 0f;
                sy = 1f;
                return;
            case LuxDiffractionOrientation.V:
                sx = 1f;
                sy = 0f;
                return;
            }
            Vector3f radial;
            if (orientation == LuxDiffractionOrientation.RadialUV)
            {
                Float du = ctx.uv.x - centerU;
                Float dv = ctx.uv.y - centerV;
                radial = ctx.si.dpdu * du + ctx.si.dpdv * dv;
            }
            else
            {
                Point3f centerRender = OSLScene.renderFromWorld.Apply(center);
                radial = ctx.p - centerRender;
            }
            Vector3f n = (Vector3f)ctx.ns;
            radial -= n * pbrt.Dot(radial, n);
            sx = 1f;
            sy = 0f;
            if (pbrt.LengthSquared(radial) < 1e-12f)
            {
                return;
            }
            Frame frame = Frame.FromXZ(pbrt.Normalize(ctx.dpdus), n);
            Vector3f rl = frame.ToLocal(pbrt.Normalize(radial));
            Float len = MathF.Sqrt(rl.x * rl.x + rl.y * rl.y);
            if (len >= 1e-6f)
            {
                sx = rl.x / len;
                sy = rl.y / len;
            }
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            // One wavelength is diffracted (the hero), the others of the sample end here
            lambda.TerminateSecondary();
            SampledSpectrum reflectance = pbrt.Clamp(texEval.Apply(kr, ctx, lambda), 0, 1);
            Float d = Math.Max(1e-3f, texEval.Apply(spacing, ctx));
            Float fill = pbrt.Clamp(texEval.Apply(fillFactor, ctx), 0f, 1f);
            Float rough = pbrt.Clamp(texEval.Apply(roughness, ctx), 0f, 1f);
            Float sx, sy;
            Across(ctx, out sx, out sy);
            LuxDiffractionBxDF bxdf = new LuxDiffractionBxDF(reflectance, lambda[0], d, fill, rough, blaze, maxOrder, sx, sy);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString() { return pbrt.StringPrintf("[ LuxDiffractionMaterial orientation: %s ]", orientation); }

        // The parameters of LuxCore: kr (1), spacing (1600 nm), roughness (0), fillfactor (.5), orientation ("radial"), center (0 0 0),
        // centeru and centerv (.5), blaze (0 degrees) and orders (8, 1 to 32)
        public static LuxDiffractionMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            string name = parameters.GetOneString("orientation", "radial");
            LuxDiffractionOrientation orientation;
            if (name == "u")
            {
                orientation = LuxDiffractionOrientation.U;
            }
            else if (name == "v")
            {
                orientation = LuxDiffractionOrientation.V;
            }
            else if (name == "radialuv")
            {
                orientation = LuxDiffractionOrientation.RadialUV;
            }
            else if (name == "radial")
            {
                orientation = LuxDiffractionOrientation.Radial;
            }
            else
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("Unknown diffraction orientation: %s (expected u/v/radialuv/radial)", name));
                return null;
            }
            Point3f center = parameters.GetOnePoint3f("center", new Point3f(0, 0, 0));
            int orders = (int)Math.Max(0f, parameters.GetOneFloat("orders", parameters.GetOneInt("orders", 8)));
            orders = Math.Min(Math.Max(orders, 1), 32);
            return new LuxDiffractionMaterial(SpectrumParameter(parameters, "kr", 1f, alloc), parameters.GetFloatTexture("spacing", 1600f, alloc),
                                              parameters.GetFloatTexture("roughness", 0f, alloc), parameters.GetFloatTexture("fillfactor", 0.5f, alloc),
                                              orientation, center, pbrt.Clamp(parameters.GetOneFloat("centeru", 0.5f), 0f, 1f),
                                              pbrt.Clamp(parameters.GetOneFloat("centerv", 0.5f), 0f, 1f),
                                              parameters.GetOneFloat("blaze", 0f) * (Float)(Math.PI / 180.0), orders,
                                              parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxDiffractionMaterial Private Data
        private SpectrumTexture kr;
        private FloatTexture spacing, roughness, fillFactor;
        private LuxDiffractionOrientation orientation;
        private Point3f center;
        private Float centerU, centerV, blaze;
        private int maxOrder;
    }
}

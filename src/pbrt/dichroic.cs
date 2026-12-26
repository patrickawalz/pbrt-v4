// (not in pbrt-v4) dichroic.cs
//
// Dichroic glass and interference filters: a plate of glass with a coating of thin films (a Bragg mirror: cells of films repeated) on its
// face. The coating reflects a band of wavelengths and lets the others through, so that what it reflects and what it lets through
// have complementary colours, and both move to the blue when the plate is turned. The light goes straight through the plate as through
// pbrt's thin dielectric (the two faces are parallel).
//
//   Material "dichroic" "float layereta" [ 2.35 1.46 ] "float layerthickness" [ 58 94 ] "integer layerrepeat" 8
//       "float glasseta" 1.52  "float glassthickness" 3  "spectrum glassabsorption" ...  "bool coatboth" false
//
//   "float layereta", "float layerthickness"   the films of one cell from the air to the glass (nanometres), "integer layerrepeat" the cells
//   "float glasseta" (1.52), "float glassthickness" (3 mm), "spectrum glassabsorption" (1/mm; a tinted glass), "bool coatboth" (false: the
//                                              coating is on one face, the one that a ray from the side of the normal meets first; true: on both faces)
//
// The film terms are those of the Bragg mirror of the renderer (FrBraggPolarised: closed form for any number of cells, both
// polarisations, with their phases), so that a polarised render has the retardance that the coating puts between s and p. The plate is
// the ladder of the incoherent reflections between its faces, for each polarisation:
//   reflected    Rf + (1 - Rf)(1 - Rf') Rb a^2 / (1 - Rf' Rb a^2)
//   transmitted  (1 - Rf)(1 - Rb) a / (1 - Rf' Rb a^2)
// with Rf the reflectance of the first face for the light from the air, Rf' that of the same face for the light from inside the glass,
// Rb that of the other face from inside and a the transmission of the glass (one crossing, at the angle in it). The first reflection keeps the phase
// of the coating; what the ladder adds is taken as intensity (the glass is thick against the coherence of the light). Without
// polarisation the plate is the average of the two polarisations.

using System;
using System.Collections.Generic;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class DichroicBxDF : BxDF
    {
        public DichroicBxDF() { }

        public DichroicBxDF(SampledWavelengths lambda, Float[] layerEta, Float[] layerThickness, int repeat, Float glassEta, Float glassThickness, SampledSpectrum glassAbsorption, bool coatBoth)
        {
            this.lambda = lambda;
            this.layerEta = layerEta;
            this.layerThickness = layerThickness;
            this.repeat = repeat;
            this.glassEta = glassEta;
            this.glassThickness = glassThickness;
            this.glassAbsorption = glassAbsorption;
            this.coatBoth = coatBoth;
        }

        public static string Name() { return "DichroicBxDF"; }

        public override string ToString() { return StringPrintf("[ DichroicBxDF glass: %f cells: %d ]", glassEta, repeat); }

        public override BxDFFlags Flags() { return BxDFFlags.Reflection | BxDFFlags.Transmission | BxDFFlags.Specular; }

        public override void Regularize() { }

        public override bool HasMuellerMatrix() { return true; }

        // The terms of the plate for the light that arrives from the side of wo: for each wavelength, the reflected and the transmitted
        // fractions of each polarisation (Rs, Rp, Ts, Tp), the coating's first reflection (its reflectance and phases) and the phases of what the coating transmits
        private struct Terms
        {
            public SampledSpectrum Rs, Rp, Ts, Tp, FirstS, FirstP, Ds, Dp, DsT, DpT;
        }

        private Terms Evaluate(Float cosine, bool frontSide)
        {
            Terms t = default;
            t.Rs = new SampledSpectrum(0f);
            t.Rp = new SampledSpectrum(0f);
            t.Ts = new SampledSpectrum(0f);
            t.Tp = new SampledSpectrum(0f);
            t.FirstS = new SampledSpectrum(0f);
            t.FirstP = new SampledSpectrum(0f);
            t.Ds = new SampledSpectrum(0f);
            t.Dp = new SampledSpectrum(0f);
            t.DsT = new SampledSpectrum(0f);
            t.DpT = new SampledSpectrum(0f);
            bool outerCoated = frontSide || coatBoth, exitCoated = frontSide ? coatBoth : true;
            Float sin2 = 1 - cosine * cosine;
            Float cosInside = SafeSqrt(1 - sin2 / (glassEta * glassEta));
            pstd.complex glass = new pstd.complex(glassEta, 0f), air = new pstd.complex(1f, 0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                Float wavelength = lambda[c];
                Float fs, fp, ds, dp, dsT = 0, dpT = 0, unusedA, unusedB;
                if (outerCoated)
                {
                    FrBraggPolarised(cosine, 1f, layerEta, layerThickness, repeat, false, wavelength, glass, out fs, out fp, out ds, out dp, out dsT, out dpT);
                }
                else
                {
                    FrDielectricPolarised(cosine, glassEta, out fs, out fp, out ds, out dp);
                }
                Float insideS, insideP, exitS, exitP;
                if (outerCoated || exitCoated)
                {
                    Float coatedS, coatedP;
                    FrBraggPolarised(cosInside, glassEta, layerEta, layerThickness, repeat, true, wavelength, air, out coatedS, out coatedP, out unusedA, out unusedB, out Float _, out Float _);
                    Float plainS, plainP;
                    FrDielectricPolarised(cosInside, 1 / glassEta, out plainS, out plainP, out unusedA, out unusedB);
                    insideS = outerCoated ? coatedS : plainS;
                    insideP = outerCoated ? coatedP : plainP;
                    exitS = exitCoated ? coatedS : plainS;
                    exitP = exitCoated ? coatedP : plainP;
                }
                else
                {
                    FrDielectricPolarised(cosInside, 1 / glassEta, out insideS, out insideP, out unusedA, out unusedB);
                    exitS = insideS;
                    exitP = insideP;
                }
                double path = cosInside > 0 ? glassThickness / cosInside : 0;
                double a = Math.Exp(-(double)glassAbsorption[c] * path), a2 = a * a;
                double denomS = 1 - (double)insideS * exitS * a2, denomP = 1 - (double)insideP * exitP * a2;
                t.Rs[c] = (Float)(fs + (1 - fs) * (1 - insideS) * exitS * a2 / denomS);
                t.Rp[c] = (Float)(fp + (1 - fp) * (1 - insideP) * exitP * a2 / denomP);
                t.Ts[c] = (Float)((1 - fs) * (1 - exitS) * a / denomS);
                t.Tp[c] = (Float)((1 - fp) * (1 - exitP) * a / denomP);
                t.FirstS[c] = fs;
                t.FirstP[c] = fp;
                t.Ds[c] = ds;
                t.Dp[c] = dp;
                t.DsT[c] = dsT;
                t.DpT[c] = dpT;
            }
            return t;
        }

        // The Mueller matrix of the reflection, with a first element of 1 for each wavelength (the value carries the rest); the phase terms are those of the first reflection
        private Attenuation Reflection(BSDF bsdf, Float side, Vector3f wo, Vector3f wi, Terms t, TransportMode mode)
        {
            SampledSpectrum[] e = new SampledSpectrum[16];
            for (int k = 0; k < 16; ++k)
            {
                e[k] = new SampledSpectrum(0f);
            }
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                Float A = 0.5f * (t.Rs[c] + t.Rp[c]), B = 0.5f * (t.Rs[c] - t.Rp[c]);
                if (!(A > 0))
                {
                    e[0][c] = 1;
                    e[5][c] = 1;
                    e[10][c] = 1;
                    e[15][c] = 1;
                    continue;
                }
                Float D = t.Ds[c] - t.Dp[c], coherent = std.sqrt(t.FirstS[c] * t.FirstP[c]);
                e[0][c] = 1;
                e[1][c] = B / A;
                e[4][c] = B / A;
                e[5][c] = 1;
                e[10][c] = std.cos(D) * coherent / A;
                e[11][c] = std.sin(D) * coherent / A;
                e[14][c] = -std.sin(D) * coherent / A;
                e[15][c] = std.cos(D) * coherent / A;
            }
            Attenuation matrix = new Attenuation(new MuellerMatrix(e[0], e[1], e[2], e[3], e[4], e[5], e[6], e[7], e[8], e[9], e[10], e[11], e[12], e[13], e[14], e[15]));
            return matrix.Scattered(bsdf.LocalToRender(side * wo), bsdf.LocalToRender(side * wi), bsdf.LocalToRender(new Vector3f(0, 0, side)), mode == TransportMode.Radiance);
        }

        private bool Transmission(BSDF bsdf, Float side, Vector3f wo, Vector3f wi, Terms t, TransportMode mode, out Attenuation matrix)
        {
            matrix = default;
            SampledSpectrum scale = new SampledSpectrum(0f);
            bool any = false;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                Float norm = 0.5f * (t.Ts[c] + t.Tp[c]);
                scale[c] = norm > 0 ? 1 / norm : 0;
                any |= norm > 0;
            }
            if (!any)
            {
                return false;
            }
            matrix = Attenuation.Fresnel(scale, t.Ts, t.Tp, t.DsT, t.DpT);
            Vector3f normalAtWo = new Vector3f(0, 0, side), normalAtWi = new Vector3f(0, 0, -side);
            matrix = matrix.Scattered(bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(normalAtWo), bsdf.LocalToRender(normalAtWi), mode == TransportMode.Radiance);
            return !matrix.HasNaNs();
        }

        // The unpolarised reflectance and transmittance of the plate at the wavelengths of the path, for the light that arrives with the cosine from the front (the coated side) or the back
        public void Spectra(Float cosine, bool frontSide, out SampledSpectrum R, out SampledSpectrum T)
        {
            Terms t = Evaluate(cosine, frontSide);
            R = (t.Rs + t.Rp) * 0.5f;
            T = (t.Ts + t.Tp) * 0.5f;
        }

        private bool Choose(Vector3f wo, Float uc, BxDFReflTransFlags sampleFlags, out bool reflect, out Float chosen, out Terms t, out SampledSpectrum R, out SampledSpectrum T)
        {
            reflect = false;
            chosen = 0;
            t = Evaluate(std.abs(wo.z), wo.z > 0);
            R = (t.Rs + t.Rp) * 0.5f;
            T = (t.Ts + t.Tp) * 0.5f;
            Float pr = (sampleFlags & BxDFReflTransFlags.Reflection) != 0 ? R.Average() : 0;
            Float pt = (sampleFlags & BxDFReflTransFlags.Transmission) != 0 ? T.Average() : 0;
            if (wo.z == 0 || (pr == 0 && pt == 0))
            {
                return false;
            }
            reflect = uc < pr / (pr + pt);
            chosen = (reflect ? pr : pt) / (pr + pt);
            return true;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return new SampledSpectrum(0f);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return 0;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (!Choose(wo, uc, sampleFlags, out bool reflect, out Float chosen, out Terms t, out SampledSpectrum R, out SampledSpectrum T))
            {
                return default;
            }
            Float cosine = std.abs(wo.z);
            Float side = wo.z > 0 ? 1 : -1;
            if (reflect)
            {
                Vector3f wi = new Vector3f(-wo.x, -wo.y, wo.z);
                return new BSDFSample(R / cosine, wi, chosen, BxDFFlags.SpecularReflection);
            }
            Vector3f wt = new Vector3f(-wo.x, -wo.y, -side * cosine);
            return new BSDFSample(T / cosine, wt, chosen, BxDFFlags.SpecularTransmission);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            return new SampledSpectrum(0f);
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            if (!Choose(wo, uc, sampleFlags, out bool reflect, out Float chosen, out Terms t, out SampledSpectrum R, out SampledSpectrum T))
            {
                return default;
            }
            Float cosine = std.abs(wo.z);
            Float side = wo.z > 0 ? 1 : -1;
            if (reflect)
            {
                Vector3f wi = new Vector3f(-wo.x, -wo.y, wo.z);
                matrix = Reflection(bsdf, side, wo, wi, t, mode);
                polarised = !matrix.HasNaNs();
                return new BSDFSample(R / cosine, wi, chosen, BxDFFlags.SpecularReflection);
            }
            Vector3f wt = new Vector3f(-wo.x, -wo.y, -side * cosine);
            polarised = Transmission(bsdf, side, wo, wt, t, mode, out matrix);
            return new BSDFSample(T / cosine, wt, chosen, BxDFFlags.SpecularTransmission);
        }

        private SampledWavelengths lambda;
        private Float[] layerEta, layerThickness;
        private int repeat = 1;
        private Float glassEta = 1.52f, glassThickness = 3;
        private SampledSpectrum glassAbsorption;
        private bool coatBoth;
    }

    public sealed unsafe class DichroicMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        public DichroicBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            return new DichroicBxDF(lambda, layerEta, layerThickness, repeat, glassEta, glassThickness, glassAbsorption.Sample(lambda), coatBoth);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            DichroicBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "DichroicMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ DichroicMaterial ]"; }

        public static DichroicMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            DichroicMaterial m = new DichroicMaterial();
            List<Float> eta = parameters.GetFloatArray("layereta"), thickness = parameters.GetFloatArray("layerthickness");
            if (eta == null || thickness == null || eta.Count == 0 || eta.Count != thickness.Count)
            {
                ErrorExit(loc, "\"dichroic\": \"layereta\" and \"layerthickness\" (nanometres) must list the films of one cell, the same number of each.");
            }
            m.layerEta = eta.ToArray();
            m.layerThickness = thickness.ToArray();
            m.repeat = Math.Max(1, parameters.GetOneInt("layerrepeat", 1));
            m.glassEta = parameters.GetOneFloat("glasseta", 1.52f);
            m.glassThickness = parameters.GetOneFloat("glassthickness", 3f);
            Spectrum absorption = parameters.GetOneSpectrum("glassabsorption", null, SpectrumType.Unbounded, alloc);
            m.glassAbsorption = absorption != null ? absorption : new ConstantSpectrum(0f);
            m.coatBoth = parameters.GetOneBool("coatboth", false);
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private Float[] layerEta, layerThickness;
        private int repeat = 1;
        private Float glassEta = 1.52f, glassThickness = 3;
        private Spectrum glassAbsorption;
        private bool coatBoth;
        private FloatTexture displacement;
        private Image normalMap;
    }
}

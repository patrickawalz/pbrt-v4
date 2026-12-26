// (not in pbrt-v4) scratched.cs
//
// Brushed and scratched metal by wave optics: a metal surface with long thin scratches (grooves) in a direction that has a spread, the
// look of brushed aluminium, of a polished disc with circular marks, of a CD. A scratch is long, a few wavelengths wide and some tens to
// hundreds of nanometres deep, so it diffracts light across itself into a streak (and the depth of the groove puts the colours of the
// interference of the bottom and the top of the groove on it). The model is that of scalar (Kirchhoff) diffraction, averaged over the scratches
// of the footprint as Werner, Velinov, Jakob and Hullin, "Scratch iridescence: wave-optical rendering of diffractive surface structure"
// (SIGGRAPH Asia 2017), do it for the mean BRDF:
//
//   Material "scratched" "spectrum eta" "metal-Al-eta" "spectrum k" "metal-Al-k"
//       "float scratchwidth" 1500 "float scratchdepth" 300 "float coverage" 0.3 "float orientationspread" 4
//       "string orientation" "u"
//
// The field that a patch of the surface sends to the direction wo when the light arrives from wi is the integral over the patch of
// exp(i (q . r + k (wi_z + wo_z) h (r))), with q = k (wi_t + wo_t) the tangential part of the change of the wave vector and h the height. The
// patch is the flat surface with scratches in it. The scratches are at random places, so the diffracted light of different scratches adds in
// intensity; one scratch of the direction t across a groove of the width w and the depth d (the box profile) gives
//
//   G (q) = (exp (-i k (wi_z + wo_z) d) - 1) w sinc (q w / 2)          q the part of q across the scratch, the part along it is zero (the scratch is long)
//
// and the density over q of the diffracted light, with N scratches in the unit of length across, scratch directions with the density P (the brush,
// a Gaussian of the angle with the standard deviation of the spread), is
//
//   rho (q) = N P (phi (q)) |G (|q|)|^2 / (2 pi |q|),   phi (q) the direction that is across q
//
// (its integral is the share of the area that the scratches take, N times the integral of |exp (i phi) - 1|^2 over a groove, in the way of
// Parseval, so the energy is that of the scalar theory). The BRDF is f = F k^2 rho (q): the Fresnel term F of the metal at the half vector
// and the change of the density of q to that of the directions (d^2 q = k^2 cos theta d omega). The groove width and depth are drawn from
// lognormal distributions ("integer classes" of them, stratified: the widths and depths of the classes are paired in a fixed way). What the
// scratches do not diffract is the mean field of the surface in the specular direction: a mirror of the weight |1 + N sum (G (0))|^2 at each
// wavelength, which is where the depth gives the colour of the mirror part (the groove of the depth lambda / 4 at normal incidence takes light
// from the mirror by interference, the depth lambda / 2 takes none).
//
// The wavelength enters the lobe (q is k times the change of the direction), so the four wavelengths of a path have four different streaks. They
// are drawn by single sample multiple importance sampling over the wavelengths (a direction is drawn with the lobe of one of the four, chosen at random, and the density is the average of the
// four), which is unbiased for all four. The direction across the groove is drawn from the brush (the spread) and the length of the
// vector q from the envelope min (1, 1 / x^2) of sinc^2 (x = q w / 2): the part that is not that of the envelope is a weight that is at most 2.
//
//   "float scratchwidth" (1500 nm), "float widthvariation" (0.35: the standard deviation of the logarithm), "float scratchdepth" (300 nm),
//   "float depthvariation" (0.3), "float coverage" (0.3: the share of the area that the scratches take, at most 1), "float orientationspread" (4 degrees),
//   "float rotation" (0 degrees from the first tangent), "float scratchlength" (2000000 nm: the length that rounds the lobe about the
//   direction of the mirror), "integer classes" (8), "string orientation": "u" (the scratches go along u), "v", "circular" (round the point
//   "centeru" "centerv" (0.5, 0.5) of the uv domain: a polished disc), "radialuv" (along the radius from it).
//   "spectrum eta", "spectrum k" the metal (aluminium).
//
// What it leaves out: the box groove only (the cross section of a real scratch is smoother; the width distribution makes up for it), the
// scratches that cross each other, and the polarisation that the diffraction itself changes (the Mueller matrix is that of the conductor at the half vector).

using System;
using System.Collections.Generic;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    // The classes of grooves of a surface
    public sealed class ScratchClasses
    {
        public double[] width, depth;
        public double scratchesPerNanometre;
        public double sigma, brushAngle, minimumFrequency;

        public static ScratchClasses Create(double meanWidth, double widthVariation, double meanDepth, double depthVariation, double coverage, int classes, double spreadRadians)
        {
            ScratchClasses s = new ScratchClasses();
            s.width = new double[classes];
            s.depth = new double[classes];
            double meanOfWidths = 0;
            for (int m = 0; m < classes; ++m)
            {
                double zw = Quantile((m + 0.5) / classes), zd = Quantile(((m * 3 + 1) % classes + 0.5) / classes);
                s.width[m] = meanWidth * Math.Exp(widthVariation * zw);
                s.depth[m] = meanDepth * Math.Exp(depthVariation * zd);
                meanOfWidths += s.width[m] / classes;
            }
            s.scratchesPerNanometre = coverage / meanOfWidths;
            s.sigma = Math.Max(spreadRadians, 1e-4);
            return s;
        }

        // The quantile of the normal distribution
        public static double Quantile(double p)
        {
            return 1.4142135623730951 * SpectralLineSampling.InverseErrorFunction(2 * p - 1);
        }
    }

    public sealed unsafe class ScratchedBxDF : BxDF
    {
        public ScratchedBxDF() { }

        public ScratchedBxDF(SampledWavelengths lambda, SampledSpectrum eta, SampledSpectrum k, ScratchClasses classes)
        {
            this.lambda = lambda;
            this.eta = eta;
            this.k = k;
            this.classes = classes;
        }

        public static string Name() { return "ScratchedBxDF"; }

        public override string ToString() { return "[ ScratchedBxDF ]"; }

        public override bool HasMuellerMatrix() { return true; }

        public override BxDFFlags Flags() { return BxDFFlags.Reflection | BxDFFlags.Specular | BxDFFlags.Glossy; }

        public override void Regularize() { }

        private double Wavenumber(int c) { return 2 * Math.PI / lambda[c]; }

        // The wrapped Gaussian of the brush: the density of the angle across the period pi
        private double Brush(double angle)
        {
            double d = angle - classes.brushAngle;
            d -= Math.PI * Math.Floor(d / Math.PI + 0.5);
            double sigma = classes.sigma, sum = 0;
            for (int n = -2; n <= 2; ++n)
            {
                double z = (d + n * Math.PI) / sigma;
                sum += Math.Exp(-0.5 * z * z);
            }
            return sum / (sigma * 2.5066282746310002);
        }

        // The unpolarised Fresnel reflectance of the metal for the cosine
        private Float Fresnel(int c, Float cosine)
        {
            FrComplexPolarised(std.min<Float>(cosine, 1f), new pstd.complex(eta[c], k[c]), out Float Fs, out Float Fp, out Float Ds, out Float Dp);
            return 0.5f * (Fs + Fp);
        }

        // The weight of the mirror (the mean field) at each wavelength for the light at the cosine
        private SampledSpectrum Mirror(Float cosine)
        {
            SampledSpectrum s = new SampledSpectrum(0f);
            int count = classes.width.Length;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                double wave = Wavenumber(c), re = 1, im = 0;
                for (int m = 0; m < count; ++m)
                {
                    double phase = wave * 2 * cosine * classes.depth[m];
                    double scale = classes.scratchesPerNanometre * classes.width[m] / count;
                    re += scale * (Math.Cos(phase) - 1);
                    im += scale * -Math.Sin(phase);
                }
                s[c] = (Float)Math.Min(re * re + im * im, 1);
            }
            return s;
        }

        private static double Sinc2(double x)
        {
            return Math.Abs(x) < 1e-6 ? 1 : Math.Sin(x) * Math.Sin(x) / (x * x);
        }

        // The diffracted lobe: f at each wavelength for two directions of the same side of the surface
        private SampledSpectrum Lobe(Vector3f wo, Vector3f wi)
        {
            SampledSpectrum f = new SampledSpectrum(0f);
            Vector3f wh = wo + wi;
            if (LengthSquared(wh) == 0)
            {
                return f;
            }
            wh = Normalize(wh);
            Float cosine = AbsDot(wo, wh);
            double pz = Math.Abs(wo.z) + Math.Abs(wi.z);
            int count = classes.width.Length;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                double wave = Wavenumber(c);
                double qx = wave * (wo.x + wi.x), qy = wave * (wo.y + wi.y), r = Math.Sqrt(qx * qx + qy * qy);
                double rEffective = Math.Sqrt(r * r + classes.minimumFrequency * classes.minimumFrequency);
                if (!(rEffective > 0))
                {
                    continue;
                }
                double brush = Brush(Math.Atan2(qy, qx) - 0.5 * Math.PI);
                double sum = 0;
                for (int m = 0; m < count; ++m)
                {
                    double phase = wave * pz * classes.depth[m];
                    double s = Math.Sin(0.5 * phase);
                    double w = classes.width[m];
                    sum += 4 * s * s * w * w * Sinc2(0.5 * r * w);
                }
                double rho = classes.scratchesPerNanometre / count * brush * sum / (2 * Math.PI * rEffective);
                f[c] = (Float)(Fresnel(c, cosine) * wave * wave * rho);
            }
            return f;
        }

        // The density of the directions of the lobe (the average over the wavelengths and the classes of the way to draw them)
        private Float LobeDensity(Vector3f wo, Vector3f wi)
        {
            int count = classes.width.Length;
            double sum = 0;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                double wave = Wavenumber(c);
                double qx = wave * (wo.x + wi.x), qy = wave * (wo.y + wi.y), r = Math.Sqrt(qx * qx + qy * qy);
                if (!(r > 0))
                {
                    continue;
                }
                // the direction across q is drawn from the brush: q is along phi + pi / 2 on either side
                double density = 0.5 * Brush(Math.Atan2(qy, qx) - 0.5 * Math.PI);
                for (int m = 0; m < count; ++m)
                {
                    double x = 0.5 * r * classes.width[m];
                    double envelope = x < 1 ? 0.5 : 0.5 / (x * x);
                    double radial = envelope * 0.5 * classes.width[m];
                    sum += radial * density / r * wave * wave * Math.Abs(wi.z);
                }
            }
            return (Float)(sum / (NSpectrumSamples * count));
        }

        private Float SpecularShare(Float cosine)
        {
            return Clamp(Mirror(cosine).Average(), 0.05f, 0.95f);
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return Evaluate(default, wo, wi, mode, false, out bool _, out Attenuation _);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            return Evaluate(bsdf, wo, wi, mode, true, out polarised, out matrix);
        }

        private SampledSpectrum Evaluate(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, bool keep, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            if (!SameHemisphere(wo, wi) || wo.z == 0)
            {
                return new SampledSpectrum(0f);
            }
            Float side = wo.z > 0 ? 1 : -1;
            Vector3f a = new Vector3f(wo.x, wo.y, std.abs(wo.z)), b = new Vector3f(wi.x, wi.y, std.abs(wi.z));
            SampledSpectrum value = Lobe(a, b);
            if (keep)
            {
                polarised = FacetMatrix(bsdf, side, wo, wi, Normalize(wo + wi), mode, out matrix);
            }
            return value;
        }

        // The Mueller matrix of the metal for the facet of the normal wm (first element 1)
        private bool FacetMatrix(BSDF bsdf, Float side, Vector3f wo, Vector3f wi, Vector3f wm, TransportMode mode, out Attenuation matrix)
        {
            Float cosine = AbsDot(wo, wm);
            SampledSpectrum Fs = new SampledSpectrum(0f), Fp = new SampledSpectrum(0f), Ds = new SampledSpectrum(0f), Dp = new SampledSpectrum(0f), scale = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                FrComplexPolarised(std.min<Float>(cosine, 1f), new pstd.complex(eta[c], k[c]), out Float fs, out Float fp, out Float ds, out Float dp);
                Fs[c] = fs;
                Fp[c] = fp;
                Ds[c] = ds;
                Dp[c] = dp;
                Float mean = 0.5f * (fs + fp);
                scale[c] = mean > 0 ? 1 / mean : 0;
            }
            matrix = Attenuation.Fresnel(scale, Fs, Fp, Ds, Dp).Scattered(bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(wm), mode == TransportMode.Radiance);
            return !matrix.HasNaNs();
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !SameHemisphere(wo, wi) || wo.z == 0)
            {
                return 0;
            }
            Vector3f a = new Vector3f(wo.x, wo.y, std.abs(wo.z)), b = new Vector3f(wi.x, wi.y, std.abs(wi.z));
            return (1 - SpecularShare(std.abs(wo.z))) * LobeDensity(a, b);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return Sample(default, wo, uc, u, mode, sampleFlags, false, out bool _, out Attenuation _);
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            return Sample(bsdf, wo, uc, u, mode, sampleFlags, true, out polarised, out matrix);
        }

        private pstd.optional<BSDFSample> Sample(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags, bool keep,
                                                 out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z == 0)
            {
                return default;
            }
            Float side = wo.z > 0 ? 1 : -1;
            Vector3f a = new Vector3f(wo.x, wo.y, std.abs(wo.z));
            Float cosine = a.z;
            Float pMirror = SpecularShare(cosine);
            if (uc < pMirror)
            {
                Vector3f wiMirror = new Vector3f(-wo.x, -wo.y, wo.z);
                SampledSpectrum mirror = Mirror(cosine), value = new SampledSpectrum(0f);
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    value[c] = mirror[c] * Fresnel(c, cosine) / cosine;
                }
                if (keep)
                {
                    polarised = FacetMatrix(bsdf, side, wo, wiMirror, new Vector3f(0, 0, side), mode, out matrix);
                }
                return new BSDFSample(value, wiMirror, pMirror, BxDFFlags.SpecularReflection);
            }
            Float uChoice = (uc - pMirror) / (1 - pMirror);
            int count = classes.width.Length, choices = NSpectrumSamples * count;
            Float scaled = Math.Min(uChoice, 0.99999994f) * choices;
            int choice = Math.Min((int)scaled, choices - 1);
            Float fraction = scaled - choice;
            int cSample = choice / count, mSample = choice % count;
            double wave = Wavenumber(cSample);
            Float uRadial = Math.Min(u.x, 0.99999994f);
            double x = uRadial < 0.5f ? 2 * uRadial : 0.5 / (1 - uRadial);
            double r = 2 * x / classes.width[mSample];
            double delta = classes.sigma * 1.4142135623730951 * SpectralLineSampling.InverseErrorFunction(2 * Math.Min(Math.Max(u.y, 1e-7f), 1 - 1e-7f) - 1);
            double psi = classes.brushAngle + delta + 0.5 * Math.PI + (fraction < 0.5f ? 0 : Math.PI);
            double qx = r * Math.Cos(psi), qy = r * Math.Sin(psi);
            double tx = qx / wave - wo.x, ty = qy / wave - wo.y;
            double t2 = tx * tx + ty * ty;
            if (!(t2 < 1))
            {
                return default;
            }
            Vector3f b = new Vector3f((Float)tx, (Float)ty, (Float)Math.Sqrt(1 - t2));
            if (!(b.z > 1e-4f))
            {
                return default;
            }
            SampledSpectrum fl = Lobe(a, b);
            Float pdf = (1 - pMirror) * LobeDensity(a, b);
            if (!(pdf > 0))
            {
                return default;
            }
            Vector3f wi = new Vector3f(b.x, b.y, side * b.z);
            if (keep)
            {
                polarised = FacetMatrix(bsdf, side, wo, wi, Normalize(wo + wi), mode, out matrix);
            }
            return new BSDFSample(fl, wi, pdf, BxDFFlags.GlossyReflection);
        }

        private SampledWavelengths lambda;
        private SampledSpectrum eta, k;
        private ScratchClasses classes;
    }

    public enum ScratchOrientation
    {
        U,
        V,
        Circular,
        Radial
    }

    public sealed unsafe class ScratchedMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { }, new SpectrumTexture[] { eta, k });
        }

        // The angle of the scratches in the shading frame of the hit
        private double BrushAngle(MaterialEvalContext ctx)
        {
            double angle = rotation;
            switch (orientation)
            {
            case ScratchOrientation.U:
                return angle;
            case ScratchOrientation.V:
                return angle + 0.5 * Math.PI;
            }
            Vector3f radial = ctx.si.dpdu * (Float)(ctx.uv.x - centerU) + ctx.si.dpdv * (Float)(ctx.uv.y - centerV);
            Vector3f n = (Vector3f)ctx.ns;
            radial -= n * Dot(radial, n);
            if (LengthSquared(radial) < 1e-12f)
            {
                return angle;
            }
            Frame frame = Frame.FromXZ(Normalize(ctx.dpdus), n);
            Vector3f local = frame.ToLocal(Normalize(radial));
            double along = Math.Atan2(local.y, local.x);
            return angle + (orientation == ScratchOrientation.Circular ? along + 0.5 * Math.PI : along);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            ScratchClasses classes = ScratchClasses.Create(width, widthVariation, depth, depthVariation, coverage, classCount, spread);
            classes.brushAngle = BrushAngle(ctx);
            classes.minimumFrequency = 2 * Math.PI / length;
            ScratchedBxDF bxdf = new ScratchedBxDF(lambda, texEval.Apply(eta, ctx, lambda), texEval.Apply(k, ctx, lambda), classes);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "ScratchedMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ ScratchedMaterial ]"; }

        public static ScratchedMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            ScratchedMaterial m = new ScratchedMaterial();
            m.eta = parameters.GetSpectrumTextureOrNull("eta", SpectrumType.Unbounded, alloc);
            m.k = parameters.GetSpectrumTextureOrNull("k", SpectrumType.Unbounded, alloc);
            if (m.eta == null)
            {
                m.eta = new SpectrumConstantTexture(GetNamedSpectrum("metal-Al-eta"));
            }
            if (m.k == null)
            {
                m.k = new SpectrumConstantTexture(GetNamedSpectrum("metal-Al-k"));
            }
            m.width = parameters.GetOneFloat("scratchwidth", 1500f);
            m.widthVariation = parameters.GetOneFloat("widthvariation", 0.35f);
            m.depth = parameters.GetOneFloat("scratchdepth", 300f);
            m.depthVariation = parameters.GetOneFloat("depthvariation", 0.3f);
            m.coverage = Math.Min(Math.Max(parameters.GetOneFloat("coverage", 0.3f), 0f), 1f);
            m.spread = parameters.GetOneFloat("orientationspread", 4f) * Math.PI / 180;
            m.rotation = parameters.GetOneFloat("rotation", 0f) * Math.PI / 180;
            m.length = parameters.GetOneFloat("scratchlength", 2000000f);
            m.classCount = Math.Max(1, parameters.GetOneInt("classes", 8));
            m.centerU = parameters.GetOneFloat("centeru", 0.5f);
            m.centerV = parameters.GetOneFloat("centerv", 0.5f);
            string name = parameters.GetOneString("orientation", "u");
            if (name == "u")
            {
                m.orientation = ScratchOrientation.U;
            }
            else if (name == "v")
            {
                m.orientation = ScratchOrientation.V;
            }
            else if (name == "circular")
            {
                m.orientation = ScratchOrientation.Circular;
            }
            else if (name == "radialuv")
            {
                m.orientation = ScratchOrientation.Radial;
            }
            else
            {
                ErrorExit(loc, "\"scratched\": \"orientation\" is \"u\", \"v\", \"circular\" or \"radialuv\".");
            }
            if (!(m.width > 0) || !(m.length > 0) || !(m.widthVariation >= 0) || !(m.depthVariation >= 0))
            {
                ErrorExit(loc, "\"scratched\": the width and the length must be positive.");
            }
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private SpectrumTexture eta, k;
        private double width, widthVariation, depth, depthVariation, coverage, spread, rotation, length, centerU, centerV;
        private int classCount;
        private ScratchOrientation orientation;
        private FloatTexture displacement;
        private Image normalMap;
    }
}

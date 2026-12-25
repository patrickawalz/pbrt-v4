// (not in pbrt-v4) Labradorescence: the coloured flash of Labradorite and Spectrolite. After Weidlich and Wilkie, "Rendering the
// Effect of Labradorescence" (Graphics Interface 2009).
//
// The stone is made of parallel, microscopically thin lamellae of Albite and Anorthite, whose indices differ by a little. The
// light that is refracted into the stone is partly reflected by every lamella plane, and the reflections from the planes
// interfere: the colour comes from inside the stone (the paper's section 3.1), it is highly directional (only the light that a
// lamella plane reflects towards the eye is coloured), and it is not polarised. The reflection off the surface of the stone is
// that of any dielectric (Fresnel, polarised).
//
// This file has the reflectance model, a BxDF for what is under the surface, the material, and a texture that makes the zones of
// colour of the paper's section 3.2.2:
//
//   Material "labradorescence" "float eta" 1.56 "float na" 1.53 "float nb" 1.58
//       "texture da" 72 "texture db" 67 "texture sigmaa" 16 "texture sigmab" 16 "float lamellae" 600
//       "float roughness" 0.05 "float surfaceroughness" 0 "spectrum reflectance" 0.08
//       "vector lamellanormal" [0 1 0]
//
//   eta                the index of the stone (the host of the lamellae); the surface is a dielectric of it (surfaceroughness)
//   na, nb             the indices of the two kinds of lamella (the paper's n_a and n_b: Albite 1.53, Anorthite 1.58)
//   da, db             the mean thicknesses of the lamellae in nanometres (textures, so that they can change over the stone)
//   sigmaa, sigmab     the standard deviation of the thickness of a lamella from its mean, in nanometres (textures): the
//                      "variance" of the paper (figure 8): it makes the colour grey as it grows
//   lamellae           the number of lamellae of the stone N of the paper's equation 9, which scales the reflectance
//                      (2 N r^2 times the I of equation 9, as the paper's I is the intensity over 2 N r^2)
//   roughness          the spread of the lamella planes about their mean plane (the roughness of a microfacet distribution
//                      of their normals; 0: a perfect mirror), "distribution" "gamma" "remaproughness" as "conductor"
//   reflectance        the grey body of the stone under the coloured reflection (a diffuse base)
//   lamellanormal      the normal of the lamella planes (the "plane of schiller", the (010) face of the crystal) in the
//                      space of the scene, the same all over the stone; with none, the lamellae are parallel to the surface
//                      (a stone cut along the layers, which shows the flash best)
//   distribution       also "sggx": the lamella planes as the plate-like flakes of the SGGX distribution (their normals about the
//                      normal of the lamellae, "roughness" the spread), with the single scattering of their half-space: the planes
//                      shadow each other at grazing angles, and the normals are sampled exactly from those that the light sees
//   equation           "derived" (default) or "printed": see LabradorescenceModel
//
// The coloured reflection is the bottom of a layered BxDF under the surface of the stone, the same walk (StackBxDF) that the
// other layered materials use, so the light that the lamellae reflect leaves through the surface (it is refracted, Fresnel
// weighted, and lost where it is totally reflected) and the polarisation, the bidirectional integrators and the Metropolis ones
// work as they do for them: the surface has the Mueller matrix of a dielectric and the lamellae depolarise.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // LabradorescenceModel Definition
    // The reflectance of the lamellae (equations 1 to 9 of the paper). The light that is in the stone at the angle phi to the
    // normal of the lamellae meets alternate layers a and b, whose thicknesses are random variables with the mean d and the
    // standard deviation sigma (equation 6). The path difference between two reflecting planes is that of a thin film
    // (equations 2, 4 and 5: p = 2 pi / lambda 2 n cos(theta), n cos(theta) = sqrt(n^2 - eta^2 sin^2(phi)) in the layer), the
    // random thicknesses average to the factors exp(-alpha) of equations 7 and 8, and the intensity of the sum of the reflections
    // of N pairs of planes is then a geometric series that equation 9 gives in closed form.
    //
    // The equation as it is printed does not give the intensity that equations 3 to 8 define: a Monte Carlo sum of the
    // reflections of equation 3 with the random thicknesses of equation 6 (labradorescence_test.cs) agrees with the series
    //     I = 1 + 2 Re[(w - (u + v) / 2) / (1 - w)],  u = exp(-alpha_a + i p_a d_a),  v = exp(-alpha_b + i p_b d_b),  w = u v
    // and so with the closed form that this has in M = (p_a d_a + p_b d_b) / 2 and N = (p_a d_a - p_b d_b) / 2:
    //     I = [1 - e^(-2 alpha_a - 2 alpha_b) - (e^(-alpha_a) + e^(-alpha_b)) (1 - e^(-alpha_a - alpha_b)) cos M cos N
    //          + (e^(-alpha_a) - e^(-alpha_b)) (1 + e^(-alpha_a - alpha_b)) sin M sin N] / [1 + e^(-2 alpha_a - 2 alpha_b) - 2 cos(2M) e^(-alpha_a - alpha_b)]
    // Equation 8 as printed, alpha = (p d)^2 sigma^2 d^2 / 2, has the units of a length squared and so cannot be the alpha of equation 7
    // (L = p d, alpha = L^2 <gamma^2> / 2 with the relative spread gamma); the paper gives sigma in nm (16, 20, 60), so it is the
    // spread of the thickness itself, alpha = (p sigma)^2 / 2 = (p d)^2 (sigma / d)^2 / 2, which this uses.
    // which has the denominator of the printed equation and the same peaks (Bragg's law), widths and heights that follow the
    // variance. "derived" is that closed form; "printed" is the equation as it stands in the paper.
    public static class LabradorescenceModel
    {
        // The intensity I of equation 9 at the wavelength lambda (nm), for light inside the stone whose angle to the normal of
        // the lamellae has the cosine cosine; the amplitude reflection coefficient r of the interface is given back as well
        public static double Intensity(double lambda, double cosine, double hostEta, double na, double nb, double da, double db, double sigmaA,
                                       double sigmaB, bool printed, out double r2)
        {
            r2 = 0;
            double sine2 = Math.Max(0, 1 - cosine * cosine) * hostEta * hostEta;
            double ca2 = na * na - sine2, cb2 = nb * nb - sine2;
            if (!(ca2 > 0) || !(cb2 > 0))
            {
                // (totally reflected by the layers: nothing is left of the coloured reflection)
                return 0;
            }
            double ca = Math.Sqrt(ca2), cb = Math.Sqrt(cb2);
            // The amplitude coefficients of the interface of the two kinds of layer, for the two polarisations; the light is
            // not polarised, so the mean of the intensities
            double rs = (ca - cb) / (ca + cb);
            double rp = (nb * nb * ca - na * na * cb) / (nb * nb * ca + na * na * cb);
            r2 = 0.5 * (rs * rs + rp * rp);
            double pa = 2 * Math.PI / lambda * 2 * ca, pb = 2 * Math.PI / lambda * 2 * cb;
            double alphaA = 0.5 * pa * sigmaA * pa * sigmaA, alphaB = 0.5 * pb * sigmaB * pb * sigmaB;
            double M = 0.5 * (pa * da + pb * db), N = 0.5 * (pa * da - pb * db);
            double ea = Math.Exp(-alphaA), eb = Math.Exp(-alphaB), q = ea * eb, q2 = q * q;
            double denominator = 1 + q2 - 2 * Math.Cos(2 * M) * q;
            double numerator;
            if (printed)
            {
                numerator = (1 - q2) * (1 - Math.Cos(M) * Math.Cos(N) * (ea - eb) / (1 - q2) + Math.Sin(M) * Math.Sin(N) * (ea + eb) / (1 + q2));
            }
            else
            {
                numerator = 1 - q2 - (ea + eb) * (1 - q) * Math.Cos(M) * Math.Cos(N) + (ea - eb) * (1 + q) * Math.Sin(M) * Math.Sin(N);
            }
            if (!(denominator > 1e-12))
            {
                denominator = 1e-12;
            }
            return Math.Max(0, numerator / denominator);
        }

        // The fraction of the light that the lamellae reflect: 2 N r^2 I (the paper's I is the intensity over 2 N r^2), at most 1
        public static double Reflectance(double lambda, double cosine, double hostEta, double na, double nb, double da, double db, double sigmaA,
                                         double sigmaB, double lamellae, bool printed)
        {
            double intensity = Intensity(lambda, cosine, hostEta, na, nb, da, db, sigmaA, sigmaB, printed, out double r2);
            return Math.Min(1.0, 2 * lamellae * r2 * intensity);
        }
    }

    // LamellaParameters Definition: the lamellae of a point of the stone
    public struct LamellaParameters
    {
        public double hostEta, na, nb, da, db, sigmaA, sigmaB, lamellae;
        public bool printed;
    }

    // LamellaBottomBxDF Definition
    // What is under the surface of the stone, for the light that is in it, above (the layered BxDF turns the light that goes down
    // into light that goes up): the coloured reflection of the lamellae and the grey body of the stone. It reflects only.
    //
    // The lamellae reflect as a microsurface whose normals are spread about the normal of the lamella planes n (not the normal
    // of the surface): the microfacet BRDF of a rough conductor, with the reflectance of the lamellae for its Fresnel factor.
    // The angle that the light makes with a lamella is that to the plane of the microfacet, and the reflection is not polarised.
    // Light that the planes reflect to the other side of the surface of the stone is not returned (it goes into the stone). The
    // body is a diffuse lobe. Where the lamellae reflect a share of the light the body is not weakened, as in the paper, so the
    // reflectance of the lamellae is kept to 1 minus that of the body, and the two lobes together never return more than they get.
    public sealed unsafe class LamellaBottomBxDF : BxDF
    {
        public LamellaBottomBxDF() { }
        public LamellaBottomBxDF(MicrofacetDistribution mfDistrib, SampledSpectrum wavelengths, LamellaParameters parameters, Vector3f normal,
                                 SampledSpectrum body, bool sggx = false, Float sggxAlpha = 0)
        {
            this.sggx = sggx;
            if (sggx)
            {
                // The lamella planes as the plate-like flakes of the SGGX distribution: S = diag(alpha^2, alpha^2, 1), their normals
                // about the normal of the lamellae (z of their frame)
                Float alpha2 = Math.Max(sggxAlpha * sggxAlpha, 1e-6f);
                this.S = new SGGXMatrix(alpha2, alpha2, 1, 0, 0, 0);
                this.sggxInverse = S.Inverse();
                this.rootDeterminant = pbrt.SafeSqrt(S.Determinant());
            }
            this.mfDistrib = mfDistrib;
            this.wavelengths = wavelengths;
            this.parameters = parameters;
            this.normal = Normalize(normal);
            this.frame = Frame.FromZ(this.normal);
            this.body = body;
            this.hasBody = (bool)body;
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = mfDistrib.EffectivelySmooth() ? BxDFFlags.SpecularReflection : BxDFFlags.GlossyReflection;
            if (hasBody)
            {
                flags = flags | BxDFFlags.DiffuseReflection;
            }
            return flags;
        }

        // The reflectance of the lamellae for light at the wavelengths of the path that makes the angle with cosine `cosine` with a
        // lamella plane, by the model of the paper
        public SampledSpectrum Lamellae(Float cosine)
        {
            SampledSpectrum reflectance = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double R = LabradorescenceModel.Reflectance(wavelengths[i], cosine, parameters.hostEta, parameters.na, parameters.nb, parameters.da,
                                                            parameters.db, parameters.sigmaA, parameters.sigmaB, parameters.lamellae, parameters.printed);
                // (the body is not weakened by the reflection, so the two stay within 1)
                reflectance[i] = (Float)Math.Min(R, Math.Max(0.0, 1 - (double)body[i]));
            }
            return reflectance;
        }

        // The probability of sampling the lamellae, from the light's direction only
        private Float LamellaShare(Vector3f wo)
        {
            if (!hasBody)
            {
                return 1;
            }
            Float R = Lamellae(AbsDot(wo, normal)).Average();
            Float B = body.Average();
            return Clamp(R / (R + B + 1e-9f), 0.05f, 0.95f);
        }

        // The direction in the frame of the lamellae, on the side of the plane that the light comes from (sign: -1 if it was turned)
        private Vector3f Local(Vector3f w, Float side)
        {
            Vector3f local = frame.ToLocal(w);
            return side < 0 ? -local : local;
        }

        private Vector3f World(Vector3f local, Float side)
        {
            return frame.FromLocal(side < 0 ? -local : local);
        }

        // The reflection of the lamellae at the half vector wm: the microfacet term of the lobe, or, for the SGGX flakes, the single
        // scattering of their half-space, D(wm) / (4 (cos(o) sigma(i) + cos(i) sigma(o))), both with the reflectance of the lamellae
        private SampledSpectrum GlossyTerm(Vector3f a, Vector3f b, Vector3f wm)
        {
            if (sggx)
            {
                // (twice the half-space's single scattering: the reflectance of the lamellae is that of a whole stack of mirrors, not a
                // flake that is partly transparent, so for plates that lie flat, where sigma is the cosine, the lobe is that of the
                // microfacet term D / (4 cos(o) cos(i)) and no darker)
                Float denominator = 2 * (a.z * S.ProjectedArea(b) + b.z * S.ProjectedArea(a));
                if (!(denominator > 0))
                {
                    return new SampledSpectrum(0f);
                }
                Float q = Dot(wm, sggxInverse.Times(wm));
                Float D = 1 / (pbrt.Pi * rootDeterminant * q * q);
                return Lamellae(AbsDot(a, wm)) * (D / denominator);
            }
            return mfDistrib.DG(a, b, wm) * Lamellae(AbsDot(a, wm)) / (4 * a.z * b.z);
        }

        // The density of sampling the half vector wm from a, for the direction it gives
        private Float GlossyPDF(Vector3f a, Vector3f wm)
        {
            if (sggx)
            {
                Float area = S.ProjectedArea(a);
                if (!(area > 0))
                {
                    return 0;
                }
                Float q = Dot(wm, sggxInverse.Times(wm));
                return 1 / (pbrt.Pi * rootDeterminant * q * q) / (4 * area);
            }
            return mfDistrib.PDF(a, wm) / (4 * AbsDot(a, wm));
        }

        // A normal of the flakes that a sees, with the density D(m) <a, m> / sigma(a) (Heitz et al. 2015, their listing)
        private Vector3f SggxSampleNormal(Vector3f wo, Point2f u)
        {
            Float r = pbrt.SafeSqrt(u.x), phi = 2 * pbrt.Pi * u.y;
            Float x = r * std.cos(phi), y = r * std.sin(phi), z = pbrt.SafeSqrt(1 - x * x - y * y);
            Vector3f wk, wj;
            pbrt.CoordinateSystem(wo, &wk, &wj);
            Vector3f sk = S.Times(wk), sj = S.Times(wj), si = S.Times(wo);
            Float skk = Dot(wk, sk), sjj = Dot(wj, sj), sii = Dot(wo, si);
            Float skj = Dot(wk, sj), ski = Dot(wk, si), sji = Dot(wj, si);
            Float determinant = std.abs(skk * sjj * sii - skj * skj * sii - ski * ski * sjj - sji * sji * skk + 2 * skj * ski * sji);
            Float root = pbrt.SafeSqrt(determinant), inverseRoot = 1 / pbrt.SafeSqrt(sii), part = pbrt.SafeSqrt(sjj * sii - sji * sji);
            Vector3f mk = new Vector3f(root / part, 0, 0);
            Vector3f mj = new Vector3f(-inverseRoot * (ski * sji - skj * sii) / part, inverseRoot * part, 0);
            Vector3f mi = new Vector3f(inverseRoot * ski, inverseRoot * sji, inverseRoot * sii);
            Vector3f local = Normalize(x * mk + y * mj + z * mi);
            return Normalize(local.x * wk + local.y * wj + local.z * wo);
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!(wo.z > 0) || !(wi.z > 0))
            {
                return default;
            }
            SampledSpectrum value = new SampledSpectrum(0f);
            if (hasBody)
            {
                value += body * InvPi;
            }
            if (!mfDistrib.EffectivelySmooth())
            {
                Float side = Dot(wo, normal) < 0 ? -1 : 1;
                Vector3f a = Local(wo, side), b = Local(wi, side);
                if (a.z > 0 && b.z > 0)
                {
                    Vector3f wm = a + b;
                    if (LengthSquared(wm) > 0)
                    {
                        wm = Normalize(wm);
                        Float cosTheta_o = a.z, cosTheta_i = b.z;
                        value += GlossyTerm(a, b, wm);
                    }
                }
            }
            return value;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0))
            {
                return default;
            }
            Float share = LamellaShare(wo);
            Float side = Dot(wo, normal) < 0 ? -1 : 1;
            if (uc < share)
            {
                Vector3f a = Local(wo, side);
                if (!(a.z > 0))
                {
                    return default;
                }
                if (mfDistrib.EffectivelySmooth())
                {
                    Vector3f mirrored = new Vector3f(-a.x, -a.y, a.z);
                    Vector3f wiSmooth = World(mirrored, side);
                    if (!(wiSmooth.z > 0) || a.z == 0)
                    {
                        return default;
                    }
                    SampledSpectrum fs = Lamellae(a.z) / a.z;
                    return new BSDFSample(fs, wiSmooth, share, BxDFFlags.SpecularReflection);
                }
                Vector3f wm = sggx ? SggxSampleNormal(a, u) : mfDistrib.Sample_wm(a, u);
                Vector3f b = Reflect(a, wm);
                if (!SameHemisphere(a, b))
                {
                    return default;
                }
                Vector3f wiRough = World(b, side);
                if (!(wiRough.z > 0))
                {
                    return default;
                }
                Float cosTheta_o = AbsCosTheta(a), cosTheta_i = AbsCosTheta(b);
                if (cosTheta_i == 0 || cosTheta_o == 0)
                {
                    return default;
                }
                Float pdf = share * GlossyPDF(a, wm);
                if (hasBody)
                {
                    pdf += (1 - share) * CosineHemispherePDF(AbsCosTheta(wiRough));
                }
                SampledSpectrum f = GlossyTerm(a, b, wm);
                if (hasBody)
                {
                    f += body * InvPi;
                }
                return new BSDFSample(f, wiRough, pdf, BxDFFlags.GlossyReflection);
            }
            if (!hasBody)
            {
                return default;
            }
            Vector3f wiBody = SampleCosineHemisphere(u);
            if (!(wiBody.z > 0))
            {
                return default;
            }
            Float pdfBody = (1 - share) * CosineHemispherePDF(wiBody.z);
            SampledSpectrum fBody = body * InvPi;
            if (!mfDistrib.EffectivelySmooth())
            {
                Vector3f a = Local(wo, side), b = Local(wiBody, side);
                if (a.z > 0 && b.z > 0)
                {
                    Vector3f wm = a + b;
                    if (LengthSquared(wm) > 0)
                    {
                        wm = Normalize(wm);
                        fBody += GlossyTerm(a, b, wm);
                        pdfBody += share * GlossyPDF(a, wm);
                    }
                }
            }
            return new BSDFSample(fBody, wiBody, pdfBody, BxDFFlags.DiffuseReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0) || !(wi.z > 0))
            {
                return 0;
            }
            Float share = LamellaShare(wo);
            Float pdf = hasBody ? (1 - share) * CosineHemispherePDF(AbsCosTheta(wi)) : 0;
            if (!mfDistrib.EffectivelySmooth())
            {
                Float side = Dot(wo, normal) < 0 ? -1 : 1;
                Vector3f a = Local(wo, side), b = Local(wi, side);
                if (a.z > 0 && b.z > 0)
                {
                    Vector3f wm = a + b;
                    if (LengthSquared(wm) > 0)
                    {
                        wm = Normalize(wm);
                        pdf += share * GlossyPDF(a, wm);
                    }
                }
            }
            return pdf;
        }

        // For the polarised integrators: both lobes depolarise, which is what a BxDF with no Mueller matrix of its own gets
        // (StackBxDF.EventMatrix); and the light that the surface reflects keeps the matrix of its Fresnel reflection

        public override void Regularize() { mfDistrib.Regularize(); }

        public override string ToString()
        {
            return StringPrintf("[ LamellaBottomBxDF mfDistrib: %s normal: %s ]", mfDistrib, normal);
        }

        private MicrofacetDistribution mfDistrib;
        private SampledSpectrum wavelengths, body;
        private bool hasBody;
        private LamellaParameters parameters;
        private Vector3f normal;
        private Frame frame;
        private bool sggx;
        private SGGXMatrix S, sggxInverse;
        private Float rootDeterminant;
    }

    // LabradorescenceMaterial Definition
    public sealed unsafe class LabradorescenceMaterial : Material
    {
        public LabradorescenceMaterial(Float eta, Float na, Float nb, FloatTexture da, FloatTexture db, FloatTexture sigmaA, FloatTexture sigmaB, Float lamellae,
                                       FloatTexture uRoughness, FloatTexture vRoughness, bool remapRoughness, MicrofacetDistributionType distribution, Float gamma,
                                       FloatTexture surfaceRoughness, SpectrumTexture reflectance, bool hasNormal, Vector3f lamellaNormal, bool printed,
                                       int maxDepth, int nSamples, FloatTexture displacement, Image normalMap, bool useSggx)
        {
            this.useSggx = useSggx;
            this.eta = eta; this.na = na; this.nb = nb;
            this.da = da; this.db = db; this.sigmaA = sigmaA; this.sigmaB = sigmaB;
            this.lamellae = lamellae;
            this.uRoughness = uRoughness; this.vRoughness = vRoughness;
            this.remapRoughness = remapRoughness;
            this.distribution = distribution;
            this.gamma = gamma;
            this.surfaceRoughness = surfaceRoughness;
            this.reflectance = reflectance;
            this.hasNormal = hasNormal;
            this.lamellaNormal = lamellaNormal;
            this.printed = printed;
            this.maxDepth = maxDepth;
            this.nSamples = nSamples;
            this.displacement = displacement;
            this.normalMap = normalMap;
        }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { da, db, sigmaA, sigmaB, uRoughness, vRoughness, surfaceRoughness }, new SpectrumTexture[] { reflectance });
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                       ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            Float uRough = texEval.Apply(uRoughness, ctx), vRough = texEval.Apply(vRoughness, ctx);
            Float surfaceRough = texEval.Apply(surfaceRoughness, ctx);
            if (remapRoughness)
            {
                uRough = TrowbridgeReitzDistribution.RoughnessToAlpha(uRough);
                vRough = TrowbridgeReitzDistribution.RoughnessToAlpha(vRough);
                surfaceRough = TrowbridgeReitzDistribution.RoughnessToAlpha(surfaceRough);
            }
            MicrofacetDistribution lamellaDistribution = MicrofacetDistribution.Create(distribution, uRough, vRough, gamma);
            LamellaParameters parameters = new LamellaParameters();
            parameters.hostEta = eta;
            parameters.na = na;
            parameters.nb = nb;
            parameters.da = Math.Max(0.0, texEval.Apply(da, ctx));
            parameters.db = Math.Max(0.0, texEval.Apply(db, ctx));
            parameters.sigmaA = Math.Max(0.0, texEval.Apply(sigmaA, ctx));
            parameters.sigmaB = Math.Max(0.0, texEval.Apply(sigmaB, ctx));
            parameters.lamellae = lamellae;
            parameters.printed = printed;
            SampledSpectrum wavelengths = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                wavelengths[i] = lambda[i];
            }
            // The normal of the lamella planes in the shading frame: the normal of the surface if they follow it
            Vector3f normal = new Vector3f(0, 0, 1);
            if (hasNormal)
            {
                Frame frame = Frame.FromXZ(Normalize(ctx.dpdus), (Vector3f)ctx.ns);
                normal = frame.ToLocal(lamellaNormal);
            }
            SampledSpectrum body = Clamp(texEval.Apply(reflectance, ctx, lambda), 0, 1);
            LamellaBottomBxDF bottom = new LamellaBottomBxDF(lamellaDistribution, wavelengths, parameters, normal, body, useSggx, uRough);
            DielectricBxDF top = new DielectricBxDF(eta, new TrowbridgeReitzDistribution(surfaceRough, surfaceRough));
            StackBxDF stack = new StackBxDF(top, bottom, 1e-4f, new SampledSpectrum(0f), 0, maxDepth, nSamples, true);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(stack));
        }

        public static string Name() { return "LabradorescenceMaterial"; }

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
            return pbrt.StringPrintf("[ LabradorescenceMaterial eta: %f na: %f nb: %f lamellae: %f ]", eta, na, nb, lamellae);
        }

        public static LabradorescenceMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            Float eta = parameters.GetOneFloat("eta", 1.56f);
            Float na = parameters.GetOneFloat("na", 1.53f), nb = parameters.GetOneFloat("nb", 1.58f);
            if (!(eta >= 1) || !(na > 1) || !(nb > 1))
            {
                pbrt.ErrorExit(loc, "\"labradorescence\": the indices \"eta\", \"na\" and \"nb\" must be above 1.");
            }
            string equation = parameters.GetOneString("equation", "derived");
            if (equation != "derived" && equation != "printed")
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: equation unknown (derived, printed).", equation));
            }
            FloatTexture uRoughness = parameters.GetFloatTextureOrNull("uroughness", alloc);
            FloatTexture vRoughness = parameters.GetFloatTextureOrNull("vroughness", alloc);
            if (uRoughness == null)
            {
                uRoughness = parameters.GetFloatTexture("roughness", 0.05f, alloc);
            }
            if (vRoughness == null)
            {
                vRoughness = parameters.GetFloatTexture("roughness", 0.05f, alloc);
            }
            SpectrumTexture reflectance = parameters.GetSpectrumTexture("reflectance", null, SpectrumType.Albedo, alloc);
            if (reflectance == null)
            {
                reflectance = new SpectrumConstantTexture(new ConstantSpectrum(0.08f));
            }
            List<Float> direction = parameters.GetFloatArray("lamellanormal");
            bool hasNormal = direction.Count == 3;
            Vector3f lamellaNormal = hasNormal ? new Vector3f(direction[0], direction[1], direction[2]) : new Vector3f(0, 0, 1);
            if (hasNormal && LengthSquared(lamellaNormal) == 0)
            {
                pbrt.ErrorExit(loc, "\"lamellanormal\" needs a direction.");
            }
            return new LabradorescenceMaterial(eta, na, nb, parameters.GetFloatTexture("da", 72f, alloc), parameters.GetFloatTexture("db", 67f, alloc),
                                               parameters.GetFloatTexture("sigmaa", 16f, alloc), parameters.GetFloatTexture("sigmab", 16f, alloc),
                                               parameters.GetOneFloat("lamellae", 600f), uRoughness, vRoughness, parameters.GetOneBool("remaproughness", true),
                                               parameters.GetOneString("distribution", "ggx") == "sggx" ? MicrofacetDistribution.ParseType("ggx", loc) : MicrofacetDistribution.ParseType(parameters.GetOneString("distribution", "ggx"), loc),
                                               parameters.GetOneFloat("gamma", 2f), parameters.GetFloatTexture("surfaceroughness", 0f, alloc), reflectance,
                                               hasNormal, hasNormal ? Normalize(lamellaNormal) : lamellaNormal, equation == "printed",
                                               parameters.GetOneInt("maxdepth", 10), parameters.GetOneInt("nsamples", 1),
                                               parameters.GetFloatTextureOrNull("displacement", alloc), normalMap, parameters.GetOneString("distribution", "ggx") == "sggx");
        }

        private Float eta, na, nb, lamellae, gamma;
        private FloatTexture da, db, sigmaA, sigmaB;
        private FloatTexture uRoughness, vRoughness, surfaceRoughness;
        private bool remapRoughness, hasNormal, printed, useSggx;
        private MicrofacetDistributionType distribution;
        private SpectrumTexture reflectance;
        private Vector3f lamellaNormal;
        private int maxDepth, nSamples;
        private FloatTexture displacement;
        private Image normalMap;
    }

    // FloatZoneMapTexture Definition
    // The zones of colour of the stone (section 3.2.2 of the paper, its figures 6 and 11): a noise texture (the paper's Perlin
    // noise, any float texture) indexes a table of values, and the values of the entries on both sides of it are blended
    // linearly (smooth transitions between the zones), or the value of the entry below it is taken (sharp edges). The result is
    // a float texture, which can be a parameter of the material ("da", "db", "sigmaa", "sigmab") or the noise of another table, as
    // the hierarchy of the paper's figure 11.
    //
    //   Texture "zones" "float" "zonemap" "texture value" "noise" "float thresholds" [ 0 0.5 0.7 0.9 ] "float values" [ 70 70 72 90 ]
    //       "bool sharp" false
    //
    // The value below the first threshold and above the last one is that of the first and last entry.
    public sealed unsafe class FloatZoneMapTexture : FloatTexture
    {
        public FloatZoneMapTexture(FloatTexture source, Float[] thresholds, Float[] values, bool sharp)
        {
            this.source = source;
            this.thresholds = thresholds;
            this.values = values;
            this.sharp = sharp;
            lowest = values[0];
            highest = values[0];
            for (int i = 1; i < values.Length; ++i)
            {
                lowest = Math.Min(lowest, values[i]);
                highest = Math.Max(highest, values[i]);
            }
        }

        public override Float MinValue() { return lowest; }
        public override Float MaxValue() { return highest; }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return Map(source.Evaluate(ctx));
        }

        public Float Map(Float x)
        {
            if (!(x > thresholds[0]))
            {
                return values[0];
            }
            int last = thresholds.Length - 1;
            if (x >= thresholds[last])
            {
                return values[last];
            }
            int at = 0;
            while (at + 1 < last && x >= thresholds[at + 1])
            {
                ++at;
            }
            if (sharp)
            {
                return values[at];
            }
            Float span = thresholds[at + 1] - thresholds[at];
            Float t = span > 0 ? (x - thresholds[at]) / span : 1;
            return (1 - t) * values[at] + t * values[at + 1];
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ FloatZoneMapTexture source: %s entries: %d sharp: %s ]", source, values.Length, sharp ? "true" : "false");
        }

        public static FloatZoneMapTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            List<Float> thresholds = parameters.GetFloatArray("thresholds");
            List<Float> values = parameters.GetFloatArray("values");
            if (values.Count == 0 || thresholds.Count != values.Count)
            {
                pbrt.ErrorExit(loc, "\"zonemap\" needs a \"float values\" for every \"float thresholds\".");
            }
            for (int i = 1; i < thresholds.Count; ++i)
            {
                if (!(thresholds[i] >= thresholds[i - 1]))
                {
                    pbrt.ErrorExit(loc, "\"zonemap\": the thresholds must not decrease.");
                }
            }
            return new FloatZoneMapTexture(parameters.GetFloatTexture("value", 0f, alloc), thresholds.ToArray(), values.ToArray(),
                                           parameters.GetOneBool("sharp", false));
        }

        private FloatTexture source;
        private Float[] thresholds, values;
        private bool sharp;
        private Float lowest, highest;
    }
}

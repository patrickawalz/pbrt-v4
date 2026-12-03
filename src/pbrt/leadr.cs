// (not in pbrt-v4) LEADR mapping: Dupuy, Heitz, Iehl, Poulin, Ostromoukhov, "Linear Efficient Antialiased Displacement and
// Reflectance Mapping", SIGGRAPH Asia 2013.
//
// A height map (displacement) too small for the pixel to show is a rough surface to the pixel. LEADR filters the gradients
// of the height, h_u and h_v, and the second moments of them, h_u^2, h_u h_v and h_v^2: they are linear in the slopes of the
// footprint, so a pyramid (LeanMap, lean.cs, from the heights) gives them for any footprint. The slopes of the footprint are
// then a Gaussian (Beckmann) distribution with the mean of the filtered gradient and the covariance M - b b^T of the moments,
// plus the roughness of the material itself.
//
// Not as the paper: the paper writes the BRDF against the mesonormal (the mean normal of the footprint) and corrects
// the cosines with the ratio of the mesonormal to the normal of the macro surface. Here the model is written against the
// normal of the macro surface directly: the distribution of the normals is normalised to the projected area on the macro
// surface, the Smith masking uses the Smith masking of that distribution measured against its tilted mean surface (the mean of the slope tilts the mean surface, which
// is what the masking is measured against), and the visible normals of the non-centered distribution are sampled. The
// two are the same model; this one needs no correction factor, and the integrator's cosine of the macro surface is the one
// the BRDF is divided by. The BRDF is of a single scattering and reflects from the side of the surface the normal points to
// (the other side does not reflect).
//
// Parameters of "leadrconductor": "string heightmap" (an image; the first channel is the height), "float heightscale" (the
// length of the height 1; default 1), "float roughness", "uroughness", "vroughness" (default 0.05), "bool remaproughness"
// (default true), and the conductor "eta" and "k", or "reflectance", as for "conductor".

using System;

namespace pbrt
{
    using static pbrt;

    // LeadrBxDF Definition
    // All vectors live in the local frame of the BSDF (the macro surface normal is +z, +x is the tangent along u).
    public sealed unsafe class LeadrBxDF : BxDF
    {
        // LeadrBxDF Public Methods
        // The slopes of the footprint are a Gaussian with the mean (meanX, meanY) and the covariance (xx, xy, yy), in the units of
        // the slope in the local frame
        public LeadrBxDF(double meanX, double meanY, double covarianceXX, double covarianceXY, double covarianceYY,
                         SampledSpectrum eta, SampledSpectrum k)
        {
            this.meanX = meanX;
            this.meanY = meanY;
            this.xx = Math.Max(covarianceXX, MinimumVariance);
            this.yy = Math.Max(covarianceYY, MinimumVariance);
            // The covariance between the axes cannot be larger than the geometric mean of the variances
            double limit = 0.999 * Math.Sqrt(xx * yy);
            this.xy = Math.Max(-limit, Math.Min(limit, covarianceXY));
            this.eta = eta;
            this.k = k;
            this.determinant = xx * yy - xy * xy;
            this.l11 = Math.Sqrt(xx);
            this.l21 = xy / l11;
            this.l22 = Math.Sqrt(Math.Max(yy - l21 * l21, MinimumVariance * 1e-3));
        }

        public override BxDFFlags Flags()
        {
            return BxDFFlags.GlossyReflection;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (wo.z <= 0 || wi.z <= 0)
            {
                return default;
            }
            Vector3f wm = wi + wo;
            if (LengthSquared(wm) == 0)
            {
                return default;
            }
            wm = Normalize(wm);
            double d = D(wm);
            if (d <= 0)
            {
                return default;
            }
            double g2 = Masking(wo, wi);
            SampledSpectrum F = FrComplex(AbsDot(wo, wm), eta, k);
            return F * (Float)(d * g2 / (4 * wo.z * wi.z));
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode,
                                                           BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z <= 0)
            {
                return default;
            }
            Vector3f wm;
            if (!SampleVisibleNormal(wo, u, out wm))
            {
                return default;
            }
            Vector3f wi = Reflect(wo, wm);
            if (wi.z <= 0)
            {
                return default;
            }
            double woDotWm = Dot(wo, wm);
            if (woDotWm <= 0)
            {
                return default;
            }
            double d = D(wm);
            double g2 = Masking(wo, wi);
            Float pdf = (Float)(VisiblePdf(wo, wm) / (4 * woDotWm));
            if (!(pdf > 0))
            {
                return default;
            }
            SampledSpectrum F = FrComplex((Float)woDotWm, eta, k);
            SampledSpectrum value = F * (Float)(d * g2 / (4 * wo.z * wi.z));
            return new BSDFSample(value, wi, pdf, BxDFFlags.GlossyReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z <= 0 || wi.z <= 0)
            {
                return 0;
            }
            Vector3f wm = wo + wi;
            if (LengthSquared(wm) == 0)
            {
                return 0;
            }
            wm = Normalize(wm);
            double woDotWm = Dot(wo, wm);
            if (woDotWm <= 0)
            {
                return 0;
            }
            return (Float)(VisiblePdf(wo, wm) / (4 * woDotWm));
        }

        public override void Regularize()
        {
            // The roughness of 0.1 is the variance 0.005 of the slope
            xx = Math.Max(xx, RegularizedVariance);
            yy = Math.Max(yy, RegularizedVariance);
            determinant = xx * yy - xy * xy;
            l11 = Math.Sqrt(xx);
            l21 = xy / l11;
            l22 = Math.Sqrt(Math.Max(yy - l21 * l21, MinimumVariance * 1e-3));
        }

        public override string ToString()
        {
            return StringPrintf("[ LeadrBxDF mean: (%f, %f) covariance: (%f, %f, %f) eta: %s k: %s ]", (Float)meanX, (Float)meanY,
                                (Float)xx, (Float)xy, (Float)yy, eta, k);
        }

        // The density of the slopes: the Gaussian of the footprint
        public double SlopeDensity(double sx, double sy)
        {
            double dx = sx - meanX;
            double dy = sy - meanY;
            double q = (yy * dx * dx - 2 * xy * dx * dy + xx * dy * dy) / determinant;
            return Math.Exp(-0.5 * q) / (2 * Math.PI * Math.Sqrt(determinant));
        }

        // The density of the normals, per solid angle of the normal and per projected area of the macro surface: P(s) / cos^4
        public double D(Vector3f wm)
        {
            if (wm.z <= 0)
            {
                return 0;
            }
            double cos2 = (double)wm.z * wm.z;
            double sx = -(double)wm.x / wm.z;
            double sy = -(double)wm.y / wm.z;
            return SlopeDensity(sx, sy) / (cos2 * cos2);
        }

        // The area of the facets that face the direction, over the area of the macro surface: the mean of max(0, w.z - w.xy . s)
        // over the slopes s
        public double VisibleArea(Vector3f w)
        {
            double c = w.z - (w.x * meanX + w.y * meanY);
            double variance = w.x * (xx * w.x + xy * w.y) + w.y * (xy * w.x + yy * w.y);
            if (variance < 1e-18)
            {
                return Math.Max(0, c);
            }
            double sigma = Math.Sqrt(variance);
            return sigma * RampIntegral(c / sigma);
        }

        // The Smith masking of the direction: the share of the area that the mean surface shows that the facets show, G1 = 1 / (1 + Lambda),
        // with Lambda the area of the facets that turn from the direction over the area that the mean surface shows. The mean
        // surface is tilted by the mean of the slope, so it shows w.z - w.xy . mean of the macro surface (the paper's mesonormal): a
        // direction that the mean surface turns from is hidden.
        public double Masking(Vector3f w)
        {
            if (w.z <= 0)
            {
                return 0;
            }
            double c = w.z - (w.x * meanX + w.y * meanY);
            if (c <= 0)
            {
                return 0;
            }
            double area = VisibleArea(w);
            return area > 0 ? Math.Min(1, c / area) : 0;
        }

        // The masking and the shadowing of the pair of directions, height uncorrelated: 1 / (1 + Lambda_o + Lambda_i)
        public double Masking(Vector3f wo, Vector3f wi)
        {
            double go = Masking(wo);
            double gi = Masking(wi);
            double denominator = go + gi - go * gi;
            return denominator > 0 ? go * gi / denominator : 0;
        }

        // The visible normals: the density of the normals that face the direction, weighted by what the direction sees of them
        public double VisiblePdf(Vector3f wo, Vector3f wm)
        {
            double woDotWm = Dot(wo, wm);
            if (woDotWm <= 0)
            {
                return 0;
            }
            double area = VisibleArea(wo);
            return area > 0 ? woDotWm * D(wm) / area : 0;
        }

        // The slope s with the density max(0, w.z - w.xy . s) P(s) / (the area that the direction sees). The distance of the facets from the
        // grazing angle, w.z - w.xy . s, is along the one direction of the slopes that the direction sees, and a Gaussian
        // along it (weighted by the distance, so with a closed form integral that is inverted by bisection); the slope across
        // it is a Gaussian that does not depend on the distance.
        public bool SampleVisibleNormal(Vector3f wo, Point2f u, out Vector3f wm)
        {
            wm = default;
            // The Cholesky factor L of the covariance: s = mean + L z, z of the unit Gaussians
            double ax = l11 * wo.x + l21 * wo.y;
            double ay = l22 * wo.y;
            double length = Math.Sqrt(ax * ax + ay * ay);
            double z0, z1;
            if (length < 1e-12)
            {
                // The direction sees no slope: the slopes are the Gaussian of the footprint
                double radius = Math.Sqrt(-2 * Math.Log(Math.Max(1e-300, 1 - (double)u[0])));
                double angle = 2 * Math.PI * u[1];
                z0 = radius * Math.Cos(angle);
                z1 = radius * Math.Sin(angle);
            }
            else
            {
                double m = wo.x * meanX + wo.y * meanY;
                double chat = (wo.z - m) / length;
                double total = RampIntegral(chat);
                if (!(total > 1e-300))
                {
                    return false;
                }
                // The distance in the units of the length: G(X) = total * u0, with G the integral of x phi(x - chat) from 0
                double target = total * Math.Min(Math.Max((double)u[0], 1e-9), 1 - 1e-9);
                double low = 0;
                double high = Math.Max(chat, 0) + 12;
                for (int i = 0; i < 80; ++i)
                {
                    double mid = 0.5 * (low + high);
                    double value = Math.Exp(-0.5 * (mid - chat) * (mid - chat)) * -InverseSqrtTwoPi + InverseSqrtTwoPi * Math.Exp(-0.5 * chat * chat) +
                                   chat * (NormalCdf(mid - chat) - NormalCdf(-chat));
                    if (value < target)
                    {
                        low = mid;
                    }
                    else
                    {
                        high = mid;
                    }
                }
                double x = 0.5 * (low + high);
                double zeta = chat - x;
                double eta2 = Math.Sqrt(2) * ErfInv((Float)(2 * Math.Min(Math.Max((double)u[1], 1e-7), 1 - 1e-7) - 1));
                // z along the direction a / |a| and across it
                z0 = (ax * zeta - ay * eta2) / length;
                z1 = (ay * zeta + ax * eta2) / length;
            }
            double sx = meanX + l11 * z0;
            double sy = meanY + l21 * z0 + l22 * z1;
            Vector3f n = new Vector3f((Float)(-sx), (Float)(-sy), 1);
            wm = Normalize(n);
            return true;
        }

        // The integral of max(0, x + t) phi(t) dt over the unit Gaussian: phi(x) + x Phi(x)
        private static double RampIntegral(double x)
        {
            if (x < -6)
            {
                // The tail: the series of phi(x) (1/x^2 - 3/x^4 + 15/x^6), without the cancellation
                double x2 = x * x;
                return InverseSqrtTwoPi * Math.Exp(-0.5 * x2) * (1 / x2) * (1 - 3 / x2 + 15 / (x2 * x2));
            }
            return InverseSqrtTwoPi * Math.Exp(-0.5 * x * x) + x * NormalCdf(x);
        }

        private static double NormalCdf(double x)
        {
            return 0.5 * (1 + Erf(x / Math.Sqrt(2)));
        }

        // LeadrBxDF Private Members
        private const double MinimumVariance = 1e-6;
        private const double RegularizedVariance = 0.005;
        private const double InverseSqrtTwoPi = 0.3989422804014327;
        private double meanX, meanY;
        private double xx, xy, yy, determinant;
        private double l11, l21, l22;
        private SampledSpectrum eta, k;
    }

    // LeadrConductorMaterial Definition
    public sealed unsafe class LeadrConductorMaterial : Material
    {
        // LeadrConductorMaterial Public Methods
        public LeadrConductorMaterial(SpectrumTexture eta, SpectrumTexture k, SpectrumTexture reflectance, FloatTexture uRoughness,
                                      FloatTexture vRoughness, bool remapRoughness, Float heightScale, string heightMapName)
        {
            this.eta = eta;
            this.k = k;
            this.reflectance = reflectance;
            this.uRoughness = uRoughness;
            this.vRoughness = vRoughness;
            this.remapRoughness = remapRoughness;
            this.heightScale = heightScale;
            this.heightMapName = heightMapName;
        }

        // The pyramid of the gradients of the height map, set by Attach
        public LeanMap heights;

        public override FloatTexture GetDisplacement() { return null; }
        public override Image GetNormalMap() { return null; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                           ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { uRoughness, vRoughness }, new SpectrumTexture[] { eta, k, reflectance });
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                       ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            Float uRough = texEval.Apply(uRoughness, ctx), vRough = texEval.Apply(vRoughness, ctx);
            if (remapRoughness)
            {
                uRough = TrowbridgeReitzDistribution.RoughnessToAlpha(uRough);
                vRough = TrowbridgeReitzDistribution.RoughnessToAlpha(vRough);
            }
            SampledSpectrum etas, ks;
            if (eta != null)
            {
                etas = texEval.Apply(eta, ctx, lambda);
                ks = texEval.Apply(k, ctx, lambda);
            }
            else
            {
                // Avoid r==0 NaN case...
                SampledSpectrum r = pbrt.Clamp(texEval.Apply(reflectance, ctx, lambda), 0, .9999f);
                etas = new SampledSpectrum(1f);
                ks = 2 * pbrt.Sqrt(r) / pbrt.Sqrt(pbrt.ClampZero(new SampledSpectrum(1f) - r));
            }

            // The slopes of the footprint, from the height map, in the units of the surface: the change of the height over a
            // length is the change over the texture coordinate divided by the length of dpdu (and of dpdv)
            double meanX = 0, meanY = 0, covarianceXX = 0, covarianceXY = 0, covarianceYY = 0;
            if (heights != null)
            {
                LeanSample sample = heights.Lookup(ctx.uv, ctx.dudx, ctx.dudy, ctx.dvdx, ctx.dvdy);
                double lengthU = Math.Max(1e-12, pbrt.Length(ctx.dpdus));
                double lengthV = 1;
                double flipV = 1;
                if (ctx.si != null)
                {
                    lengthV = Math.Max(1e-12, pbrt.Length(ctx.si.shading.dpdv));
                    // The local frame has +y at the normal crossed with the tangent: dpdv may point the other way
                    Vector3f y = pbrt.Cross((Vector3f)ctx.ns, pbrt.Normalize(ctx.dpdus));
                    flipV = pbrt.Dot(y, ctx.si.shading.dpdv) < 0 ? -1 : 1;
                }
                else
                {
                    lengthV = lengthU;
                }
                double invU = 1 / lengthU;
                double invV = flipV / lengthV;
                meanX = sample.bx * invU;
                meanY = sample.by * invV;
                covarianceXX = sample.sxx * invU * invU;
                covarianceXY = sample.sxy * invU * invV;
                covarianceYY = sample.syy * invV * invV;
            }
            // The roughness of the material: the variance of the slope of a Beckmann distribution of the roughness alpha
            covarianceXX += 0.5 * uRough * uRough;
            covarianceYY += 0.5 * vRough * vRough;
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(new LeadrBxDF(meanX, meanY, covarianceXX, covarianceXY, covarianceYY, etas, ks)));
        }

        public override string ToString()
        {
            return StringPrintf("[ LeadrConductorMaterial heightMap: %s heightScale: %f eta: %s k: %s reflectance: %s uRoughness: %s " +
                                "vRoughness: %s remapRoughness: %s ]", heightMapName, heightScale, eta, k, reflectance, uRoughness,
                                vRoughness, remapRoughness);
        }

        public static LeadrConductorMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            SpectrumTexture eta = parameters.GetSpectrumTextureOrNull("eta", SpectrumType.Unbounded, alloc);
            SpectrumTexture k = parameters.GetSpectrumTextureOrNull("k", SpectrumType.Unbounded, alloc);
            SpectrumTexture reflectance = parameters.GetSpectrumTextureOrNull("reflectance", SpectrumType.Albedo, alloc);
            if (reflectance != null && (eta != null || k != null))
            {
                ErrorExit(loc, "For the leadrconductor material, both \"reflectance\" and \"eta\" and \"k\" can't be provided.");
            }
            if (reflectance == null)
            {
                if (eta == null)
                {
                    eta = new SpectrumConstantTexture(GetNamedSpectrum("metal-Cu-eta"));
                }
                if (k == null)
                {
                    k = new SpectrumConstantTexture(GetNamedSpectrum("metal-Cu-k"));
                }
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
            bool remapRoughness = parameters.GetOneBool("remaproughness", true);
            Float heightScale = parameters.GetOneFloat("heightscale", 1f);
            string heightMapName = parameters.GetOneString("heightmap", "");
            if (heightMapName.Length == 0)
            {
                ErrorExit(loc, "The leadrconductor material needs a \"string heightmap\".");
            }
            return new LeadrConductorMaterial(eta, k, reflectance, uRoughness, vRoughness, remapRoughness, heightScale, heightMapName);
        }

        // The pyramid of the height map of the material (the file is read relative to the scene)
        public static void Attach(Material material, System.Func<string, string> resolveFilename, FileLoc loc)
        {
            LeadrConductorMaterial leadr = material as LeadrConductorMaterial;
            if (leadr == null)
            {
                return;
            }
            string fn = resolveFilename(leadr.heightMapName);
            Image image = LoadHeightMap(fn, loc);
            leadr.heights = LeanMap.FromHeights(image, leadr.heightScale);
        }

        // The first channel of an image: the height
        private static Image LoadHeightMap(string fn, FileLoc loc)
        {
            ImageAndMetadata im = Image.Read(fn, new Allocator(), ColorEncoding.Linear);
            ImageChannelDesc desc = im.image.GetChannelDesc(new string[] { "Y" });
            if (!desc)
            {
                desc = im.image.GetChannelDesc(new string[] { "R" });
            }
            if (!desc)
            {
                ErrorExit(loc, StringPrintf("%s: the height map needs a Y or an R channel", fn));
            }
            return im.image.SelectChannels(desc);
        }

        // LeadrConductorMaterial Private Members
        private SpectrumTexture eta, k, reflectance;
        private FloatTexture uRoughness, vRoughness;
        private bool remapRoughness;
        private Float heightScale;
        private string heightMapName;
    }
}

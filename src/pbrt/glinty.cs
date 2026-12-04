// (not in pbrt-v4) glinty.cs
//
// Glinty microfacet distributions: Kemppinen, Paulin, Thonat, Thiery, Lehtinen, Boubekeur, "Evaluating and Sampling Glinty NDFs in
// Constant Time", ACM Trans. Graph. 44(6), 2025 (SIGGRAPH Asia), with the fragment shader that accompanies the paper
// (https://www.shadertoy.com/view/tcdGDl), see docs/glinty.md.
//
// The facets of a surface are the points of a 4D point process: a position in the texture (u, v) and a position in the
// disk UOmega that the map T of the smooth distribution (the Trowbridge-Reitz or the Beckmann one) takes to the normal.
// The points are the jittered cells of an implicit grid, found from the cell and a hash, so there is nothing to store. The
// grid is chosen by the footprint of the pixel on the texture: from afar the facets in the footprint are many and only the
// facets near the half vector in angle count, and a closed-form term stands for the others; from close by there are a few
// facets and the footprint covers a few cells in space. Every facet is a Gaussian lobe on the disk, the pixel filter is
// a Gaussian on the texture, and two levels of the grid are mixed by a Russian roulette per facet.
//
// Here it is a MicrofacetDistribution (GlintyDistribution) that any microfacet BxDF of the renderer takes, so the glints
// go with a conductor, the films on it, a dielectric (a glinty transmission) and the multiple scattering. Where the paper
// has no importance sampling that can be written as a density (its reservoir of Algorithm 2 estimates it), the sampling
// here is a mixture whose density is exact: the visible normals of the smooth distribution, and the facets of the
// footprint (the cells of the grid that the lobes are cut to, so that the density at a normal is a sum over a few lobes).
// A mixture of exact densities is unbiased, which the reservoir is only in the mean.
//
// Reciprocity: D depends on the half vector and the position only, and the masking is the Smith one of the smooth
// distribution, so f(wo, wi) = f(wi, wo) as for any microfacet BxDF.
// Energy: as in the paper (its Fig. 15) the glinty distribution is not normalised at every point: its mean over the
// facets of a footprint is the smooth distribution, and the lobes lose mass at the border of the disk. The tests measure it.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // (not in pbrt-v4) How much of the loss of the glinty distribution (its mean over the surface is below the smooth one) is corrected
    public enum GlintConservation
    {
        // The estimator of the paper
        None,
        // The explicit sum is divided by the mass of the pixel filter in the cells that it visits
        Spatial,
        // And the facets are of the unit square: the sum of a level is divided by the mass of the lobe in the square, and the
        // angular compensation is of the cells that are visited (ECGlint)
        Full
    }

    // GlintParams Definition
    // The parameters of a material that is glinty: "float glintdensity" (the facets per unit of the uv square, the N of the paper;
    // 0 or none: not glinty), "float glintroughness" (the microroughness alpha* of one facet: small values glitter, larger ones are
    // stable), "float glintanisotropy" (the log2 of the stretch of the facets along u against v; 0), "float glintfilter" (the size of
    // the pixel filter on the surface; 0.7), "float glintsampling" (the share of the normals drawn from the facets; 0.5).
    public sealed class GlintParams
    {
        public Float density = 800000;
        public Float microRoughness = 0.01f;
        public Float anisotropy = 0;
        public Float filterSize = 0.7f;
        public Float samplingShare = 0.5f;
        public GlintConservation conservation = GlintConservation.None;

        // null if the material is not glinty
        public static GlintParams Create(ParameterDictionary parameters)
        {
            Float density = parameters.GetOneFloat("glintdensity", 0);
            GlintParams p = new GlintParams();
            p.microRoughness = parameters.GetOneFloat("glintroughness", 0.01f);
            p.anisotropy = parameters.GetOneFloat("glintanisotropy", 0);
            p.filterSize = parameters.GetOneFloat("glintfilter", 0.7f);
            p.samplingShare = Clamp(parameters.GetOneFloat("glintsampling", 0.5f), 0, 1);
            p.conservation = parameters.GetOneBool("glintconserve", false) ? GlintConservation.Full : GlintConservation.None;
            if (!(density > 0))
            {
                return null;
            }
            p.density = density;
            return p;
        }

        // The distribution of the material, glinty at the point of the context; the distribution itself if the material is not
        // glinty, or its base is not one of the Trowbridge-Reitz and Beckmann distributions
        public static MicrofacetDistribution Apply(MicrofacetDistribution baseDistribution, GlintParams glint, MaterialEvalContext ctx)
        {
            if (glint == null || ctx.si == null || baseDistribution.EffectivelySmooth())
            {
                return baseDistribution;
            }
            bool beckmann = baseDistribution is BeckmannDistribution;
            if (!beckmann && !(baseDistribution is TrowbridgeReitzDistribution))
            {
                return baseDistribution;
            }
            return new GlintyDistribution(baseDistribution, beckmann, glint, ctx.uv[0], ctx.uv[1], ctx.dudx, ctx.dudy, ctx.dvdx, ctx.dvdy);
        }
    }

    public abstract unsafe partial class Material
    {
        // (not in pbrt-v4) The glints of the material, null without
        public GlintParams glint = null;
    }

    // GlintyDistribution Definition
    public sealed unsafe class GlintyDistribution : MicrofacetDistribution
    {
        // GlintyDistribution Public Methods
        public GlintyDistribution(MicrofacetDistribution baseDistribution, bool beckmann, GlintParams parameters, Float u, Float v,
                                  Float dudx, Float dudy, Float dvdx, Float dvdy)
        {
            this.baseDistribution = baseDistribution;
            this.beckmann = beckmann;
            this.microRoughness = parameters.microRoughness;
            this.samplingShare = parameters.samplingShare;
            this.conservation = parameters.conservation;
            alphaX = baseDistribution.AlphaX();
            alphaY = baseDistribution.AlphaY();
            double stretch = Math.Pow(2, parameters.anisotropy);
            stretchX = stretch;
            stretchY = 1 / stretch;
            double n = parameters.density;
            resolution = Math.Sqrt(n);
            invDensity = 1 / n;

            // The spatial position and the footprint, stretched by A
            spatialX = stretchX * u;
            spatialY = stretchY * v;
            // J = [[dudx, dudy], [dvdx, dvdy]] (the columns are the changes along the screen axes), made an ellipse (Heckbert)
            double j00 = dudx, j10 = dvdx, j01 = dudy, j11 = dvdy;
            Ellipsoid(ref j00, ref j10, ref j01, ref j11);
            j00 *= stretchX;
            j01 *= stretchX;
            j10 *= stretchY;
            j11 *= stretchY;
            double f = parameters.filterSize;
            // The covariance of the filter on the surface, (f J)(f J)^T
            double s00 = f * f * (j00 * j00 + j01 * j01);
            double s01 = f * f * (j00 * j10 + j01 * j11);
            double s11 = f * f * (j10 * j10 + j11 * j11);
            // A footprint of no size (a ray without differentials) is a pixel of a very small size
            double floor = 1e-12;
            s00 += floor;
            s11 += floor;
            double det = s00 * s11 - s01 * s01;
            spatialCovXX = s00;
            spatialCovXY = s01;
            spatialCovYY = s11;
            spatialDet = det;
            spatialInvXX = s11 / det;
            spatialInvXY = -s01 / det;
            spatialInvYY = s00 / det;

            // The level of the grid
            double c0 = resolution * Math.Sqrt(j00 * j00 + j10 * j10);
            double c1 = resolution * Math.Sqrt(j01 * j01 + j11 * j11);
            double lambda = Math.Log2(Math.Max(Math.Max(c0, c1) * f, 1e-30)) + Math.Pow(2, f);
            lambda = Math.Min(Math.Max(lambda, 0), 24);
            int lowLevel = (int)Math.Floor(lambda);
            for (int m = 0; m < 2; ++m)
            {
                int level = lowLevel + m;
                double weight = 1 - Math.Abs(lambda - level);
                if (weight <= 0)
                {
                    continue;
                }
                GlintLevel entry = new GlintLevel();
                entry.level = level;
                entry.weight = weight;
                entry.angularResolution = Math.Pow(2, level);
                entry.spatialResolution = resolution * Math.Pow(2, -level);
                entry.baseCellX = Math.Floor(spatialX * entry.spatialResolution + 0.5);
                entry.baseCellY = Math.Floor(spatialY * entry.spatialResolution + 0.5);
                if (conservation != GlintConservation.None)
                {
                    // The mass of the filter in the 2 x 2 cells that the explicit sum visits
                    double inverseResolution = 1 / entry.spatialResolution;
                    entry.spatialCaptured = FilterMass((entry.baseCellX - 1) * inverseResolution, (entry.baseCellX + 1) * inverseResolution,
                                                       (entry.baseCellY - 1) * inverseResolution, (entry.baseCellY + 1) * inverseResolution);
                    entry.spatialCaptured = Math.Max(entry.spatialCaptured, 1e-6);
                }
                levels.Add(entry);
            }
        }

        // The density of the normals: the smooth one times the density of the facets (Algorithm 1, the glint response of the
        // footprint at the half vector)
        public override Float D(Vector3f wm)
        {
            if (!(wm.z > 0))
            {
                return 0;
            }
            Float smooth = baseDistribution.D(wm);
            if (!(smooth > 0))
            {
                return 0;
            }
            double xa, ya;
            ToDisk(wm, out xa, out ya);
            // d is the factor of the paper's Jacobian of the map, pi D of the smooth distribution
            double d = Math.PI * smooth;
            double varianceX = d * microRoughness * microRoughness / stretchX;
            double varianceY = d * microRoughness * microRoughness / stretchY;
            double inverseX = 1 / varianceX, inverseY = 1 / varianceY;
            double normalisation = 1 / (2 * Math.PI * Math.Sqrt(varianceX * varianceY));

            double filter = 0;
            double sigmaAngularX = Math.Sqrt(varianceX), sigmaAngularY = Math.Sqrt(varianceY);
            for (int li = 0; li < levels.Count; ++li)
            {
                GlintLevel level = levels[li];
                double resA = level.angularResolution;
                double resS = level.spatialResolution;
                // The 2 x 2 cells of the angular grid nearest to the half vector (one cell if the grid has one)
                double baseAX = Math.Min(Math.Max(Math.Floor(xa * resA + 0.5), 1), resA - 1);
                double baseAY = Math.Min(Math.Max(Math.Floor(ya * resA + 0.5), 1), resA - 1);
                int angularCells = resA >= 2 ? 2 : 1;
                double levelSum = 0;
                for (int jy = 0; jy < angularCells; ++jy)
                {
                    for (int jx = 0; jx < angularCells; ++jx)
                    {
                        long cax = resA >= 2 ? (long)baseAX - 1 + jx : 0;
                        long cay = resA >= 2 ? (long)baseAY - 1 + jy : 0;
                        for (int sy = 0; sy < 2; ++sy)
                        {
                            for (int sx = 0; sx < 2; ++sx)
                            {
                                long csx = (long)level.baseCellX - 1 + sx;
                                long csy = (long)level.baseCellY - 1 + sy;
                                double rsx, rsy, rax, ray, r, unused;
                                Facet(csx, csy, cax, cay, level.level, out rsx, out rsy, out rax, out ray, out r, out unused);
                                double roulette = SmoothStep(Math.Max(0, r - 0.1), Math.Min(1, r + 0.1), level.weight);
                                if (roulette <= 0)
                                {
                                    continue;
                                }
                                double gsx = (csx + rsx) / resS, gsy = (csy + rsy) / resS;
                                double gax = (cax + rax) / resA, gay = (cay + ray) / resA;
                                double dax = xa - gax, day = ya - gay;
                                double angular = normalisation * Math.Exp(-0.5 * (dax * dax * inverseX + day * day * inverseY));
                                double dsx = spatialX - gsx, dsy = spatialY - gsy;
                                double quadratic = dsx * dsx * spatialInvXX + 2 * dsx * dsy * spatialInvXY + dsy * dsy * spatialInvYY;
                                double spatial = Math.Exp(-0.5 * quadratic) / (Math.Sqrt(spatialDet) * 2 * Math.PI);
                                levelSum += roulette * angular * spatial * invDensity;
                            }
                        }
                    }
                }
                if (conservation == GlintConservation.None)
                {
                    filter += levelSum + level.weight * Compensation(xa, ya, sigmaAngularX, sigmaAngularY, resA);
                    continue;
                }
                // The mean of the explicit sum over the jitters of the facets is the mass of the filter in the cells that it visits
                // times the mass of the lobe in the angular cells that it visits: the first is divided out
                levelSum /= level.spatialCaptured;
                if (conservation == GlintConservation.Spatial)
                {
                    filter += levelSum + level.weight * Compensation(xa, ya, sigmaAngularX, sigmaAngularY, resA);
                    continue;
                }
                // The angular cells that are visited (the base cell is the clamped one), and the lobe in the unit square
                double contain = Interval(xa, sigmaAngularX, 0, 1) * Interval(ya, sigmaAngularY, 0, 1);
                double explicitMass = 1;
                if (resA >= 2)
                {
                    explicitMass = Interval(xa, sigmaAngularX, (baseAX - 1) / resA, (baseAX + 1) / resA) *
                                   Interval(ya, sigmaAngularY, (baseAY - 1) / resA, (baseAY + 1) / resA);
                }
                else
                {
                    explicitMass = contain;
                }
                // The facets are of the unit square: what the lobe has outside of it is not a loss of the surface
                filter += (levelSum + level.weight * Math.Max(0, contain - explicitMass)) / Math.Max(contain, 1e-6);
            }
            return (Float)(filter * smooth);
        }

        public override Float Lambda(Vector3f w) { return baseDistribution.Lambda(w); }
        public override Float Sigma(Vector3f w) { return baseDistribution.Sigma(w); }
        public override Vector3f Sample_wm_SingleSided(Vector3f w, Point2f u) { return baseDistribution.Sample_wm_SingleSided(w, u); }
        public override bool EffectivelySmooth() { return baseDistribution.EffectivelySmooth(); }
        public override void Regularize() { baseDistribution.Regularize(); }
        public override Float AlphaX() { return baseDistribution.AlphaX(); }
        public override Float AlphaY() { return baseDistribution.AlphaY(); }
        public override double UnitSlopeCdf(double x) { return baseDistribution.UnitSlopeCdf(x); }
        public override double UnitSlopeDensity(double x) { return baseDistribution.UnitSlopeDensity(x); }
        public override double UnitSlopeMoment(double x) { return baseDistribution.UnitSlopeMoment(x); }
        public override double SampleUnitSlopeAcross(double x, double u) { return baseDistribution.SampleUnitSlopeAcross(x, u); }

        // The smooth distribution, which the masking and the sampling of the visible normals of the facets fall back on
        public MicrofacetDistribution Base() { return baseDistribution; }

        // A normal: from the facets of the footprint (the share of the glint sampling), else a visible normal of the smooth
        // distribution
        public override Vector3f Sample_wm(Vector3f w, Point2f u)
        {
            if (w.z < 0)
            {
                w = -w;
            }
            EnsureSampler();
            if (!(sampler.total > 0))
            {
                return baseDistribution.Sample_wm_SingleSided(w, u);
            }
            if (u[0] < sampler.share)
            {
                Float remainder = u[0] / sampler.share;
                Vector3f wm = sampler.Sample(this, remainder, u[1]);
                return wm;
            }
            return baseDistribution.Sample_wm_SingleSided(w, new Point2f((u[0] - sampler.share) / (1 - sampler.share), u[1]));
        }

        // The density of Sample_wm (per solid angle of the normal)
        public override Float PDF(Vector3f w, Vector3f wm)
        {
            if (w.z < 0)
            {
                w = -w;
            }
            EnsureSampler();
            Float smooth = baseDistribution.D(w, wm);
            if (!(sampler.total > 0))
            {
                return smooth;
            }
            return (1 - sampler.share) * smooth + sampler.share * sampler.Pdf(this, wm);
        }

        public override string ToString()
        {
            return StringPrintf("[ GlintyDistribution base: %s microRoughness: %f levels: %d ]", baseDistribution, (Float)microRoughness, levels.Count);
        }

        // GlintyDistribution Private Methods
        private sealed class GlintLevel
        {
            public int level;
            public double weight;
            public double angularResolution;
            public double spatialResolution;
            public double baseCellX, baseCellY;
            public double spatialCaptured = 1;
        }

        // The point of the cell (the spatial cell, the angular cell) at a level: the two jitters, a number for the roulette
        private static void Facet(long csx, long csy, long cax, long cay, int level, out double rsx, out double rsy, out double rax,
                                  out double ray, out double roulette, out double spare)
        {
            ulong h = 0x9E3779B97F4A7C15UL;
            h = Mix(h ^ (ulong)csx);
            h = Mix(h ^ ((ulong)csy * 0xC2B2AE3D27D4EB4FUL));
            h = Mix(h ^ ((ulong)cax * 0x165667B19E3779F9UL));
            h = Mix(h ^ ((ulong)cay * 0x27D4EB2F165667C5UL));
            h = Mix(h ^ ((ulong)level * 0x9E3779B97F4A7C15UL));
            ulong h1 = Mix(h + 1), h2 = Mix(h + 2), h3 = Mix(h + 3), h4 = Mix(h + 4), h5 = Mix(h + 5);
            rsx = Unit(h1);
            rsy = Unit(h2);
            rax = Unit(h3);
            ray = Unit(h4);
            roulette = Unit(h5);
            spare = 0;
        }

        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        // [0, 1)
        private static double Unit(ulong h)
        {
            return (h >> 11) * (1.0 / 9007199254740992.0);
        }

        private static double SmoothStep(double edge0, double edge1, double x)
        {
            double t = Math.Min(Math.Max((x - edge0) / (edge1 - edge0), 0), 1);
            return t * t * (3 - 2 * t);
        }

        private static double NormalCdf(double x)
        {
            return 0.5 * (1 + Erf(x / Math.Sqrt(2)));
        }

        // The mass of a Gaussian of the centre c and the deviation sigma between two limits
        private static double Interval(double centre, double sigma, double low, double high)
        {
            return NormalCdf((high - centre) / sigma) - NormalCdf((low - centre) / sigma);
        }

        // The mass of the pixel filter (the Gaussian of the covariance of the footprint, at the spatial position) in a box of the
        // spatial coordinates: the integral over x of the density of x times the mass of y given x, by the Gauss-Legendre rule
        private double FilterMass(double x0, double x1, double y0, double y1)
        {
            double sigmaX = Math.Sqrt(spatialCovXX);
            double slope = spatialCovXY / spatialCovXX;
            double conditionalSigma = Math.Sqrt(Math.Max(spatialDet / spatialCovXX, 1e-300));
            double zLow = Math.Max((x0 - spatialX) / sigmaX, -8), zHigh = Math.Min((x1 - spatialX) / sigmaX, 8);
            if (!(zHigh > zLow))
            {
                return 0;
            }
            // 5-point Gauss-Legendre rule on pieces of at most two standard deviations
            double[] nodes = { -0.9061798459386640, -0.5384693101056831, 0, 0.5384693101056831, 0.9061798459386640 };
            double[] weights = { 0.2369268850561891, 0.4786286704993665, 0.5688888888888889, 0.4786286704993665, 0.2369268850561891 };
            int pieces = Math.Max(1, (int)Math.Ceiling((zHigh - zLow) / 2));
            double width = (zHigh - zLow) / pieces;
            double total = 0;
            for (int p = 0; p < pieces; ++p)
            {
                double centre = zLow + (p + 0.5) * width;
                for (int k = 0; k < 5; ++k)
                {
                    double z = centre + 0.5 * width * nodes[k];
                    double density = Math.Exp(-0.5 * z * z) / Math.Sqrt(2 * Math.PI);
                    double meanY = spatialY + slope * sigmaX * z;
                    double massY = NormalCdf((y1 - meanY) / conditionalSigma) - NormalCdf((y0 - meanY) / conditionalSigma);
                    total += 0.5 * width * weights[k] * density * massY;
                }
            }
            return total;
        }

        // The facets that the explicit sum does not take, in the angular direction: the mass of the lobe of x over the unit
        // square (the whole of the facets), less the mass over the 2 x 2 cells that the sum takes (Eq. 10 of the paper)
        private static double Compensation(double xa, double ya, double sigmaX, double sigmaY, double resA)
        {
            double containing = Interval(xa, sigmaX, 0, 1) * Interval(ya, sigmaY, 0, 1);
            double cx = Math.Floor(xa * resA + 0.5) / resA, cy = Math.Floor(ya * resA + 0.5) / resA;
            double explicitly = Interval(xa, sigmaX, Math.Max(0, cx - 1 / resA), Math.Min(1, cx + 1 / resA)) *
                                Interval(ya, sigmaY, Math.Max(0, cy - 1 / resA), Math.Min(1, cy + 1 / resA));
            return containing - explicitly;
        }

        // The footprint as an ellipse: the Jacobian of the ellipse of the same shape whose axes are the ones that the
        // pixel is stretched along (the ellipsoid of Heckbert's filter)
        private static void Ellipsoid(ref double j00, ref double j10, ref double j01, ref double j11)
        {
            double determinant = j00 * j11 - j01 * j10;
            double minimum = 1e-7;
            if (!(Math.Abs(determinant) > 1e-30) || double.IsNaN(determinant))
            {
                double size = Math.Max(Math.Max(Math.Abs(j00), Math.Abs(j01)), Math.Max(Math.Abs(j10), Math.Abs(j11)));
                size = Math.Max(size, minimum);
                j00 = size;
                j10 = 0;
                j01 = 0;
                j11 = size;
                return;
            }
            // inv_quadratic of the transpose: with the columns of the transpose (j00, j01) and (j10, j11) the columns of M
            double m0x = j00, m0y = j01, m1x = j10, m1y = j11;
            double d = m0x * m1y - m1x * m0y;
            double ax = m0x / d, ay = m0y / d, bx = m1x / d, by = m1y / d;
            double qa = ax * ax + ay * ay;
            double qb = -(ax * bx + ay * by);
            double qc = bx * bx + by * by;
            // Q = [[qc, qb], [qb, qa]] (columns (qc, qb) and (qb, qa))
            double q00 = qc, q01 = qb, q10 = qb, q11 = qa;
            double tr = 0.5 * (q00 + q11);
            double disc = Math.Sqrt(Math.Max(0, tr * tr - (q00 * q11 - q01 * q10)));
            double l1 = tr - disc, l2 = tr + disc;
            if (!(l1 > 1e-30) || !(l2 > 1e-30))
            {
                double size = Math.Max(Math.Max(Math.Abs(j00), Math.Abs(j01)), Math.Max(Math.Abs(j10), Math.Abs(j11)));
                size = Math.Max(size, minimum);
                j00 = size;
                j10 = 0;
                j01 = 0;
                j11 = size;
                return;
            }
            double v1x = l1 - q11, v1y = q01;
            double v2x = q10, v2y = l2 - q00;
            double n1 = 1 / Math.Sqrt(l1), n2 = 1 / Math.Sqrt(l2);
            double len1 = Math.Sqrt(v1x * v1x + v1y * v1y), len2 = Math.Sqrt(v2x * v2x + v2y * v2y);
            if (!(len1 > 0) || !(len2 > 0))
            {
                return;
            }
            // mat2(normalize(v1) * n.x, normalize(v2) * n.y): the columns
            double c0x = v1x / len1 * n1, c0y = v1y / len1 * n1;
            double c1x = v2x / len2 * n2, c1y = v2y / len2 * n2;
            j00 = c0x;
            j10 = c0y;
            j01 = c1x;
            j11 = c1y;
        }

        // The normal to the point of the disk [0, 1]^2 that the map T of the smooth distribution gives it (the disk of radius 1/2)
        private void ToDisk(Vector3f h, out double x, out double y)
        {
            if (beckmann)
            {
                double sx = h.x / (alphaX * h.z), sy = h.y / (alphaY * h.z);
                double r2 = sx * sx + sy * sy;
                double radius = Math.Sqrt(r2);
                double disk = Math.Sqrt(Math.Max(0, 1 - Math.Exp(-r2)));
                double scale = radius > 1e-12 ? disk / radius : 0;
                x = 0.5 * sx * scale + 0.5;
                y = 0.5 * sy * scale + 0.5;
                return;
            }
            double hx = h.x / alphaX, hy = h.y / alphaY, hz = h.z;
            double length = Math.Sqrt(hx * hx + hy * hy + hz * hz);
            double nz = hz / length;
            double lambert = 1 / Math.Sqrt(1 + nz);
            x = 0.5 * (hx / length) * lambert + 0.5;
            y = 0.5 * (hy / length) * lambert + 0.5;
        }

        // The inverse of ToDisk, for a point inside the disk
        private bool FromDisk(double x, double y, out Vector3f h)
        {
            h = new Vector3f(0, 0, 1);
            double vx = 2 * (x - 0.5), vy = 2 * (y - 0.5);
            double r2 = vx * vx + vy * vy;
            if (!(r2 < 1))
            {
                return false;
            }
            if (beckmann)
            {
                double radius = Math.Sqrt(-Math.Log(Math.Max(1 - r2, 1e-300)));
                double disk = Math.Sqrt(r2);
                double scale = disk > 1e-12 ? radius / disk : 0;
                double sx = alphaX * vx * scale, sy = alphaY * vy * scale;
                h = Normalize(new Vector3f((Float)sx, (Float)sy, 1));
                return true;
            }
            double nz = 1 - r2;
            double nxy = Math.Sqrt(2 - r2);
            double hx = alphaX * vx * nxy, hy = alphaY * vy * nxy;
            h = Normalize(new Vector3f((Float)hx, (Float)hy, (Float)nz));
            return true;
        }

        // The area of the disk per solid angle of the normal at the normal: dx / d(omega)
        private double DiskPerSolidAngle(Vector3f h)
        {
            if (beckmann)
            {
                double sx = h.x / (alphaX * h.z), sy = h.y / (alphaY * h.z);
                return Math.Exp(-(sx * sx + sy * sy)) / (4 * alphaX * alphaY * (double)h.z * h.z * h.z);
            }
            double hx = h.x / alphaX, hy = h.y / alphaY, hz = h.z;
            double length = Math.Sqrt(hx * hx + hy * hy + hz * hz);
            return 1 / (alphaX * alphaY) / (8 * length * length * length);
        }

        private void EnsureSampler()
        {
            if (sampler == null)
            {
                sampler = new GlintSampler(this, samplingShare);
            }
        }

        // The facets of the footprint that the sampling draws from. The lobe of a facet is cut to the cell of the angular grid
        // that holds its point, which is inside the disk, so that the density at a point of the disk is a sum over the lobes of
        // the cell of the point (the 2 x 2 spatial cells of a level), exact and cheap. The levels are the ones of the footprint,
        // from the grids of at most MaxSamplerLevel (a finer angular grid has facets that are dense enough for the smooth
        // distribution to be as good, and costs four to the level).
        private sealed class GlintSampler
        {
            public double total;
            public Float share;

            public GlintSampler(GlintyDistribution owner, Float requestedShare)
            {
                share = 0;
                total = 0;
                List<double> cumulative = new List<double>();
                for (int li = 0; li < owner.levels.Count; ++li)
                {
                    GlintLevel level = owner.levels[li];
                    if (level.level > MaxSamplerLevel)
                    {
                        levelOffsets.Add(-1);
                        continue;
                    }
                    int cells = 1 << level.level;
                    levelOffsets.Add(lobes.Count);
                    double resA = level.angularResolution;
                    double resS = level.spatialResolution;
                    for (int sy = 0; sy < 2; ++sy)
                    {
                        for (int sx = 0; sx < 2; ++sx)
                        {
                            long csx = (long)level.baseCellX - 1 + sx;
                            long csy = (long)level.baseCellY - 1 + sy;
                            for (int cy = 0; cy < cells; ++cy)
                            {
                                for (int cx = 0; cx < cells; ++cx)
                                {
                                    Lobe lobe = new Lobe();
                                    lobe.level = li;
                                    lobe.cx = cx;
                                    lobe.cy = cy;
                                    // The cell must be inside the disk
                                    double x0 = cx / resA, x1 = (cx + 1) / resA, y0 = cy / resA, y1 = (cy + 1) / resA;
                                    bool inside = Corner(x0, y0) && Corner(x1, y0) && Corner(x0, y1) && Corner(x1, y1);
                                    double rsx, rsy, rax, ray, r, unused;
                                    Facet(csx, csy, cx, cy, level.level, out rsx, out rsy, out rax, out ray, out r, out unused);
                                    double roulette = SmoothStep(Math.Max(0, r - 0.1), Math.Min(1, r + 0.1), level.weight);
                                    if (inside && roulette > 0)
                                    {
                                        double gsx = (csx + rsx) / resS, gsy = (csy + rsy) / resS;
                                        double dsx = owner.spatialX - gsx, dsy = owner.spatialY - gsy;
                                        double quadratic = dsx * dsx * owner.spatialInvXX + 2 * dsx * dsy * owner.spatialInvXY + dsy * dsy * owner.spatialInvYY;
                                        double spatial = roulette * Math.Exp(-0.5 * quadratic) / (Math.Sqrt(owner.spatialDet) * 2 * Math.PI);
                                        double gax = (cx + rax) / resA, gay = (cy + ray) / resA;
                                        Vector3f centre;
                                        if (spatial > 1e-300 && owner.FromDisk(gax, gay, out centre))
                                        {
                                            double d = Math.PI * owner.baseDistribution.D(centre);
                                            double sigmaX = owner.microRoughness * Math.Sqrt(d / owner.stretchX);
                                            double sigmaY = owner.microRoughness * Math.Sqrt(d / owner.stretchY);
                                            if (sigmaX > 1e-12 && sigmaY > 1e-12)
                                            {
                                                lobe.gx = gax;
                                                lobe.gy = gay;
                                                lobe.sigmaX = sigmaX;
                                                lobe.sigmaY = sigmaY;
                                                lobe.spatial = spatial;
                                                lobe.x0 = x0;
                                                lobe.x1 = x1;
                                                lobe.y0 = y0;
                                                lobe.y1 = y1;
                                                lobe.massX = Interval(gax, sigmaX, x0, x1);
                                                lobe.massY = Interval(gay, sigmaY, y0, y1);
                                                lobe.weight = spatial * lobe.massX * lobe.massY;
                                            }
                                        }
                                    }
                                    lobes.Add(lobe);
                                    total += lobe.weight;
                                    cumulative.Add(total);
                                }
                            }
                        }
                    }
                }
                cumulativeWeights = cumulative.ToArray();
                if (total > 0)
                {
                    share = requestedShare;
                }
            }

            // A normal from the facets: remainder picks the lobe, u the position in it
            public Vector3f Sample(GlintyDistribution owner, Float remainder, Float v)
            {
                double target = remainder * total;
                int lo = 0, hi = cumulativeWeights.Length - 1;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (cumulativeWeights[mid] < target)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid;
                    }
                }
                Lobe lobe = lobes[lo];
                // The lobes of weight zero are never picked, unless the target is exactly at the end
                double before = lo > 0 ? cumulativeWeights[lo - 1] : 0;
                double within = lobe.weight > 0 ? (target - before) / lobe.weight : 0.5;
                within = Math.Min(Math.Max(within, 1e-9), 1 - 1e-9);
                double x = TruncatedNormal(lobe.gx, lobe.sigmaX, lobe.x0, lobe.x1, within);
                double y = TruncatedNormal(lobe.gy, lobe.sigmaY, lobe.y0, lobe.y1, Math.Min(Math.Max((double)v, 1e-9), 1 - 1e-9));
                Vector3f h;
                if (!owner.FromDisk(x, y, out h))
                {
                    return new Vector3f(0, 0, 1);
                }
                return h;
            }

            // The density of Sample per solid angle of the normal
            public Float Pdf(GlintyDistribution owner, Vector3f wm)
            {
                if (!(wm.z > 0) || !(total > 0))
                {
                    return 0;
                }
                double xa, ya;
                owner.ToDisk(wm, out xa, out ya);
                double sum = 0;
                for (int li = 0; li < owner.levels.Count; ++li)
                {
                    if (levelOffsets[li] < 0)
                    {
                        continue;
                    }
                    GlintLevel level = owner.levels[li];
                    int cells = 1 << level.level;
                    int cx = (int)Math.Floor(xa * cells), cy = (int)Math.Floor(ya * cells);
                    if (cx < 0 || cy < 0 || cx >= cells || cy >= cells)
                    {
                        continue;
                    }
                    for (int s = 0; s < 4; ++s)
                    {
                        Lobe lobe = lobes[levelOffsets[li] + s * cells * cells + cy * cells + cx];
                        if (!(lobe.weight > 0))
                        {
                            continue;
                        }
                        double dx = (xa - lobe.gx) / lobe.sigmaX, dy = (ya - lobe.gy) / lobe.sigmaY;
                        sum += lobe.spatial * Math.Exp(-0.5 * (dx * dx + dy * dy)) / (2 * Math.PI * lobe.sigmaX * lobe.sigmaY);
                    }
                }
                double density = sum / total;
                return (Float)(density * owner.DiskPerSolidAngle(wm));
            }

            private static bool Corner(double x, double y)
            {
                double dx = x - 0.5, dy = y - 0.5;
                return dx * dx + dy * dy <= 0.25 - 1e-12;
            }

            private sealed class Lobe
            {
                public int level, cx, cy;
                public double gx, gy, sigmaX, sigmaY, spatial;
                public double x0, x1, y0, y1;
                public double massX, massY;
                public double weight;
            }

            private const int MaxSamplerLevel = 3;
            private readonly List<Lobe> lobes = new List<Lobe>();
            private readonly List<int> levelOffsets = new List<int>();
            private double[] cumulativeWeights;
        }

        // The Gaussian cut to [low, high], at the cumulative probability u
        private static double TruncatedNormal(double centre, double sigma, double low, double high, double u)
        {
            double a = NormalCdf((low - centre) / sigma);
            double b = NormalCdf((high - centre) / sigma);
            double p = a + u * (b - a);
            double x = centre + sigma * NormalQuantile(p);
            return Math.Min(Math.Max(x, low), high);
        }

        // The quantile function of the standard normal distribution (Acklam), with a step of Halley's method
        private static double NormalQuantile(double p)
        {
            p = Math.Min(Math.Max(p, 1e-300), 1 - 1e-16);
            double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
            double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
            double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
            double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
            double x;
            if (p < 0.02425)
            {
                double q = Math.Sqrt(-2 * Math.Log(p));
                x = (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            else if (p > 1 - 0.02425)
            {
                double q = Math.Sqrt(-2 * Math.Log(1 - p));
                x = -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            else
            {
                double q = p - 0.5, r = q * q;
                x = (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * q / (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
            }
            double e = NormalCdf(x) - p;
            double u = e * Math.Sqrt(2 * Math.PI) * Math.Exp(x * x / 2);
            return x - u / (1 + x * u / 2);
        }

        // GlintyDistribution Private Members
        private readonly MicrofacetDistribution baseDistribution;
        private readonly bool beckmann;
        private readonly double alphaX, alphaY;
        private readonly double microRoughness;
        private readonly Float samplingShare;
        // (not in pbrt-v4) The correction of the loss of the mean, None for the estimator of the paper
        public GlintConservation conservation;
        private readonly double stretchX, stretchY;
        private readonly double resolution, invDensity;
        private readonly double spatialX, spatialY;
        private readonly double spatialCovXX, spatialCovXY, spatialCovYY, spatialDet;
        private readonly double spatialInvXX, spatialInvXY, spatialInvYY;
        private readonly List<GlintLevel> levels = new List<GlintLevel>();
        private GlintSampler sampler;
    }

    // GlintyMultiScatterBxDF Definition
    // A glinty surface with its multiple scattering. The first reflection (or refraction) of the walk on the microsurface is the
    // one that sees the facets of the footprint, so it is the single scattering BxDF of the glinty distribution; the reflections
    // that follow average many facets and are those of the smooth distribution (the random walk of the multiple scattering
    // BxDF, from the second scattering on). The sum is reciprocal as each of them is, and its mean over the surface is the one
    // of the smooth microsurface with all of its multiple scattering, as the glints of the single scattering average to the
    // smooth single scattering. The directions are drawn from the single scattering BxDF alone, which has a density wherever
    // the higher orders reflect.
    public sealed unsafe class GlintyMultiScatterBxDF : BxDF
    {
        // GlintyMultiScatterBxDF Public Methods
        public GlintyMultiScatterBxDF(BxDF glintySingle, BxDF higherOrders)
        {
            this.glintySingle = glintySingle;
            this.higherOrders = higherOrders;
        }

        public override BxDFFlags Flags()
        {
            return glintySingle.Flags() | higherOrders.Flags();
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return glintySingle.f(wo, wi, mode) + higherOrders.f(wo, wi, mode);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            pstd.optional<BSDFSample> sample = glintySingle.Sample_f(wo, uc, u, mode, sampleFlags);
            if (!sample.has_value() || !(sample.value().pdf > 0))
            {
                return sample;
            }
            BSDFSample s = sample.value();
            if ((s.flags & BxDFFlags.Specular) != 0)
            {
                return sample;
            }
            // The value with the higher orders, for the same direction
            s.f = f(wo, s.wi, mode);
            return s;
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return glintySingle.PDF(wo, wi, mode, sampleFlags);
        }

        public override void Regularize()
        {
            glintySingle.Regularize();
            higherOrders.Regularize();
        }

        public override string ToString()
        {
            return StringPrintf("[ GlintyMultiScatterBxDF single: %s higher orders: %s ]", glintySingle, higherOrders);
        }

        // GlintyMultiScatterBxDF Private Members
        private BxDF glintySingle, higherOrders;
    }
}

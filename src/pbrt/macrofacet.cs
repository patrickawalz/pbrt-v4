// (not in pbrt-v4) macrofacet.cs: Gaussian process statistical surfaces as media.
//
// Huang, Cui, Wang, Yan, "Macrofacet Theory for Gaussian Process Statistical Surfaces" (SIGGRAPH Asia 2026), and the code that
// goes with it (Macrofacet-master, util/scattering.h and .cpp, media.h and .cpp, lights/media of the sphere, the knob and the
// NanoVDB volume). A surface that is a realisation of a Gaussian process is, on the average, an ordinary exponential medium whose
// extinction depends on the direction of the ray:
//
//   sigma_t(x, w) = rho(x) sigma(w),    sigma_s = sigma_t,
//   rho(x)        = phi(h; 0, s^2) / Phi(h; 0, s^2) for the signed distance h to the surface (the density of the height over its
//                   distribution function: the chance that the surface is at x, given that it is not above it),
//   sigma(w)      = the projected area of the normals of the surface seen along w (Lambda of the distribution of normals).
//
// The scattering is the reflection by a facet: the phase function is F D_wo(m) / (4 <wo, m>) for the half vector m, D_wo the
// distribution of the normals that wo sees (the vNDF), F the Schlick Fresnel of the albedo. The distribution of the normals is that
// of a GGX or a Beckmann surface, or the Gaussian process one (D of the paper's equation 38).
//
// The extinction is not the same both ways: sigma_t(x, w) is the projected area of the surface for the light that travels along
// w, and the surface that faces away from it does not stop it. sigma_s p is the same both ways (it is the reflection). The
// integrators therefore say which way the photon travels along the ray that they follow (MacrofacetOrientation).

using System;

namespace pbrt
{
    public enum NormalDistributionType
    {
        GGX,
        Beckmann,
        GP
    }

    // The distribution of the normals of a surface, in the frame of its normal (z). The members are those of the code of the paper
    // (NormalDistribution in util/scattering.h) that the media call.
    public abstract unsafe class NormalDistribution
    {
        // The distribution of the normals itself: the integral of D(m) <m, z> over the normals is 1
        public abstract Float D(Vector3f wm);

        // The projected area of the surface for light that travels along w: the integral of D(m) <w, m> over the normals that face w
        public abstract Float ProjectedArea(Vector3f w);

        // The distribution of the normals that w sees: D(m) <w, m> / sigma(w) (D(w, m) of the code of the paper)
        public abstract Float VisibleD(Vector3f w, Vector3f wm);

        // A normal that w sees, with the density that it was drawn with over the normals
        public abstract bool SampleNormal(Vector3f w, Point2f u, out Vector3f wm, out Float pdf);

        // The density over the normals with which SampleNormal draws wm
        public abstract Float SamplingDensity(Vector3f w, Vector3f wm);

        public static NormalDistribution Create(NormalDistributionType type, Float alphaX, Float alphaY, Float alphaZ)
        {
            if (type == NormalDistributionType.GGX)
            {
                return new GGXNormalDistribution(alphaX, alphaY);
            }
            if (type == NormalDistributionType.Beckmann)
            {
                return new BeckmannNormalDistribution(alphaX, alphaY);
            }
            return new GPNormalDistribution(alphaX, alphaY, alphaZ);
        }
    }

    // A weighted blend of normal distributions (up to four, the weights are normalised): the surface is made of facets of each of them in
    // the shares of the weights. D and the projected area are the weighted sums; the normals that w sees are those of the component that
    // is chosen with the probability w_i sigma_i(w) / sum w_j sigma_j(w), and then drawn from it, so that the density of a draw is the
    // mixture of the densities of the components, which is what SamplingDensity gives.
    public sealed unsafe class BlendedNormalDistribution : NormalDistribution
    {
        public BlendedNormalDistribution(NormalDistribution[] components, Float[] weights)
        {
            count = components.Length;
            this.components = (NormalDistribution[])components.Clone();
            this.weights = new Float[count];
            Float total = 0;
            for (int i = 0; i < count; ++i)
            {
                total += weights[i];
            }
            for (int i = 0; i < count; ++i)
            {
                this.weights[i] = weights[i] / total;
            }
        }

        public override Float D(Vector3f wm)
        {
            Float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                sum += weights[i] * components[i].D(wm);
            }
            return sum;
        }

        public override Float ProjectedArea(Vector3f w)
        {
            Float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                sum += weights[i] * components[i].ProjectedArea(w);
            }
            return sum;
        }

        public override Float VisibleD(Vector3f w, Vector3f wm)
        {
            Float area = ProjectedArea(w);
            if (!(area > 0))
            {
                return 0;
            }
            return std.max(pbrt.Dot(w, wm), 0f) * D(wm) / area;
        }

        // The probability that the normal that w sees is drawn from the component i
        private Float Share(int i, Vector3f w, Float area)
        {
            return weights[i] * components[i].ProjectedArea(w) / area;
        }

        public override bool SampleNormal(Vector3f w, Point2f u, out Vector3f wm, out Float pdf)
        {
            wm = default;
            pdf = 0;
            Float area = ProjectedArea(w);
            if (!(area > 0))
            {
                return false;
            }
            // (the first number picks the component and is spread again over the unit interval for the draw from it)
            Float lower = 0;
            int chosen = count - 1;
            Float upper = 1;
            for (int i = 0; i < count; ++i)
            {
                upper = lower + Share(i, w, area);
                if (u.x < upper || i == count - 1)
                {
                    chosen = i;
                    break;
                }
                lower = upper;
            }
            Float remapped = upper > lower ? std.min((u.x - lower) / (upper - lower), 1 - 1e-7f) : 0;
            Float unused;
            if (!components[chosen].SampleNormal(w, new Point2f(std.max(remapped, 0f), u.y), out wm, out unused))
            {
                return false;
            }
            pdf = SamplingDensity(w, wm);
            return pdf > 0;
        }

        public override Float SamplingDensity(Vector3f w, Vector3f wm)
        {
            Float area = ProjectedArea(w);
            if (!(area > 0))
            {
                return 0;
            }
            Float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                sum += Share(i, w, area) * components[i].SamplingDensity(w, wm);
            }
            return sum;
        }

        private int count;
        private NormalDistribution[] components;
        private Float[] weights;
    }

    // The normal distributions that are a function of the slope (GGX, Beckmann): the same projection, visible normals and sampling
    // by the stretched configuration (Heitz 2014, Heitz and d'Eon 2014), with the slope distribution of each
    public abstract unsafe class SlopeNormalDistribution : NormalDistribution
    {
        protected SlopeNormalDistribution(Float alphaX, Float alphaY)
        {
            // (the code of the paper keeps a surface that is smooth in both directions as it is, and divides by its alpha: here no alpha
            // is below 1e-4, as it is not for a surface that has some roughness)
            this.alphaX = std.max<Float>(alphaX, 1e-4f);
            this.alphaY = std.max<Float>(alphaY, 1e-4f);
        }

        public Float AlphaX() { return alphaX; }

        public Float AlphaY() { return alphaY; }

        // The slope distribution of the surface with alpha 1 for x and y: a slope (x, y) that the normal (-x, -y, 1) has
        protected abstract double P22(double slopeX, double slopeY);

        // The slope of a normal that is seen under the angle thetaI, for alpha 1
        protected abstract void SampleP22_11(double thetaI, double u1, double u2, out double slopeX, out double slopeY);

        // The alpha along the horizontal direction of w
        protected double AlphaOf(Vector3f w)
        {
            double invSinTheta2 = 1.0 / (1.0 - (double)w.z * w.z);
            double cosPhi2 = (double)w.x * w.x * invSinTheta2;
            double sinPhi2 = (double)w.y * w.y * invSinTheta2;
            return Math.Sqrt(cosPhi2 * alphaX * alphaX + sinPhi2 * alphaY * alphaY);
        }

        public override Float D(Vector3f wm)
        {
            if (wm.z <= 0)
            {
                return 0;
            }
            double slopeX = -(double)wm.x / wm.z;
            double slopeY = -(double)wm.y / wm.z;
            double z2 = (double)wm.z * wm.z;
            return (Float)(P22(slopeX, slopeY) / (z2 * z2));
        }

        public override Float VisibleD(Vector3f w, Vector3f wm)
        {
            if (wm.z <= 0)
            {
                return 0;
            }
            double area = ProjectedArea(w);
            if (area < 1.1920929e-7)
            {
                return 0;
            }
            return (Float)((1.0 / area) * Math.Max(0.0f, pbrt.Dot(w, wm)) * D(wm));
        }

        public override Float SamplingDensity(Vector3f w, Vector3f wm)
        {
            return VisibleD(w, wm);
        }

        public override bool SampleNormal(Vector3f w, Point2f u, out Vector3f wm, out Float pdf)
        {
            wm = default;
            pdf = 0;
            // Stretch to match the configuration with alpha 1
            double sx = alphaX * w.x, sy = alphaY * w.y, sz = w.z;
            double length = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (!(length > 0))
            {
                return false;
            }
            sx /= length;
            sy /= length;
            sz /= length;
            // Sample the visible slope with alpha 1
            double slopeX11, slopeY11;
            SampleP22_11(Math.Acos(Math.Max(-1.0, Math.Min(1.0, sz))), u.x, u.y, out slopeX11, out slopeY11);
            // Align with the view direction
            double phi = Math.Atan2(sy, sx);
            double slopeX = Math.Cos(phi) * slopeX11 - Math.Sin(phi) * slopeY11;
            double slopeY = Math.Sin(phi) * slopeX11 + Math.Cos(phi) * slopeY11;
            // Stretch back
            slopeX *= alphaX;
            slopeY *= alphaY;
            if (double.IsNaN(slopeX) || double.IsInfinity(slopeX) || double.IsNaN(slopeY) || double.IsInfinity(slopeY))
            {
                return false;
            }
            double nx = -slopeX, ny = -slopeY, nz = 1;
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            wm = new Vector3f((Float)(nx / nl), (Float)(ny / nl), (Float)(nz / nl));
            pdf = SamplingDensity(w, wm);
            return pdf > 0;
        }

        protected Float alphaX, alphaY;
    }

    // GGX (Trowbridge and Reitz), as TrowbridgeReitzDistribution of the code of the paper
    public sealed unsafe class GGXNormalDistribution : SlopeNormalDistribution
    {
        public GGXNormalDistribution(Float alphaX, Float alphaY) : base(alphaX, alphaY)
        {
        }

        protected override double P22(double slopeX, double slopeY)
        {
            double tmp = 1.0 + slopeX * slopeX / ((double)alphaX * alphaX) + slopeY * slopeY / ((double)alphaY * alphaY);
            return 1.0 / (Math.PI * alphaX * alphaY) / (tmp * tmp);
        }

        public override Float ProjectedArea(Vector3f w)
        {
            if (w.z > 0.9999f)
            {
                return 1;
            }
            if (w.z < -0.9999f)
            {
                return 0;
            }
            double sinTheta2 = 1.0 - (double)w.z * w.z;
            double alphaI = AlphaOf(w);
            return (Float)(0.5 * (w.z + Math.Sqrt((double)w.z * w.z + sinTheta2 * alphaI * alphaI)));
        }

        protected override void SampleP22_11(double thetaI, double u1, double u2, out double slopeX, out double slopeY)
        {
            if (thetaI < 0.0001)
            {
                double r = Math.Sqrt(u1 / (1.0 - u1));
                double phi = 6.28318530718 * u2;
                slopeX = r * Math.Cos(phi);
                slopeY = r * Math.Sin(phi);
                return;
            }
            double sinThetaI = Math.Sin(thetaI);
            double cosThetaI = Math.Cos(thetaI);
            double tanThetaI = sinThetaI / cosThetaI;
            double projectedArea = 0.5 * (cosThetaI + 1.0);
            if (projectedArea < 0.0001 || double.IsNaN(projectedArea))
            {
                slopeX = 0;
                slopeY = 0;
                return;
            }
            double c = 1.0 / projectedArea;
            double A = 2.0 * u1 / cosThetaI / c - 1.0;
            double B = tanThetaI;
            double tmp = 1.0 / (A * A - 1.0);
            double Dd = Math.Sqrt(Math.Max(0.0, B * B * tmp * tmp - (A * A - B * B) * tmp));
            double slopeX1 = B * tmp - Dd;
            double slopeX2 = B * tmp + Dd;
            slopeX = (A < 0.0 || slopeX2 > 1.0 / tanThetaI) ? slopeX1 : slopeX2;
            double U2, S;
            if (u2 > 0.5)
            {
                S = 1.0;
                U2 = 2.0 * (u2 - 0.5);
            }
            else
            {
                S = -1.0;
                U2 = 2.0 * (0.5 - u2);
            }
            double z = (U2 * (U2 * (U2 * 0.27385 - 0.73369) + 0.46341)) / (U2 * (U2 * (U2 * 0.093073 + 0.309420) - 1.000000) + 0.597999);
            slopeY = S * z * Math.Sqrt(1.0 + slopeX * slopeX);
        }
    }

    // Beckmann, as BeckmannDistribution of the code of the paper
    public sealed unsafe class BeckmannNormalDistribution : SlopeNormalDistribution
    {
        public BeckmannNormalDistribution(Float alphaX, Float alphaY) : base(alphaX, alphaY)
        {
        }

        protected override double P22(double slopeX, double slopeY)
        {
            return 1.0 / (Math.PI * alphaX * alphaY) * Math.Exp(-slopeX * slopeX / ((double)alphaX * alphaX) - slopeY * slopeY / ((double)alphaY * alphaY));
        }

        public override Float ProjectedArea(Vector3f w)
        {
            if (w.z > 0.9999f)
            {
                return 1;
            }
            if (w.z < -0.9999f)
            {
                return 0;
            }
            double alphaI = AlphaOf(w);
            double sinTheta = Math.Sqrt(1.0 - (double)w.z * w.z);
            double a = w.z / sinTheta / alphaI;
            return (Float)(0.5 * (Erf(a) + 1.0) * w.z + 1.0 / (2.0 * Math.Sqrt(Math.PI)) * alphaI * sinTheta * Math.Exp(-a * a));
        }

        protected override void SampleP22_11(double thetaI, double u1, double u2, out double slopeX, out double slopeY)
        {
            if (thetaI < 0.0001)
            {
                double r = Math.Sqrt(-Math.Log(u1));
                double phi = 6.28318530718 * u2;
                slopeX = r * Math.Cos(phi);
                slopeY = r * Math.Sin(phi);
                return;
            }
            double sinThetaI = Math.Sin(thetaI);
            double cosThetaI = Math.Cos(thetaI);
            // The slope associated to thetaI, and the projected area
            double slopeI = cosThetaI / sinThetaI;
            double a = cosThetaI / sinThetaI;
            double projectedArea = 0.5 * (Erf(a) + 1.0) * cosThetaI + 1.0 / (2.0 * Math.Sqrt(Math.PI)) * sinThetaI * Math.Exp(-a * a);
            if (projectedArea < 0.0001 || double.IsNaN(projectedArea))
            {
                slopeX = 0;
                slopeY = 0;
                return;
            }
            // The VNDF normalisation factor
            double c = 1.0 / projectedArea;
            // Search
            double erfMin = -0.9999;
            double erfMax = Math.Max(erfMin, Erf(slopeI));
            double erfCurrent = 0.5 * (erfMin + erfMax);
            while (erfMax - erfMin > 0.00001)
            {
                if (!(erfCurrent >= erfMin && erfCurrent <= erfMax))
                {
                    erfCurrent = 0.5 * (erfMin + erfMax);
                }
                // Evaluate the slope
                double slope = ErfInverse(erfCurrent);
                // CDF
                double cdf = (slope >= slopeI) ? 1.0 : c * (1.0 / (2.0 * Math.Sqrt(Math.PI)) * sinThetaI * Math.Exp(-slope * slope) + cosThetaI * (0.5 + 0.5 * Erf(slope)));
                double diff = cdf - u1;
                // Test the estimate
                if (Math.Abs(diff) < 0.00001)
                {
                    break;
                }
                // Update the bounds
                if (diff > 0.0)
                {
                    if (erfMax == erfCurrent)
                    {
                        break;
                    }
                    erfMax = erfCurrent;
                }
                else
                {
                    if (erfMin == erfCurrent)
                    {
                        break;
                    }
                    erfMin = erfCurrent;
                }
                // Update the estimate
                double derivative = 0.5 * c * cosThetaI - 0.5 * c * sinThetaI * slope;
                erfCurrent -= diff / derivative;
            }
            slopeX = ErfInverse(Math.Min(erfMax, Math.Max(erfMin, erfCurrent)));
            slopeY = ErfInverse(2.0 * u2 - 1.0);
        }

        // erf and its inverse in double precision (the inverse by Newton's steps from the single precision one)
        public static double Erf(double x)
        {
            return pbrt.Erf(x);
        }

        public static double ErfInverse(double y)
        {
            double x = pbrt.ErfInv((Float)y);
            for (int i = 0; i < 2; ++i)
            {
                double derivative = 2.0 / Math.Sqrt(Math.PI) * Math.Exp(-x * x);
                if (derivative > 1e-300)
                {
                    x -= (Erf(x) - y) / derivative;
                }
            }
            return x;
        }
    }

    // The Gaussian process distribution of the normals (equation 38 of the paper), GPDistribution of the code of the paper. Its
    // directions are sampled from the Beckmann distribution of the same alphas, mixed with a uniform one over the hemisphere that
    // the direction sees (the density is the mixture's, exactly).
    public sealed unsafe class GPNormalDistribution : NormalDistribution
    {
        public GPNormalDistribution(Float alphaX, Float alphaY, Float alphaZ)
        {
            beckmann = new BeckmannNormalDistribution(alphaX, alphaY);
            this.alphaX = beckmann.AlphaX();
            this.alphaY = beckmann.AlphaY();
            this.alphaZ = std.max<Float>(alphaZ, 1e-4f);
        }

        public Float AlphaX() { return alphaX; }

        public Float AlphaY() { return alphaY; }

        public Float AlphaZ() { return alphaZ; }

        // The share of the normals that are drawn uniformly (the code of the paper: 0.1)
        public const Float UniformShare = 0.1f;

        // d(m): equation 38, written so that no term overflows or cancels (exp(-C + B^2 / A) is exp(-C sx / A) with
        // sx = x^2 / ax^2 + y^2 / ay^2, and exp(-C) alone multiplies the other term)
        public override Float D(Vector3f wm)
        {
            double C = 1.0 / ((double)alphaZ * alphaZ);
            double sx = (double)wm.x * wm.x / ((double)alphaX * alphaX) + (double)wm.y * wm.y / ((double)alphaY * alphaY);
            double A = sx + (double)wm.z * wm.z * C;
            double B = wm.z * C;
            double sqrtPi = Math.Sqrt(Math.PI);
            double sqrtA = Math.Sqrt(A);
            double ratio = B * B / A;
            double first = (ratio + 1.0) / (2.0 * A * A) * Math.Exp(-C);
            double second = Math.Exp(-C * sx / A) * B * sqrtPi / (2.0 * A * A * sqrtA) * (1.5 + ratio) * pbrt.Erfc(-B / sqrtA);
            double d = 1.0 / (Math.PI * sqrtPi * alphaX * alphaY * alphaZ) * (first + second);
            return (Float)d;
        }

        private double AlphaOf(Vector3f w)
        {
            return Math.Sqrt((double)alphaX * alphaX * w.x * w.x + (double)alphaY * alphaY * w.y * w.y + (double)alphaZ * alphaZ * w.z * w.z);
        }

        public override Float ProjectedArea(Vector3f w)
        {
            double alphaI = AlphaOf(w);
            double a = w.z / alphaI;
            return (Float)(0.5 * (pbrt.Erf(a) + 1.0) * w.z + 1.0 / (2.0 * Math.Sqrt(Math.PI)) * alphaI * Math.Exp(-a * a));
        }

        public override Float VisibleD(Vector3f w, Vector3f wm)
        {
            double area = ProjectedArea(w);
            if (area == 0)
            {
                return 0;
            }
            return (Float)(Math.Max(pbrt.Dot(w, wm), 0.0f) * D(wm) / area);
        }

        public override Float SamplingDensity(Vector3f w, Vector3f wm)
        {
            if (pbrt.Dot(w, wm) <= 0)
            {
                return 0;
            }
            return UniformShare * pbrt.Inv2Pi + (1 - UniformShare) * beckmann.VisibleD(w, wm);
        }

        // One sample of the mixture: the first number says which of the two draws, and is spread again over the unit interval for
        // the draw that it chose
        public override bool SampleNormal(Vector3f w, Point2f u, out Vector3f wm, out Float pdf)
        {
            if (u.x < UniformShare)
            {
                Frame frame = Frame.FromZ(w);
                wm = frame.FromLocal(pbrt.SampleUniformHemisphere(new Point2f(u.x / UniformShare, u.y)));
            }
            else
            {
                Float unused;
                if (!beckmann.SampleNormal(w, new Point2f(std.min<Float>((u.x - UniformShare) / (1 - UniformShare), 1 - 1e-7f), u.y), out wm, out unused))
                {
                    pdf = 0;
                    return false;
                }
            }
            pdf = SamplingDensity(w, wm);
            return pdf > 0;
        }

        private BeckmannNormalDistribution beckmann;
        private Float alphaX, alphaY, alphaZ;
    }

    // Which way the photon goes along the ray that is followed. sigma_t(x, w) of a macrofacet medium is that of the light that
    // travels along w, and the rays of the integrators go either way: the rays of a camera subpath, and the shadow rays of the
    // next event estimates, go against the light (the photon travels along -d); the rays of a light subpath go with it, and so
    // does the connection of a light vertex to a camera vertex. The walks and the connections say which they are.
    public static class MacrofacetOrientation
    {
        [ThreadStatic] private static bool photonAlongRay;

        public static bool PhotonAlongRay
        {
            get { return photonAlongRay; }
            set { photonAlongRay = value; }
        }

        // The direction of the photon for the ray that goes along d
        public static Vector3f PhotonDirection(Vector3f d)
        {
            return photonAlongRay ? d : -d;
        }
    }

    // SpecularPhaseFunction Definition: the reflection by the facets of the surface. wo and wi point away from the point, as in all
    // the phase functions of Magi. sigma_s p is symmetric; the phase function is that of a light that leaves along wo, which is
    // what the extinction of the camera subpaths along wo agrees with. A light subpath arrives along -wo and has the extinction
    // of that direction: its phase function is divided by sigma(-wo) in place of sigma(wo) (adjoint), so that sigma_s p / sigma_t,
    // the weight of a scattering, is the same function of the pair of directions.
    public sealed unsafe class SpecularPhaseFunction : PhaseFunction
    {
        // flakeK: polarisation only, the extinction coefficient of the conductor of the facets at the wavelengths (a perfect mirror
        // where it is the default)
        public SpecularPhaseFunction(SampledSpectrum albedo, NormalDistribution distribution, Frame frame, bool adjoint, SampledSpectrum flakeK)
        {
            this.albedo = albedo;
            this.distribution = distribution;
            this.frame = frame;
            this.adjoint = adjoint;
            this.flakeK = flakeK;
        }

        // The Mueller matrix of the scattering from wo to wi, with the phase function divided out (its first element is 1, so that
        // the energy is the Schlick Fresnel of the scalar phase function, whatever k is): the reflection by the facet whose normal is
        // the half vector, a mirror of the conductor 1 + i k. False where there is no facet that does it.
        public bool MuellerMatrix(Vector3f wo, Vector3f wi, bool fromCamera, out PolarisedLightSystem.Attenuation attenuation)
        {
            attenuation = default;
            Vector3f h = wo + wi;
            Float length2 = pbrt.LengthSquared(h);
            if (length2 < 1e-12f)
            {
                return false;
            }
            h = h / std.sqrt(length2);
            Float cosine = pbrt.AbsDot(wo, h);
            SampledSpectrum Fs = new SampledSpectrum(0f), Fp = new SampledSpectrum(0f), Ds = new SampledSpectrum(0f), Dp = new SampledSpectrum(0f);
            SampledSpectrum scale = new SampledSpectrum(0f);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                Float fs, fp, ds, dp;
                pbrt.FrComplexPolarised(cosine, new pstd.complex(1, flakeK[i]), out fs, out fp, out ds, out dp);
                Fs[i] = fs;
                Fp[i] = fp;
                Ds[i] = ds;
                Dp[i] = dp;
                Float F = 0.5f * (fs + fp);
                scale[i] = F > 0 ? 1 / F : 0;
            }
            attenuation = PolarisedLightSystem.Attenuation.Fresnel(scale, Fs, Fp, Ds, Dp).Scattered(wo, wi, h, fromCamera);
            return true;
        }

        // (a conductor of this extinction reflects all but a millionth: the perfect mirror)
        public const Float PerfectMirrorK = 1e6f;

        public override bool WavelengthDependent() { return true; }

        public override bool DependsOnAngleOnly() { return false; }

        // The Schlick Fresnel of the albedo, at the angle between the direction and the normal of the facet
        private SampledSpectrum Fresnel(Float cosine)
        {
            Float t = std.pow(1 - cosine, 5);
            SampledSpectrum result = new SampledSpectrum(0f);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                result[i] = (1 - t) * albedo[i] + t;
            }
            return result;
        }

        // The factor of the adjoint form: sigma(wo) / sigma(-wo) (the form that divides by the extinction of the way the photon
        // arrives)
        private Float AdjointScale(Vector3f localWo)
        {
            Float arrives = distribution.ProjectedArea(-localWo);
            if (!(arrives > 1e-7f))
            {
                return 0;
            }
            return distribution.ProjectedArea(localWo) / arrives;
        }

        // 0.25 D(wo, wh) / <wo, wh>, for the half vector of the two directions (in the frame of the normal)
        private Float Reflection(Vector3f localWo, Vector3f localWi, out Float cosine)
        {
            cosine = 0;
            Vector3f sum = localWo + localWi;
            Float length2 = pbrt.LengthSquared(sum);
            if (!(length2 > 0))
            {
                return 0;
            }
            Vector3f wh = sum / std.sqrt(length2);
            cosine = pbrt.Dot(localWo, wh);
            if (!(cosine > 0))
            {
                return 0;
            }
            return 0.25f * distribution.VisibleD(localWo, wh) / cosine;
        }

        public override SampledSpectrum pSpectral(Vector3f wo, Vector3f wi)
        {
            Vector3f localWo = frame.ToLocal(wo);
            Vector3f localWi = frame.ToLocal(wi);
            Float cosine;
            Float value = Reflection(localWo, localWi, out cosine);
            if (!(value > 0))
            {
                return new SampledSpectrum(0f);
            }
            if (adjoint)
            {
                value *= AdjointScale(localWo);
            }
            return Fresnel(cosine) * value;
        }

        public override Float p(Vector3f wo, Vector3f wi)
        {
            return pSpectral(wo, wi)[0];
        }

        // The density with which Sample_p draws wi from wo: the density of the normal that is drawn over four <wo, m>
        public override Float PDF(Vector3f wo, Vector3f wi)
        {
            Vector3f localWo = frame.ToLocal(wo);
            Vector3f localWi = frame.ToLocal(wi);
            Vector3f sum = localWo + localWi;
            Float length2 = pbrt.LengthSquared(sum);
            if (!(length2 > 0))
            {
                return 0;
            }
            Vector3f wh = sum / std.sqrt(length2);
            Float cosine = pbrt.Dot(localWo, wh);
            if (!(cosine > 0))
            {
                return 0;
            }
            return distribution.SamplingDensity(localWo, wh) / (4 * cosine);
        }

        // (the value and the density are those of the functions at the direction that was drawn, rounded as they are when asked for it
        // again, so that the weight of a sample and the density that the weights of the strategies take are the same numbers)
        public override pstd.optional<PhaseFunctionSample> Sample_p(Vector3f wo, Point2f u)
        {
            Vector3f localWo = frame.ToLocal(wo);
            Vector3f wm;
            Float pdfNormal;
            if (!distribution.SampleNormal(localWo, u, out wm, out pdfNormal))
            {
                return default;
            }
            Float cosine = pbrt.Dot(localWo, wm);
            if (!(cosine > 0))
            {
                return default;
            }
            Vector3f wi = pbrt.Normalize(frame.FromLocal(-localWo + 2 * cosine * wm));
            PhaseFunctionSample sample = new PhaseFunctionSample();
            sample.wi = wi;
            sample.pdf = PDF(wo, wi);
            sample.spec = pSpectral(wo, wi);
            sample.hasSpec = true;
            sample.p = sample.spec[0];
            if (!(sample.pdf > 0) || !(sample.p > 0 || (bool)sample.spec))
            {
                return default;
            }
            return sample;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SpecularPhaseFunction adjoint: %s ]", adjoint ? "true" : "false");
        }

        private SampledSpectrum albedo;
        private NormalDistribution distribution;
        private Frame frame;
        private bool adjoint;
        private SampledSpectrum flakeK;
    }
}

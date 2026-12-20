// (not in pbrt-v4) blendedtransmittance.cs
//
// The heterogeneous non-exponential transmittance of Vicini, Jakob and Kaplanyan, "A Non-Exponential Transmittance Model for Volumetric Scene
// Representations" (SIGGRAPH 2021), section 4. The transmittance function is a blend of the exponential and the linear one by a transmittance
// mode gamma that varies in space:
//     f(tau, gamma) = gamma exp(-tau) + (1 - gamma) max(0, 1 - tau / 2)
// (equation 6: gamma = 1 is the exponential medium and gamma = 0 the linear transmittance of an opaque surface; both have the same mean free path),
// and the transmittance of a segment is the recursive integral of equation 7
//     T(x, y) = 1 + integral of  df/dtau( f^-1(T(x, x_t), gamma(t)), gamma(t) ) sigma_t(t) dt,
// whose state along a ray is only the transmittance so far. A path tracer samples the free flight from the density Tpdf = -dT/dt (equation 9), by
// marching until T(x, x_t) = u (the CDF is one minus it) and the scatterer adds the albedo: the weight of a collision is sigma_s g / (sigma_t g)
// of the wavelength that samples, g = -df/dtau at the optical depth that the transmittance so far inverts to.
//
//   "string transmittancemodel"  "blend"
//   "float gamma"                the transmittance mode, 0 to 1 (default 0.5), or
//   "float gammagrid"            a grid of it, "integer gammares" [nx ny nz] samples over "point3 gammap0", "gammap1" (default the unit cube of the
//                                space of the medium), trilinear and cell centred like the density grid of "uniformgrid" (clamped at its edge)
//   "float marchstep"            the step of the ray marching, in units of the medium (default: 1/64 of the diagonal of the grid of gamma, or
//                                of 1 if gamma is constant, and a medium that is the same everywhere and has a constant gamma is one step)
//
// What is exact and what is not. The ray marching is the paper's (Listing 1, equation 8): in each step the extinction and gamma are those of
// the middle of the step (the paper evaluates them at the start of it; the middle is of second order and is the same at the limit of a small
// step), and over a step the recursion is exact: the transmittance after a distance h is f(f^-1(T) + sigma h, gamma). Its distribution of the
// free flight is therefore exact in a medium whose extinction and mode are the same everywhere, in any step, and converges quadratically in
// the step otherwise: the rendering is biased by the quadrature of the march, as the paper's (they say "exploring unbiased estimators is an
// interesting avenue for future work"). The last step is not bisected: the point at which T = u in the step is the closed form
// (f^-1(u) - f^-1(T)) / sigma. The model is not reciprocal (the paper, section 4.1), so a connection of two scatterers (bdpt, mlt) would not
// have the same value from either end: the path tracers ("volpath", "integralvolpath") render it, "bdpt" does not.
// The extinction of each wavelength marches with its own transmittance; the gamma is the same for all of them, and the density of the
// free flight of a wavelength is its own, so a chromatic medium is the single sample MIS of the wavelengths, as in the other volumes.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class BlendedTransmittance
    {
        public static BlendedTransmittance Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc)
        {
            string model = parameters.GetOneString("transmittancemodel", "exponential");
            if (model == "exponential")
            {
                return null;
            }
            if (model != "blend")
            {
                ErrorExit(loc, "\"transmittancemodel\": \"" + model + "\" unknown (\"exponential\" or \"blend\").");
            }
            BlendedTransmittance result = new BlendedTransmittance();
            result.renderFromMedium = renderFromMedium;
            result.constantGamma = parameters.GetOneFloat("gamma", 0.5f);
            float[] grid = parameters.GetFloatArray("gammagrid").ToArray();
            if (grid.Length > 0)
            {
                int[] resolution = parameters.GetIntArray("gammares").ToArray();
                if (resolution.Length != 3 || resolution[0] * resolution[1] * resolution[2] != grid.Length)
                {
                    ErrorExit(loc, "\"gammagrid\" needs \"integer gammares\" [nx ny nz] with nx ny nz values.");
                }
                result.grid = grid;
                result.nx = resolution[0];
                result.ny = resolution[1];
                result.nz = resolution[2];
                result.boundsMin = parameters.GetOnePoint3f("gammap0", new Point3f(0f, 0f, 0f));
                result.boundsMax = parameters.GetOnePoint3f("gammap1", new Point3f(1f, 1f, 1f));
                for (int i = 0; i < grid.Length; ++i)
                {
                    if (!(grid[i] >= 0 && grid[i] <= 1))
                    {
                        ErrorExit(loc, "\"gammagrid\": the transmittance mode is from 0 to 1.");
                    }
                }
            }
            else if (!(result.constantGamma >= 0 && result.constantGamma <= 1))
            {
                ErrorExit(loc, "\"gamma\": the transmittance mode is from 0 to 1.");
            }
            float diagonal = grid.Length > 0 ? Length(result.boundsMax - result.boundsMin) : 1;
            result.marchStep = parameters.GetOneFloat("marchstep", diagonal / 64);
            if (!(result.marchStep > 0))
            {
                ErrorExit(loc, "\"marchstep\" must be positive.");
            }
            return result;
        }

        // Whether the mode is the same everywhere
        public bool ConstantMode()
        {
            return grid == null;
        }

        public double MarchStep()
        {
            return marchStep;
        }

        // The transmittance mode at a point of the scene
        public double Gamma(Point3f pRender)
        {
            if (grid == null)
            {
                return constantGamma;
            }
            Point3f p = renderFromMedium.ApplyInverse(pRender);
            double u = (p.x - boundsMin.x) / (boundsMax.x - boundsMin.x) * nx - 0.5;
            double v = (p.y - boundsMin.y) / (boundsMax.y - boundsMin.y) * ny - 0.5;
            double w = (p.z - boundsMin.z) / (boundsMax.z - boundsMin.z) * nz - 0.5;
            int i0 = (int)Math.Floor(u), j0 = (int)Math.Floor(v), k0 = (int)Math.Floor(w);
            double du = u - i0, dv = v - j0, dw = w - k0;
            double sum = 0;
            for (int c = 0; c < 8; ++c)
            {
                int di = c & 1, dj = (c >> 1) & 1, dk = (c >> 2) & 1;
                int i = Math.Min(Math.Max(i0 + di, 0), nx - 1);
                int j = Math.Min(Math.Max(j0 + dj, 0), ny - 1);
                int k = Math.Min(Math.Max(k0 + dk, 0), nz - 1);
                double weight = (di == 1 ? du : 1 - du) * (dj == 1 ? dv : 1 - dv) * (dk == 1 ? dw : 1 - dw);
                sum += weight * grid[(k * ny + j) * nx + i];
            }
            return Math.Min(Math.Max(sum, 0), 1);
        }

        // f(tau, gamma), equation 6
        public static double F(double tau, double gamma)
        {
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            return gamma * Math.Exp(-tau) + (1 - gamma) * Math.Max(0, 1 - tau / 2);
        }

        // -df/dtau (tau, gamma): the density of the free flight in the optical depth
        public static double G(double tau, double gamma)
        {
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            return gamma * Math.Exp(-tau) + (tau < 2 ? (1 - gamma) / 2 : 0);
        }

        // f^-1(y, gamma) with respect to tau. Below 2 it is tau = c + W(k exp(-c)) with c = (1 - gamma - y) / a, k = gamma / a, a = (1 - gamma) / 2
        // (the supplemental material, equation 8, in the principal branch); above 2 only the exponential is left.
        public static double FInverse(double y, double gamma)
        {
            if (y >= 1)
            {
                return 0;
            }
            if (gamma >= 1 - 1e-12)
            {
                return y > 0 ? -Math.Log(y) : double.PositiveInfinity;
            }
            if (gamma <= 1e-12)
            {
                return 2 - 2 * Math.Max(y, 0);
            }
            if (y <= 0)
            {
                return double.PositiveInfinity;
            }
            if (y <= gamma * Math.Exp(-2))
            {
                return -Math.Log(y / gamma);
            }
            double a = (1 - gamma) / 2;
            double c = (1 - gamma - y) / a;
            double exponent = Math.Log(gamma / a) - c;
            return c + LambertWOfExp(exponent);
        }

        // The z of z exp(z) = exp(L), by Newton's method on z + ln z = L
        private static double LambertWOfExp(double L)
        {
            double z = L >= 1 ? L - Math.Log(L) : Math.Exp(L) / (1 + Math.Exp(L));
            for (int iteration = 0; iteration < 60; ++iteration)
            {
                double residual = z + Math.Log(z) - L;
                double step = residual / (1 + 1 / z);
                double next = z - step;
                if (!(next > 0))
                {
                    next = z / 2;
                }
                if (Math.Abs(next - z) <= 1e-15 * Math.Max(1, Math.Abs(z)))
                {
                    z = next;
                    break;
                }
                z = next;
            }
            return z;
        }

        // The ray marching along a ray from its origin to the distance: the transmittance of each wavelength so far goes in "T" and comes out as
        // it is at the end, or at the point where the transmittance of the first wavelength is "u" (a negative u does not look for one), whose
        // distance is "hit" and where "T" is that at the hit. "gammaHit" and "sigmaHit" are the mode and the extinction of the step of the hit
        public bool March(Medium medium, Ray ray, double distance, SampledWavelengths lambda, double[] T, double u, out double hit, out double gammaHit,
                          out SampledSpectrum sigmaHit)
        {
            hit = 0;
            gammaHit = 0;
            sigmaHit = new SampledSpectrum(0f);
            bool uniform = Volume.Uniform(medium);
            if (uniform && ConstantMode())
            {
                MediumProperties mp = medium.SamplePoint(ray.o, ray.d, lambda, ray.time);
                return Step(mp.sigma_a + mp.sigma_s, constantGamma, 0, distance, T, u, ref hit, ref gammaHit, ref sigmaHit);
            }
            RayMajorantIterator iterator = medium.SampleRay(ray, (Float)distance, lambda, new ScratchBuffer());
            double last = 0;
            while (true)
            {
                pstd.optional<RayMajorantSegment> next = iterator.Next();
                if (!next)
                {
                    break;
                }
                RayMajorantSegment segment = next.value();
                double a = Math.Max(segment.tMin, last), b = Math.Min(segment.tMax, distance);
                last = Math.Max(last, b);
                if (!(b > a) || !(segment.sigma_maj.MaxComponentValue() > 0))
                {
                    continue;
                }
                if (double.IsPositiveInfinity(b))
                {
                    // (a segment without end: 64 mean free paths of its majorant, where the exponential is gone)
                    b = a + 64 / segment.sigma_maj.MaxComponentValue();
                }
                int steps = Math.Max(1, (int)Math.Ceiling((b - a) / marchStep));
                double h = (b - a) / steps;
                for (int n = 0; n < steps; ++n)
                {
                    double start = a + n * h;
                    Point3f middle = ray.Apply((Float)(start + h / 2));
                    MediumProperties mp = medium.SamplePoint(middle, ray.d, lambda, ray.time);
                    if (Step(mp.sigma_a + mp.sigma_s, Gamma(middle), start, start + h, T, u, ref hit, ref gammaHit, ref sigmaHit))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // One step of the march of constant extinction and mode. Returns whether the first wavelength reaches u in it
        private static bool Step(SampledSpectrum sigma, double gamma, double start, double end, double[] T, double u, ref double hit, ref double gammaHit,
                                 ref SampledSpectrum sigmaHit)
        {
            double length = end - start;
            double tau0 = FInverse(T[0], gamma);
            if (u >= 0 && sigma[0] > 0)
            {
                double after = F(tau0 + sigma[0] * length, gamma);
                if (u >= after)
                {
                    double h = Math.Min(Math.Max((FInverse(u, gamma) - tau0) / sigma[0], 0), length);
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        T[i] = F(FInverse(T[i], gamma) + sigma[i] * h, gamma);
                    }
                    T[0] = u;
                    hit = start + h;
                    gammaHit = gamma;
                    sigmaHit = sigma;
                    return true;
                }
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                if (sigma[i] > 0)
                {
                    T[i] = F(FInverse(T[i], gamma) + sigma[i] * length, gamma);
                }
            }
            return false;
        }

        private Transform renderFromMedium;
        private double constantGamma;
        private float[] grid;
        private int nx, ny, nz;
        private Point3f boundsMin, boundsMax;
        private double marchStep;
    }

    // BlendedVolume Definition: the walk of "scattering" "multiple" with the free flight of the blended transmittance. The state across the pieces of a
    // ray that crosses surfaces in the medium is the draw u and the transmittance of each wavelength so far (the fields of the free flight of
    // freepathkernel.cs are used for it: the draw in freePathTauStar, the transmittance in freePathTauDone and in freePathChainTau).
    public sealed unsafe class BlendedVolume : Volume
    {
        public BlendedVolume(VolumeContext ctx, Medium medium) : base(ctx, medium)
        {
            model = medium.blend;
        }

        public static bool HasBlendedChildren(CompositeMedium composite)
        {
            Medium[] children = composite.Children();
            for (int k = 0; k < children.Length; ++k)
            {
                if (children[k].blend != null)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Near(Point3f a, Point3f b)
        {
            return DistanceSquared(a, b) <= 1e-6f * (1 + LengthSquared(new Vector3f(a)));
        }

        public override bool Integrate(VolumeServices rs, Ray wi, out SampledSpectrum L, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                       out Point3f P, out Ray wo, out VolumeGeometry g)
        {
            Vector3f direction = Normalize(wi.d);
            Ray ray = new Ray(wi.o, direction, wi.time);
            Float distance;
            bool hit = rs.GetNearestHit(wi, out P, out distance, out g);
            transmittance = new SampledSpectrum(1f);
            L = new SampledSpectrum(0f);
            wo = new Ray(P, wi.d, wi.time);
            SampledWavelengths lambda = m_ctx.lambda;

            double u;
            double[] T = new double[NSpectrumSamples];
            SampledSpectrum rho = new SampledSpectrum(1f);
            if (m_ctx.freePathPieceMedium == medium && Near(wi.o, m_ctx.freePathPieceEnd) && Dot(direction, m_ctx.freePathPieceDirection) > 0.999999f)
            {
                u = m_ctx.freePathTauStar;
                T = (double[])m_ctx.freePathTauDone.Clone();
                rho = m_ctx.freePathRho;
            }
            else
            {
                u = rs.GenerateRandomNumber();
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    T[i] = 1;
                }
            }
            m_ctx.freePathPieceMedium = null;
            m_ctx.freePathCollisionMedium = null;

            double reach = IsInf(distance) ? double.PositiveInfinity : distance;
            double s, gamma;
            SampledSpectrum sigmaStep;
            if (model.March(medium, ray, reach, lambda, T, u, out s, out gamma, out sigmaStep))
            {
                P = ray.Apply((Float)s);
                MediumProperties mp = medium.SamplePoint(P, direction, lambda, wi.time);
                SampledSpectrum sigma_t = mp.sigma_a + mp.sigma_s;
                SampledSpectrum kernelOverPdf = new SampledSpectrum(0f), density = new SampledSpectrum(0f);
                double g0 = BlendedTransmittance.G(BlendedTransmittance.FInverse(T[0], gamma), gamma);
                double p0 = sigmaStep[0] * g0;
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    if (!(p0 > 0) || !(rho[i] > 0))
                    {
                        continue;
                    }
                    double gi = BlendedTransmittance.G(BlendedTransmittance.FInverse(T[i], gamma), gamma);
                    kernelOverPdf[i] = (Float)(gi / p0 / rho[i]);
                    density[i] = (Float)(sigmaStep[i] * gi / p0 / rho[i]);
                }
                SampledSpectrum densityOfPath = m_ctx.r * density;
                if ((bool)mp.Le && (bool)densityOfPath)
                {
                    SampledSpectrum layered = m_ctx.emissionWeight * m_ctx.EmissionPointWeight(P, sigma_t) * kernelOverPdf * mp.sigma_a * mp.Le / densityOfPath.Average();
                    L += layered;
                    rs.NoteLayer(m_ctx.medium.layer, layered);
                }
                weight = kernelOverPdf * mp.sigma_s;
                m_ctx.r = densityOfPath;
                g = new VolumeGeometry();
                g.isSurface = false;
                g.phase = mp.phase;
                g.scatter = new MediumInteraction(P, -wi.d, wi.time, medium, mp.phase);
                wo = new Ray(P, wi.d, wi.time);
                return true;
            }

            // No collision before the surface: the transmittance of each wavelength over that of the first is the ratio of the densities of the
            // draw (the weights of the pieces of a segment multiply to the ratio at the end)
            SampledSpectrum newRho = new SampledSpectrum(0f);
            weight = new SampledSpectrum(0f);
            if (!(T[0] > 0))
            {
                return false;
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                newRho[i] = (Float)(T[i] / T[0]);
                weight[i] = rho[i] > 0 ? newRho[i] / rho[i] : 0;
            }
            m_ctx.r *= weight;
            if (hit)
            {
                m_ctx.freePathPieceMedium = medium;
                m_ctx.freePathPieceEnd = P;
                m_ctx.freePathPieceDirection = direction;
                m_ctx.freePathTauStar = u;
                m_ctx.freePathTauDone = T;
                m_ctx.freePathRho = newRho;
            }
            return hit;
        }

        // The transmittance of a piece of a connection: the march from its start with the transmittance so far of the pieces before it (the
        // state of the ray that goes through the medium), and the ratio of the two, which multiply to the transmittance of the whole
        public override SampledSpectrum Transmittance(VolumeServices rs, Point3f P0, Point3f P1)
        {
            Vector3f d = P1 - P0;
            Float length = Length(d);
            SampledSpectrum result = new SampledSpectrum(1f);
            if (!(length > 0))
            {
                return result;
            }
            Ray ray = new Ray(P0, d / length, m_ctx.time);
            double[] T = new double[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                T[i] = 1;
            }
            bool chain = m_ctx.kernelChainActive;
            if (chain)
            {
                if (m_ctx.kernelChainMedium == medium && m_ctx.freePathChainTau != null)
                {
                    T = (double[])m_ctx.freePathChainTau.Clone();
                }
                else
                {
                    m_ctx.kernelChainMedium = medium;
                }
            }
            double[] before = (double[])T.Clone();
            double s, gamma;
            SampledSpectrum sigmaStep;
            model.March(medium, ray, length, m_ctx.lambda, T, -1, out s, out gamma, out sigmaStep);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                result[i] = before[i] > 0 ? (Float)(T[i] / before[i]) : 0;
            }
            if (chain)
            {
                m_ctx.freePathChainTau = T;
            }
            return result;
        }

        // What the medium emits along a piece, seen from the surface at its start: the integral of the density of the free flight times the
        // absorption and the emission. It is estimated at the point where a draw of u ends along the piece (the pieces of a ray are one
        // segment: the transmittance so far is that of the chain), as Integrate does.
        public override SampledSpectrum Emission(VolumeServices rs, Point3f P0, Point3f P1)
        {
            SampledSpectrum result = new SampledSpectrum(0f);
            Vector3f d = P1 - P0;
            Float length = Length(d);
            if (!(length > 0))
            {
                return result;
            }
            Vector3f direction = d / length;
            Ray ray = new Ray(P0, direction, m_ctx.time);
            SampledWavelengths lambda = m_ctx.lambda;
            double[] T = new double[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                T[i] = 1;
            }
            if (m_ctx.kernelChainActive && m_ctx.kernelChainMedium == medium && m_ctx.freePathChainTau != null)
            {
                T = (double[])m_ctx.freePathChainTau.Clone();
            }
            double u = rs.GenerateRandomNumber();
            double s, gamma;
            SampledSpectrum sigmaStep;
            if (!(T[0] > u) || !model.March(medium, ray, IsInf(length) ? double.PositiveInfinity : length, lambda, T, u, out s, out gamma, out sigmaStep))
            {
                return result;
            }
            Point3f point = ray.Apply((Float)s);
            MediumProperties mp = medium.SamplePoint(point, direction, lambda, m_ctx.time);
            if (!(bool)mp.Le)
            {
                return result;
            }
            SampledSpectrum sigma_t = mp.sigma_a + mp.sigma_s;
            double g0 = BlendedTransmittance.G(BlendedTransmittance.FInverse(T[0], gamma), gamma);
            double p0 = sigmaStep[0] * g0;
            if (!(p0 > 0))
            {
                return result;
            }
            m_ctx.emissionDensityUsed = true;
            SampledSpectrum density = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double gi = BlendedTransmittance.G(BlendedTransmittance.FInverse(T[i], gamma), gamma);
                result[i] = (Float)(gi / p0 * mp.sigma_a[i] * mp.Le[i]);
                density[i] = (Float)(sigmaStep[i] * gi / p0);
            }
            SampledSpectrum densityOfPath = m_ctx.emissionDensity * density;
            if (!(bool)densityOfPath)
            {
                return new SampledSpectrum(0f);
            }
            return m_ctx.EmissionPointWeight(point, sigma_t) * result / densityOfPath.Average();
        }

        private readonly BlendedTransmittance model;
    }
}

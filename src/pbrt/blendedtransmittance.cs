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
//   "string kernel" "fgf" with "float fgfhurst" in (-0.5, 0): the pink noise of the fractional Gaussian field of Guo, Chen, Hu, Yan, Guo and Liu (2019),
//                                whose line average of the extinction has the variance S_p(H) t^2H with S_p = S_w / (Gamma(2H + 3) |sin(pi H)|) (equations 19
//                                and 20) and the Gamma distribution of mean sigma_m and shape alpha(t) = sigma_m^2 / var: the transmittance of equation 24,
//                                T(t) = (1 + sigma_m t / alpha(t))^-alpha(t). It depends on the distance, not on a scale of the density, so it is not a mean of
//                                exponentials; as a function of the optical depth (t = tau / sigma_m, "float fgfextinction" the mean extinction sigma_m at density 1,
//                                "float fgfnoise" S_w, default 1) it is a transmittance like f above, with T'(0) = -1, and marches as one. The extension from
//                                the homogeneous medium to others by the optical depth is the assumption of Bitterli et al. (equation 5), not of Guo et al.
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
        // Whether the parameters are those of the pink noise of a fractional Gaussian field
        public static bool IsPinkNoise(ParameterDictionary parameters)
        {
            if (parameters.GetOneString("kernel", "exponential") != "fgf")
            {
                return false;
            }
            Float hurst = parameters.GetOneFloat("fgfhurst", 0.5f);
            return hurst > -0.5f && hurst < 0;
        }

        public static BlendedTransmittance Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Medium medium)
        {
            string model = parameters.GetOneString("transmittancemodel", "exponential");
            if (IsPinkNoise(parameters))
            {
                if (model != "exponential")
                {
                    ErrorExit(loc, "\"kernel\" \"fgf\" of pink noise has its own transmittance: do not give \"transmittancemodel\".");
                }
                return CreatePink(parameters, renderFromMedium, loc, medium);
            }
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

        private static BlendedTransmittance CreatePink(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Medium medium)
        {
            BlendedTransmittance result = new BlendedTransmittance();
            result.renderFromMedium = renderFromMedium;
            result.pink = true;
            double hurst = parameters.GetOneFloat("fgfhurst", 0.5f);
            double noise = parameters.GetOneFloat("fgfnoise", 1);
            double extinction = parameters.GetOneFloat("fgfextinction", 0);
            if (!(extinction > 0) && medium != null)
            {
                double sum = 0;
                for (int i = 0; i < 16; ++i)
                {
                    sum += medium.AggregateExtinction(SampledWavelengths.SampleUniform((i + 0.5f) / 16)).Average();
                }
                extinction = sum / 16;
            }
            if (!(extinction > 0) || !(noise > 0))
            {
                ErrorExit(loc, "\"kernel\" \"fgf\": \"fgfextinction\" (the mean extinction; taken from the medium where it knows it) and \"fgfnoise\" must be positive.");
            }
            double variance = noise / (Math.Exp(LogGamma(2 * hurst + 3)) * Math.Abs(Math.Sin(Math.PI * hurst)));
            result.pinkExponent = -2 * hurst;
            result.pinkScale = Math.Pow(extinction, 2 + 2 * hurst) / variance;
            result.constantGamma = 1;
            float diagonal = 1;
            result.marchStep = parameters.GetOneFloat("marchstep", diagonal / 64);
            if (!(result.marchStep > 0))
            {
                ErrorExit(loc, "\"marchstep\" must be positive.");
            }
            return result;
        }

        // The transmittance of the model at an optical depth (mode: that of the blend, and nothing for the pink noise), and its inverse and density
        public double Transmittance(double tau, double gamma)
        {
            return pink ? PinkF(tau) : F(tau, gamma);
        }

        public double TransmittanceInverse(double y, double gamma)
        {
            return pink ? PinkInverse(y) : FInverse(y, gamma);
        }

        public double Density(double tau, double gamma)
        {
            return pink ? PinkG(tau) : G(tau, gamma);
        }

        // alpha(tau) = pinkScale tau^p of the Gamma distribution of the line average (p = -2H); T = (1 + tau / alpha)^-alpha
        private double PinkF(double tau)
        {
            if (!(tau > 0))
            {
                return 1;
            }
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            double alpha = pinkScale * Math.Pow(tau, pinkExponent);
            return Math.Exp(-alpha * Math.Log(1 + tau / alpha));
        }

        // -dT/dtau = T ((p alpha / tau) ln(1 + tau / alpha) + (1 - p) / (1 + tau / alpha))
        private double PinkG(double tau)
        {
            if (!(tau > 0))
            {
                return 1;
            }
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            double alpha = pinkScale * Math.Pow(tau, pinkExponent);
            double x = tau / alpha;
            double T = Math.Exp(-alpha * Math.Log(1 + x));
            // (p alpha / tau) ln(1 + x) = p ln(1 + x) / x, which is p at x = 0)
            double first = x < 1e-8 ? pinkExponent : pinkExponent * Math.Log(1 + x) / x;
            return T * (first + (1 - pinkExponent) / (1 + x));
        }

        // The tau of T(tau) = y, by Newton's method kept inside a bracket (T falls monotonically from 1 to 0)
        private double PinkInverse(double y)
        {
            if (y >= 1)
            {
                return 0;
            }
            if (!(y > 0))
            {
                return double.PositiveInfinity;
            }
            double lo = 0, hi = Math.Max(1, -Math.Log(y));
            while (PinkF(hi) > y)
            {
                lo = hi;
                hi *= 2;
            }
            double tau = Math.Min(Math.Max(-Math.Log(y), lo), hi);
            for (int iteration = 0; iteration < 100; ++iteration)
            {
                double value = PinkF(tau) - y;
                if (value > 0)
                {
                    lo = tau;
                }
                else
                {
                    hi = tau;
                }
                double slope = PinkG(tau);
                double next = slope > 0 ? tau + value / slope : 0.5 * (lo + hi);
                if (!(next > lo && next < hi))
                {
                    next = 0.5 * (lo + hi);
                }
                if (Math.Abs(next - tau) <= 1e-14 * Math.Max(1, tau))
                {
                    tau = next;
                    break;
                }
                tau = next;
            }
            return tau;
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

        // The z of z exp(z) = exp(L), by Halley's method on g(z) = z + ln z - L (g' = 1 + 1 / z, g'' = -1 / z^2)
        private static double LambertWOfExp(double L)
        {
            double z = L >= 1 ? L - Math.Log(L) : Math.Exp(L) / (1 + Math.Exp(L));
            for (int iteration = 0; iteration < 40; ++iteration)
            {
                double g = z + Math.Log(z) - L;
                double d1 = 1 + 1 / z;
                double d2 = -1 / (z * z);
                double next = z - 2 * g * d1 / (2 * d1 * d1 - g * d2);
                if (!(next > 0))
                {
                    next = z / 2;
                }
                if (Math.Abs(next - z) <= 1e-14 * Math.Max(1, Math.Abs(z)))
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
        // distance is "hit" and where "T" is that at the hit. "gammaHit" and "sigmaHit" are the mode and the extinction of the step of the hit.
        // (The march keeps the optical depth that each transmittance inverts to under the mode of the step, which a step of the same mode only
        // adds to: the inverse is taken again only where the mode changes.)
        public bool March(Medium medium, Ray ray, double distance, SampledWavelengths lambda, double[] T, double u, out double hit, out double gammaHit,
                          out SampledSpectrum sigmaHit)
        {
            hit = 0;
            gammaHit = 0;
            sigmaHit = new SampledSpectrum(0f);
            MarchState state = new MarchState();
            state.tau = new double[NSpectrumSamples];
            state.gamma = -1;
            bool uniform = Volume.Uniform(medium);
            bool found = false;
            if (uniform && ConstantMode())
            {
                MediumProperties mp = medium.SamplePoint(ray.o, ray.d, lambda, ray.time);
                found = StepOf(ref state, T, mp.sigma_a + mp.sigma_s, constantGamma, 0, distance, u, ref hit, ref gammaHit, ref sigmaHit);
            }
            else
            {
                RayMajorantIterator iterator = medium.SampleRay(ray, (Float)distance, lambda, new ScratchBuffer());
                double last = 0;
                while (!found)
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
                    for (int n = 0; n < steps && !found; ++n)
                    {
                        double start = a + n * h;
                        Point3f middle = ray.Apply((Float)(start + h / 2));
                        MediumProperties mp = medium.SamplePoint(middle, ray.d, lambda, ray.time);
                        found = StepOf(ref state, T, mp.sigma_a + mp.sigma_s, Gamma(middle), start, start + h, u, ref hit, ref gammaHit, ref sigmaHit);
                    }
                }
            }
            // (the transmittance of each wavelength where the march ends)
            if (state.gamma >= 0)
            {
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    T[i] = Transmittance(state.tau[i], state.gamma);
                }
            }
            if (found)
            {
                T[0] = u;
            }
            return found;
        }

        private struct MarchState
        {
            public double[] tau;
            public double gamma;
        }

        // One step of the march of constant extinction and mode. Returns whether the first wavelength reaches u in it
        private bool StepOf(ref MarchState state, double[] T, SampledSpectrum sigma, double gamma, double start, double end, double u, ref double hit,
                            ref double gammaHit, ref SampledSpectrum sigmaHit)
        {
            if (state.gamma < 0)
            {
                // (the first step: the transmittance that comes in)
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    state.tau[i] = TransmittanceInverse(T[i], gamma);
                }
                state.gamma = gamma;
            }
            else if (gamma != state.gamma)
            {
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    state.tau[i] = TransmittanceInverse(Transmittance(state.tau[i], state.gamma), gamma);
                }
                state.gamma = gamma;
            }
            double length = end - start;
            if (u >= 0 && sigma[0] > 0 && u >= Transmittance(state.tau[0] + sigma[0] * length, gamma))
            {
                double h = Math.Min(Math.Max((TransmittanceInverse(u, gamma) - state.tau[0]) / sigma[0], 0), length);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    state.tau[i] += sigma[i] * h;
                }
                hit = start + h;
                gammaHit = gamma;
                sigmaHit = sigma;
                return true;
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                state.tau[i] += sigma[i] * length;
            }
            return false;
        }

        private Transform renderFromMedium;
        private double constantGamma;
        private float[] grid;
        private int nx, ny, nz;
        private Point3f boundsMin, boundsMax;
        private double marchStep;
        private bool pink;
        private double pinkExponent, pinkScale;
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
                double g0 = model.Density(model.TransmittanceInverse(T[0], gamma), gamma);
                double p0 = sigmaStep[0] * g0;
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    if (!(p0 > 0) || !(rho[i] > 0))
                    {
                        continue;
                    }
                    double gi = model.Density(model.TransmittanceInverse(T[i], gamma), gamma);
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
            double g0 = model.Density(model.TransmittanceInverse(T[0], gamma), gamma);
            double p0 = sigmaStep[0] * g0;
            if (!(p0 > 0))
            {
                return result;
            }
            m_ctx.emissionDensityUsed = true;
            SampledSpectrum density = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double gi = model.Density(model.TransmittanceInverse(T[i], gamma), gamma);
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

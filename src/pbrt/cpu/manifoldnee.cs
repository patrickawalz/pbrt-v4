// (not in pbrt-v4) cpu/manifoldnee.cs
//
// Manifold next event estimation (MNEE): the direct light of a point light or a distant light that reaches a surface through a chain of
// delta specular surfaces (a mirror, a smooth dielectric): the shadow ray of the ordinary estimator is blocked by the first of them, so the
// estimator found nothing, and a path from the surface cannot sample such a light by its scattering function. This file solves for the
// specular path between the surface and the light and gives the geometric term of its density.
//
// Ported from SuperLuxCore (a fork of LuxCoreRender; Copyright 1998-2026 by the authors of LuxCoreRender; Apache License, Version 2.0,
// http://www.apache.org/licenses/LICENSE-2.0): src/slg/engines/pathtracer_mnee.cpp (the solver, the chain solver, the chain discovery) and
// include/slg/engines/mneeseedcache.h (manifoldseedcache.cs). The algorithms are those of
//   Hanika, Droske, Fascione, "Manifold Next Event Estimation", 2015, and
//   Zeltner, Georgiev, Jakob, Gross, "Specular Manifold Sampling for Rendering High-Frequency Caustics and Glints", 2020 (the half vector
//   constraint and the geometric term; the reference implementation manifold_ss.cpp of SMS);
// the Jacobian of the constraint is the analytic one of the half vector with the curvature terms of the differentials of the surface; the
// chain of N vertices solves a block tridiagonal system (Kaplanyan et al. 2014, "Path Space Regularization"/"Natural Constrained
// Optimization of Specular Chains": the block Thomas recursion).
//
// What is not ported from LuxCore: the vertices of the BSSRDF boundary of the Cycles materials (MneeInitCyclesVertex and the localTrace of the
// solver: they need the cyclesbssrdf materials), the seeds of the photon tracer (this renderer has no photon GI), the kernels of the GPU, and the
// switches of the environment that print statistics and debug lines.
//
// The conventions of this renderer: the mirror is a smooth ConductorBxDF, the glass is a smooth DielectricBxDF; the dispersion of a dielectric is
// that of the sampled index of the wavelengths (the secondary wavelengths are terminated where the index is sampled): the manifold is solved for
// the hero wavelength and the estimate keeps its bin (ManifoldChain.KeepHero).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // The 2 x 2 algebra of the constraint
    public struct ManifoldVec2
    {
        public Float x, y;
    }

    public struct ManifoldMat2
    {
        public Float a11, a12, a21, a22;

        public static ManifoldMat2 Zero()
        {
            return new ManifoldMat2();
        }

        public static ManifoldMat2 Identity()
        {
            ManifoldMat2 m = new ManifoldMat2();
            m.a11 = 1;
            m.a22 = 1;
            return m;
        }

        public Float Determinant()
        {
            return a11 * a22 - a12 * a21;
        }

        public ManifoldMat2 Inverse(Float det)
        {
            ManifoldMat2 m = new ManifoldMat2();
            m.a11 = a22 / det;
            m.a12 = -a12 / det;
            m.a21 = -a21 / det;
            m.a22 = a11 / det;
            return m;
        }

        public static ManifoldMat2 operator *(ManifoldMat2 A, ManifoldMat2 B)
        {
            ManifoldMat2 m = new ManifoldMat2();
            m.a11 = A.a11 * B.a11 + A.a12 * B.a21;
            m.a12 = A.a11 * B.a12 + A.a12 * B.a22;
            m.a21 = A.a21 * B.a11 + A.a22 * B.a21;
            m.a22 = A.a21 * B.a12 + A.a22 * B.a22;
            return m;
        }

        public static ManifoldMat2 operator -(ManifoldMat2 A, ManifoldMat2 B)
        {
            ManifoldMat2 m = new ManifoldMat2();
            m.a11 = A.a11 - B.a11;
            m.a12 = A.a12 - B.a12;
            m.a21 = A.a21 - B.a21;
            m.a22 = A.a22 - B.a22;
            return m;
        }

        public ManifoldVec2 Apply(ManifoldVec2 v)
        {
            ManifoldVec2 r = new ManifoldVec2();
            r.x = a11 * v.x + a12 * v.y;
            r.y = a21 * v.x + a22 * v.y;
            return r;
        }
    }

    // A vertex of the specular chain on the surface of a caster (the ManifoldVertex of Zeltner restricted to what the solver needs)
    public struct ManifoldVertex
    {
        public Point3f p;
        public Vector3f dpdu, dpdv;
        public Normal3f n, gn, dndu, dndv;
        // The orthonormal tangents (make_orthonormal)
        public Vector3f s, t;
        // The relative index (interior over exterior), 1 for a conductor
        public Float eta;
        // Whether dpdu, dpdv, dndu and dndv are the derivatives of the surface and of its unit normal at the point (a triangle, a sphere, a
        // cylinder, a disk): the geometric term of a chain is then made of them in double precision (manifoldchainterm.cs)
        public bool exact;
    }

    // The end of the specular connection: a point (a point light, a spot light: wo = Normalize(pos - x1) moves with the vertex), or a direction
    // (a distant light: wo is the fixed direction to the light, and the Jacobian of the end is taken in the space of the directions)
    public struct ManifoldEndpoint
    {
        public Point3f pos;
        public Vector3f dir;
        public bool isDir;
        // (smspartition.cs) The light that the endpoint is a point of: the prior of the seeds is of a light
        public Light light;
    }

    // A point of a specular surface that the solver traced: the interaction, the scattering function there and what the vertex of a chain
    // needs of the material
    public sealed class ManifoldSurface
    {
        public SurfaceInteraction intr;
        public BSDF bsdf;
        public Material material;
        public DielectricBxDF dielectric;
        public ConductorBxDF conductor;
        // The relative index at the wavelength that the manifold is solved for (the hero wavelength), 1 for a conductor
        public Float etaVertex;
        // The index of the material varies with the wavelength: the constraint holds at the hero wavelength only
        public bool dispersive;

        // A smooth dielectric taken as the mirror that its reflection is: the constraint of the reflection (etaVertex 1), the factor and the probability of the
        // reflection of its Fresnel term (one vertex connections; the chains of 2 or more vertices refract at the dielectrics)
        public bool reflects;

        public bool IsMirror()
        {
            return conductor != null || reflects;
        }

        public ManifoldSurface Reflecting()
        {
            ManifoldSurface surface = (ManifoldSurface)MemberwiseClone();
            surface.reflects = true;
            surface.etaVertex = 1;
            surface.dispersive = false;
            return surface;
        }

        // The surface in the mode of a path whose two segments at it have the cosines of the product `sides` to its normal: a dielectric with both on one
        // side reflected
        public ManifoldSurface ForSides(Float sides)
        {
            return dielectric != null && !reflects && sides > 0 ? Reflecting() : this;
        }

        // The same material at another point of the surface (the solved vertex)
        public ManifoldSurface At(SurfaceInteraction atIntr, BSDF atBsdf)
        {
            ManifoldSurface surface = (ManifoldSurface)MemberwiseClone();
            surface.intr = atIntr;
            surface.bsdf = atBsdf;
            return surface;
        }

        // The surface as a specular vertex of a chain: a smooth conductor (a mirror) or a smooth dielectric that bends the light (the
        // MIRROR and the GLASS of LuxCore), else null. `lambdaAfter` is the wavelengths after the scattering function was made.
        public static ManifoldSurface Create(SurfaceInteraction intr, BSDF bsdf, SampledWavelengths lambdaBefore, SampledWavelengths lambdaAfter)
        {
            if (!bsdf)
            {
                return null;
            }
            ManifoldSurface surface = new ManifoldSurface();
            surface.intr = intr;
            surface.bsdf = bsdf;
            surface.material = intr.material;
            BxDF bxdf = bsdf.GetBxDF();
            if (bxdf is ConductorBxDF conductor && conductor.IsSpecular())
            {
                surface.conductor = conductor;
                surface.etaVertex = 1;
                return surface;
            }
            if (bxdf is DielectricBxDF dielectric && dielectric.IsSpecular() && dielectric.Eta() > 0 && dielectric.Eta() != 1)
            {
                surface.dielectric = dielectric;
                surface.etaVertex = dielectric.Eta();
                surface.dispersive = !lambdaBefore.SecondaryTerminated() && lambdaAfter.SecondaryTerminated();
                return surface;
            }
            return null;
        }
    }

    // What the solver asks of the scene: the first surface along a ray (the passes through of the surfaces without a material, and of the
    // materials that the shadow rays pass, are the tracer's), the surface found below a point (to project a vertex on its surface)
    public abstract class ManifoldTracer
    {
        // The first surface along the ray that has a scattering function, up to tMax. False when no surface does. `surface` is null where
        // the surface is not a specular vertex of a chain (the scattering function of it can be had from `intr`/`bsdf`).
        public abstract bool Trace(Ray ray, Float tMax, out SurfaceInteraction intr, out BSDF bsdf);

        // The surface that the wavelengths see: the dispersion of the material terminates the secondary wavelengths of this copy
        public abstract SampledWavelengths PathWavelengths();

        public abstract SampledWavelengths WorkingWavelengths();

        // The specular vertex at the point of the surface that was found
        public ManifoldSurface Specular(SurfaceInteraction intr, BSDF bsdf)
        {
            return ManifoldSurface.Create(intr, bsdf, PathWavelengths(), WorkingWavelengths());
        }
    }

    // One vertex of the chain
    public struct ManifoldChainVertex
    {
        public ManifoldVertex v;
        // The relative index of the material (1 for a conductor); the constraint turns it over where the previous point is on the side of
        // -gn, as the residual of a single vertex does
        public Float etaVertex;
        public bool dispersive;
        public ManifoldSurface surface;
    }

    // The block of three 2 x 2 matrices of a vertex of the tridiagonal Jacobian of the chain: x_{i-1}, x_i, x_{i+1}
    public struct ManifoldJacobianBlock
    {
        public ManifoldMat2 prev, cur, next;
    }

    // The counts of the outcomes of the solves, printed at the end of the process with the environment variable MAGI_MNEE_STATS (the
    // statistics of LuxCore's LUX_MNEE_SEED_STATS)
    public static class ManifoldStats
    {
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> counts = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();
        public static readonly bool enabled = Environment.GetEnvironmentVariable("MAGI_MNEE_STATS") != null;
        // MAGI_MNEE_ITER: the residual of every iteration of the chain solver (LUX_MNEE_ITER of LuxCore)
        public static readonly bool iterationTrace = Environment.GetEnvironmentVariable("MAGI_MNEE_ITER") != null;

        static ManifoldStats()
        {
            if (enabled)
            {
                AppDomain.CurrentDomain.ProcessExit += (object sender, EventArgs e) =>
                {
                    List<string> keys = new List<string>(counts.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    foreach (string key in keys)
                    {
                        Console.Error.WriteLine("[MNEE] " + key + " = " + counts[key]);
                    }
                };
            }
        }

        public static void Count(string what)
        {
            if (enabled)
            {
                counts.AddOrUpdate(what, 1, (string k, long v) => v + 1);
            }
        }

        public static void Count(string what, long amount)
        {
            if (enabled)
            {
                counts.AddOrUpdate(what, amount, (string k, long v) => v + amount);
            }
        }
    }

    public static unsafe partial class ManifoldSolver
    {
        static readonly bool forceTracedTerm = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAGI_CHAIN_TERM_TRACED"));
        public const int MaxChainVertices = 4;
        // The iterations of a solve in a cell with repeated failures (a probe)
        public const int FailProbeIterations = 8;
        // The two steps of a Newton iteration that improve the residual by less than 25%: it crawls towards a root that is not reachable
        public const Float CrawlRatio = 0.75f;
        public const Float SolveTolerance = 3e-4f;

        // The error of the position that the last successful SolveSingleVertex of the thread left (see there)
        [ThreadStatic] public static Float LastSolveSlack;
        // (smspartition.cs) The trust region of the walk that runs: a vertex of the iteration outside it ends the walk. Null for a walk without one.
        [ThreadStatic] public static SmsTrustRegion trustRegion;

        // The default of "smsmaxiterations" and of "smsmaxspecular"
        public const int DefaultMaxIterations = 12;
        public const int DefaultMaxSpecular = 4;

        static Vector3f AsVector(Normal3f n)
        {
            return new Vector3f(n.x, n.y, n.z);
        }

        static Normal3f AsNormal(Vector3f v)
        {
            return new Normal3f(v.x, v.y, v.z);
        }

        // The coordinate system of the Cycles-like frame of LuxCore (MneeCoordinateSystem)
        public static void CoordinateSystem(Vector3f n, out Vector3f s, out Vector3f t)
        {
            if (Math.Abs(n.x) > Math.Abs(n.y))
            {
                Float invNorm = 1 / std.sqrt(n.x * n.x + n.z * n.z);
                s = new Vector3f(-n.z * invNorm, 0, n.x * invNorm);
            }
            else
            {
                Float invNorm = 1 / std.sqrt(n.y * n.y + n.z * n.z);
                s = new Vector3f(0, n.z * invNorm, -n.y * invNorm);
            }
            t = Cross(n, s);
        }

        // The orthonormal parameterization of the surface (make_orthonormal of Zeltner's ManifoldVertex)
        static void Orthonormalize(ref ManifoldVertex v)
        {
            Float invNorm1 = 1 / std.sqrt(LengthSquared(v.dpdu));
            v.dpdu *= invNorm1;
            v.dndu = new Normal3f(v.dndu.x * invNorm1, v.dndu.y * invNorm1, v.dndu.z * invNorm1);

            Float dp = Dot(v.dpdu, v.dpdv);
            Vector3f dpdvTmp = v.dpdv - dp * v.dpdu;
            Normal3f dndvTmp = new Normal3f(v.dndv.x - dp * v.dndu.x, v.dndv.y - dp * v.dndu.y, v.dndv.z - dp * v.dndu.z);
            Float invNorm2 = 1 / std.sqrt(LengthSquared(dpdvTmp));
            v.dpdv = dpdvTmp * invNorm2;
            v.dndv = new Normal3f(dndvTmp.x * invNorm2, dndvTmp.y * invNorm2, dndvTmp.z * invNorm2);

            // The tangents of the constraint are perpendicular to the shading normal (the s and t of Zeltner's ManifoldVertex): the half vector is
            // along that normal where both of its components along them vanish. dpdu and dpdv stay those of the surface itself, which the
            // derivatives dndu and dndv belong to and whose area the geometric term has.
            Vector3f normal = AsVector(v.n);
            Vector3f s = v.dpdu - normal * Dot(normal, v.dpdu);
            if (LengthSquared(s) < 1e-12f)
            {
                s = v.dpdu;
            }
            s = Normalize(s);
            Vector3f t = Cross(normal, s);
            if (Dot(t, v.dpdv) < 0)
            {
                t = -t;
            }
            v.s = s;
            v.t = t;
        }

        // The vertex at an intersection (MneeInitVertex): the differentials of the shading geometry, the shading normal and the geometric normal
        public static ManifoldVertex InitVertex(SurfaceInteraction intr, Float eta)
        {
            ManifoldVertex v = new ManifoldVertex();
            v.p = intr.p();
            // (the differentials of the surface, not those of the shading geometry: a triangle with normals at its corners has the second shading
            // tangent turned to the normal cross the first, which is not the direction that dndv is the derivative along)
            v.dpdu = intr.dpdu;
            v.dpdv = intr.dpdv;
            v.n = intr.shading.n;
            v.gn = intr.n;
            v.dndu = intr.shading.dndu;
            v.dndv = intr.shading.dndv;
            // (a triangle with normals at its corners: the derivatives are those of the interpolated normal m, and the normal is m / |m|, whose
            // derivative is (dm - n (n . dm)) / |m|. Without this the curvature, and with it the geometric term, is off by the square of the
            // angle between the corner normals: about one percent on a coarse mesh.)
            v.exact = intr.shading.differentialsExact;
            if (intr.shading.interpolatedNormalLength > 0)
            {
                Float inverse = 1 / intr.shading.interpolatedNormalLength;
                v.dndu = (v.dndu - v.n * Dot(v.n, v.dndu)) * inverse;
                v.dndv = (v.dndv - v.n * Dot(v.n, v.dndv)) * inverse;
            }
            v.eta = eta;

            // A mesh without parameterization has degenerate differentials: an orthonormal flat frame around the shading normal takes its
            // place (the curvature is lost there: the mesh is flat for the solver)
            Float dpduLenSq = LengthSquared(v.dpdu);
            Float dpdvLenSq = LengthSquared(v.dpdv);
            Float dpduDpdv = Dot(v.dpdu, v.dpdv);
            if (dpduLenSq < 1e-24f || dpdvLenSq < 1e-24f || dpduDpdv * dpduDpdv > 0.9999f * 0.9999f * dpduLenSq * dpdvLenSq)
            {
                CoordinateSystem(AsVector(v.n), out Vector3f s, out Vector3f t);
                v.dpdu = s;
                v.dpdv = t;
                v.dndu = new Normal3f(0, 0, 0);
                v.dndv = new Normal3f(0, 0, 0);
                v.exact = false;
            }
            Orthonormalize(ref v);
            return v;
        }

        // The vertex of a seed of the cache: the point and the normal, a flat frame (the first proposal projects it on the surface again)
        public static bool InitSeedVertex(Point3f p, Normal3f n, Float eta, out ManifoldVertex v)
        {
            v = new ManifoldVertex();
            v.p = p;
            v.n = n;
            v.gn = n;
            CoordinateSystem(AsVector(n), out v.dpdu, out v.dpdv);
            v.dndu = new Normal3f(0, 0, 0);
            v.dndv = new Normal3f(0, 0, 0);
            v.eta = eta;
            Orthonormalize(ref v);
            return true;
        }

        // The half vector constraint: h = wi + eta wo (negated for eta != 1), C = (h . s, h . t); false for a degenerate configuration
        public static bool Residual(Point3f x0p, ManifoldEndpoint ep, ManifoldVertex vtx, out ManifoldVec2 C, Float etaOverride = 0,
                                    Float minDistance = 1e-3f)
        {
            C = default;
            Vector3f wi = x0p - vtx.p;
            Float r01 = Length(wi);
            if (r01 < minDistance)
            {
                return false;
            }
            wi /= r01;

            Vector3f wo;
            if (ep.isDir)
            {
                wo = ep.dir;
            }
            else
            {
                wo = ep.pos - vtx.p;
                Float r12 = Length(wo);
                if (r12 < minDistance)
                {
                    return false;
                }
                wo /= r12;
            }

            Float eta = etaOverride > 0 ? etaOverride : vtx.eta;
            if (Dot(wi, vtx.gn) < 0)
            {
                eta = 1 / eta;
            }
            Vector3f h = wi + eta * wo;
            if (eta != 1)
            {
                h = -h;
            }
            h *= 1 / Length(h);

            C.x = Dot(vtx.s, h);
            C.y = Dot(vtx.t, h);
            return true;
        }

        // The residual with its Jacobian and the geometric term (Zeltner's geometric_term, with the curvature terms of the differentials):
        // dw0/dx1 |det(inv(J1) J2)|; J1 is the Jacobian of the constraint of the vertex (the Newton step), J2 the one of the end
        public static Float GeometricTermWithJacobians(Point3f x0p, ManifoldEndpoint ep, ManifoldVertex vtx, out ManifoldMat2 jacVertex,
                                                       out Float det1Out, out Float det2Out, out ManifoldVec2 residualOut, out bool residualOk,
                                                       Float minDistance = 1e-3f)
        {
            jacVertex = default;
            det1Out = 0;
            det2Out = 0;
            residualOut = default;
            residualOk = false;
            Vector3f wi = x0p - vtx.p;
            Float r01 = Length(wi);
            if (r01 < minDistance)
            {
                return 0;
            }
            wi /= r01;

            Vector3f wo;
            Float r12 = 0;
            if (ep.isDir)
            {
                wo = ep.dir;
            }
            else
            {
                wo = ep.pos - vtx.p;
                r12 = Length(wo);
                if (r12 < minDistance)
                {
                    return 0;
                }
                wo /= r12;
            }

            Float eta = vtx.eta;
            if (Dot(wi, vtx.gn) < 0)
            {
                eta = 1 / eta;
            }
            Vector3f h = wi + eta * wo;
            if (eta != 1)
            {
                h = -h;
            }
            Float hLen = Length(h);
            if (hLen < 1e-9f)
            {
                // wi = -eta wo: no direction of constraint
                return 0;
            }
            Float ilh = 1 / hLen;
            h *= ilh;
            residualOk = true;
            residualOut.x = Dot(vtx.s, h);
            residualOut.y = Dot(vtx.t, h);
            // The coupling of wo to x1: for a point wo = Normalize(pos - x1) moves with x1; for a direction it is constant (the terms of the
            // motion of wo drop out of J1)
            Float ilo = ep.isDir ? 0 : (1 / r12) * eta * ilh;
            Float ili = (1 / r01) * ilh;

            Vector3f s = vtx.s;
            Vector3f t = vtx.t;

            // dC/dx1 (the vertex, with the terms of the curvature)
            Vector3f dhDdu = -vtx.dpdu * (ili + ilo) + wi * (Dot(wi, vtx.dpdu) * ili) + wo * (Dot(wo, vtx.dpdu) * ilo);
            Vector3f dhDdv = -vtx.dpdv * (ili + ilo) + wi * (Dot(wi, vtx.dpdv) * ili) + wo * (Dot(wo, vtx.dpdv) * ilo);
            dhDdu -= h * Dot(dhDdu, h);
            dhDdv -= h * Dot(dhDdv, h);
            if (eta != 1)
            {
                dhDdu = -dhDdu;
                dhDdv = -dhDdv;
            }
            Float dotHN = Dot(h, vtx.n);
            Float dotHDndu = Dot(h, vtx.dndu);
            Float dotHDndv = Dot(h, vtx.dndv);
            Float dotDpduN = Dot(vtx.dpdu, vtx.n);
            Float dotDpdvN = Dot(vtx.dpdv, vtx.n);
            ManifoldMat2 j1 = new ManifoldMat2();
            j1.a11 = Dot(dhDdu, s) - Dot(vtx.dpdu, vtx.dndu) * dotHN - dotDpduN * dotHDndu;
            j1.a12 = Dot(dhDdv, s) - Dot(vtx.dpdu, vtx.dndv) * dotHN - dotDpduN * dotHDndv;
            j1.a21 = Dot(dhDdu, t) - Dot(vtx.dpdv, vtx.dndu) * dotHN - dotDpdvN * dotHDndu;
            j1.a22 = Dot(dhDdv, t) - Dot(vtx.dpdv, vtx.dndv) * dotHN - dotDpdvN * dotHDndv;

            // dC/dx2: the end moves on its own measure. For a point the frame is perpendicular to the direction from the light to the vertex
            // (-wo); moving the position by eps s2 turns wo by (s2 - wo (wo . s2)) / r12, the factor ilo. For a direction the end is the
            // direction itself, so the factor is eta ilh (the 1/r12 of the position does not apply).
            Vector3f dLight = -wo;
            CoordinateSystem(dLight, out Vector3f s2, out Vector3f t2);
            Float ilo2 = ep.isDir ? eta * ilh : ilo;
            Vector3f dhDdu2 = ilo2 * (s2 - wo * Dot(wo, s2));
            Vector3f dhDdv2 = ilo2 * (t2 - wo * Dot(wo, t2));
            dhDdu2 -= h * Dot(dhDdu2, h);
            dhDdv2 -= h * Dot(dhDdv2, h);
            if (eta != 1)
            {
                dhDdu2 = -dhDdu2;
                dhDdv2 = -dhDdv2;
            }
            ManifoldMat2 j2 = new ManifoldMat2();
            j2.a11 = Dot(dhDdu2, s);
            j2.a12 = Dot(dhDdv2, s);
            j2.a21 = Dot(dhDdu2, t);
            j2.a22 = Dot(dhDdv2, t);

            Float det1 = j1.Determinant();
            Float det2 = j2.Determinant();
            jacVertex = j1;
            det1Out = det1;
            det2Out = det2;
            if (Math.Abs(det1) < 1e-9f || Math.Abs(det2) < 1e-15f)
            {
                return 0;
            }

            Float dx1Dx2 = Math.Abs(det2 / det1);
            Vector3f d01 = x0p - vtx.p;
            Float r01sq = LengthSquared(d01);
            Float dw0Dx1 = Math.Abs(Dot(d01, vtx.gn)) / (std.sqrt(r01sq) * r01sq);
            return dw0Dx1 * dx1Dx2;
        }

        // The surface below a point that was moved off it (MneeReproject): the ray starts a little above the surface along the geometric
        // normal and goes against it
        public static bool Reproject(ManifoldTracer tracer, Point3f pOff, Normal3f gn, Float gap, Float time, out SurfaceInteraction intr,
                                     out BSDF bsdf)
        {
            Point3f origin = pOff + gap * AsVector(gn);
            Ray ray = new Ray(origin, -AsVector(gn), time);
            return tracer.Trace(ray, Infinity, out intr, out bsdf);
        }

        // The ray origin of a trace from an interaction (the offset of the origin, as the scattering function does)
        public static Point3f RayOrigin(Interaction x0, Vector3f d)
        {
            return x0.OffsetRayOrigin(d);
        }

        // The Newton solve of the specular constraint between x0 and the end, for one vertex (Zeltner's newton_solver, n_offset = 0, step
        // scale 1): used by the estimate of the eye side and by the connection of the light side to the camera. On success `vtx` and
        // `finalHit` are the solved vertex. A seed of the cache (hasSeed) replaces the seeding by the line and the mirror.
        public static bool SolveSingleVertex(ManifoldTracer tracer, Interaction x0, Float time, ManifoldEndpoint ep, ManifoldSurface shadowHit,
                                             Float etaVertex, int maxIterations, bool hasSeed, ManifoldVertex seed, out ManifoldVertex vtx,
                                             out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float gOut, out Float det1Out,
                                             out Float det2Out, bool shiftSeed = true)
        {
            Point3f x0p = x0.p();
            gOut = 0;
            det1Out = 0;
            det2Out = 0;
            if (hasSeed)
            {
                vtx = seed;
            }
            else
            {
                vtx = InitVertex(shadowHit.intr, etaVertex);
            }
            finalIntr = shadowHit.intr;
            finalBsdf = shadowHit.bsdf;

            // The seed of the line lies on the line from x0 to the end, where the half vector degenerates (h = (1 - eta) wi). For a mirror
            // (eta = 1) the line carries no information and the iteration diverges from it: the reflection chain is seeded by the first
            // hit of the ray from x0 to the end mirrored across the tangent plane at the point that blocked the ray (the "Modified MNEE" of
            // Zeltner: exact for a flat mirror, the best local approximation for a curved one). For eta != 1 the line is a good seed.
            if (!hasSeed && etaVertex == 1)
            {
                Normal3f gn1 = shadowHit.intr.n;
                Point3f x1Line = shadowHit.intr.p();
                Vector3f dSeed;
                if (ep.isDir)
                {
                    // The end is at infinity along the mirrored direction
                    dSeed = ep.dir - 2 * Dot(ep.dir, gn1) * AsVector(gn1);
                }
                else
                {
                    Vector3f x1ToLight = ep.pos - x1Line;
                    Float proj = 2 * Dot(x1ToLight, gn1);
                    Vector3f mirroredLight = new Vector3f(ep.pos.x, ep.pos.y, ep.pos.z) - proj * AsVector(gn1);
                    dSeed = Normalize(mirroredLight - new Vector3f(x0p.x, x0p.y, x0p.z));
                }
                Ray seedRay = new Ray(RayOrigin(x0, dSeed), dSeed, time);
                if (tracer.Trace(seedRay, Infinity, out SurfaceInteraction seedIntr, out BSDF seedBsdf) && SameObject(seedIntr, shadowHit.intr))
                {
                    vtx = InitVertex(seedIntr, etaVertex);
                }
            }

            // A small deterministic offset in the tangent plane so that the first half vector never degenerates (an end off the axis that is
            // still on the line from x0 to the centre). It selects the basin only: the solve is pulled to the exact solution.
            // (a seed that is a solution already, the exact solutions of analyticmirror.cs, is not moved)
            if (shiftSeed)
            {
                Float seedShift = Math.Max(1e-4f, 1e-3f * Distance(x0p, vtx.p));
                vtx.p += (vtx.dpdu + vtx.dpdv) * (seedShift / std.sqrt(2f));
            }

            bool solved = false;
            Float beta = 1;
            int crawlStrikes = 0;
            ManifoldVec2 residual = default;
            ManifoldMat2 jac = default;
            Float lastG = 0, lastDet1 = 0, lastDet2 = 0;
            int iteration = 0;

            while (iteration < maxIterations)
            {
                // One half vector for the residual and the Jacobian; `residualOk` tells "no valid h" (the residual fails: bail) from "g = 0
                // for a singular Jacobian" (still an attempt of Newton)
                Float g = GeometricTermWithJacobians(x0p, ep, vtx, out jac, out lastDet1, out lastDet2, out residual, out bool residualOk);
                lastG = g;
                if (!residualOk)
                {
                    ManifoldStats.Count("single-fail-residual");
                    break;
                }
                Float resNorm = std.sqrt(residual.x * residual.x + residual.y * residual.y);
                if (ManifoldStats.iterationTrace)
                {
                    Console.Error.WriteLine("[SV] it " + iteration + " res " + resNorm + " beta " + beta + " x0 " + x0p + " v " + vtx.p + " eta " + etaVertex);
                }
                if (resNorm < SolveTolerance)
                {
                    solved = true;
                    break;
                }

                Float det = jac.Determinant();
                if (Math.Abs(det) < 1e-9f)
                {
                    ManifoldStats.Count("single-fail-det");
                    break;
                }
                ManifoldMat2 invJac = jac.Inverse(det);
                ManifoldVec2 dX = invJac.Apply(residual);
                // Near the singular configurations (det J1 -> 0 along the axis of the mirror) the step is the direction of descent but its
                // length explodes: it is capped to a part of the distance of the vertex, and the line search finds the decrease
                Float dXNorm = std.sqrt(dX.x * dX.x + dX.y * dX.y);
                Float dXMax = 0.25f * Distance(x0p, vtx.p);
                if (dXNorm > dXMax)
                {
                    dX.x *= dXMax / dXNorm;
                    dX.y *= dXMax / dXNorm;
                }

                // The line search accepts the step when the residual decreases and the projection stays on the same object (the residual of
                // the half vector is strongly nonlinear for a coarse seed: the search keeps the iteration in the basin of Newton)
                bool stepAccepted = false;
                bool crawled = false;
                while (beta > 1e-2f)
                {
                    Point3f pProp = vtx.p - beta * (vtx.dpdu * dX.x + vtx.dpdv * dX.y);
                    Vector3f dProp = Normalize(pProp - x0p);
                    Ray propRay = new Ray(RayOrigin(x0, dProp), dProp, time);
                    if (!tracer.Trace(propRay, Infinity, out SurfaceInteraction propIntr, out BSDF propBsdf))
                    {
                        // The proposal left every surface (past the silhouette of the caster as x0 sees it): halving beta lands on the
                        // mesh again, so it is a rejected step
                        beta *= 0.5f;
                        ++iteration;
                        continue;
                    }
                    if (!SameObject(propIntr, shadowHit.intr))
                    {
                        beta *= 0.5f;
                        ++iteration;
                        continue;
                    }
                    ManifoldVertex vProp = InitVertex(propIntr, etaVertex);
                    if (!Residual(x0p, ep, vProp, out ManifoldVec2 resProp))
                    {
                        beta *= 0.5f;
                        ++iteration;
                        continue;
                    }
                    Float resPropNorm = std.sqrt(resProp.x * resProp.x + resProp.y * resProp.y);
                    if (resPropNorm < resNorm)
                    {
                        // The crawl bail: near a root the residual collapses quadratically, so two steps in a row with a decrease below 25%
                        // mean that the walk crawls across the facets to a root that cannot be reached
                        if (resPropNorm > CrawlRatio * resNorm)
                        {
                            if (++crawlStrikes >= 2)
                            {
                                crawled = true;
                                break;
                            }
                        }
                        else
                        {
                            crawlStrikes = 0;
                        }
                        beta = Math.Min(1f, 2 * beta);
                        vtx = vProp;
                        finalIntr = propIntr;
                        finalBsdf = propBsdf;
                        stepAccepted = true;
                        break;
                    }
                    beta *= 0.5f;
                    ++iteration;
                }
                if (crawled || !stepAccepted)
                {
                    ManifoldStats.Count(crawled ? "single-fail-crawl" : "single-fail-nostep");
                    break;
                }
                if (trustRegion != null && !trustRegion.Contains(vtx.p))
                {
                    // (the trust region of the partition of the sample space: the walk that leaves it failed)
                    ManifoldStats.Count("single-fail-trust");
                    break;
                }
                ++iteration;
            }

            // The solve stops where the residual is under the tolerance, which leaves the vertex off the solution by the residual over the Jacobian: more than the
            // tolerance with which specular manifold sampling takes two walks for the same solution where the Jacobian is small. A few steps of Newton more (the
            // quadratic convergence takes the residual to the precision of the arithmetic) make the walks of one solution end on it
            if (solved)
            {
                for (int polish = 0; polish < 3; ++polish)
                {
                    Float polishG = GeometricTermWithJacobians(x0p, ep, vtx, out ManifoldMat2 polishJac, out Float polishDet1, out Float polishDet2,
                                                               out ManifoldVec2 polishResidual, out bool polishOk);
                    if (!polishOk)
                    {
                        break;
                    }
                    lastG = polishG;
                    lastDet1 = polishDet1;
                    lastDet2 = polishDet2;
                    Float polishNorm = std.sqrt(polishResidual.x * polishResidual.x + polishResidual.y * polishResidual.y);
                    Float polishDeterminant = polishJac.Determinant();
                    if (polishNorm < 1e-6f || Math.Abs(polishDeterminant) < 1e-9f)
                    {
                        break;
                    }
                    ManifoldVec2 polishStep = polishJac.Inverse(polishDeterminant).Apply(polishResidual);
                    Point3f polishPoint = vtx.p - (vtx.dpdu * polishStep.x + vtx.dpdv * polishStep.y);
                    Vector3f polishDirection = Normalize(polishPoint - x0p);
                    Ray polishRay = new Ray(RayOrigin(x0, polishDirection), polishDirection, time);
                    if (!tracer.Trace(polishRay, Infinity, out SurfaceInteraction polishIntr, out BSDF polishBsdf) || !SameObject(polishIntr, shadowHit.intr))
                    {
                        break;
                    }
                    ManifoldVertex polishVertex = InitVertex(polishIntr, etaVertex);
                    if (!Residual(x0p, ep, polishVertex, out ManifoldVec2 polishNext) ||
                        std.sqrt(polishNext.x * polishNext.x + polishNext.y * polishNext.y) >= polishNorm)
                    {
                        break;
                    }
                    vtx = polishVertex;
                    finalIntr = polishIntr;
                    finalBsdf = polishBsdf;
                }
            }

            // The error of the position of the solution, that the residual left over the Jacobian: near a fold of the caustic (a Jacobian that is nearly singular)
            // it is larger than the tolerance with which specular manifold sampling takes two walks for the same solution
            LastSolveSlack = 0;
            if (solved)
            {
                Float slackG = GeometricTermWithJacobians(x0p, ep, vtx, out ManifoldMat2 slackJac, out Float slackDet1, out Float slackDet2,
                                                          out ManifoldVec2 slackResidual, out bool slackOk);
                if (slackOk)
                {
                    lastG = slackG;
                    lastDet1 = slackDet1;
                    lastDet2 = slackDet2;
                    Float slackDeterminant = slackJac.Determinant();
                    Float slackNorm = std.sqrt(slackResidual.x * slackResidual.x + slackResidual.y * slackResidual.y);
                    if (Math.Abs(slackDeterminant) > 1e-12f)
                    {
                        ManifoldMat2 slackInverse = slackJac.Inverse(slackDeterminant);
                        Float inverseNorm = std.sqrt(slackInverse.a11 * slackInverse.a11 + slackInverse.a12 * slackInverse.a12 +
                                                     slackInverse.a21 * slackInverse.a21 + slackInverse.a22 * slackInverse.a22);
                        LastSolveSlack = inverseNorm * Math.Max(slackNorm, 1e-6f) * Math.Max(Length(vtx.dpdu), Length(vtx.dpdv));
                    }
                    else
                    {
                        LastSolveSlack = Infinity;
                    }
                    // (never more than a part of the distance, where two solutions are two)
                    LastSolveSlack = Math.Min(LastSolveSlack, 0.02f * Distance(x0p, vtx.p));
                }
            }

            // (the solution that the polish moved out of the trust region is not one that the walk found)
            if (solved && trustRegion != null && !trustRegion.Contains(vtx.p))
            {
                ManifoldStats.Count("single-fail-trust");
                solved = false;
            }

            // On success the last iteration's g and determinants are those of the solved vertex
            if (solved)
            {
                gOut = lastG;
                det1Out = lastDet1;
                det2Out = lastDet2;
            }
            return solved;
        }

        // The same object (the mesh index of LuxCore): the same material and the same area light
        public static bool SameObject(SurfaceInteraction a, SurfaceInteraction b)
        {
            return ReferenceEquals(a.material, b.material) && ReferenceEquals(a.areaLight, b.areaLight);
        }

        //--------------------------------------------------------------------------------------------------------------------------
        // The chain of N >= 2 delta specular vertices:  x0 -> x1 -> ... -> xN -> y
        //
        // One half vector constraint for each vertex; the constraint of vertex i involves x_{i-1}, x_i and x_{i+1} only, so the Jacobian is
        // block tridiagonal. The Newton step is the block Thomas recursion, the geometric term of the chain is |det(dx_1/dy)|, that is the (1, N)
        // block of the inverse Jacobian times the Jacobian of the end; for N = 1 it is the geometric term of the single vertex.
        //--------------------------------------------------------------------------------------------------------------------------

        // The constraint at a vertex of the chain: wi points to the previous point, wo to the next point (the last vertex of a chain that ends at a
        // distant light has the fixed direction in `dirNext`)
        static bool ChainResidual(Point3f pPrev, Point3f pNext, bool hasDirNext, Vector3f dirNext, ManifoldVertex v, Float etaVertex,
                                  out ManifoldVec2 C)
        {
            C = default;
            Vector3f wi = pPrev - v.p;
            Float r0 = Length(wi);
            if (r0 < 1e-4f)
            {
                return false;
            }
            wi *= 1 / r0;

            Vector3f wo;
            if (hasDirNext)
            {
                wo = dirNext;
            }
            else
            {
                wo = pNext - v.p;
                Float r1 = Length(wo);
                if (r1 < 1e-4f)
                {
                    return false;
                }
                wo *= 1 / r1;
            }

            Float eta = etaVertex;
            if (Dot(wi, v.gn) < 0)
            {
                eta = 1 / eta;
            }
            Vector3f h = wi + eta * wo;
            if (eta != 1)
            {
                h = -h;
            }
            Float l = Length(h);
            // collinear segments: for eta = 1, wi = -wo gives h = 0 and the constraint carries no information
            if (l < 1e-5f)
            {
                return false;
            }
            h *= 1 / l;

            C.x = Dot(v.s, h);
            C.y = Dot(v.t, h);
            return true;
        }

        static void ChainPoints(Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, Point3f[] pts)
        {
            pts[0] = x0p;
            for (int i = 0; i < n; ++i)
            {
                pts[i + 1] = chain[i].v.p;
            }
            pts[n + 1] = ep.pos;
        }

        // The residuals of the whole chain (no access to the scene)
        static bool ChainResiduals(Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, ManifoldVec2[] residual,
                                   out Float maxResidual)
        {
            maxResidual = 0;
            Point3f[] pts = new Point3f[MaxChainVertices + 2];
            ChainPoints(x0p, ep, chain, n, pts);
            for (int i = 0; i < n; ++i)
            {
                bool hasDirNext = ep.isDir && i == n - 1;
                if (!ChainResidual(pts[i], pts[i + 2], hasDirNext, ep.dir, chain[i].v, chain[i].etaVertex, out residual[i]))
                {
                    return false;
                }
                maxResidual = Math.Max(maxResidual, std.sqrt(residual[i].x * residual[i].x + residual[i].y * residual[i].y));
            }
            return true;
        }

        // The finite difference Jacobian of the chain: perturbing vertex i changes the constraints at i - 1, i and i + 1 only. The perturbed
        // vertex is projected on its surface, so the rotation of the normal (the curvature) is in it. It is made even when the residuals are
        // zero (the line is the solution for a flat interface at normal incidence): the geometric term needs it.
        static bool ChainJacobian(ManifoldTracer tracer, Float time, Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n,
                                  ManifoldJacobianBlock[] blocks, ManifoldVec2[] residual, out Float maxResidual)
        {
            if (!ChainResiduals(x0p, ep, chain, n, residual, out maxResidual))
            {
                return false;
            }
            for (int i = 0; i < n; ++i)
            {
                blocks[i] = default;
            }

            Point3f[] pts = new Point3f[MaxChainVertices + 2];
            ChainPoints(x0p, ep, chain, n, pts);
            Point3f[] ptsP = new Point3f[MaxChainVertices + 2];

            for (int i = 0; i < n; ++i)
            {
                Float eps = Math.Max(1e-5f, 1e-4f * Distance(pts[i], pts[i + 1]));
                for (int k = 0; k < 2; ++k)
                {
                    Point3f pPert = chain[i].v.p + (k == 0 ? eps * chain[i].v.dpdu : eps * chain[i].v.dpdv);
                    if (!Reproject(tracer, pPert, chain[i].v.gn, 0.5f * eps, time, out SurfaceInteraction pertIntr, out BSDF pertBsdf))
                    {
                        return false;
                    }
                    ManifoldVertex pertV = InitVertex(pertIntr, chain[i].etaVertex);
                    for (int u = 0; u < n + 2; ++u)
                    {
                        ptsP[u] = pts[u];
                    }
                    ptsP[i + 1] = pertV.p;

                    for (int j = i - 1; j <= i + 1; ++j)
                    {
                        if (j < 0 || j >= n)
                        {
                            continue;
                        }
                        ManifoldVertex vj = j == i ? pertV : chain[j].v;
                        bool hasDirNext = ep.isDir && j == n - 1;
                        if (!ChainResidual(ptsP[j], ptsP[j + 2], hasDirNext, ep.dir, vj, chain[j].etaVertex, out ManifoldVec2 CP))
                        {
                            return false;
                        }
                        Float dCx = (CP.x - residual[j].x) / eps;
                        Float dCy = (CP.y - residual[j].y) / eps;
                        if (j == i - 1)
                        {
                            if (k == 0)
                            {
                                blocks[j].next.a11 = dCx;
                                blocks[j].next.a21 = dCy;
                            }
                            else
                            {
                                blocks[j].next.a12 = dCx;
                                blocks[j].next.a22 = dCy;
                            }
                        }
                        else if (j == i)
                        {
                            if (k == 0)
                            {
                                blocks[i].cur.a11 = dCx;
                                blocks[i].cur.a21 = dCy;
                            }
                            else
                            {
                                blocks[i].cur.a12 = dCx;
                                blocks[i].cur.a22 = dCy;
                            }
                        }
                        else
                        {
                            if (k == 0)
                            {
                                blocks[j].prev.a11 = dCx;
                                blocks[j].prev.a21 = dCy;
                            }
                            else
                            {
                                blocks[j].prev.a12 = dCx;
                                blocks[j].prev.a22 = dCy;
                            }
                        }
                    }
                }
            }
            return true;
        }

        // The block Thomas decomposition (the supplement of Kaplanyan 2014, fig. 2; invert_tridiagonal_step of the reference): false for a
        // singular diagonal block
        static bool TridiagonalInvert(ManifoldJacobianBlock[] blocks, int n, ManifoldMat2[] tmp, ManifoldMat2[] invLambda)
        {
            if (n == 0)
            {
                return false;
            }
            Float det = blocks[0].cur.Determinant();
            if (Math.Abs(det) < 1e-12f)
            {
                return false;
            }
            invLambda[0] = blocks[0].cur.Inverse(det);
            tmp[0] = blocks[0].prev;
            for (int i = 1; i < n; ++i)
            {
                tmp[i] = blocks[i].prev * invLambda[i - 1];
                ManifoldMat2 m = blocks[i].cur - tmp[i] * blocks[i - 1].next;
                det = m.Determinant();
                if (Math.Abs(det) < 1e-12f)
                {
                    return false;
                }
                invLambda[i] = m.Inverse(det);
            }
            return true;
        }

        // The Newton step of the chain (a vector on the right)
        static bool TridiagonalSolve(ManifoldJacobianBlock[] blocks, int n, ManifoldVec2[] rhs, ManifoldVec2[] dx)
        {
            ManifoldMat2[] tmp = new ManifoldMat2[MaxChainVertices];
            ManifoldMat2[] invLambda = new ManifoldMat2[MaxChainVertices];
            if (!TridiagonalInvert(blocks, n, tmp, invLambda))
            {
                return false;
            }
            dx[0] = rhs[0];
            for (int i = 1; i < n; ++i)
            {
                ManifoldVec2 back = tmp[i].Apply(dx[i - 1]);
                dx[i].x = rhs[i].x - back.x;
                dx[i].y = rhs[i].y - back.y;
            }
            dx[n - 1] = invLambda[n - 1].Apply(dx[n - 1]);
            for (int i = n - 2; i >= 0; --i)
            {
                ManifoldVec2 back = blocks[i].next.Apply(dx[i + 1]);
                ManifoldVec2 diff = new ManifoldVec2();
                diff.x = dx[i].x - back.x;
                diff.y = dx[i].y - back.y;
                dx[i] = invLambda[i].Apply(diff);
            }
            return true;
        }

        // The same recursion with a matrix on the right: a unit block at the last vertex gives the (1, N) block of the inverse Jacobian of the
        // constraints, the response of the chain to a motion of the light
        static bool TridiagonalSolveMatrixRhs(ManifoldJacobianBlock[] blocks, int n, out ManifoldMat2 dxFirst)
        {
            dxFirst = default;
            ManifoldMat2[] tmp = new ManifoldMat2[MaxChainVertices];
            ManifoldMat2[] invLambda = new ManifoldMat2[MaxChainVertices];
            if (!TridiagonalInvert(blocks, n, tmp, invLambda))
            {
                return false;
            }
            ManifoldMat2[] d = new ManifoldMat2[MaxChainVertices];
            for (int i = 0; i < n; ++i)
            {
                d[i] = ManifoldMat2.Zero();
            }
            d[n - 1] = ManifoldMat2.Identity();
            for (int i = 1; i < n; ++i)
            {
                d[i] = d[i] - tmp[i] * d[i - 1];
            }
            d[n - 1] = invLambda[n - 1] * d[n - 1];
            for (int i = n - 2; i >= 0; --i)
            {
                d[i] = invLambda[i] * (d[i] - blocks[i].next * d[i + 1]);
            }
            dxFirst = d[0];
            return true;
        }

        // dC_last/dy: how the constraint of the last vertex reacts to a motion of the end (the emitter_interaction_to_vertex of the reference)
        static ManifoldMat2 ChainLightJacobian(Point3f pPrev, ManifoldEndpoint ep, ManifoldVertex v, Float etaVertex, Float eps)
        {
            Vector3f wo = ep.isDir ? ep.dir : Normalize(ep.pos - v.p);
            Vector3f dLight = -wo;
            CoordinateSystem(dLight, out Vector3f s2, out Vector3f t2);

            Vector3f wi = Normalize(pPrev - v.p);
            Float eta = etaVertex;
            if (Dot(wi, v.gn) < 0)
            {
                eta = 1 / eta;
            }
            Vector3f h = wi + eta * wo;
            if (eta != 1)
            {
                h = -h;
            }
            Float l = Length(h);
            if (l < 1e-6f)
            {
                return ManifoldMat2.Zero();
            }
            h *= 1 / l;
            Float C0x = Dot(v.s, h), C0y = Dot(v.t, h);

            Float[,] CP = new Float[2, 2];
            for (int k = 0; k < 2; ++k)
            {
                // a point: the position moves on the tangent frame; a direction: it is tilted by eps on the same frame
                Vector3f woP = ep.isDir ? Normalize(ep.dir + (k == 0 ? eps * s2 : eps * t2))
                                        : Normalize(ep.pos + (k == 0 ? eps * s2 : eps * t2) - v.p);
                Vector3f hP = wi + eta * woP;
                if (eta != 1)
                {
                    hP = -hP;
                }
                hP *= 1 / Length(hP);
                CP[k, 0] = Dot(v.s, hP);
                CP[k, 1] = Dot(v.t, hP);
            }

            ManifoldMat2 m = new ManifoldMat2();
            m.a11 = (CP[0, 0] - C0x) / eps;
            m.a12 = (CP[1, 0] - C0x) / eps;
            m.a21 = (CP[0, 1] - C0y) / eps;
            m.a22 = (CP[1, 1] - C0y) / eps;
            return m;
        }

        // A chain vertex from a delta specular hit (MneeChainVertexInit): false for the materials that the solver does not model
        public static bool ChainVertexInit(ManifoldSurface surface, out ManifoldChainVertex cv)
        {
            cv = default;
            if (surface == null)
            {
                return false;
            }
            cv.surface = surface;
            cv.etaVertex = surface.etaVertex;
            cv.dispersive = surface.dispersive;
            cv.v = InitVertex(surface.intr, cv.etaVertex);
            return true;
        }

        // The direction after a vertex of the walk of the discovery: the refraction at a dielectric (etaVertex = interior over exterior), the
        // reflection at a mirror and at a total internal reflection. Walking the physical path finds the interfaces that the straight line
        // misses when the solved path leaves the line far (curved glass near the silhouette).
        public static Vector3f ChainWalkDir(Vector3f d, ManifoldChainVertex cv)
        {
            Vector3f gn = AsVector(cv.v.gn);
            if (cv.surface.IsMirror())
            {
                return d - 2 * Dot(d, gn) * gn;
            }
            // d travels into the vertex; gn is the geometric normal. When it faces the incident side the ray enters the denser medium
            // (etaRel = nc / nt), else it leaves (etaRel = nt / nc): the side test of the residual (Dot(wi, gn), wi = -d)
            Vector3f N = gn;
            Float cosI = -Dot(d, N);
            Float etaRel;
            if (cosI > 0)
            {
                etaRel = 1 / cv.etaVertex;
            }
            else
            {
                N = -N;
                cosI = -cosI;
                etaRel = cv.etaVertex;
            }
            Float sin2T = etaRel * etaRel * (1 - cosI * cosI);
            if (sin2T >= 1)
            {
                return d - 2 * Dot(d, N) * N;
            }
            Float cosT = std.sqrt(1 - sin2T);
            return etaRel * d + (etaRel * cosI - cosT) * N;
        }

        // The topology of the chain: the walk of the refracted and reflected path from the surface that blocked the connection collects the delta
        // specular surfaces that it crosses (the first vertex is the blocker, which the caller has). `seedV0`/`seedV1` can carry a consistent
        // pair [solved vertex, the surface that blocked again] of the single vertex solve that failed: both lie on the path of the solved ray,
        // a far better seed than what the straight line finds. Returns the vertices collected; the solver takes 2 or more.
        // (not in LuxCore) The walk from the end instead of from x0: the ray goes from the light through the point where the shadow ray was
        // stopped, and follows the refractions and reflections of the specular surfaces it meets; the chain is returned in the order of
        // the vertices from x0. The straight line from x0 puts the first vertex where the line meets the caster, which for the focused part
        // of a caustic is far from the vertex of the path; the line from the light is a seed of the other basin.
        public static int ChainDiscoverFromEnd(ManifoldTracer tracer, Interaction x0, Float time, ManifoldEndpoint ep, ManifoldSurface firstSurface,
                                               ManifoldChainVertex[] chain, int maxVertices, Float aimShift = 0)
        {
            Point3f aim = firstSurface.intr.p();
            if (aimShift != 0)
            {
                // along the tangent of the surface toward x0 (the plane of x0, the light and the caster holds the roots of a symmetric caster)
                Vector3f toX0 = x0.p() - aim;
                Vector3f tangent = toX0 - Dot(toX0, firstSurface.intr.n) * AsVector(firstSurface.intr.n);
                Float len = Length(tangent);
                if (len < 1e-6f)
                {
                    return 0;
                }
                aim = aim + (aimShift * len) * (tangent / len);
            }
            Point3f origin;
            Vector3f dir;
            if (ep.isDir)
            {
                origin = aim + 100 * ep.dir;
                dir = -ep.dir;
            }
            else
            {
                origin = ep.pos;
                dir = Normalize(aim - origin);
            }
            ManifoldChainVertex[] walk = new ManifoldChainVertex[MaxChainVertices];
            int n = 0;
            Interaction last = null;
            for (int guard = 0; guard < MaxChainVertices * 2 && n < maxVertices; ++guard)
            {
                Ray ray = last == null ? new Ray(origin, dir, time) : new Ray(RayOrigin(last, dir), dir, time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hitIntr, out BSDF hitBsdf))
                {
                    break;
                }
                ManifoldSurface hitSurface = tracer.Specular(hitIntr, hitBsdf);
                if (hitSurface == null || !ChainVertexInit(hitSurface, out ManifoldChainVertex cv))
                {
                    break;
                }
                dir = ChainWalkDir(dir, cv);
                walk[n] = cv;
                last = cv.surface.intr;
                ++n;
            }
            for (int i = 0; i < n; ++i)
            {
                chain[i] = walk[n - 1 - i];
            }
            return n;
        }

        public static int ChainDiscover(ManifoldTracer tracer, Interaction x0, Float time, ManifoldEndpoint ep, ManifoldSurface firstSurface,
                                        ManifoldChainVertex[] chain, int maxVertices, ManifoldSurface seedV0 = null, ManifoldSurface seedV1 = null)
        {
            if (maxVertices < 2)
            {
                return 0;
            }
            Point3f x0p = x0.p();
            if (!ChainVertexInit(seedV0 ?? firstSurface, out chain[0]))
            {
                return 0;
            }
            int n = 1;

            // The direction in which the path arrives at the last vertex: the straight line from x0 to the end for a fresh walk, the solved
            // direction of the second segment when a pair seeded the chain
            Vector3f dir = ep.isDir ? ep.dir : Normalize(ep.pos - x0p);
            if (seedV1 != null && ChainVertexInit(seedV1, out chain[1]))
            {
                chain[1].v.p = seedV1.intr.p();
                dir = ep.isDir ? ep.dir : Normalize(ep.pos - chain[0].v.p);
                n = 2;
            }

            dir = ChainWalkDir(dir, chain[n - 1]);
            // Whether the walk is inside a dielectric body (entered an interface of glass and not yet left): a matte hit is then geometry
            // that intrudes in the glass (a box that the caster rests on); it is skipped and the walk collects the interface of the exit
            bool insideGlass;
            if (n == 2)
            {
                insideGlass = chain[0].surface.dielectric != null && Dot(Normalize(chain[0].v.p - x0p), chain[0].v.gn) < 0;
                if (chain[1].surface.dielectric != null)
                {
                    insideGlass = Dot(Normalize(chain[1].v.p - chain[0].v.p), chain[1].v.gn) < 0;
                }
            }
            else
            {
                insideGlass = chain[0].surface.dielectric != null && Dot(dir, chain[0].v.gn) < 0;
            }
            Interaction skipOrigin = null;
            for (int guard = 0; guard < MaxChainVertices * 4 && n < maxVertices; ++guard)
            {
                Interaction origin = skipOrigin ?? chain[n - 1].surface.intr;
                Ray ray = new Ray(RayOrigin(origin, dir), dir, time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hitIntr, out BSDF hitBsdf))
                {
                    // the ray escaped: the last vertex may see the light
                    break;
                }
                ManifoldSurface hitSurface = tracer.Specular(hitIntr, hitBsdf);
                if (hitSurface == null)
                {
                    if (insideGlass)
                    {
                        // An opaque intrusion in the dielectric: the walk steps past it in the same direction
                        skipOrigin = hitIntr;
                        continue;
                    }
                    // a surface that is not specular ends the chain
                    break;
                }
                if (!ChainVertexInit(hitSurface, out ManifoldChainVertex cv))
                {
                    break;
                }
                Vector3f dIn = dir;
                dir = ChainWalkDir(dir, cv);
                if (cv.surface.dielectric != null)
                {
                    // entering when the geometric normal faces the incident side; a bounce of total internal reflection stays inside
                    insideGlass = Dot(dIn, cv.v.gn) < 0 || Dot(dIn, dir) < 0;
                }
                chain[n] = cv;
                skipOrigin = null;
                ++n;
            }
            return n;
        }

        // The Newton solve of the whole chain (the block tridiagonal step, the line search with the projection on the shapes): used by the
        // estimator of the eye side and by the connection of the light side to the camera. `failWhy` names the stage that failed.
        public static bool SolveChain(ManifoldTracer tracer, Float time, Point3f x0p, ManifoldEndpoint endpoint, ManifoldChainVertex[] chain,
                                      int n, int maxIterations, out string failWhy, ManifoldJacobianBlock[] blocksOut)
        {
            ManifoldJacobianBlock[] blocks = new ManifoldJacobianBlock[MaxChainVertices];
            ManifoldVec2[] residual = new ManifoldVec2[MaxChainVertices];
            Float maxResidual = 0;
            Float beta = 1;
            int crawlStrikes = 0;
            int iteration = 0;
            failWhy = "iterations";
            ManifoldChainVertex[] trial = new ManifoldChainVertex[MaxChainVertices];
            ManifoldVec2[] trialRes = new ManifoldVec2[MaxChainVertices];

            while (iteration < maxIterations)
            {
                if (!ChainJacobian(tracer, time, x0p, endpoint, chain, n, blocks, residual, out maxResidual))
                {
                    failWhy = "jacobian";
                    return false;
                }
                if (ManifoldStats.iterationTrace)
                {
                    string line = "MNEE_MS_IT x0=" + x0p.x + " " + x0p.y + " " + x0p.z + " it=" + iteration + " res=" + maxResidual + " beta=" + beta;
                    for (int k = 0; k < n; ++k)
                    {
                        line += " | x" + (k + 1) + "=" + chain[k].v.p.x + " " + chain[k].v.p.y + " " + chain[k].v.p.z + " C=(" + residual[k].x + " " + residual[k].y + ")";
                    }
                    Console.Error.WriteLine(line);
                }
                if (maxResidual < 1e-5f)
                {
                    // the Jacobian that the geometric term needs is the one of the solved chain: it is given back
                    if (blocksOut != null)
                    {
                        for (int i = 0; i < n; ++i)
                        {
                            blocksOut[i] = blocks[i];
                        }
                    }
                    return true;
                }

                ManifoldVec2[] dx = new ManifoldVec2[MaxChainVertices];
                if (!TridiagonalSolve(blocks, n, residual, dx))
                {
                    failWhy = "tridiagonal";
                    return false;
                }

                bool stepAccepted = false;
                while (beta > 1e-2f)
                {
                    bool projected = true;
                    for (int i = 0; i < n; ++i)
                    {
                        Float eps = Math.Max(1e-5f, 1e-4f * Distance(x0p, chain[i].v.p));
                        Point3f pProp = chain[i].v.p - beta * (chain[i].v.dpdu * dx[i].x + chain[i].v.dpdv * dx[i].y);
                        if (!Reproject(tracer, pProp, chain[i].v.gn, 0.5f * eps, time, out SurfaceInteraction propIntr, out BSDF propBsdf))
                        {
                            projected = false;
                            break;
                        }
                        ManifoldSurface propSurface = tracer.Specular(propIntr, propBsdf);
                        // the material data and the mode of the constraint of the seed stay: the position and the differentials move
                        if (propSurface == null || (propSurface.conductor != null) != (chain[i].surface.conductor != null))
                        {
                            projected = false;
                            break;
                        }
                        trial[i] = chain[i];
                        trial[i].v = InitVertex(propIntr, chain[i].etaVertex);
                        trial[i].surface = propSurface;
                    }

                    if (ManifoldStats.iterationTrace)
                    {
                        Float tm = -1;
                        bool okr = projected && ChainResiduals(x0p, endpoint, trial, n, trialRes, out tm);
                        Console.Error.WriteLine("[TRIAL] beta " + beta + " projected " + projected + " resOk " + okr + " trial " + tm + " cur " + maxResidual + " linear " + (1 - beta) * maxResidual);
                    }
                    if (projected && ChainResiduals(x0p, endpoint, trial, n, trialRes, out Float trialMax) && trialMax < maxResidual)
                    {
                        // The crawl bail of the chain: each accepted step costs n projections, so a crawling joint solve burns the budget n times
                        // faster than one vertex (the same two strikes)
                        if (trialMax > CrawlRatio * maxResidual)
                        {
                            if (++crawlStrikes >= 2)
                            {
                                failWhy = "no-step";
                                return false;
                            }
                        }
                        else
                        {
                            crawlStrikes = 0;
                        }
                        for (int i = 0; i < n; ++i)
                        {
                            chain[i] = trial[i];
                        }
                        beta = Math.Min(1f, 2 * beta);
                        stepAccepted = true;
                        break;
                    }
                    beta *= 0.5f;
                    ++iteration;
                }
                if (!stepAccepted)
                {
                    failWhy = "no-step";
                    return false;
                }
                ++iteration;
            }
            return false;
        }

        // The geometric term of a chain that is already a solution (the vertices of a walk of the light, whose residual is zero up to the
        // rounding of the walk): the Jacobian of the chain at it, then the term. The tolerance of the residual is not asked.
        public static bool ChainGeometry(ManifoldTracer tracer, Float time, Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n,
                                         out Float geometricTerm)
        {
            geometricTerm = 0;
            ManifoldJacobianBlock[] blocks = new ManifoldJacobianBlock[MaxChainVertices];
            ManifoldVec2[] residual = new ManifoldVec2[MaxChainVertices];
            if (!ChainJacobian(tracer, time, x0p, ep, chain, n, blocks, residual, out Float maxResidual))
            {
                return false;
            }
            return ChainGeometricTerm(x0p, ep, chain, n, blocks, out geometricTerm, out string failWhy, tracer, time);
        }

        // The geometric term of the solved chain: dw0/dx1 |det(dx_1/dy)| with dx_1/dy = (A^-1)_{1,N} dC_N/dy; `blocks` is the Jacobian at the
        // solved chain (SolveChain gave it back). False where the term cannot be made.
        public static bool ChainGeometricTerm(Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, ManifoldJacobianBlock[] blocks,
                                              out Float geometricTerm, out string failWhy, ManifoldTracer tracer = null, Float time = 0)
        {
            geometricTerm = 0;
            bool exact = true;
            for (int i = 0; i < n; ++i)
            {
                exact = exact && chain[i].v.exact;
            }
            // (MAGI_CHAIN_TERM_TRACED: the traced term for every chain, for its test against the exact one)
            if (exact && !forceTracedTerm)
            {
                return ChainGeometricTermExact(null, 0, x0p, ep, chain, n, out geometricTerm, out failWhy);
            }
            if (tracer != null && ChainGeometricTermExact(tracer, time, x0p, ep, chain, n, out geometricTerm, out failWhy))
            {
                return true;
            }
            failWhy = "geo-tridiagonal";
            if (!TridiagonalSolveMatrixRhs(blocks, n, out ManifoldMat2 dxFirst))
            {
                return false;
            }
            Point3f pPrev = n >= 2 ? chain[n - 2].v.p : x0p;
            Float epsLight = Math.Max(1e-5f, 1e-4f * Distance(x0p, chain[n - 1].v.p));
            ManifoldMat2 lightJac = ChainLightJacobian(pPrev, ep, chain[n - 1].v, chain[n - 1].etaVertex, epsLight);
            ManifoldMat2 dxDy = dxFirst * lightJac;

            Vector3f d01 = x0p - chain[0].v.p;
            Float r01sq = LengthSquared(d01);
            failWhy = "r01sq";
            if (r01sq < 1e-6f)
            {
                return false;
            }
            Float dw0Dx1 = Math.Abs(Dot(d01, chain[0].v.gn)) / (std.sqrt(r01sq) * r01sq);
            geometricTerm = dw0Dx1 * Math.Abs(dxDy.Determinant());
            failWhy = "geo-term";
            return geometricTerm > 0 && !std.isnan(geometricTerm) && !std.isinf(geometricTerm);
        }
    }
}

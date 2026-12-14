// (not in pbrt-v4) bernsteincaustics.cs
//
// The Bernstein bounds for caustics (bernsteinbounds.cs) in the connections of specular manifold sampling: for a light at a position, an object of
// triangles and a flat receiver (the setting of the paper and of the authors' code), the connection of a point of the receiver samples the triangles of
// its cell by their bounds and finds all the paths through each (speculartrianglesolver.cs); the estimate divides by the probability of the triangle.
//
// Options of the integrator: "bool bernstein" (false), "point3 bernsteinreceiver" (three points: a corner of the receiver and the ends of its two edges
// from that corner, in world space), "integer bernsteinresolution" (64: the cells along each edge), "string bernsteinsolver" ("subdivision" or "resultant":
// the solver of the paths of a triangle). A point that is not on the receiver, a light that is not at a
// position, an object that is not all triangles: the connection is the one of specular manifold sampling, as without the option.
//
// The bounds of a light and an object are made the first time a connection asks for them. The normals of a triangle are turned to the side of the light
// (the authors' code has the light in front of the normals); the refraction is the one of the light that goes through the surface, with the relative
// index of the side it goes to over the side it comes from.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace pbrt
{
    public sealed partial class SpecularManifoldSampler
    {
        // The triangles of the objects that are all triangles: three corners and three normals each, in render space
        readonly Dictionary<CasterKey, BoundVector[]> trianglePositions = new Dictionary<CasterKey, BoundVector[]>();
        readonly Dictionary<CasterKey, BoundVector[]> triangleNormals = new Dictionary<CasterKey, BoundVector[]>();

        bool bernstein;
        // (the environment variable MAGI_BERNSTEIN_CHECK: the test of the bounds against all the triangles, see SolveBernstein)
        readonly bool checkBounds = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAGI_BERNSTEIN_CHECK"));
        // The positions of the lights at a position (the end of a connection is one of them where it is such a light's)
        readonly HashSet<Point3f> bernsteinLights = new HashSet<Point3f>();
        BoundVector receiverOrigin, receiverU, receiverV, receiverNormal;
        double receiverScale;
        readonly BernsteinBoundOptions bernsteinOptions = new BernsteinBoundOptions();

        // The bounds of one light, one object and one of the two modes (the reflection, the refraction)
        sealed class BernsteinEntry
        {
            public SpecularDistribution distribution;
            // (the triangles with their normals turned to the light)
            public BoundVector[] positions;
            public BoundVector[] normals;
            // (0: the reflection)
            public double eta;
            public bool valid;
        }

        struct BernsteinKey : IEquatable<BernsteinKey>
        {
            public CasterKey caster;
            public Point3f light;
            public bool reflect;

            public bool Equals(BernsteinKey other)
            {
                return caster.Equals(other.caster) && light.x == other.light.x && light.y == other.light.y && light.z == other.light.z && reflect == other.reflect;
            }

            public override bool Equals(object other)
            {
                return other is BernsteinKey key && Equals(key);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(caster.GetHashCode(), light.x, light.y, light.z, reflect);
            }
        }

        readonly ConcurrentDictionary<BernsteinKey, Lazy<BernsteinEntry>> bernsteinEntries = new ConcurrentDictionary<BernsteinKey, Lazy<BernsteinEntry>>();

        // The receiver: the corner `corner` and the ends `endU` and `endV` of its two edges
        // ("bernsteinsolver") 0: "subdivision", 1: "resultant"
        public int bernsteinSolver;

        public void EnableBernstein(Point3f corner, Point3f endU, Point3f endV, int resolution, List<Point3f> lightPositions)
        {
            foreach (Point3f position in lightPositions)
            {
                bernsteinLights.Add(position);
            }
            receiverOrigin = new BoundVector(corner);
            receiverU = new BoundVector(endU) - receiverOrigin;
            receiverV = new BoundVector(endV) - receiverOrigin;
            BoundVector normal = receiverU.Cross(receiverV);
            if (!(normal.Norm() > 0))
            {
                return;
            }
            receiverNormal = normal.Normalized();
            receiverScale = Math.Max(receiverU.Norm(), receiverV.Norm());
            bernsteinOptions.resolution = Math.Max(1, Math.Min(1024, resolution));
            bernstein = true;
        }

        // Whether the point is on the receiver; (u, v) are its parameters there
        bool OnReceiver(Point3f point, out double u, out double v)
        {
            BoundVector offset = new BoundVector(point) - receiverOrigin;
            u = offset.Dot(receiverU) / receiverU.Dot(receiverU);
            v = offset.Dot(receiverV) / receiverV.Dot(receiverV);
            if (Math.Abs(offset.Dot(receiverNormal)) > 1e-4 * receiverScale)
            {
                return false;
            }
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }

        // Whether the connection of x0 to the end through the object is the one of the bounds: all its solutions are then found, each with a known
        // probability
        public bool BernsteinCovers(CasterKey key, ManifoldEndpoint ep, Interaction x0)
        {
            return bernstein && !ep.isDir && bernsteinLights.Contains(ep.pos) && trianglePositions.ContainsKey(key) && OnReceiver(x0.p(), out double u, out double v) &&
                   Math.Abs(receiverU.Dot(receiverV)) <= 1e-6 * receiverU.Norm() * receiverV.Norm();
        }

        BernsteinEntry MakeEntry(ManifoldTracer tracer, BernsteinKey key)
        {
            BernsteinEntry entry = new BernsteinEntry();
            BoundVector[] positions = trianglePositions[key.caster];
            BoundVector[] sourceNormals = triangleNormals[key.caster];
            BoundVector light = new BoundVector(key.light);
            int triangles = positions.Length / 3;
            BoundVector[] normals = new BoundVector[sourceNormals.Length];
            // The side of the light at the object (that of the first triangle that it is not in the plane of): the relative index of the refraction
            // is the one of the side that the light goes to over the side that it comes from
            double materialEta = 0;
            bool outside = true;
            bool probed = false;
            for (int k = 0; k < triangles; ++k)
            {
                BoundVector centre = (positions[3 * k] + positions[3 * k + 1] + positions[3 * k + 2]) * (1.0 / 3);
                BoundVector normal = (sourceNormals[3 * k] + sourceNormals[3 * k + 1] + sourceNormals[3 * k + 2]).Normalized();
                double side = normal.Dot(light - centre);
                double flip = side >= 0 ? 1 : -1;
                for (int c = 0; c < 3; ++c)
                {
                    normals[3 * k + c] = sourceNormals[3 * k + c] * flip;
                }
                if (!probed && side != 0 && !key.reflect)
                {
                    // (the surface as the tracer has it: the index of the dielectric there)
                    Vector3f outward = new Vector3f((float)(normal.x * flip), (float)(normal.y * flip), (float)(normal.z * flip));
                    Point3f at = new Point3f((float)centre.x, (float)centre.y, (float)centre.z);
                    Float gap = (Float)(1e-3 * (1 + centre.Norm()));
                    Ray ray = new Ray(at + outward * gap, -outward, 0);
                    if (tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf) && key.caster.Matches(intr))
                    {
                        ManifoldSurface surface = tracer.Specular(intr, bsdf);
                        if (surface != null && surface.dielectric != null)
                        {
                            materialEta = surface.dielectric.Eta();
                            // (the normal of the surface points out of the dielectric: the light is outside where it is on that side)
                            outside = Dot(intr.n, outward) > 0;
                            probed = true;
                        }
                    }
                }
            }
            entry.positions = positions;
            entry.normals = normals;
            SpecularDistribution distribution = new SpecularDistribution(bernsteinOptions);
            if (key.reflect)
            {
                entry.eta = 0;
                distribution.BoundReflection(light, positions, normals, receiverOrigin, receiverU, receiverV);
            }
            else
            {
                if (!probed || !(materialEta > 0) || materialEta == 1)
                {
                    entry.valid = false;
                    return entry;
                }
                // (sin(refracted) = eta sin(incident): into the dielectric 1 / its index, out of it its index)
                entry.eta = outside ? 1 / materialEta : materialEta;
                distribution.BoundRefraction(light, positions, normals, receiverOrigin, receiverU, receiverV, entry.eta, false);
            }
            distribution.Prepare();
            entry.distribution = distribution;
            entry.valid = true;
            return entry;
        }

        // The solutions of the connection of x0 (a point of the receiver) to the light at ep.pos through the object, by the bounds: the triangles of the
        // cell of x0 are sampled, each with its probability, and all the paths through a sampled triangle are found; `factors` has 1 over the
        // probability for each solution. `mirror`: the reflections (of a mirror, or of a dielectric with `reflect`); otherwise the refractions of a
        // dielectric. False where the bounds do not take the connection (BernsteinCovers).
        public bool SolveBernstein(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, bool mirror, bool reflect, int maxIterations,
                                   Func<float> random, List<ManifoldSurface> surfaces, List<ManifoldVertex> vertices, List<SurfaceInteraction> intrs,
                                   List<BSDF> bsdfs, List<Float> terms, List<Float> factors)
        {
            if (!BernsteinCovers(key, ep, x0))
            {
                return false;
            }
            BernsteinKey entryKey = new BernsteinKey();
            entryKey.caster = key;
            entryKey.light = ep.pos;
            entryKey.reflect = mirror;
            BernsteinEntry entry = bernsteinEntries.GetOrAdd(entryKey, (BernsteinKey k) => new Lazy<BernsteinEntry>(() => MakeEntry(tracer, k))).Value;
            if (!entry.valid)
            {
                return false;
            }
            OnReceiver(x0.p(), out double u, out double v);
            List<KeyValuePair<int, float>> sampled = new List<KeyValuePair<int, float>>();
            if (checkBounds)
            {
                // (MAGI_BERNSTEIN_CHECK) every triangle of the object, each with the probability 1: the estimate does not rest on the bounds, and
                // the solutions whose triangle the cell does not have are counted ("bernstein-check-outside")
                for (int k = 0; k < entry.positions.Length / 3; ++k)
                {
                    sampled.Add(new KeyValuePair<int, float>(k, 1));
                }
            }
            else
            {
                entry.distribution.Sample((float)u, (float)v, random, sampled);
            }
            ManifoldStats.Count("bernstein-connections");
            ManifoldStats.Count("bernstein-triangles", sampled.Count);
            if (sampled.Count == 0)
            {
                return true;
            }
            BoundVector xD = new BoundVector(x0.p());
            BoundVector xL = new BoundVector(ep.pos);
            List<double> roots = new List<double>();
            List<Point3f> points = new List<Point3f>();
            List<Vector3f> normals = new List<Vector3f>();
            List<Float> pointFactors = new List<Float>();
            List<int> pointTriangles = new List<int>();
            Float size = 0;
            for (int i = 0; i < sampled.Count; ++i)
            {
                int k = sampled[i].Key;
                BoundVector p0 = entry.positions[3 * k], e1 = entry.positions[3 * k + 1] - p0, e2 = entry.positions[3 * k + 2] - p0;
                BoundVector n0 = entry.normals[3 * k], m1 = entry.normals[3 * k + 1] - n0, m2 = entry.normals[3 * k + 2] - n0;
                roots.Clear();
                // (the comparison of the two solvers, bernsteinbounds_test.cs: both find every path. On a triangle that has a path the resultant is the
                // faster for the reflection and the subdivision for the refraction; in a render most of the sampled triangles have none, the
                // subdivision leaves those at once and the resultant does all its work, so the subdivision is the faster overall. The resultant is
                // the one of the polynomials of the subdivision: the authors' plane polynomial vanishes where the components of xL - xD sum to
                // zero, and their resultant loses nearly all the paths there.)
                bool resultant = bernsteinSolver == 1;
                if (resultant)
                {
                    SpecularResultantSolver.Solve(xD, xL, p0, e1, e2, n0, m1, m2, entry.eta, 36, true, roots);
                }
                else
                {
                    SpecularTriangleSolver.Solve(xD, xL, p0, e1, e2, n0, m1, m2, entry.eta, roots);
                }
                for (int r = 0; r + 1 < roots.Count; r += 2)
                {
                    BoundVector x = p0 + e1 * roots[r] + e2 * roots[r + 1];
                    BoundVector n = (n0 + m1 * roots[r] + m2 * roots[r + 1]).Normalized();
                    points.Add(new Point3f((float)x.x, (float)x.y, (float)x.z));
                    normals.Add(new Vector3f((float)n.x, (float)n.y, (float)n.z));
                    pointFactors.Add(1 / sampled[i].Value);
                    pointTriangles.Add(k);
                    size = Math.Max(size, (Float)Math.Max(e1.Norm(), e2.Norm()));
                }
            }
            ManifoldStats.Count("bernstein-roots", points.Count);
            if (points.Count == 0)
            {
                return true;
            }
            List<int> accepted = new List<int>();
            AcceptPoints(tracer, x0, ep, key, reflect, !mirror, maxIterations, points.ToArray(), normals.ToArray(), points.Count, size, surfaces, vertices, intrs,
                         bsdfs, terms, accepted);
            for (int i = 0; i < accepted.Count; ++i)
            {
                factors.Add(pointFactors[accepted[i]]);
                if (checkBounds)
                {
                    ManifoldStats.Count(entry.distribution.SamplerAt((float)u, (float)v).Probability(pointTriangles[accepted[i]]) > 0
                                            ? "bernstein-check-inside" : "bernstein-check-outside");
                }
            }
            ManifoldStats.Count("bernstein-solutions", accepted.Count);
            return true;
        }
    }
}

// (not in pbrt-v4) bernsteincaustics.cs
//
// The Bernstein bounds for caustics (bernsteinbounds.cs) in the connections of specular manifold sampling: for a light at a position, an object of
// triangles and a flat receiver (the setting of the paper and of the authors' code), the connection of a point of the receiver samples the triangles of
// its cell by their bounds and finds all the paths through each (speculartrianglesolver.cs); the estimate divides by the probability of the triangle.
//
// Options of the integrator: "bool bernstein" (false), "point3 bernsteinreceiver" (three points: a corner of the receiver and the ends of its two edges
// from that corner, in world space), "integer bernsteinresolution" (64: the cells along each edge), "string bernsteinpairbounds" ("interval" or "polynomial": the bounds of two refractions), "integer bernsteinpairresolution" (their cells along each edge), "string bernsteinsolver" ("subdivision" or "resultant":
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
        // ("bernsteinpairbounds") The bounds of the pairs of triangles of two refractions. 0: "polynomial", the Bernstein bounds of the paper
        // (bernsteinbounds6.cs); 1: "interval", the intervals of the forward trace (SpecularPairSolver.BoundCells)
        public int bernsteinPairBounds;
        // ("bernsteinpairresolution") The cells along each edge of the receiver for the pairs; 0: 256 for the bounds of intervals (they cost little, and
        // a fine grid leaves about one pair to solve for a connection), "bernsteinresolution" for the polynomial ones
        public int bernsteinPairResolution;

        int PairResolution()
        {
            if (bernsteinPairResolution > 0)
            {
                return Math.Min(1024, bernsteinPairResolution);
            }
            return bernsteinPairBounds == 1 ? 256 : bernsteinOptions.resolution;
        }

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

        // ---- two refractions: the light goes into an object of triangles through one of them and out of it through another (bernsteinbounds6.cs) ----

        // The pairs of triangles of one light and one object
        sealed class BernsteinPairEntry
        {
            // (the triangles with their normals turned out of the dielectric)
            public BoundVector[] positions;
            public BoundVector[] normals;
            // (sin(refracted) = eta sin(incident) where the light goes in: 1 over the index of the dielectric relative to the outside)
            public double eta;
            public bool valid;
            public int[] first, second;
            // The pairs of each cell of the receiver (indices into `first` and `second`)
            public List<int>[] cells;
        }

        readonly ConcurrentDictionary<BernsteinKey, Lazy<BernsteinPairEntry>> bernsteinPairs = new ConcurrentDictionary<BernsteinKey, Lazy<BernsteinPairEntry>>();
        readonly ConcurrentDictionary<CasterKey, ExactChainObject> pairObjects = new ConcurrentDictionary<CasterKey, ExactChainObject>();

        static TrianglePairSequence PairSequence(BernsteinPairEntry entry, BoundVector light, int a, int b)
        {
            TrianglePairSequence q = new TrianglePairSequence();
            q.pL = light;
            q.p10 = entry.positions[3 * a];
            q.p11 = entry.positions[3 * a + 1] - q.p10;
            q.p12 = entry.positions[3 * a + 2] - q.p10;
            q.n10 = entry.normals[3 * a];
            q.n11 = entry.normals[3 * a + 1] - q.n10;
            q.n12 = entry.normals[3 * a + 2] - q.n10;
            q.p20 = entry.positions[3 * b];
            q.p21 = entry.positions[3 * b + 1] - q.p20;
            q.p22 = entry.positions[3 * b + 2] - q.p20;
            q.n20 = entry.normals[3 * b];
            q.n21 = entry.normals[3 * b + 1] - q.n20;
            q.n22 = entry.normals[3 * b + 2] - q.n20;
            return q;
        }

        BernsteinPairEntry MakePairEntry(ManifoldTracer tracer, BernsteinKey key)
        {
            BernsteinPairEntry entry = new BernsteinPairEntry();
            BoundVector[] positions = trianglePositions[key.caster];
            BoundVector[] sourceNormals = triangleNormals[key.caster];
            BoundVector light = new BoundVector(key.light);
            int triangles = positions.Length / 3;
            BoundVector[] normals = new BoundVector[sourceNormals.Length];
            double materialEta = 0;
            // The outside of every triangle: the side that the normal of the surface, as the tracer has it, points to
            for (int k = 0; k < triangles; ++k)
            {
                BoundVector centre = (positions[3 * k] + positions[3 * k + 1] + positions[3 * k + 2]) * (1.0 / 3);
                BoundVector normal = (sourceNormals[3 * k] + sourceNormals[3 * k + 1] + sourceNormals[3 * k + 2]).Normalized();
                Point3f at = new Point3f((float)centre.x, (float)centre.y, (float)centre.z);
                Vector3f along = new Vector3f((float)normal.x, (float)normal.y, (float)normal.z);
                Float gap = (Float)(1e-3 * (1 + centre.Norm()));
                bool probed = false;
                double flip = 1;
                for (int side = 0; side < 2 && !probed; ++side)
                {
                    Vector3f from = side == 0 ? along : -along;
                    Ray ray = new Ray(at + from * gap, -from, 0);
                    if (tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf) && key.caster.Matches(intr) && Distance(intr.p(), at) <= 2 * gap)
                    {
                        ManifoldSurface surface = tracer.Specular(intr, bsdf);
                        if (surface == null || surface.dielectric == null)
                        {
                            return entry;
                        }
                        materialEta = surface.dielectric.Eta();
                        flip = Dot(intr.n, along) >= 0 ? 1 : -1;
                        probed = true;
                    }
                }
                if (!probed)
                {
                    return entry;
                }
                for (int c = 0; c < 3; ++c)
                {
                    normals[3 * k + c] = sourceNormals[3 * k + c] * flip;
                }
            }
            if (!(materialEta > 0) || materialEta == 1)
            {
                return entry;
            }
            entry.positions = positions;
            entry.normals = normals;
            entry.eta = 1 / materialEta;
            int resolution = PairResolution();
            BernsteinBoundOptions options = new BernsteinBoundOptions();
            options.resolution = resolution;
            // (the positions alone, as the authors' code runs the two refractions: a part of the first triangle is cut until its light is within a few
            // cells, or to a sixteenth of the triangle)
            options.minimumWidth = 1.0 / 16;
            options.infiniteAreaTolerance = 4.0 / ((double)resolution * resolution);
            double[][] boxes = new double[triangles][];
            for (int k = 0; k < triangles; ++k)
            {
                double[] box = new double[6];
                for (int axis = 0; axis < 3; ++axis)
                {
                    double low = Math.Min(positions[3 * k][axis], Math.Min(positions[3 * k + 1][axis], positions[3 * k + 2][axis]));
                    double high = Math.Max(positions[3 * k][axis], Math.Max(positions[3 * k + 1][axis], positions[3 * k + 2][axis]));
                    box[2 * axis] = low;
                    box[2 * axis + 1] = high;
                }
                boxes[k] = box;
            }
            List<int>[] firstOf = new List<int>[triangles];
            List<int>[] secondOf = new List<int>[triangles];
            List<int[]>[] cellsOf = new List<int[]>[triangles];
            double eta = entry.eta;
            System.Threading.Tasks.Parallel.For(0, triangles, (int a) =>
            {
                // The light of the triangle after its refraction, in the parts of a grid of 4 by 4: the other triangles that none of them can reach
                // are left out before their bounds are made
                TrianglePairSequence own = PairSequence(entry, light, a, a);
                List<double[]> beams = new List<double[]>();
                for (int i = 0; i < 4; ++i)
                {
                    for (int j = 0; j < 4; ++j)
                    {
                        if (i + j > 3)
                        {
                            continue;
                        }
                        double[] beam = new double[12];
                        if (SpecularPairSolver.Beam(own, eta, 0.25 * i, 0.25 * (i + 1), 0.25 * j, 0.25 * (j + 1), beam))
                        {
                            beams.Add(beam);
                        }
                    }
                }
                if (beams.Count == 0)
                {
                    return;
                }
                List<int> firsts = new List<int>();
                List<int> seconds = new List<int>();
                List<int[]> cellLists = new List<int[]>();
                for (int b = 0; b < triangles; ++b)
                {
                    if (b == a)
                    {
                        continue;
                    }
                    bool reached = false;
                    for (int k = 0; k < beams.Count && !reached; ++k)
                    {
                        reached = SpecularPairSolver.BeamReaches(beams[k], boxes[b]);
                    }
                    if (!reached)
                    {
                        continue;
                    }
                    TrianglePairSequence q = PairSequence(entry, light, a, b);
                    q.p30 = receiverOrigin;
                    q.p31 = receiverU;
                    q.p32 = receiverV;
                    HashSet<int> pairCells;
                    if (bernsteinPairBounds == 1)
                    {
                        pairCells = new HashSet<int>();
                        SpecularPairSolver.BoundCells(q, eta, resolution, 1.0 / 256, pairCells);
                    }
                    else
                    {
                        DoubleRefractionBounder bounder = new DoubleRefractionBounder(options, eta);
                        bounder.Compute(q);
                        pairCells = bounder.cells;
                    }
                    if (pairCells.Count == 0)
                    {
                        continue;
                    }
                    int[] list = new int[pairCells.Count];
                    pairCells.CopyTo(list);
                    firsts.Add(a);
                    seconds.Add(b);
                    cellLists.Add(list);
                }
                firstOf[a] = firsts;
                secondOf[a] = seconds;
                cellsOf[a] = cellLists;
            });
            List<int> first = new List<int>();
            List<int> second = new List<int>();
            List<int>[] cells = new List<int>[resolution * resolution];
            long filled = 0;
            for (int a = 0; a < triangles; ++a)
            {
                if (firstOf[a] == null)
                {
                    continue;
                }
                for (int k = 0; k < firstOf[a].Count; ++k)
                {
                    int pair = first.Count;
                    first.Add(firstOf[a][k]);
                    second.Add(secondOf[a][k]);
                    foreach (int cell in cellsOf[a][k])
                    {
                        if (cells[cell] == null)
                        {
                            cells[cell] = new List<int>();
                        }
                        cells[cell].Add(pair);
                        ++filled;
                    }
                }
            }
            entry.first = first.ToArray();
            entry.second = second.ToArray();
            entry.cells = cells;
            entry.valid = true;
            ManifoldStats.Count("bernstein-pairs", first.Count);
            ManifoldStats.Count("bernstein-pair-cells", filled);
            return entry;
        }

        BernsteinPairEntry PairEntry(ManifoldTracer tracer, CasterKey key, Point3f light)
        {
            BernsteinKey entryKey = new BernsteinKey();
            entryKey.caster = key;
            entryKey.light = light;
            entryKey.reflect = false;
            return bernsteinPairs.GetOrAdd(entryKey, (BernsteinKey k) => new Lazy<BernsteinPairEntry>(() => MakePairEntry(tracer, k))).Value;
        }

        // An object of triangles that is a closed surface (every edge is the edge of two triangles), with its box
        sealed class ClosedMesh
        {
            public bool closed;
            public double[] box;
        }

        readonly ConcurrentDictionary<CasterKey, ClosedMesh> closedMeshes = new ConcurrentDictionary<CasterKey, ClosedMesh>();

        ClosedMesh MakeClosedMesh(CasterKey key)
        {
            ClosedMesh mesh = new ClosedMesh();
            BoundVector[] positions = trianglePositions[key];
            mesh.box = new double[] { double.MaxValue, double.MinValue, double.MaxValue, double.MinValue, double.MaxValue, double.MinValue };
            Dictionary<(double, double, double), int> corners = new Dictionary<(double, double, double), int>();
            Dictionary<(int, int), int> edges = new Dictionary<(int, int), int>();
            int[] index = new int[3];
            for (int k = 0; k + 2 < positions.Length; k += 3)
            {
                for (int c = 0; c < 3; ++c)
                {
                    BoundVector p = positions[k + c];
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        mesh.box[2 * axis] = Math.Min(mesh.box[2 * axis], p[axis]);
                        mesh.box[2 * axis + 1] = Math.Max(mesh.box[2 * axis + 1], p[axis]);
                    }
                    (double, double, double) corner = (p.x, p.y, p.z);
                    if (!corners.TryGetValue(corner, out index[c]))
                    {
                        index[c] = corners.Count;
                        corners[corner] = index[c];
                    }
                }
                for (int c = 0; c < 3; ++c)
                {
                    int a = index[c], b = index[(c + 1) % 3];
                    (int, int) edge = a < b ? (a, b) : (b, a);
                    edges.TryGetValue(edge, out int count);
                    edges[edge] = count + 1;
                }
            }
            mesh.closed = edges.Count > 0;
            foreach (KeyValuePair<(int, int), int> edge in edges)
            {
                if (edge.Value != 2)
                {
                    mesh.closed = false;
                    break;
                }
            }
            return mesh;
        }

        static bool OutsideBox(double[] box, BoundVector p)
        {
            return p.x < box[0] || p.x > box[1] || p.y < box[2] || p.y > box[3] || p.z < box[4] || p.z > box[5];
        }

        static bool OutsideBox(double[] box, Point3f p)
        {
            return p.x < box[0] || p.x > box[1] || p.y < box[2] || p.y > box[3] || p.z < box[4] || p.z > box[5];
        }

        // Whether the object is a closed surface of triangles with x0 and the end of the connection outside its box: no path of one refraction joins
        // the two (the segment after the refraction is inside the object and has to leave it), and every chain of two vertices on the object is a
        // refraction into it and one out of it
        public bool ClosedMeshOutside(CasterKey key, Interaction x0, ManifoldEndpoint ep)
        {
            if (ep.isDir || !trianglePositions.ContainsKey(key))
            {
                return false;
            }
            ClosedMesh mesh = closedMeshes.GetOrAdd(key, (CasterKey k) => MakeClosedMesh(k));
            return mesh.closed && OutsideBox(mesh.box, x0.p()) && OutsideBox(mesh.box, ep.pos);
        }

        // Whether the chains of two refractions through the object, from x0 (a point of the receiver) to the light at the end, are those of the pairs of
        // triangles: all of them are then found by SolveBernsteinPairs
        public bool PairCovers(ManifoldTracer tracer, CasterKey key, ManifoldEndpoint ep, Interaction x0)
        {
            return BernsteinCovers(key, ep, x0) && PairEntry(tracer, key, ep.pos).valid;
        }

        // Whether some object has such chains for this connection
        public bool PairsExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep)
        {
            if (!bernstein || ep.isDir)
            {
                return false;
            }
            for (int i = 0; i < keys.Count; ++i)
            {
                if (PairCovers(tracer, keys[i], ep, x0))
                {
                    return true;
                }
            }
            return false;
        }

        // Whether a chain of two vertices is one that SolveBernsteinPairs finds: both vertices on one object of the pairs, x0 on the outside of the
        // first and the light on the outside of the second (`n0` and `n1`: the normals of the surface there, which point out of the dielectric)
        bool PairChainCovered(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, SurfaceInteraction intr0, SurfaceInteraction intr1, Point3f p0,
                              Normal3f n0, Point3f p1, Normal3f n1)
        {
            if (!bernstein || ep.isDir)
            {
                return false;
            }
            for (int i = 0; i < keys.Count; ++i)
            {
                if (keys[i].Matches(intr0) && keys[i].Matches(intr1))
                {
                    return PairCovers(tracer, keys[i], ep, x0) && Dot(n0, x0.p() - p0) > 0 && Dot(n1, ep.pos - p1) > 0;
                }
            }
            return false;
        }

        // (the chain as the walks have it)
        public bool PairChainIsExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldChainVertex[] chain)
        {
            return PairChainCovered(tracer, x0, ep, chain[0].surface.intr, chain[1].surface.intr, chain[0].v.p, chain[0].v.gn, chain[1].v.p, chain[1].v.gn);
        }

        // (the chain at two points that another strategy found: the surfaces there are the first ones along the segments from x0)
        public bool PairFoundIsExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, Point3f[] found)
        {
            if (!bernstein || ep.isDir || found.Length != 2)
            {
                return false;
            }
            Vector3f toFirst = Normalize(found[0] - x0.p());
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, toFirst), toFirst, x0.time);
            if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hit0, out BSDF bsdf0) ||
                Distance(hit0.p(), found[0]) > 2e-3f * (Distance(found[0], x0.p()) + 1e-3f))
            {
                return false;
            }
            Vector3f toSecond = Normalize(found[1] - hit0.p());
            Ray inner = new Ray(ManifoldSolver.RayOrigin(hit0, toSecond), toSecond, x0.time);
            if (!tracer.Trace(inner, Infinity, out SurfaceInteraction hit1, out BSDF bsdf1) ||
                Distance(hit1.p(), found[1]) > 2e-3f * (Distance(found[1], hit0.p()) + 1e-3f))
            {
                return false;
            }
            return PairChainCovered(tracer, x0, ep, hit0, hit1, hit0.p(), hit0.n, hit1.p(), hit1.n);
        }

        // All the chains of two refractions from x0 to the light at the end through the objects of the pairs: the pairs of the cell of x0, every path
        // of each pair (specularpairsolver.cs), then the chain at the two points as the scene has it (BuildChain), with its geometric term
        public void SolveBernsteinPairs(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int maxIterations, List<ManifoldChainVertex[]> chains,
                                        List<int> lengths, List<Float> terms)
        {
            if (!bernstein || ep.isDir)
            {
                return;
            }
            for (int i = 0; i < keys.Count; ++i)
            {
                CasterKey key = keys[i];
                if (!PairCovers(tracer, key, ep, x0))
                {
                    continue;
                }
                BernsteinPairEntry entry = PairEntry(tracer, key, ep.pos);
                OnReceiver(x0.p(), out double u, out double v);
                int resolution = PairResolution();
                int row = Math.Min(resolution - 1, (int)(v * resolution));
                int column = Math.Min(resolution - 1, (int)(u * resolution));
                List<int> pairs = entry.cells[row * resolution + column];
                ManifoldStats.Count("bernstein-pair-connections");
                if (pairs == null)
                {
                    continue;
                }
                ManifoldStats.Count("bernstein-pair-solves", pairs.Count);
                ExactChainObject glass = pairObjects.GetOrAdd(key, (CasterKey k) =>
                {
                    ExactChainObject made = new ExactChainObject();
                    made.key = k;
                    made.glass = true;
                    return made;
                });
                ExactChainObject[] sequence = new ExactChainObject[] { glass, glass };
                BoundVector light = new BoundVector(ep.pos);
                BoundVector xD = new BoundVector(x0.p());
                List<double> roots = new List<double>();
                List<BoundVector> found = new List<BoundVector>();
                for (int k = 0; k < pairs.Count; ++k)
                {
                    TrianglePairSequence q = PairSequence(entry, light, entry.first[pairs[k]], entry.second[pairs[k]]);
                    roots.Clear();
                    SpecularPairSolver.Solve(q, entry.eta, xD, roots);
                    for (int r = 0; r + 3 < roots.Count; r += 4)
                    {
                        BoundVector x1 = q.p10 + q.p11 * roots[r] + q.p12 * roots[r + 1];
                        BoundVector x2 = q.p20 + q.p21 * roots[r + 2] + q.p22 * roots[r + 3];
                        // (a path through an edge is a root of the triangles of both sides)
                        double scale = 1e-6 * (1 + (x1 - x2).Norm());
                        bool known = false;
                        for (int f = 0; f + 1 < found.Count && !known; f += 2)
                        {
                            known = (found[f] - x1).Norm() + (found[f + 1] - x2).Norm() < scale;
                        }
                        if (known)
                        {
                            continue;
                        }
                        found.Add(x1);
                        found.Add(x2);
                        // (the chain goes from x0: the triangle that the light leaves the object through is its first vertex)
                        Point3d[] points = new Point3d[] { new Point3d(x2.x, x2.y, x2.z), new Point3d(x1.x, x1.y, x1.z) };
                        int before = chains.Count;
                        BuildChain(tracer, x0, ep, sequence, points, maxIterations, chains, lengths, terms, true);
                        ManifoldStats.Count(chains.Count > before ? "bernstein-pair-chains" : "bernstein-pair-dropped");
                        if (chains.Count > before)
                        {
                            // The geometric term of the path as the pair has it, in double precision. The one of the chain is made of
                            // differences of single precision: its error is in a determinant that the term divides by, which makes the
                            // term too large on the average (4.5% over the chains of a slab with normals at its corners).
                            double term = SpecularPairSolver.GeometricTerm(q, entry.eta, xD, roots[r], roots[r + 1], roots[r + 2], roots[r + 3]);
                            if (term > 0)
                            {
                                terms[terms.Count - 1] = (Float)term;
                            }
                        }
                    }
                }
            }
        }
    }
}

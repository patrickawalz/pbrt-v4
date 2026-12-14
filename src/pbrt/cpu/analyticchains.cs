// (not in pbrt-v4) cpu/analyticchains.cs
//
// The exact solutions of the chains of mirrors for specular manifold sampling: flat mirrors in any number and at most one sphere or cylinder mirror.
//
// A flat mirror is undone by the image: the path x0 -> P0 -> P1 -> ... reflected at P0 is the straight continuation of the image of x0 in the plane of P0, and
// so on, so the planes before the curved vertex move the start to its image (reflected in the first plane, that image in the second, ...) and the planes
// after it move the end to its image (reflected in the last plane, that image in the one before, ...). What is left is Alhazen's problem of the curved
// mirror between the two images (analyticmirror.cs), and the points on the planes are the crossings of the straight lines of the unfolded path with them.
// Without a curved mirror the unfolded path is one straight line from the image of the start to the end. Every solution of the chain of objects is found
// with probability 1, so the factor K of the series of walks of the sampler is 1 for all of them.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // A mirror object that the chains solve exactly: a flat one or a sphere or a cylinder
    public sealed class ExactChainObject
    {
        public CasterKey key;
        public bool flat;
        // A glass sphere (its chain is the entry and the exit of the same sphere)
        public bool glass;
        public AnalyticPlane plane;
        public AnalyticMirrorShape shape;
    }

    public sealed partial class SpecularManifoldSampler
    {
        // The most sequences of objects that a connection tries (above it the chains are left to the walks)
        public const int MaxExactSequences = 400;

        ExactChainObject[] chainObjects;
        readonly object chainLock = new object();
        readonly Dictionary<int, List<ExactChainObject[]>> chainSequences = new Dictionary<int, List<ExactChainObject[]>>();

        // The objects whose mirror chains are exact: the flat and the round mirrors
        ExactChainObject[] ChainObjects(ManifoldTracer tracer)
        {
            lock (chainLock)
            {
                if (chainObjects != null)
                {
                    return chainObjects;
                }
                List<ExactChainObject> list = new List<ExactChainObject>();
                foreach (CasterKey key in keys)
                {
                    if (planes.TryGetValue(key, out AnalyticPlane flat))
                    {
                        if (IsFlatMirror(tracer, key, flat))
                        {
                            ExactChainObject entry = new ExactChainObject();
                            entry.key = key;
                            entry.flat = true;
                            entry.plane = flat;
                            list.Add(entry);
                        }
                    }
                    else if (analytic.TryGetValue(key, out AnalyticMirrorShape shape) && IsExactMirror(tracer, key, shape))
                    {
                        ExactChainObject entry = new ExactChainObject();
                        entry.key = key;
                        entry.flat = false;
                        entry.shape = shape;
                        list.Add(entry);
                    }
                }
                chainObjects = list.ToArray();
                return chainObjects;
            }
        }

        // Whether the material of the flat object is a mirror (probe rays on both sides of the plane at the point that the object gave)
        bool IsFlatMirror(ManifoldTracer tracer, CasterKey key, AnalyticPlane flat)
        {
            return IsFlatMirror(tracer, key, flat, false);
        }

        // (`reflect`: the reflection of a smooth dielectric, in the place of a mirror)
        bool IsFlatMirror(ManifoldTracer tracer, CasterKey key, AnalyticPlane flat, bool reflect)
        {
            System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool> status = reflect ? reflectorStatus : mirrorStatus;
            if (status.TryGetValue(key, out bool known))
            {
                return known;
            }
            for (int side = 0; side < 2; ++side)
            {
                Vector3f outward = side == 0 ? flat.normal : -flat.normal;
                Ray ray = new Ray(flat.point + outward * 1e-3f, -outward, 0);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf) || !key.Matches(intr))
                {
                    continue;
                }
                ManifoldSurface surface = tracer.Specular(intr, bsdf);
                bool mirror = surface != null && (reflect ? surface.dielectric != null : surface.IsMirror());
                status[key] = mirror;
                return mirror;
            }
            return false;
        }

        // The sequences of objects of the chains of 2 to `maxVertices` vertices that are exact (flat mirrors, never the same one twice in a row, and at most one
        // round mirror); null where there are none or too many
        List<ExactChainObject[]> ExactSequences(ManifoldTracer tracer, int maxVertices)
        {
            lock (chainLock)
            {
                if (chainSequences.TryGetValue(maxVertices, out List<ExactChainObject[]> known))
                {
                    return known;
                }
            }
            ExactChainObject[] objects = ChainObjects(tracer);
            List<ExactChainObject[]> result = null;
            if (objects.Length > 0 && maxVertices >= 2)
            {
                result = new List<ExactChainObject[]>();
                bool overflow = false;
                for (int n = 2; n <= maxVertices && !overflow; ++n)
                {
                    ExactChainObject[] sequence = new ExactChainObject[n];
                    Extend(objects, sequence, 0, 0, result, ref overflow);
                }
                if (overflow || result.Count == 0)
                {
                    result = null;
                }
            }
            lock (chainLock)
            {
                chainSequences[maxVertices] = result;
            }
            return result;
        }

        static void Extend(ExactChainObject[] objects, ExactChainObject[] sequence, int position, int roundCount, List<ExactChainObject[]> result, ref bool overflow)
        {
            if (overflow)
            {
                return;
            }
            if (position == sequence.Length)
            {
                if (result.Count >= MaxExactSequences)
                {
                    overflow = true;
                    return;
                }
                result.Add((ExactChainObject[])sequence.Clone());
                return;
            }
            for (int i = 0; i < objects.Length; ++i)
            {
                ExactChainObject candidate = objects[i];
                if (!candidate.flat && roundCount >= 1)
                {
                    continue;
                }
                if (position > 0 && ReferenceEquals(sequence[position - 1], candidate))
                {
                    continue;
                }
                sequence[position] = candidate;
                Extend(objects, sequence, position + 1, roundCount + (candidate.flat ? 0 : 1), result, ref overflow);
            }
        }

        ExactChainObject[] glassObjects;

        // The whole glass spheres (a dielectric, not a mirror): the entry and the exit of one of them is an exact chain
        ExactChainObject[] GlassObjects(ManifoldTracer tracer)
        {
            lock (chainLock)
            {
                if (glassObjects != null)
                {
                    return glassObjects;
                }
                List<ExactChainObject> list = new List<ExactChainObject>();
                foreach (CasterKey key in keys)
                {
                    if (analytic.TryGetValue(key, out AnalyticMirrorShape shape) && !shape.cylinder && ProbeGlass(tracer, key, shape, out Float eta))
                    {
                        ExactChainObject entry = new ExactChainObject();
                        entry.key = key;
                        entry.glass = true;
                        entry.shape = shape;
                        list.Add(entry);
                    }
                }
                glassObjects = list.ToArray();
                return glassObjects;
            }
        }

        // Whether the sphere is a dielectric, with the ratio of its index over the outside one for the wavelengths of the tracer
        bool ProbeGlass(ManifoldTracer tracer, CasterKey key, AnalyticMirrorShape shape, out Float eta)
        {
            eta = 1;
            Vector3f[] directions = new Vector3f[] { new Vector3f(1, 0, 0), new Vector3f(-1, 0, 0), new Vector3f(0, 1, 0), new Vector3f(0, -1, 0) };
            for (int i = 0; i < directions.Length; ++i)
            {
                Point3f onSurface = shape.center + directions[i] * shape.radius;
                Ray ray = new Ray(onSurface + directions[i] * (1e-3f * shape.radius), -directions[i], 0);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf) || !key.Matches(intr))
                {
                    continue;
                }
                ManifoldSurface surface = tracer.Specular(intr, bsdf);
                if (surface == null || surface.IsMirror() || !(surface.etaVertex > 0) || surface.etaVertex == 1)
                {
                    return false;
                }
                eta = surface.etaVertex;
                return true;
            }
            return false;
        }

        // Whether the chains of the exact objects are summed by SolveExactChains for this length limit
        public bool ChainsExact(ManifoldTracer tracer, int maxVertices)
        {
            return ExactSequences(tracer, maxVertices) != null || (maxVertices >= 2 && GlassObjects(tracer).Length > 0);
        }

        static bool OnObject(ExactChainObject candidate, Point3f p)
        {
            if (candidate.flat)
            {
                Float scale = 1 + Distance(p, candidate.plane.point);
                return Math.Abs(Dot(candidate.plane.normal, p - candidate.plane.point)) <= 1e-4f * scale;
            }
            Vector3f offset = p - candidate.shape.center;
            if (candidate.shape.cylinder)
            {
                offset = offset - candidate.shape.axis * Dot(offset, candidate.shape.axis);
            }
            return Math.Abs(Length(offset) - candidate.shape.radius) <= 1e-3f * candidate.shape.radius;
        }

        // Whether the chain at the points `found` is one that SolveExactChains sums over, from where its points are (the factor of the series of a chain that
        // another strategy sampled)
        public bool FoundIsExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, Point3f[] found, int maxVertices)
        {
            int n = found.Length;
            if (n < 2 || n > maxVertices)
            {
                return false;
            }
            if (n == 2 && PairFoundIsExact(tracer, x0, ep, found))
            {
                return true;
            }
            if (n == 2)
            {
                ExactChainObject[] glass = GlassObjects(tracer);
                for (int i = 0; i < glass.Length; ++i)
                {
                    if (OnObject(glass[i], found[0]) && OnObject(glass[i], found[1]))
                    {
                        return OutsideSphere(glass[i].shape, x0.p()) && (ep.isDir || OutsideSphere(glass[i].shape, ep.pos));
                    }
                }
            }
            ExactChainObject[] objects = ChainObjects(tracer);
            if (objects.Length == 0 || ExactSequences(tracer, maxVertices) == null)
            {
                return false;
            }
            int round = 0;
            ExactChainObject previous = null;
            for (int k = 0; k < n; ++k)
            {
                ExactChainObject match = null;
                for (int i = 0; i < objects.Length && match == null; ++i)
                {
                    if (!ReferenceEquals(objects[i], previous) && OnObject(objects[i], found[k]))
                    {
                        match = objects[i];
                    }
                }
                if (match == null)
                {
                    return false;
                }
                if (!match.flat)
                {
                    ++round;
                }
                previous = match;
            }
            return round <= 1;
        }

        // Whether no chain of one vertex on the object joins x0 and the end: a glass sphere with both of them outside it (one refraction cannot leave it)
        public bool SingleImpossible(ManifoldTracer tracer, CasterKey key, Interaction x0, ManifoldEndpoint ep)
        {
            if (ClosedMeshOutside(key, x0, ep))
            {
                return true;
            }
            ExactChainObject[] glass = GlassObjects(tracer);
            for (int i = 0; i < glass.Length; ++i)
            {
                if (glass[i].key.Equals(key))
                {
                    return OutsideSphere(glass[i].shape, x0.p()) && (ep.isDir || OutsideSphere(glass[i].shape, ep.pos));
                }
            }
            return false;
        }

        // Whether every chain of 2 to `maxVertices` vertices from x0 to the end is one that SolveExactChains sums over (the walks of the chains have nothing to
        // find): the one object of the scene is a glass sphere, with x0 and the end outside it
        public bool OnlyExactChains(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int maxVertices)
        {
            if (keys.Count != 1 || maxVertices != 2)
            {
                return false;
            }
            // (a closed object of triangles: its chains of two vertices are those of the pairs only where the pairs take the connection)
            if (ClosedMeshOutside(keys[0], x0, ep))
            {
                return PairCovers(tracer, keys[0], ep, x0);
            }
            return SingleImpossible(tracer, keys[0], x0, ep);
        }

        // Whether the end of the connection is outside the sphere (a direction always is)
        static bool OutsideSphere(AnalyticMirrorShape shape, Point3f p)
        {
            return Distance(p, shape.center) > shape.radius * (1 + 1e-6f);
        }

        // Whether the chain is one that SolveExactChains sums over (the walks of the chains leave those to it)
        public bool ChainIsExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, int maxVertices)
        {
            if (n < 2 || n > maxVertices)
            {
                return false;
            }
            if (n == 2 && PairChainIsExact(tracer, x0, ep, chain))
            {
                return true;
            }
            if (n == 2)
            {
                ExactChainObject[] glass = GlassObjects(tracer);
                for (int i = 0; i < glass.Length; ++i)
                {
                    if (glass[i].key.Matches(chain[0].surface.intr) && glass[i].key.Matches(chain[1].surface.intr))
                    {
                        // (the entry and the exit of the sphere, from a point and to an end that are outside it)
                        return OutsideSphere(glass[i].shape, x0.p()) && (ep.isDir || OutsideSphere(glass[i].shape, ep.pos));
                    }
                }
            }
            ExactChainObject[] objects = ChainObjects(tracer);
            if (objects.Length == 0 || ExactSequences(tracer, maxVertices) == null)
            {
                return false;
            }
            int round = 0;
            ExactChainObject previous = null;
            for (int k = 0; k < n; ++k)
            {
                SurfaceInteraction intr = chain[k].surface.intr;
                ExactChainObject match = null;
                for (int i = 0; i < objects.Length; ++i)
                {
                    if (objects[i].key.Matches(intr))
                    {
                        match = objects[i];
                        break;
                    }
                }
                if (match == null || ReferenceEquals(match, previous))
                {
                    return false;
                }
                if (!match.flat)
                {
                    ++round;
                }
                previous = match;
            }
            return round <= 1;
        }

        struct Point3d
        {
            public double x, y, z;

            public Point3d(double x, double y, double z)
            {
                this.x = x;
                this.y = y;
                this.z = z;
            }

            public static Point3d From(Point3f p)
            {
                return new Point3d(p.x, p.y, p.z);
            }

            public Point3f ToFloat()
            {
                return new Point3f((Float)x, (Float)y, (Float)z);
            }
        }

        static double DotPlane(AnalyticPlane plane, Point3d q)
        {
            return plane.normal.x * (q.x - plane.point.x) + plane.normal.y * (q.y - plane.point.y) + plane.normal.z * (q.z - plane.point.z);
        }

        static Point3d Reflect(Point3d q, AnalyticPlane plane)
        {
            double d = 2 * DotPlane(plane, q);
            return new Point3d(q.x - d * plane.normal.x, q.y - d * plane.normal.y, q.z - d * plane.normal.z);
        }

        // The crossing of the segment from a to b with the plane, strictly between its ends
        static bool Cross(Point3d a, Point3d b, AnalyticPlane plane, out Point3d hit)
        {
            double da = DotPlane(plane, a);
            double db = DotPlane(plane, b);
            hit = a;
            if (!(da * db < 0))
            {
                return false;
            }
            double t = da / (da - db);
            hit = new Point3d(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
            return true;
        }

        // All the chains of the exact sequences from x0 to the end, each a solution of the specular constraint with its geometric term. The chains that the scene
        // does not carry (the point is not on the object, another surface is in the way of a segment) are dropped.
        public void SolveExactChains(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int maxVertices, int maxIterations, List<ManifoldChainVertex[]> chains,
                                     List<int> lengths, List<Float> terms)
        {
            List<ExactChainObject[]> sequences = ExactSequences(tracer, maxVertices);
            Point3f from = x0.p();
            if (maxVertices >= 2)
            {
                ExactChainObject[] glass = GlassObjects(tracer);
                for (int g = 0; g < glass.Length; ++g)
                {
                    SolveGlassSphere(tracer, x0, ep, glass[g], maxIterations, chains, lengths, terms);
                }
                SolveBernsteinPairs(tracer, x0, ep, maxIterations, chains, lengths, terms);
            }
            if (sequences == null)
            {
                return;
            }
            Float farBase = 1;
            if (ep.isDir)
            {
                ExactChainObject[] objects = ChainObjects(tracer);
                for (int i = 0; i < objects.Length; ++i)
                {
                    Point3f at = objects[i].flat ? objects[i].plane.point : objects[i].shape.center;
                    farBase = Math.Max(farBase, Distance(from, at) + (objects[i].flat ? 0 : objects[i].shape.radius));
                }
            }
            Point3f to = ep.isDir ? from + ep.dir * (1e4f * (farBase + 1)) : ep.pos;
            for (int s = 0; s < sequences.Count; ++s)
            {
                SolveSequence(tracer, x0, ep, from, to, sequences[s], maxIterations, chains, lengths, terms);
            }
        }

        void SolveSequence(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, Point3f from, Point3f to, ExactChainObject[] sequence, int maxIterations,
                           List<ManifoldChainVertex[]> chains, List<int> lengths, List<Float> terms)
        {
            int n = sequence.Length;
            int curved = -1;
            for (int k = 0; k < n; ++k)
            {
                if (!sequence[k].flat)
                {
                    curved = k;
                }
            }
            int before = curved >= 0 ? curved : n;
            // the images of the start in the planes before the curved vertex
            Point3d[] start = new Point3d[n + 1];
            start[0] = Point3d.From(from);
            for (int k = 0; k < before; ++k)
            {
                start[k + 1] = Reflect(start[k], sequence[k].plane);
            }
            // the images of the end in the planes after the curved vertex
            Point3d[] end = new Point3d[n + 1];
            end[n] = Point3d.From(to);
            for (int k = n - 1; k > before && k >= 0; --k)
            {
                end[k] = Reflect(end[k + 1], sequence[k].plane);
            }
            Point3f[] roots = new Point3f[AnalyticMirrorRoots.MaxRoots];
            Vector3f[] normals = new Vector3f[AnalyticMirrorRoots.MaxRoots];
            int rootCount = 1;
            if (curved >= 0)
            {
                Point3d a = start[curved];
                Point3d b = curved + 1 < n ? end[curved + 1] : end[n];
                rootCount = AnalyticMirrorRoots.Solve(sequence[curved].shape, a.ToFloat(), b.ToFloat(), roots, normals, out bool degenerate);
                if (degenerate)
                {
                    rootCount = 0;
                }
            }
            for (int r = 0; r < rootCount; ++r)
            {
                Point3d[] points = new Point3d[n];
                // the terminal point of the straight line that crosses the planes before the curved vertex: the round vertex, or the end
                Point3d terminal = curved >= 0 ? Point3d.From(roots[r]) : end[n];
                bool valid = true;
                if (curved >= 0)
                {
                    points[curved] = terminal;
                }
                Point3d next = terminal;
                for (int k = before - 1; k >= 0 && valid; --k)
                {
                    valid = Cross(start[k + 1], next, sequence[k].plane, out points[k]);
                    next = points[k];
                }
                next = curved >= 0 ? points[curved] : default(Point3d);
                for (int k = before + 1; k < n && valid; ++k)
                {
                    valid = Cross(next, end[k], sequence[k].plane, out points[k]);
                    next = points[k];
                }
                if (!valid)
                {
                    ManifoldStats.Count("sms-exact-chain-unfolded");
                    continue;
                }
                BuildChain(tracer, x0, ep, sequence, points, maxIterations, chains, lengths, terms);
            }
        }

        // The entry and the exit of a glass sphere: every solution of the two refractions between the point and the end
        void SolveGlassSphere(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ExactChainObject glass, int maxIterations, List<ManifoldChainVertex[]> chains,
                              List<int> lengths, List<Float> terms)
        {
            Point3f from = x0.p();
            if (!OutsideSphere(glass.shape, from) || (!ep.isDir && !OutsideSphere(glass.shape, ep.pos)))
            {
                return;
            }
            if (!ProbeGlass(tracer, glass.key, glass.shape, out Float eta))
            {
                return;
            }
            Point3f[] entry = new Point3f[AnalyticGlassRoots.MaxRoots];
            Point3f[] exit = new Point3f[AnalyticGlassRoots.MaxRoots];
            if (!AnalyticGlassRoots.Solve(glass.shape.center, glass.shape.radius, eta, from, ep.pos, ep.isDir, ep.dir, entry, exit, out int count))
            {
                ManifoldStats.Count("sms-exact-glass-degenerate");
                return;
            }
            ExactChainObject[] sequence = new ExactChainObject[] { glass, glass };
            for (int r = 0; r < count; ++r)
            {
                Point3d[] points = new Point3d[] { Point3d.From(entry[r]), Point3d.From(exit[r]) };
                BuildChain(tracer, x0, ep, sequence, points, maxIterations, chains, lengths, terms);
            }
        }

        // The chain at the points of the unfolded path: every vertex is the first surface that the segment from the one before meets (the scene carries the
        // point), then the solver polishes it and gives its geometric term
        // (`solved`: the points are a solution already, found in double precision; where the solver cannot polish them the chain stays at them)
        void BuildChain(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ExactChainObject[] sequence, Point3d[] points, int maxIterations,
                        List<ManifoldChainVertex[]> chains, List<int> lengths, List<Float> terms, bool solved = false)
        {
            int n = sequence.Length;
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            Interaction previous = x0;
            Point3f previousPoint = x0.p();
            for (int k = 0; k < n; ++k)
            {
                Point3f target = points[k].ToFloat();
                Vector3f direction = Normalize(target - previousPoint);
                Float distance = Distance(target, previousPoint);
                Ray ray = new Ray(ManifoldSolver.RayOrigin(previous, direction), direction, x0.time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hit, out BSDF hitBsdf) || !sequence[k].key.Matches(hit) ||
                    Distance(hit.p(), target) > 2e-3f * (distance + 1e-3f))
                {
                    ManifoldStats.Count("sms-exact-chain-occluded");
                    return;
                }
                ManifoldSurface surface = tracer.Specular(hit, hitBsdf);
                if (surface == null || surface.IsMirror() == sequence[k].glass || !ManifoldSolver.ChainVertexInit(surface, out chain[k]))
                {
                    ManifoldStats.Count("sms-exact-chain-occluded");
                    return;
                }
                previous = hit;
                previousPoint = hit.p();
            }
            ManifoldJacobianBlock[] blocks = new ManifoldJacobianBlock[ManifoldSolver.MaxChainVertices];
            ManifoldChainVertex[] atPoints = solved ? (ManifoldChainVertex[])chain.Clone() : null;
            if (!ManifoldSolver.SolveChain(tracer, x0.time, x0.p(), ep, chain, n, maxIterations, out string failWhy, blocks))
            {
                if (!solved)
                {
                    ManifoldStats.Count("sms-exact-chain-polish-failed");
                    ManifoldStats.Count("sms-exact-chain-polish-failed-" + failWhy);
                    return;
                }
                ManifoldStats.Count("sms-exact-chain-kept-unpolished");
                chain = atPoints;
            }
            for (int k = 0; k < n; ++k)
            {
                if (Distance(chain[k].v.p, points[k].ToFloat()) > 2e-2f * (Distance(x0.p(), chain[k].v.p) + 1e-3f))
                {
                    ManifoldStats.Count("sms-exact-chain-moved");
                    return;
                }
            }
            if (!ManifoldSolver.ChainGeometricTerm(x0.p(), ep, chain, n, blocks, out Float g, out string geoFail, tracer, x0.time))
            {
                ManifoldStats.Count("sms-exact-chain-geo-failed");
                return;
            }
            chains.Add(chain);
            lengths.Add(n);
            terms.Add(g);
            ManifoldStats.Count("sms-exact-chain-solutions");
        }
    }
}

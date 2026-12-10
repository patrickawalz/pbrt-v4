// (not in pbrt-v4) The light cache of Hyperion (Fong et al., Production Volume Rendering, SIGGRAPH 2017 course, section 7.2).
//
// Cache points are spread over the surfaces and inside the volumes that the camera sees (a pre-pass of random paths, the hit points
// and points along the segments, filtered to an even distribution). Each cache point holds, for each light, the importance of the light
// there (the importance of the light bounds of the light tree, for the six cardinal directions of the normal, and for no normal, as at a
// point of a volume) times a visibility weight, learned in the pre-pass by shadow rays towards the light. A kd-tree answers the nearest cache
// point of a point to shade; its list of the direction of the normal gives the light by a CDF.
//
// The sampler is the mixture of this cache and the light tree (each half the probability), so a light that the cache gives no weight
// is still found, and the weights of the cache stay fixed after the pre-pass: the probability of a light at a point is the same for
// the sampling of the light and for the weighing of the emitter that is hit (multiple importance sampling stays exact).
//
// "string lightsampler" "lightcache" of "volpath" / "prodvolpath"; "integer lightcachepoints" (2048), "integer lightcachepaths" (4096),
// "integer lightcacherays" (the shadow rays of the visibility of a light at a cache point; 16), "float lightcachevisibilityfloor" (0.05: the
// share of the importance that stays for a light that no ray of the cache point sees).

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed unsafe class LightCacheSampler : LightSampler
    {
        private const int NoNormal = 6;

        private sealed class CachePoint
        {
            public Point3f p;
            public Normal3f n;
            // One list for each of the six cardinal directions (+x, -x, +y, -y, +z, -z) and one for no normal: the indices of the bounded
            // lights with weight, and the cumulative weights
            public int[][] lightIndices = new int[7][];
            public float[][] cumulative = new float[7][];
        }

        private sealed class KdNode
        {
            public int point = -1;
            public int axis;
            public KdNode left, right;
        }

        private readonly BVHLightSampler tree;
        private readonly List<Light> boundedLights = new List<Light>();
        private readonly List<Light> infiniteLights = new List<Light>();
        private readonly Dictionary<Light, int> boundedIndex = new Dictionary<Light, int>();
        private readonly Float pInfinite;
        private CachePoint[] points = new CachePoint[0];
        private KdNode root;
        public int pointCount { get { return points.Length; } }

        public LightCacheSampler(pstd.span<Light> lights, Allocator alloc)
        {
            tree = new BVHLightSampler(lights, alloc);
            for (ulong i = 0; i < lights.size(); ++i)
            {
                Light light = lights[i];
                if (light.Bounds())
                {
                    boundedIndex[light] = boundedLights.Count;
                    boundedLights.Add(light);
                }
                else
                {
                    infiniteLights.Add(light);
                }
            }
            Float count = infiniteLights.Count + (boundedLights.Count > 0 ? 1 : 0);
            pInfinite = count > 0 ? infiniteLights.Count / count : 0;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LightCacheSampler points: %d bounded lights: %d ]", points.Length, boundedLights.Count);
        }

        // The pre-pass: the cache points, and the weights of the lights at them
        public void Build(Primitive aggregate, Camera camera, int pointTarget, int pathCount, int visibilityRays, Float visibilityFloor)
        {
            if (aggregate == null || camera == null || boundedLights.Count == 0)
            {
                return;
            }
            Bounds3f sceneBounds = aggregate.Bounds();
            Float diagonal = pbrt.Length(sceneBounds.Diagonal());
            if (!(diagonal > 0) || Float.IsInfinity(diagonal))
            {
                return;
            }
            Random random = new Random(12345);
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f);

            // Candidates: the hit points of random paths (the camera ray, then cosine bounces), and one random point on each segment
            List<(Point3f p, Normal3f n)> candidates = new List<(Point3f, Normal3f)>();
            Bounds2f film = camera.GetFilm().SampleBounds();
            for (int path = 0; path < pathCount; ++path)
            {
                CameraSample cameraSample = new CameraSample();
                cameraSample.pFilm = new Point2f(film.pMin.x + (Float)random.NextDouble() * (film.pMax.x - film.pMin.x),
                                                 film.pMin.y + (Float)random.NextDouble() * (film.pMax.y - film.pMin.y));
                cameraSample.pLens = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                cameraSample.time = 0;
                cameraSample.filterWeight = 1;
                SampledWavelengths cameraLambda = lambda;
                pstd.optional<CameraRay> cameraRay = camera.GenerateRay(cameraSample, ref cameraLambda);
                if (!cameraRay)
                {
                    continue;
                }
                Ray ray = cameraRay.value().ray;
                for (int depth = 0; depth < 4; ++depth)
                {
                    pstd.optional<ShapeIntersection> hit = aggregate.Intersect(ray);
                    Float tHit = hit ? hit.value().tHit : diagonal;
                    Point3f onSegment = ray.o + ray.d * (tHit * (Float)random.NextDouble());
                    candidates.Add((onSegment, new Normal3f(0, 0, 0)));
                    if (!hit)
                    {
                        break;
                    }
                    SurfaceInteraction intr = hit.value().intr;
                    Normal3f n = intr.n;
                    Vector3f w = ray.d;
                    if (pbrt.Dot(n, w) > 0)
                    {
                        n = -n;
                    }
                    Point3f p = (Point3f)intr.pi;
                    candidates.Add((p, n));
                    Vector3f local = pbrt.SampleCosineHemisphere(new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()));
                    Vector3f wi = Frame.FromZ(new Vector3f(n.x, n.y, n.z)).FromLocal(local);
                    ray = new Ray(p + new Vector3f(n.x, n.y, n.z) * (1e-4f * diagonal), wi, 0);
                }
            }
            if (candidates.Count == 0)
            {
                return;
            }

            // An even distribution: the candidates in random order, kept when no kept point is nearer than the radius; the radius grows until the
            // number of points is near the target
            for (int i = candidates.Count - 1; i > 0; --i)
            {
                int j = random.Next(i + 1);
                (Point3f p, Normal3f n) swap = candidates[i];
                candidates[i] = candidates[j];
                candidates[j] = swap;
            }
            Float radius = diagonal / (Float)Math.Sqrt(Math.Max(pointTarget, 1)) * 0.5f;
            List<(Point3f p, Normal3f n)> kept = new List<(Point3f, Normal3f)>();
            for (int attempt = 0; attempt < 12; ++attempt)
            {
                kept = Filter(candidates, radius);
                if (kept.Count <= pointTarget * 1.5)
                {
                    break;
                }
                radius *= 1.4f;
            }

            // The weights
            points = new CachePoint[kept.Count];
            Normal3f[] axes = new Normal3f[] { new Normal3f(1, 0, 0), new Normal3f(-1, 0, 0), new Normal3f(0, 1, 0), new Normal3f(0, -1, 0),
                                                new Normal3f(0, 0, 1), new Normal3f(0, 0, -1), new Normal3f(0, 0, 0) };
            LightBounds[] bounds = new LightBounds[boundedLights.Count];
            for (int i = 0; i < bounds.Length; ++i)
            {
                bounds[i] = boundedLights[i].Bounds().value();
            }
            System.Threading.Tasks.Parallel.For(0, kept.Count, (int index) =>
            {
                Random local = new Random(7919 * (index + 1));
                CachePoint cp = new CachePoint();
                cp.p = kept[index].p;
                cp.n = kept[index].n;
                float[][] weights = new float[7][];
                for (int a = 0; a < 7; ++a)
                {
                    weights[a] = new float[bounds.Length];
                }
                for (int i = 0; i < bounds.Length; ++i)
                {
                    Float anyImportance = 0;
                    Float[] importance = new Float[7];
                    for (int a = 0; a < 7; ++a)
                    {
                        importance[a] = bounds[i].Importance(cp.p, axes[a]);
                        anyImportance += importance[a];
                    }
                    if (!(anyImportance > 0))
                    {
                        continue;
                    }
                    // The share of the light that the point sees
                    Float visible = 0;
                    Point3f origin = cp.p;
                    if (cp.n != new Normal3f(0, 0, 0))
                    {
                        origin = origin + new Vector3f(cp.n.x, cp.n.y, cp.n.z) * (1e-4f * diagonal);
                    }
                    LightSampleContext ctx = new LightSampleContext(new Point3fi(origin), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), 0);
                    int hits = 0;
                    int tries = 0;
                    for (int k = 0; k < visibilityRays; ++k)
                    {
                        pstd.optional<LightLiSample> ls = boundedLights[i].SampleLi(ctx, new Point2f((Float)local.NextDouble(), (Float)local.NextDouble()),
                                                                                     lambda, false);
                        ++tries;
                        if (!ls || !(ls.value().pdf > 0))
                        {
                            continue;
                        }
                        Interaction from = new Interaction(origin, 0, (Medium)null);
                        if (!aggregate.IntersectP(from.SpawnRayTo(ls.value().pLight), 1 - pbrt.ShadowEpsilon))
                        {
                            ++hits;
                        }
                    }
                    visible = tries > 0 ? (Float)hits / tries : 1;
                    Float factor = visibilityFloor + (1 - visibilityFloor) * visible;
                    for (int a = 0; a < 7; ++a)
                    {
                        weights[a][i] = (float)(importance[a] * factor);
                    }
                }
                for (int a = 0; a < 7; ++a)
                {
                    List<int> indices = new List<int>();
                    List<float> cumulative = new List<float>();
                    float sum = 0;
                    for (int i = 0; i < bounds.Length; ++i)
                    {
                        if (weights[a][i] > 0)
                        {
                            sum += weights[a][i];
                            indices.Add(i);
                            cumulative.Add(sum);
                        }
                    }
                    cp.lightIndices[a] = indices.ToArray();
                    cp.cumulative[a] = cumulative.ToArray();
                }
                points[index] = cp;
            });
            int[] order = new int[points.Length];
            for (int i = 0; i < order.Length; ++i)
            {
                order[i] = i;
            }
            root = BuildKd(order, 0, order.Length, 0);
        }

        private static List<(Point3f p, Normal3f n)> Filter(List<(Point3f p, Normal3f n)> candidates, Float radius)
        {
            Dictionary<(int, int, int), List<int>> grid = new Dictionary<(int, int, int), List<int>>();
            List<(Point3f p, Normal3f n)> kept = new List<(Point3f, Normal3f)>();
            Float r2 = radius * radius;
            foreach ((Point3f p, Normal3f n) candidate in candidates)
            {
                int cx = (int)Math.Floor(candidate.p.x / radius);
                int cy = (int)Math.Floor(candidate.p.y / radius);
                int cz = (int)Math.Floor(candidate.p.z / radius);
                bool near = false;
                for (int dx = -1; dx <= 1 && !near; ++dx)
                {
                    for (int dy = -1; dy <= 1 && !near; ++dy)
                    {
                        for (int dz = -1; dz <= 1 && !near; ++dz)
                        {
                            List<int> cell;
                            if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out cell))
                            {
                                continue;
                            }
                            foreach (int other in cell)
                            {
                                if (pbrt.DistanceSquared(kept[other].p, candidate.p) < r2)
                                {
                                    near = true;
                                    break;
                                }
                            }
                        }
                    }
                }
                if (near)
                {
                    continue;
                }
                List<int> own;
                if (!grid.TryGetValue((cx, cy, cz), out own))
                {
                    own = new List<int>();
                    grid[(cx, cy, cz)] = own;
                }
                own.Add(kept.Count);
                kept.Add(candidate);
            }
            return kept;
        }

        private static Float Component(Point3f p, int axis)
        {
            return axis == 0 ? p.x : axis == 1 ? p.y : p.z;
        }

        private KdNode BuildKd(int[] order, int begin, int end, int depth)
        {
            if (begin >= end)
            {
                return null;
            }
            int axis = depth % 3;
            Array.Sort(order, begin, end - begin, Comparer<int>.Create((int a, int b) => Component(points[a].p, axis).CompareTo(Component(points[b].p, axis))));
            int mid = (begin + end) / 2;
            KdNode node = new KdNode();
            node.point = order[mid];
            node.axis = axis;
            node.left = BuildKd(order, begin, mid, depth + 1);
            node.right = BuildKd(order, mid + 1, end, depth + 1);
            return node;
        }

        private void Nearest(KdNode node, Point3f p, ref int best, ref Float bestDistance)
        {
            if (node == null)
            {
                return;
            }
            Float d2 = pbrt.DistanceSquared(points[node.point].p, p);
            if (d2 < bestDistance)
            {
                bestDistance = d2;
                best = node.point;
            }
            Float delta = Component(p, node.axis) - Component(points[node.point].p, node.axis);
            KdNode nearSide = delta < 0 ? node.left : node.right;
            KdNode farSide = delta < 0 ? node.right : node.left;
            Nearest(nearSide, p, ref best, ref bestDistance);
            if (delta * delta < bestDistance)
            {
                Nearest(farSide, p, ref best, ref bestDistance);
            }
        }

        // The list of the nearest cache point that the normal of the point to shade chooses; false without cache points or weights
        private bool FindList(LightSampleContext ctx, out int[] indices, out float[] cumulative)
        {
            indices = null;
            cumulative = null;
            if (root == null)
            {
                return false;
            }
            Point3f p = ctx.p();
            int best = -1;
            Float bestDistance = Float.PositiveInfinity;
            Nearest(root, p, ref best, ref bestDistance);
            if (best < 0)
            {
                return false;
            }
            Normal3f n = ctx.ns != new Normal3f(0, 0, 0) ? ctx.ns : ctx.n;
            int list = NoNormal;
            if (n != new Normal3f(0, 0, 0))
            {
                Float ax = Math.Abs(n.x), ay = Math.Abs(n.y), az = Math.Abs(n.z);
                if (ax >= ay && ax >= az)
                {
                    list = n.x >= 0 ? 0 : 1;
                }
                else if (ay >= az)
                {
                    list = n.y >= 0 ? 2 : 3;
                }
                else
                {
                    list = n.z >= 0 ? 4 : 5;
                }
            }
            indices = points[best].lightIndices[list];
            cumulative = points[best].cumulative[list];
            return indices.Length > 0;
        }

        // The probability of a light of the cache alone
        private Float CachePMF(LightSampleContext ctx, Light light)
        {
            int[] indices;
            float[] cumulative;
            bool bounded = boundedIndex.ContainsKey(light);
            if (!bounded)
            {
                return infiniteLights.Count > 0 && infiniteLights.Contains(light) ? pInfinite / infiniteLights.Count : 0;
            }
            if (!FindList(ctx, out indices, out cumulative))
            {
                return tree.PMF(ctx, light);
            }
            int position = Array.BinarySearch(indices, boundedIndex[light]);
            if (position < 0)
            {
                return 0;
            }
            float weight = cumulative[position] - (position > 0 ? cumulative[position - 1] : 0);
            return (1 - pInfinite) * weight / cumulative[cumulative.Length - 1];
        }

        public override pstd.optional<SampledLight> Sample(LightSampleContext ctx, Float u)
        {
            if (root == null)
            {
                return tree.Sample(ctx, u);
            }
            Light light = null;
            if (u < 0.5f)
            {
                pstd.optional<SampledLight> chosen = tree.Sample(ctx, u * 2);
                if (!chosen)
                {
                    return default;
                }
                light = chosen.value().light;
            }
            else
            {
                Float v = Math.Min((u - 0.5f) * 2, (Float)pbrt.OneMinusEpsilon);
                if (v < pInfinite)
                {
                    v /= pInfinite;
                    light = infiniteLights[Math.Min((int)(v * infiniteLights.Count), infiniteLights.Count - 1)];
                }
                else
                {
                    v = Math.Min((v - pInfinite) / (1 - pInfinite), (Float)pbrt.OneMinusEpsilon);
                    int[] indices;
                    float[] cumulative;
                    if (!FindList(ctx, out indices, out cumulative))
                    {
                        pstd.optional<SampledLight> chosen = tree.Sample(ctx, u);
                        if (!chosen)
                        {
                            return default;
                        }
                        light = chosen.value().light;
                    }
                    else
                    {
                        float target = (float)v * cumulative[cumulative.Length - 1];
                        int position = Array.BinarySearch(cumulative, target);
                        if (position < 0)
                        {
                            position = ~position;
                        }
                        position = Math.Min(position, indices.Length - 1);
                        light = boundedLights[indices[position]];
                    }
                }
            }
            return new SampledLight { light = light, p = PMF(ctx, light) };
        }

        public override Float PMF(LightSampleContext ctx, Light light)
        {
            if (root == null)
            {
                return tree.PMF(ctx, light);
            }
            return 0.5f * tree.PMF(ctx, light) + 0.5f * CachePMF(ctx, light);
        }

        public override pstd.optional<SampledLight> Sample(Float u) { return tree.Sample(u); }

        public override Float PMF(Light light) { return tree.PMF(light); }
    }
}

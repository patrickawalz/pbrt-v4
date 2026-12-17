// (not in pbrt-v4) cpu/photonseeds.cs
//
// Photon driven manifold sampling (Lee, Jhang, Chang, "Photon-Driven Manifold Sampling", Proc. ACM Comput. Graph. Interact. Tech. 7(3), 2024, Article 34): the
// seeds of the walks of specular manifold sampling (specularmanifoldsampling.cs) from caustic photons, as in the paper.
//
// The photon pass (Section 4.2): the seed sampler of the sampler, run from the lights. A point of a light is sampled as for next event estimation (for a light
// at infinity the point is on the sphere around the scene, in the direction that the light samples), a vertex is proposed on a randomly chosen specular object
// (a direction toward the bounding sphere of the object from the point of the light), and the photon follows the specular law through its specular vertices
// until it meets a surface that is not specular. A photon with 1 to `smsmaxspecular` specular vertices is a caustic photon; only its vertices are stored (no
// energy: nothing is gathered). The photons are made once, by the first walk that asks, and are shared by all the threads and all the pixels.
//
// The eye pass (Section 4.3): the walk takes one photon of the whole population by Algorithm 1 (a linear search, with the probability `smsphotonupdate` of
// taking a nearer photon, so that every photon has a probability above 0), whatever its object and the number of its vertices (the photon's depth is the
// length of the chain that is solved). The seed chain is the vertices of the photon with the shading point and the endpoint of the connection in the place
// of the two ends. The rays that find the vertices on the surfaces start from the shading point (and from each vertex to the next), toward the vertex of the
// photon, inside the perturbation cone of `smsphotoncone` degrees (15 in the paper, with 2500 photons). The walk, the Bernoulli series of walks that
// estimates 1 / p(x) and the estimate are those of specular manifold sampling: the series repeats this whole process.
//
// The connections that the photon walks sample are the ones of one vertex (the objects that have no exact solutions, in the refraction of a dielectric and in
// the reflection of a mirror) and of the chains of 2 or more vertices; every connection of volpath and of bdpt takes the walk as the chain strategy does.
// The reflections of a dielectric are not specular chains of the photons (a photon at a dielectric refracts) and keep the walks of the sampler.
//
// The mixed mode ("smsphotonmode" "mixed"): the walks of the sampler keep their choice of the length and the object of the chain (Magi's own strategies), and
// `smsphotonshare` (0.5) of them take the seed from a photon of that object and length (Algorithm 1 over those photons), the others the uniform seed of the
// sampler. Every solution keeps a probability above 0 whatever the photons cover, so the estimate is unbiased by construction; the mode of the paper
// ("smsphotonmode" "paper", the default) has no such guarantee.
//
// ("smsphotons" N, 0 is off; "smsphotonmode" "paper" or "mixed"; "smsphotonshare" 0.5; "smsphotonupdate" 0.25; "smsphotoncone" 15)

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // A caustic photon: the vertices of its specular chain in the order from the shading point (the last vertex that the photon met first), the object of that
    // first vertex and the point where it ended on the surface that is not specular
    public sealed class PhotonRecord
    {
        public Point3f[] vertices;
        public CasterKey firstKey;
        public Point3f end;
    }

    public sealed partial class SpecularManifoldSampler
    {
        // The squared distances from one shading point to the end points of the photons. The walks of the experiment of one connection (all the trials of the
        // series) search from the same point, so the distances are made once and the search compares them; a thread keeps the last one.
        sealed class PhotonDistances
        {
            public Point3f point;
            public bool valid;
            public float[] distance = new float[0];
        }

        [ThreadStatic]
        static PhotonDistances lastDistances;

        // The options (photonCount 0: off)
        // (photonCount: the photon process of the paper; photonMixCount: the mixed mode, where `photonShare` of the walks of the sampler take a photon seed)
        public int photonCount;
        public int photonMixCount;
        public Float photonShare = 0.5f;
        public Float photonUpdate = 0.25f;
        public Float photonConeCos = std.cos(15f * Pi / 180f);
        public int photonMaxDepth = ManifoldSolver.MaxChainVertices;
        public List<Light> photonLights;

        readonly object photonLock = new object();
        volatile bool photonsBuilt;
        PhotonRecord[] photons = new PhotonRecord[0];
        readonly Dictionary<(CasterKey, int), int[]> photonLists = new Dictionary<(CasterKey, int), int[]>();
        float[] photonX = new float[0];
        float[] photonY = new float[0];
        float[] photonZ = new float[0];

        public int PhotonsMade
        {
            get { return photons.Length; }
        }

        public void ConfigurePhotons(int count, bool mixed, Float share, Float update, Float coneDegrees, int maxDepth)
        {
            photonCount = mixed ? 0 : Math.Max(0, count);
            photonMixCount = mixed ? Math.Max(0, count) : 0;
            photonShare = Math.Max(0, Math.Min(1, share));
            photonUpdate = Math.Max(0, Math.Min(1, update));
            photonConeCos = std.cos(Math.Max(0, Math.Min(89, coneDegrees)) * Pi / 180f);
            photonMaxDepth = Math.Max(1, Math.Min(ManifoldSolver.MaxChainVertices, maxDepth));
        }

        // Whether the paths of one vertex on the object of the surface are those of the photons: the refraction of a dielectric and the reflection of a mirror
        // (a photon never reflects at a dielectric)
        public bool PhotonWalks(ManifoldSurface caster)
        {
            return photonCount > 0 && !(caster.reflects && caster.dielectric != null);
        }

        // Whether a path of one vertex is sampled by the photon walks: on an object whose paths the photons make, and not one of the exact solutions of the
        // connection (those are summed over, each found with probability 1)
        public bool PhotonPath(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, Point3f found)
        {
            return PhotonWalks(caster) && !IsExactSolution(tracer, x0, ep, caster, found);
        }

        // The photons, made by the first walk that needs them
        void EnsurePhotons(ManifoldTracer tracer)
        {
            if (photonsBuilt)
            {
                return;
            }
            lock (photonLock)
            {
                if (photonsBuilt)
                {
                    return;
                }
                BuildPhotons(tracer);
                photonsBuilt = true;
            }
        }

        void BuildPhotons(ManifoldTracer tracer)
        {
            List<PhotonRecord> made = new List<PhotonRecord>();
            List<Light> usable = new List<Light>();
            if (photonLights != null)
            {
                foreach (Light light in photonLights)
                {
                    if (ManifoldNee.TakesLight(light))
                    {
                        usable.Add(light);
                    }
                }
            }
            if (usable.Count > 0 && keys.Count > 0)
            {
                Random random = new Random(0x50484F54);
                SampledWavelengths lambda = tracer.PathWavelengths();
                int attempts = 0;
                int maxAttempts = Math.Max(photonCount, photonMixCount) * 400;
                while (made.Count < Math.Max(photonCount, photonMixCount) && attempts++ < maxAttempts)
                {
                    CasterKey key = keys[random.Next(keys.Count)];
                    KeyValuePair<Point3f, Float> sphere = spheres[key];
                    Light light = usable[random.Next(usable.Count)];
                    LightSampleContext context = new LightSampleContext(new Point3fi(sphere.Key), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), 0);
                    pstd.optional<LightLiSample> sample = light.SampleLi(context, new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), lambda, false);
                    if (!sample || sample.value().pdf == 0)
                    {
                        continue;
                    }
                    Interaction fromLight = sample.value().pLight;
                    if (!SampleSeedFrom(tracer, fromLight, key, (Float)random.NextDouble(), (Float)random.NextDouble(), out SurfaceInteraction hit, out BSDF hitBsdf,
                                        out Vector3f direction) || !key.Matches(hit))
                    {
                        continue;
                    }
                    PhotonRecord photon = FollowPhoton(tracer, hit, hitBsdf, direction);
                    if (photon != null)
                    {
                        made.Add(photon);
                    }
                }
            }
            photons = made.ToArray();
            photonX = new float[photons.Length];
            photonY = new float[photons.Length];
            photonZ = new float[photons.Length];
            for (int i = 0; i < photons.Length; ++i)
            {
                photonX[i] = photons[i].end.x;
                photonY[i] = photons[i].end.y;
                photonZ[i] = photons[i].end.z;
            }
            if (photonMixCount > 0)
            {
                Dictionary<(CasterKey, int), List<int>> lists = new Dictionary<(CasterKey, int), List<int>>();
                for (int i = 0; i < photons.Length; ++i)
                {
                    (CasterKey, int) entry = (photons[i].firstKey, photons[i].vertices.Length);
                    if (!lists.TryGetValue(entry, out List<int> list))
                    {
                        list = new List<int>();
                        lists[entry] = list;
                    }
                    list.Add(i);
                }
                photonLists.Clear();
                foreach (KeyValuePair<(CasterKey, int), List<int>> entry in lists)
                {
                    photonLists[entry.Key] = entry.Value.ToArray();
                }
            }
            ManifoldStats.Count("sms-photons", photons.Length);
        }

        // The specular chain of a photon from its first vertex: null where it leaves the scene, has too many vertices, or meets no surface that is not specular
        PhotonRecord FollowPhoton(ManifoldTracer tracer, SurfaceInteraction hit, BSDF hitBsdf, Vector3f direction)
        {
            ManifoldSurface surface = tracer.Specular(hit, hitBsdf);
            if (surface == null || !ManifoldSolver.ChainVertexInit(surface, out ManifoldChainVertex vertex))
            {
                return null;
            }
            List<Point3f> fromLight = new List<Point3f>();
            fromLight.Add(hit.p());
            CasterKey lastKey = new CasterKey(hit.material, hit.areaLight);
            Vector3f dir = ManifoldSolver.ChainWalkDir(direction, vertex);
            Interaction origin = vertex.surface.intr;
            while (true)
            {
                Ray ray = new Ray(ManifoldSolver.RayOrigin(origin, dir), dir, 0);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction next, out BSDF nextBsdf))
                {
                    return null;
                }
                ManifoldSurface nextSurface = tracer.Specular(next, nextBsdf);
                if (nextSurface == null)
                {
                    PhotonRecord photon = new PhotonRecord();
                    photon.end = next.p();
                    photon.firstKey = lastKey;
                    fromLight.Reverse();
                    photon.vertices = fromLight.ToArray();
                    return photon;
                }
                if (fromLight.Count >= photonMaxDepth || !ManifoldSolver.ChainVertexInit(nextSurface, out ManifoldChainVertex nextVertex))
                {
                    return null;
                }
                fromLight.Add(next.p());
                lastKey = new CasterKey(next.material, next.areaLight);
                dir = ManifoldSolver.ChainWalkDir(dir, nextVertex);
                origin = nextVertex.surface.intr;
            }
        }

        // Algorithm 1 of the paper: a photon of the whole population, near the shading point. The search starts at a random photon at infinite distance, and a
        // photon that is nearer than the one held replaces it with the probability of `photonUpdate`.
        PhotonRecord SelectPhoton(Point3f x, VolumePathSupport.Services rs)
        {
            int count = photons.Length;
            PhotonDistances cache = lastDistances;
            if (cache == null)
            {
                cache = new PhotonDistances();
                lastDistances = cache;
            }
            if (!cache.valid || cache.distance.Length != count || cache.point.x != x.x || cache.point.y != x.y || cache.point.z != x.z)
            {
                if (cache.distance.Length != count)
                {
                    cache.distance = new float[count];
                }
                float[] distance = cache.distance;
                for (int i = 0; i < count; ++i)
                {
                    float dx = photonX[i] - x.x;
                    float dy = photonY[i] - x.y;
                    float dz = photonZ[i] - x.z;
                    distance[i] = dx * dx + dy * dy + dz * dz;
                }
                cache.point = x;
                cache.valid = true;
            }
            float[] d = cache.distance;
            int held = Math.Min((int)(rs.GenerateRandomNumber() * count), count - 1);
            float heldDistance = float.PositiveInfinity;
            for (int i = 0; i < count; ++i)
            {
                if (d[i] < heldDistance && rs.GenerateRandomNumber() < photonUpdate)
                {
                    held = i;
                    heldDistance = d[i];
                }
            }
            return photons[held];
        }

        // The squared distances for the search of one list of the mixed mode (the trials of a series search from the same point: the distances are made once)
        sealed class ListDistances
        {
            public int[] list;
            public Point3f point;
            public float[] distance = new float[0];
        }

        [ThreadStatic]
        static ListDistances lastListDistances;

        // Algorithm 1 over the photons of one object and one length (the mixed mode)
        bool SelectPhotonOf(Point3f x, CasterKey key, int length, VolumePathSupport.Services rs, out PhotonRecord photon)
        {
            photon = null;
            if (!photonLists.TryGetValue((key, length), out int[] list) || list.Length == 0)
            {
                return false;
            }
            int count = list.Length;
            ListDistances cache = lastListDistances;
            if (cache == null)
            {
                cache = new ListDistances();
                lastListDistances = cache;
            }
            if (!ReferenceEquals(cache.list, list) || cache.point.x != x.x || cache.point.y != x.y || cache.point.z != x.z)
            {
                if (cache.distance.Length < count)
                {
                    cache.distance = new float[count];
                }
                for (int i = 0; i < count; ++i)
                {
                    float dx = photonX[list[i]] - x.x;
                    float dy = photonY[list[i]] - x.y;
                    float dz = photonZ[list[i]] - x.z;
                    cache.distance[i] = dx * dx + dy * dy + dz * dz;
                }
                cache.list = list;
                cache.point = x;
            }
            float[] d = cache.distance;
            int held = Math.Min((int)(rs.GenerateRandomNumber() * count), count - 1);
            float heldDistance = float.PositiveInfinity;
            for (int i = 0; i < count; ++i)
            {
                if (d[i] < heldDistance && rs.GenerateRandomNumber() < photonUpdate)
                {
                    held = i;
                    heldDistance = d[i];
                }
            }
            photon = photons[list[held]];
            return true;
        }

        // The seed of a walk in the mixed mode: with the probability `photonShare` the ray from the shading point toward the first vertex of a photon of the
        // object and the length (`targets` are the vertices of the photon); false where this walk takes the uniform seed
        bool PhotonSeed(ManifoldTracer tracer, Interaction x0, CasterKey key, int length, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf, out Vector3f direction, out Point3f[] targets, out bool traced)
        {
            seedIntr = null;
            seedBsdf = default;
            direction = default;
            targets = null;
            traced = false;
            if (photonMixCount <= 0 || photonShare <= 0)
            {
                return false;
            }
            EnsurePhotons(tracer);
            if (photons.Length == 0 || !(rs.GenerateRandomNumber() < photonShare) || !SelectPhotonOf(x0.p(), key, length, rs, out PhotonRecord photon))
            {
                return false;
            }
            Vector3f toVertex = photon.vertices[0] - x0.p();
            Float distance = Length(toVertex);
            if (!(distance > 1e-6f))
            {
                return false;
            }
            direction = PhotonJitter(toVertex / distance, rs);
            targets = photon.vertices;
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            traced = tracer.Trace(ray, Infinity, out seedIntr, out seedBsdf);
            ManifoldStats.Count("sms-photon-seed");
            return true;
        }

        // The direction inside the perturbation cone around `d` (d itself where the cone is closed)
        Vector3f PhotonJitter(Vector3f d, VolumePathSupport.Services rs)
        {
            if (photonConeCos >= 1)
            {
                return d;
            }
            Float u0 = rs.GenerateRandomNumber();
            Float u1 = rs.GenerateRandomNumber();
            Float cosTheta = 1 - u0 * (1 - photonConeCos);
            Float sinTheta = std.sqrt(Math.Max((Float)0, 1 - cosTheta * cosTheta));
            Float phi = 2 * Pi * u1;
            ManifoldSolver.CoordinateSystem(d, out Vector3f s, out Vector3f t);
            return s * (sinTheta * std.cos(phi)) + t * (sinTheta * std.sin(phi)) + d * cosTheta;
        }

        // One walk of the eye pass: the photon of Algorithm 1, the seed chain of its vertices (rays toward them, inside the perturbation cone), the solve of the
        // chain. The solution is the chain in `chain` (`length` vertices, the depth of the photon); false where a step failed (the walks that fail are the
        // walks of the experiment all the same), where the photon has more vertices than `maxVertices`, or where the solution is one that the connection sums
        // over exactly.
        public bool WalkPhoton(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int maxVertices, int maxIterations, VolumePathSupport.Services rs,
                               ManifoldChainVertex[] chain, out int length, out Float g)
        {
            length = 0;
            g = 0;
            if (photonCount <= 0)
            {
                return false;
            }
            EnsurePhotons(tracer);
            if (photons.Length == 0)
            {
                ManifoldStats.Count("sms-photon-none");
                return false;
            }
            PhotonRecord photon = SelectPhoton(x0.p(), rs);
            int n = photon.vertices.Length;
            if (n > maxVertices)
            {
                ManifoldStats.Count("sms-photon-too-deep");
                return false;
            }
            Vector3f toVertex = photon.vertices[0] - x0.p();
            Float distance = Length(toVertex);
            if (!(distance > 1e-6f))
            {
                ManifoldStats.Count("sms-photon-seed-missed");
                return false;
            }
            Vector3f direction = PhotonJitter(toVertex / distance, rs);
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            if (!tracer.Trace(ray, Infinity, out SurfaceInteraction seedIntr, out BSDF seedBsdf) || !photon.firstKey.Matches(seedIntr))
            {
                ManifoldStats.Count("sms-photon-seed-missed");
                return false;
            }
            ManifoldStats.Count("sms-photon-seed");
            if (n >= 2)
            {
                return SolveSeededChain(tracer, x0, ep, n, seedIntr, seedBsdf, direction, photon.vertices, maxVertices, maxIterations, rs, chain, out length, out g);
            }
            ManifoldSurface caster = tracer.Specular(seedIntr, seedBsdf);
            if (caster == null)
            {
                ManifoldStats.Count("sms-photon-seed-missed");
                return false;
            }
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            bool solved = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, caster, caster.etaVertex, maxIterations, true, seed, out ManifoldVertex vtx,
                                                           out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float solvedG, out Float det1, out Float det2);
            ManifoldStats.Count(solved ? "sms-walk-solved" : "sms-walk-failed");
            if (!solved)
            {
                return false;
            }
            chain[0].v = vtx;
            chain[0].etaVertex = caster.etaVertex;
            chain[0].dispersive = caster.dispersive;
            chain[0].surface = caster.At(finalIntr, finalBsdf);
            if (IsExactSolution(tracer, x0, ep, chain[0].surface, vtx.p))
            {
                // (the solution is summed over exactly by the connection of its object)
                ManifoldStats.Count("sms-photon-exact-skipped");
                return false;
            }
            g = solvedG;
            length = 1;
            return true;
        }
    }
}

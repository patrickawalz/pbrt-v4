// (not in pbrt-v4) cpu/photonseeds.cs
//
// Photon driven manifold sampling (Lee, Jhang, Chang, "Photon-Driven Manifold Sampling", Proc. ACM Comput. Graph. Interact. Tech. 7(3), 2024, Article 34): the
// seeds of the walks of specular manifold sampling (specularmanifoldsampling.cs) from caustic photons.
//
// The photon pass (Section 4.2): photons start on the lights, the first vertex on an object that casts a caustic (the seed sampler of the sampler, run from the
// point of the light: the paper's reversed SMS), and follow the specular law (refraction and reflection) through the specular vertices until they meet a surface
// that is not specular. A photon with 1 to MaxChainVertices specular vertices is a caustic photon; only its vertices are stored (no energy: nothing is
// gathered). The photons are made once, by the first walk that asks, and are shared by all the threads and all the pixels.
//
// The seed (Section 4.3): the walk takes a photon whose chain has the length of the chain that is solved, on the object of the first vertex (Algorithm 1:
// a linear search with the probability `smsphotonupdate` of taking a nearer photon, so that every photon has a probability above 0), and the seed chain
// is that photon's vertices with the shading point and the point of the light of the connection in the place of the two ends. The rays that find the
// vertices on the surfaces start from the shading point (and from each vertex to the next), toward the vertex of the photon, inside a cone
// of `smsphotoncone` degrees (the perturbation cone of the paper, 15 degrees there).
//
// What this file does not take from the paper: the paper draws every seed from a photon. A seed distribution has to give every solution a probability above 0
// for the series of walks to be unbiased (the walks are repeated in the Bernoulli experiment, with the same distribution), and the photons of a fixed set
// do not reach every basin of convergence (the paper's guarantee holds for a set that covers them). So `smsphotonshare` of the walks take a photon seed and the
// others the uniform seed of the sampler: the seed distribution is the mixture, and the experiment is unchanged. Every connection, in "integralvolpath"
// and in "integralbdpt", goes through the same walks, so both integrators take it.
//
// ("smsphotons" N, 0 is off; "smsphotonshare" 0.5; "smsphotonupdate" 0.25; "smsphotoncone" 15). Lights at infinity make no photons (their connections
// take the uniform seed).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // A caustic photon: the vertices of its specular chain in the order from the shading point (the last vertex that the photon met first) and the point
    // where it ended on the surface that is not specular
    public sealed class PhotonRecord
    {
        public Point3f[] vertices;
        public Point3f end;
    }

    // The photons of one object and length of chain: their indices and the ends in arrays of their own (the search runs over them for every seed)
    public sealed class PhotonList
    {
        public int[] index;
        public float[] x;
        public float[] y;
        public float[] z;
    }

    public sealed partial class SpecularManifoldSampler
    {
        // The squared distances from one shading point to the photons of a list. The walks of the experiment of one connection (all the trials of the series)
        // search from the same point, so the distances are made once and the search compares them; a thread keeps the last one.
        sealed class PhotonDistances
        {
            public PhotonList list;
            public Point3f point;
            public float[] distance = new float[0];
        }

        [ThreadStatic]
        static PhotonDistances lastDistances;

        // The options (photonCount 0: off)
        public int photonCount;
        public Float photonShare = 0.5f;
        public Float photonUpdate = 0.25f;
        public Float photonConeCos = std.cos(15f * Pi / 180f);
        public List<Light> photonLights;

        readonly object photonLock = new object();
        volatile bool photonsBuilt;
        PhotonRecord[] photons = new PhotonRecord[0];
        readonly Dictionary<(CasterKey, int), PhotonList> photonLists = new Dictionary<(CasterKey, int), PhotonList>();

        public int PhotonsMade
        {
            get { return photons.Length; }
        }

        public void ConfigurePhotons(int count, Float share, Float update, Float coneDegrees)
        {
            photonCount = Math.Max(0, count);
            photonShare = Math.Max(0, Math.Min(1, share));
            photonUpdate = Math.Max(0, Math.Min(1, update));
            photonConeCos = std.cos(Math.Max(0, Math.Min(89, coneDegrees)) * Pi / 180f);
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
            List<CasterKey> madeKeys = new List<CasterKey>();
            List<Light> usable = new List<Light>();
            if (photonLights != null)
            {
                foreach (Light light in photonLights)
                {
                    LightType type = light.Type();
                    if (ManifoldNee.TakesLight(light) && (type == LightType.Area || type == LightType.DeltaPosition))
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
                int maxAttempts = photonCount * 400;
                while (made.Count < photonCount && attempts++ < maxAttempts)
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
                    PhotonRecord photon = FollowPhoton(tracer, hit, hitBsdf, direction, out CasterKey lastKey);
                    if (photon == null)
                    {
                        continue;
                    }
                    made.Add(photon);
                    madeKeys.Add(lastKey);
                }
            }
            photons = made.ToArray();
            Dictionary<(CasterKey, int), List<int>> lists = new Dictionary<(CasterKey, int), List<int>>();
            for (int i = 0; i < photons.Length; ++i)
            {
                (CasterKey, int) entry = (madeKeys[i], photons[i].vertices.Length);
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
                PhotonList list = new PhotonList();
                list.index = entry.Value.ToArray();
                list.x = new float[list.index.Length];
                list.y = new float[list.index.Length];
                list.z = new float[list.index.Length];
                for (int i = 0; i < list.index.Length; ++i)
                {
                    Point3f end = photons[list.index[i]].end;
                    list.x[i] = end.x;
                    list.y[i] = end.y;
                    list.z[i] = end.z;
                }
                photonLists[entry.Key] = list;
            }
            ManifoldStats.Count("sms-photons", photons.Length);
        }

        // The specular chain of a photon from its first vertex: null where it leaves the scene, has too many vertices, or meets no surface that is not specular
        PhotonRecord FollowPhoton(ManifoldTracer tracer, SurfaceInteraction hit, BSDF hitBsdf, Vector3f direction, out CasterKey lastKey)
        {
            lastKey = default;
            ManifoldSurface surface = tracer.Specular(hit, hitBsdf);
            if (surface == null || !ManifoldSolver.ChainVertexInit(surface, out ManifoldChainVertex vertex))
            {
                return null;
            }
            List<Point3f> fromLight = new List<Point3f>();
            fromLight.Add(hit.p());
            lastKey = new CasterKey(hit.material, hit.areaLight);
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
                    fromLight.Reverse();
                    photon.vertices = fromLight.ToArray();
                    return photon;
                }
                if (fromLight.Count >= ManifoldSolver.MaxChainVertices || !ManifoldSolver.ChainVertexInit(nextSurface, out ManifoldChainVertex nextVertex))
                {
                    return null;
                }
                fromLight.Add(next.p());
                lastKey = new CasterKey(next.material, next.areaLight);
                dir = ManifoldSolver.ChainWalkDir(dir, nextVertex);
                origin = nextVertex.surface.intr;
            }
        }

        // Algorithm 1 of the paper: a photon of the object of the first vertex with `length` vertices, near the shading point. The search starts at a random
        // photon at infinite distance, and a photon that is nearer than the one held replaces it with the probability of `photonUpdate`.
        bool SelectPhoton(Point3f x, CasterKey key, int length, VolumePathSupport.Services rs, out PhotonRecord photon)
        {
            photon = null;
            if (!photonLists.TryGetValue((key, length), out PhotonList list) || list.index.Length == 0)
            {
                return false;
            }
            int count = list.index.Length;
            PhotonDistances cache = lastDistances;
            if (cache == null)
            {
                cache = new PhotonDistances();
                lastDistances = cache;
            }
            if (!ReferenceEquals(cache.list, list) || cache.point.x != x.x || cache.point.y != x.y || cache.point.z != x.z)
            {
                if (cache.distance.Length < count)
                {
                    cache.distance = new float[count];
                }
                float[] distance = cache.distance;
                for (int i = 0; i < count; ++i)
                {
                    float dx = list.x[i] - x.x;
                    float dy = list.y[i] - x.y;
                    float dz = list.z[i] - x.z;
                    distance[i] = dx * dx + dy * dy + dz * dz;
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
            photon = photons[list.index[held]];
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

        // The seed of a walk from a photon: the ray from the shading point toward the first vertex of the photon; `targets` are the vertices of the photon
        // (the walk of a chain sends its next rays toward them). False where this walk takes the uniform seed (no photon of the object and the length).
        bool PhotonSeed(ManifoldTracer tracer, Interaction x0, CasterKey key, int length, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf, out Vector3f direction, out Point3f[] targets, out bool traced)
        {
            seedIntr = null;
            seedBsdf = default;
            direction = default;
            targets = null;
            traced = false;
            if (photonCount <= 0 || photonShare <= 0)
            {
                return false;
            }
            EnsurePhotons(tracer);
            if (photons.Length == 0 || !(rs.GenerateRandomNumber() < photonShare) || !SelectPhoton(x0.p(), key, length, rs, out PhotonRecord photon))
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
    }
}

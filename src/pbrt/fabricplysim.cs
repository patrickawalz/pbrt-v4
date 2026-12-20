// (not in pbrt-v4) fabricplysim.cs
//
// The 3D path tracing simulation of a ply (Sections 4.1, 4.2 and 4.4 of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading
// Model", Yu, Walter, Marschner, Weidlich 2025): a ply is a bundle of fibers, each a generalized cylinder (a cross-section swept
// along a helix of the pitch p_fiber, the cross-section turning with it), lit by the bundle of rays of a Gaussian beam of the waist
// w0 (the positions of the rays have the spatial profile of the beam, exp(-2 r^2 / w0^2), and the directions its angular
// divergence at the wavelength of 550 nm). A ray goes through a rough dielectric surface at each hit (reflection or refraction by
// the Fresnel term, with a microfacet normal of the fiber roughness), and the light that gets out of the ply is binned by its
// direction as f^miss (no fiber met), f^refl (reflections only: the paths never in the interior of a fiber) and f^high_k (all other
// paths) for the absorption coefficients sigma_k, each path weighted by exp(-sigma_k L) for L its length inside the fibers.
//
// The distribution of an ensemble of ply instances (the cross-sections, the arrangement of the fibers and their phase on the helix
// are random) is the average over the instances, as in the paper (Fig. 7).

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace pbrt
{
    public enum FiberCrossSection
    {
        Circle,
        Ellipse,
        Kidney,
        Triangle
    }

    // PlyDescription Definition
    public sealed class PlyDescription
    {
        public double plyRadius = 22;
        public int fiberCount = 30;
        public double fiberRadius = 5;
        public FiberCrossSection crossSection = FiberCrossSection.Circle;
        public double ellipseAspect = 0.7;
        public double fiberPitch = 1000;
        public double eta = 1.54;
        public double fiberRoughness = 0.0;
        public double beamWaist = 10;
        public double wavelength = 0.55;

        public double BeamCut
        {
            get
            {
                // (the beam is negligible beyond d_cut = 2 w0)
                return 2 * beamWaist;
            }
        }
    }

    // PlySimulationSettings Definition
    public sealed class PlySimulationSettings
    {
        public int incidentCount = 9;
        public int positionCount = 9;
        public int thetaBins = 90;
        public int phiBins = 180;
        public double thetaMaxDegrees = 80;
        public double[] sigma = new double[] { 0, 0.004, 0.008, 0.016, 0.032, 0.064, 0.13, 0.26, 0.5, 1.0 };
        public int instances = 32;
        public int raysPerInstance = 2000;
        public int maxBounces = 300;
        public int seed = 1;
    }

    // PlySimulator Definition
    public static class PlySimulator
    {
        public static long DebugScatterFail, DebugDepth, DebugInside;

        // PlySimulator Public Methods
        public static PlyScatteringTable Run(PlyDescription ply, PlySimulationSettings settings, Action<string> log)
        {
            double thetaMax = settings.thetaMaxDegrees * Math.PI / 180;
            double hMax = ply.plyRadius + ply.BeamCut;
            PlyScatteringTable table = new PlyScatteringTable(settings.incidentCount, settings.positionCount, settings.sigma, settings.thetaBins, settings.phiBins,
                                                               thetaMax, hMax);
            int bins = settings.thetaBins * settings.phiBins;
            int hCount = settings.positionCount;
            int sigmaCount = settings.sigma.Length;
            double rayTotal = (double)settings.instances * settings.raysPerInstance;
            for (int m = 0; m < settings.incidentCount; ++m)
            {
                double theta = table.Incident(m);
                double[] missSum = new double[hCount];
                double[] lostSum = new double[hCount];
                double[] reflSum = new double[hCount * bins];
                double[] highSum = new double[hCount * sigmaCount * bins];
                object gate = new object();
                int incident = m;
                Parallel.For(0, settings.instances, delegate (int instance)
                {
                    double[] localMiss = new double[hCount];
                    double[] localLost = new double[hCount];
                    double[] localRefl = new double[hCount * bins];
                    double[] localHigh = new double[hCount * sigmaCount * bins];
                    SimRng rng = new SimRng(Hash(settings.seed, incident, instance));
                    PlyInstance geometry = PlyInstance.Create(ply, theta, ref rng);
                    for (int n = 0; n < hCount; ++n)
                    {
                        double h = table.Position(n);
                        for (int r = 0; r < settings.raysPerInstance; ++r)
                        {
                            TraceBeamRay(ply, settings, geometry, theta, h, ref rng, n, localMiss, localLost, localRefl, localHigh, bins);
                        }
                    }
                    lock (gate)
                    {
                        for (int i = 0; i < hCount; ++i)
                        {
                            missSum[i] += localMiss[i];
                            lostSum[i] += localLost[i];
                        }
                        for (int i = 0; i < localRefl.Length; ++i)
                        {
                            reflSum[i] += localRefl[i];
                        }
                        for (int i = 0; i < localHigh.Length; ++i)
                        {
                            highSum[i] += localHigh[i];
                        }
                    }
                });
                for (int n = 0; n < hCount; ++n)
                {
                    table.rd[m * hCount + n] = (float)(missSum[n] / rayTotal);
                    int reflBase = table.ReflIndex(m, n);
                    for (int a = 0; a < settings.thetaBins; ++a)
                    {
                        double scale = 1 / (rayTotal * table.BinSolidAngle(a));
                        for (int b = 0; b < settings.phiBins; ++b)
                        {
                            int bin = a * settings.phiBins + b;
                            table.refl[reflBase + bin] = (float)(reflSum[n * bins + bin] * scale);
                            for (int k = 0; k < sigmaCount; ++k)
                            {
                                table.high[table.HighIndex(m, n, k) + bin] = (float)(highSum[(n * sigmaCount + k) * bins + bin] * scale);
                            }
                        }
                    }
                    if (log != null && n == 0)
                    {
                        log(string.Format("theta_i {0:F1} deg: lost {1:F4} of the beam at h = 0", theta * 180 / Math.PI, lostSum[n] / rayTotal));
                    }
                }
            }
            return table;
        }

        // The part of the beam that goes into each of the three distributions, as the sums of the table over the sphere (a check)
        public static void Energy(PlyScatteringTable table, int m, int n, int k, out double miss, out double refl, out double high)
        {
            miss = table.rd[m * table.positionCount + n];
            refl = 0;
            high = 0;
            int reflBase = table.ReflIndex(m, n), highBase = table.HighIndex(m, n, k);
            for (int a = 0; a < table.thetaBins; ++a)
            {
                double solid = table.BinSolidAngle(a);
                for (int b = 0; b < table.phiBins; ++b)
                {
                    int bin = a * table.phiBins + b;
                    refl += table.refl[reflBase + bin] * solid;
                    high += table.high[highBase + bin] * solid;
                }
            }
        }

        // PlySimulator Private Methods
        private static ulong Hash(int seed, int incident, int instance)
        {
            ulong h = (ulong)seed * 0x9E3779B97F4A7C15UL;
            h ^= (ulong)(incident + 1) * 0xBF58476D1CE4E5B9UL;
            h = (h ^ (h >> 30)) * 0x94D049BB133111EBUL;
            h ^= (ulong)(instance + 1) * 0xD6E8FEB86659FD93UL;
            h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
            return h ^ (h >> 31);
        }

        private static void TraceBeamRay(PlyDescription ply, PlySimulationSettings settings, PlyInstance geometry, double theta, double h, ref SimRng rng, int n,
                                         double[] miss, double[] lost, double[] refl, double[] high, int bins)
        {
            float cosT = (float)Math.Cos(theta), sinT = (float)Math.Sin(theta);
            Vector3 toLight = new Vector3(0, cosT, sinT);
            Vector3 e1 = new Vector3(1, 0, 0);
            Vector3 e2 = new Vector3(0, -sinT, cosT);
            // The spatial profile exp(-2 r^2 / w0^2) is a normal distribution of the deviation w0 / 2 on the waist; the directions
            // spread by the divergence of the beam, lambda / (pi w0), the deviation of it half of that
            float spatial = (float)(ply.beamWaist / 2);
            float angular = (float)(ply.wavelength / (2 * Math.PI * ply.beamWaist));
            rng.Gaussian(out float g1, out float g2);
            rng.Gaussian(out float a1, out float a2);
            Vector3 direction = Vector3.Normalize(-toLight + a1 * angular * e1 + a2 * angular * e2);
            Vector3 waist = new Vector3((float)h, 0, 0) + g1 * spatial * e1 + g2 * spatial * e2;
            float boundRadius = (float)ply.plyRadius;
            // The line of the ray across the ply: the distance of its projection to the axis
            Vector2 flat = new Vector2(direction.X, direction.Y);
            float flatLength = flat.Length();
            if (flatLength > 0)
            {
                Vector2 unit = flat / flatLength;
                float distance = Math.Abs(waist.X * unit.Y - waist.Y * unit.X);
                if (distance > boundRadius)
                {
                    miss[n] += 1;
                    return;
                }
            }
            float back = (2 * boundRadius + 10) / Math.Max(cosT, 0.1f);
            Vector3 origin = waist + toLight * back;
            float weight = 1;
            float inside = 0;
            bool interior = false;
            bool isInside = false;
            int depth = 0;
            while (true)
            {
                if (!geometry.Intersect(origin, direction, out float t, out Vector3 outward, out Vector3 smooth))
                {
                    if (isInside)
                    {
                        System.Threading.Interlocked.Increment(ref DebugInside);
                        lost[n] += weight;
                        return;
                    }
                    if (depth == 0)
                    {
                        miss[n] += 1;
                        return;
                    }
                    Deposit(direction, weight, inside, interior, settings, n, refl, high, bins);
                    return;
                }
                if (isInside)
                {
                    inside += t;
                }
                Vector3 point = origin + direction * t;
                bool entering = Vector3.Dot(direction, outward) < 0;
                Vector3 normal = entering ? smooth : -smooth;
                Vector3 faceNormal = entering ? outward : -outward;
                if (Vector3.Dot(normal, faceNormal) < 0.2f || Vector3.Dot(-direction, normal) <= 1e-3f)
                {
                    normal = faceNormal;
                }
                float etaRatio = entering ? (float)ply.eta : 1 / (float)ply.eta;
                bool reflect;
                Vector3 next;
                float factor = 1;
                if (!Scatter(direction, normal, etaRatio, (float)ply.fiberRoughness, ref rng, out reflect, out next, out factor))
                {
                    System.Threading.Interlocked.Increment(ref DebugScatterFail);
                    lost[n] += weight;
                    return;
                }
                weight *= factor;
                if (reflect)
                {
                    origin = point + normal * 1e-3f;
                }
                else
                {
                    origin = point - normal * 1e-3f;
                    isInside = entering;
                    interior = true;
                }
                direction = next;
                ++depth;
                if (depth > settings.maxBounces)
                {
                    System.Threading.Interlocked.Increment(ref DebugDepth);
                    lost[n] += weight;
                    return;
                }
                if (depth > 6 && weight < 0.25f)
                {
                    float survive = Math.Max(weight, 0.05f);
                    if (rng.Uniform() >= survive)
                    {
                        return;
                    }
                    weight /= survive;
                }
            }
        }

        private static void Deposit(Vector3 direction, float weight, float inside, bool interior, PlySimulationSettings settings, int n, double[] refl, double[] high, int bins)
        {
            double theta = Math.Asin(Math.Max(-1, Math.Min(1, direction.Z)));
            double phi = Math.Atan2(direction.Y, direction.X);
            if (phi < 0)
            {
                phi += 2 * Math.PI;
            }
            int a = Math.Min(settings.thetaBins - 1, Math.Max(0, (int)((theta + Math.PI / 2) / Math.PI * settings.thetaBins)));
            int b = Math.Min(settings.phiBins - 1, Math.Max(0, (int)(phi / (2 * Math.PI) * settings.phiBins)));
            int bin = a * settings.phiBins + b;
            if (!interior)
            {
                refl[n * bins + bin] += weight;
                return;
            }
            int sigmaCount = settings.sigma.Length;
            for (int k = 0; k < sigmaCount; ++k)
            {
                high[(n * sigmaCount + k) * bins + bin] += weight * Math.Exp(-settings.sigma[k] * inside);
            }
        }

        // The rough dielectric surface: the choice of reflection or refraction by the Fresnel term of a visible microfacet normal. The
        // weight is that of the masking and shadowing of the single scattering of the microfacets. False where the light is lost
        // (the sample goes below the surface).
        private static bool Scatter(Vector3 direction, Vector3 normal, float eta, float alpha, ref SimRng rng, out bool reflect, out Vector3 next, out float weight)
        {
            weight = 1;
            Vector3 wo = -direction;
            if (alpha < 1e-3f)
            {
                float cosI = Vector3.Dot(wo, normal);
                float fresnel = Fresnel(cosI, eta);
                if (rng.Uniform() < fresnel)
                {
                    reflect = true;
                    next = direction + 2 * cosI * normal;
                    return Vector3.Dot(next, normal) > 0;
                }
                reflect = false;
                return Refract(wo, normal, eta, out next);
            }
            // The frame of the normal
            Vector3 tangent = Math.Abs(normal.X) > 0.9f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
            tangent = Vector3.Normalize(tangent - Vector3.Dot(tangent, normal) * normal);
            Vector3 bitangent = Vector3.Cross(normal, tangent);
            Vector3 local = new Vector3(Vector3.Dot(wo, tangent), Vector3.Dot(wo, bitangent), Vector3.Dot(wo, normal));
            if (local.Z <= 1e-4f)
            {
                reflect = true;
                next = default;
                return false;
            }
            Vector3 half = SampleVisibleNormal(local, alpha, rng.Uniform(), rng.Uniform());
            Vector3 m = half.X * tangent + half.Y * bitangent + half.Z * normal;
            float cosM = Vector3.Dot(wo, m);
            float fresnelM = Fresnel(cosM, eta);
            float lambdaI = Lambda(local.Z, alpha);
            if (rng.Uniform() < fresnelM)
            {
                reflect = true;
                next = direction + 2 * cosM * m;
                float cosO = Vector3.Dot(next, normal);
                if (cosO <= 1e-4f)
                {
                    return false;
                }
                weight = (1 + lambdaI) / (1 + lambdaI + Lambda(cosO, alpha));
                return true;
            }
            reflect = false;
            if (!Refract(wo, m, eta, out next))
            {
                return false;
            }
            float cosT = -Vector3.Dot(next, normal);
            if (cosT <= 1e-4f)
            {
                return false;
            }
            weight = (1 + lambdaI) / (1 + lambdaI + Lambda(cosT, alpha));
            return true;
        }

        private static float Lambda(float cosTheta, float alpha)
        {
            float cos2 = cosTheta * cosTheta;
            float tan2 = Math.Max(0, 1 - cos2) / Math.Max(cos2, 1e-8f);
            return 0.5f * (-1 + MathF.Sqrt(1 + alpha * alpha * tan2));
        }

        // The sampling of the visible normals of the GGX distribution (Heitz 2018), with wo in the frame of the normal
        private static Vector3 SampleVisibleNormal(Vector3 wo, float alpha, float u1, float u2)
        {
            Vector3 stretched = Vector3.Normalize(new Vector3(alpha * wo.X, alpha * wo.Y, wo.Z));
            float lengthSquared = stretched.X * stretched.X + stretched.Y * stretched.Y;
            Vector3 t1 = lengthSquared > 0 ? new Vector3(-stretched.Y, stretched.X, 0) / MathF.Sqrt(lengthSquared) : new Vector3(1, 0, 0);
            Vector3 t2 = Vector3.Cross(stretched, t1);
            float r = MathF.Sqrt(u1);
            float phi = 2 * MathF.PI * u2;
            float p1 = r * MathF.Cos(phi);
            float p2 = r * MathF.Sin(phi);
            float s = 0.5f * (1 + stretched.Z);
            p2 = (1 - s) * MathF.Sqrt(Math.Max(0, 1 - p1 * p1)) + s * p2;
            Vector3 nh = p1 * t1 + p2 * t2 + MathF.Sqrt(Math.Max(0, 1 - p1 * p1 - p2 * p2)) * stretched;
            return Vector3.Normalize(new Vector3(alpha * nh.X, alpha * nh.Y, Math.Max(0, nh.Z)));
        }

        private static float Fresnel(float cosI, float eta)
        {
            cosI = Math.Min(1, Math.Max(-1, cosI));
            if (cosI < 0)
            {
                return 1;
            }
            float sin2T = (1 - cosI * cosI) / (eta * eta);
            if (sin2T >= 1)
            {
                return 1;
            }
            float cosT = MathF.Sqrt(1 - sin2T);
            float parallel = (eta * cosI - cosT) / (eta * cosI + cosT);
            float perpendicular = (cosI - eta * cosT) / (cosI + eta * cosT);
            return 0.5f * (parallel * parallel + perpendicular * perpendicular);
        }

        // wo points away from the surface on the side of the normal; eta is the index of the far side over that of the near side
        private static bool Refract(Vector3 wo, Vector3 normal, float eta, out Vector3 wt)
        {
            float cosI = Vector3.Dot(wo, normal);
            float sin2T = (1 - cosI * cosI) / (eta * eta);
            if (sin2T >= 1)
            {
                wt = default;
                return false;
            }
            float cosT = MathF.Sqrt(1 - sin2T);
            wt = -wo / eta + (cosI / eta - cosT) * normal;
            wt = Vector3.Normalize(wt);
            return true;
        }
    }

    // SimRng Definition
    internal struct SimRng
    {
        public SimRng(ulong seed)
        {
            state = seed * 2862933555777941757UL + 3037000493UL;
            Next();
            Next();
        }

        public uint Next()
        {
            ulong old = state;
            state = old * 6364136223846793005UL + 1442695040888963407UL;
            uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
            int rotation = (int)(old >> 59);
            return (xorshifted >> rotation) | (xorshifted << ((-rotation) & 31));
        }

        public float Uniform()
        {
            return (Next() >> 8) * (1.0f / 16777216.0f);
        }

        public void Gaussian(out float x, out float y)
        {
            float u1 = Math.Max(Uniform(), 1e-7f);
            float u2 = Uniform();
            float radius = MathF.Sqrt(-2 * MathF.Log(u1));
            x = radius * MathF.Cos(2 * MathF.PI * u2);
            y = radius * MathF.Sin(2 * MathF.PI * u2);
        }

        private ulong state;
    }

    // PlyInstance Definition: the fibers of one ply, as a mesh over a window along the ply, and its bounding volume hierarchy
    internal sealed class PlyInstance
    {
        // PlyInstance Public Methods
        public static PlyInstance Create(PlyDescription ply, double theta, ref SimRng rng)
        {
            int count = ply.fiberCount;
            const int outline = 20;
            double scale = 1;
            double[] centersX = new double[count], centersY = new double[count];
            double[][] radii = new double[count][];
            double[] orientation = new double[count];
            double[] bound = new double[count];
            // The cross-sections: a radial function of the shape for each fiber, at a random orientation
            for (int attempt = 0; attempt < 40; ++attempt)
            {
                bool packed = true;
                for (int f = 0; f < count && packed; ++f)
                {
                    radii[f] = Outline(ply, outline, scale, ref rng, out orientation[f]);
                    bound[f] = 0;
                    for (int j = 0; j < outline; ++j)
                    {
                        bound[f] = Math.Max(bound[f], radii[f][j]);
                    }
                    bool placed = false;
                    for (int tries = 0; tries < 400 && !placed; ++tries)
                    {
                        double radius = Math.Sqrt(rng.Uniform()) * Math.Max(0, ply.plyRadius - bound[f]);
                        double angle = 2 * Math.PI * rng.Uniform();
                        double x = radius * Math.Cos(angle), y = radius * Math.Sin(angle);
                        bool free = true;
                        for (int g = 0; g < f && free; ++g)
                        {
                            double dx = x - centersX[g], dy = y - centersY[g];
                            free = dx * dx + dy * dy >= 0.96 * (bound[f] + bound[g]) * (bound[f] + bound[g]) * 0.9;
                        }
                        if (free)
                        {
                            centersX[f] = x;
                            centersY[f] = y;
                            placed = true;
                        }
                    }
                    packed = placed;
                }
                if (packed)
                {
                    break;
                }
                scale *= 0.95;
            }
            double bounding = ply.plyRadius;
            double window = 6 * bounding * Math.Max(1.0, Math.Abs(Math.Tan(theta))) + 50;
            double step = ply.fiberPitch / 64;
            int segments = (int)Math.Ceiling(2 * window / step) + 1;
            if (segments > 600)
            {
                segments = 600;
            }
            double dz = 2 * window / (segments - 1);
            double phase = 2 * Math.PI * rng.Uniform();
            double chirality = 1;
            int vertexCount = count * outline * segments;
            Vector3[] vertices = new Vector3[vertexCount];
            int[] indices = new int[count * outline * (segments - 1) * 6];
            int triangle = 0;
            for (int f = 0; f < count; ++f)
            {
                for (int s = 0; s < segments; ++s)
                {
                    double z = -window + s * dz;
                    double alpha = phase + chirality * 2 * Math.PI * z / ply.fiberPitch;
                    double ca = Math.Cos(alpha), sa = Math.Sin(alpha);
                    for (int j = 0; j < outline; ++j)
                    {
                        double angle = 2 * Math.PI * j / outline + orientation[f];
                        double x = centersX[f] + radii[f][j] * Math.Cos(angle);
                        double y = centersY[f] + radii[f][j] * Math.Sin(angle);
                        vertices[(f * segments + s) * outline + j] = new Vector3((float)(ca * x - sa * y), (float)(sa * x + ca * y), (float)z);
                    }
                }
                for (int s = 0; s < segments - 1; ++s)
                {
                    for (int j = 0; j < outline; ++j)
                    {
                        int j1 = (j + 1) % outline;
                        int a = (f * segments + s) * outline + j, b = (f * segments + s) * outline + j1;
                        int c = (f * segments + s + 1) * outline + j1, d = (f * segments + s + 1) * outline + j;
                        indices[triangle++] = a;
                        indices[triangle++] = b;
                        indices[triangle++] = c;
                        indices[triangle++] = a;
                        indices[triangle++] = c;
                        indices[triangle++] = d;
                    }
                }
            }
            return new PlyInstance(vertices, indices);
        }

        // The nearest hit of the ray: the distance, the geometric normal (outward from the fiber) and the interpolated one
        public bool Intersect(Vector3 origin, Vector3 direction, out float distance, out Vector3 geometric, out Vector3 smooth)
        {
            distance = float.MaxValue;
            geometric = default;
            smooth = default;
            int hitTriangle = -1;
            float hitU = 0, hitV = 0;
            Vector3 inverse = new Vector3(1 / (direction.X == 0 ? 1e-30f : direction.X), 1 / (direction.Y == 0 ? 1e-30f : direction.Y),
                                          1 / (direction.Z == 0 ? 1e-30f : direction.Z));
            Span<int> stack = stackalloc int[64];
            int top = 0;
            int node = 0;
            while (true)
            {
                BvhNode current = nodes[node];
                if (BoxHit(current, origin, inverse, distance))
                {
                    if (current.count > 0)
                    {
                        for (int i = current.offset; i < current.offset + current.count; ++i)
                        {
                            if (HitTriangle(i, origin, direction, ref distance, out float u, out float v))
                            {
                                hitTriangle = i;
                                hitU = u;
                                hitV = v;
                            }
                        }
                        if (top == 0)
                        {
                            break;
                        }
                        node = stack[--top];
                    }
                    else
                    {
                        stack[top++] = current.offset;
                        node = node + 1;
                    }
                }
                else
                {
                    if (top == 0)
                    {
                        break;
                    }
                    node = stack[--top];
                }
            }
            if (hitTriangle < 0)
            {
                return false;
            }
            int baseIndex = hitTriangle * 3;
            Vector3 n0 = normals[orderedIndices[baseIndex]], n1 = normals[orderedIndices[baseIndex + 1]], n2 = normals[orderedIndices[baseIndex + 2]];
            smooth = Vector3.Normalize((1 - hitU - hitV) * n0 + hitU * n1 + hitV * n2);
            geometric = faceNormals[hitTriangle];
            return true;
        }

        // PlyInstance Private Methods
        private PlyInstance(Vector3[] vertices, int[] indices)
        {
            int triangleCount = indices.Length / 3;
            Vector3[] centroids = new Vector3[triangleCount];
            Vector3[] faces = new Vector3[triangleCount];
            normals = new Vector3[vertices.Length];
            for (int i = 0; i < triangleCount; ++i)
            {
                Vector3 p0 = vertices[indices[3 * i]], p1 = vertices[indices[3 * i + 1]], p2 = vertices[indices[3 * i + 2]];
                centroids[i] = (p0 + p1 + p2) / 3;
                Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                faces[i] = Vector3.Normalize(cross);
                normals[indices[3 * i]] += cross;
                normals[indices[3 * i + 1]] += cross;
                normals[indices[3 * i + 2]] += cross;
            }
            for (int i = 0; i < normals.Length; ++i)
            {
                normals[i] = Vector3.Normalize(normals[i]);
            }
            int[] order = new int[triangleCount];
            for (int i = 0; i < triangleCount; ++i)
            {
                order[i] = i;
            }
            List<BvhNode> list = new List<BvhNode>(2 * triangleCount / 2 + 1);
            Build(list, order, 0, triangleCount, centroids, vertices, indices);
            nodes = list.ToArray();
            p0s = new Vector3[triangleCount];
            edge1 = new Vector3[triangleCount];
            edge2 = new Vector3[triangleCount];
            faceNormals = new Vector3[triangleCount];
            orderedIndices = new int[3 * triangleCount];
            for (int i = 0; i < triangleCount; ++i)
            {
                int source = order[i];
                Vector3 a = vertices[indices[3 * source]], b = vertices[indices[3 * source + 1]], c = vertices[indices[3 * source + 2]];
                p0s[i] = a;
                edge1[i] = b - a;
                edge2[i] = c - a;
                faceNormals[i] = faces[source];
                orderedIndices[3 * i] = indices[3 * source];
                orderedIndices[3 * i + 1] = indices[3 * source + 1];
                orderedIndices[3 * i + 2] = indices[3 * source + 2];
            }
        }

        private static double[] Outline(PlyDescription ply, int outline, double scale, ref SimRng rng, out double orientation)
        {
            double[] radii = new double[outline];
            orientation = 2 * Math.PI * rng.Uniform();
            double fiberRadius = ply.fiberRadius * scale * (0.9 + 0.2 * rng.Uniform());
            double notchAngle = 2 * Math.PI * rng.Uniform();
            double[] wobble = new double[3];
            for (int w = 0; w < 3; ++w)
            {
                wobble[w] = (rng.Uniform() - 0.5) * 0.08;
            }
            for (int j = 0; j < outline; ++j)
            {
                double angle = 2 * Math.PI * j / outline;
                double radius = fiberRadius;
                if (ply.crossSection == FiberCrossSection.Ellipse)
                {
                    double a = fiberRadius / Math.Sqrt(ply.ellipseAspect), b = fiberRadius * Math.Sqrt(ply.ellipseAspect);
                    radius = a * b / Math.Sqrt(b * Math.Cos(angle) * b * Math.Cos(angle) + a * Math.Sin(angle) * a * Math.Sin(angle));
                }
                else if (ply.crossSection == FiberCrossSection.Kidney)
                {
                    // (a hollow on one side: the cross-sections of cotton are kidney-shaped)
                    double d = Math.Atan2(Math.Sin(angle - notchAngle), Math.Cos(angle - notchAngle));
                    radius = fiberRadius * (1.12 - 0.42 * Math.Exp(-d * d / 0.5));
                }
                else if (ply.crossSection == FiberCrossSection.Triangle)
                {
                    // (silk is triangular, with rounded corners)
                    radius = fiberRadius * (1 + 0.16 * Math.Cos(3 * (angle - notchAngle)));
                }
                for (int w = 0; w < 3; ++w)
                {
                    radius *= 1 + wobble[w] * Math.Cos((w + 2) * angle + w);
                }
                radii[j] = radius;
            }
            return radii;
        }

        private static int Build(List<BvhNode> list, int[] order, int start, int end, Vector3[] centroids, Vector3[] vertices, int[] indices)
        {
            int index = list.Count;
            list.Add(default);
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            Vector3 centroidMin = new Vector3(float.MaxValue), centroidMax = new Vector3(float.MinValue);
            for (int i = start; i < end; ++i)
            {
                int t = order[i];
                for (int v = 0; v < 3; ++v)
                {
                    Vector3 p = vertices[indices[3 * t + v]];
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                centroidMin = Vector3.Min(centroidMin, centroids[t]);
                centroidMax = Vector3.Max(centroidMax, centroids[t]);
            }
            BvhNode node = new BvhNode { min = min, max = max };
            if (end - start <= 4)
            {
                node.offset = start;
                node.count = end - start;
                list[index] = node;
                return index;
            }
            Vector3 extent = centroidMax - centroidMin;
            int axis = extent.X > extent.Y ? (extent.X > extent.Z ? 0 : 2) : (extent.Y > extent.Z ? 1 : 2);
            int middle = (start + end) / 2;
            NthElement(order, centroids, axis, start, end - 1, middle);
            Build(list, order, start, middle, centroids, vertices, indices);
            int second = Build(list, order, middle, end, centroids, vertices, indices);
            node.offset = second;
            node.count = 0;
            list[index] = node;
            return index;
        }

        private static float Key(Vector3[] centroids, int triangle, int axis)
        {
            Vector3 c = centroids[triangle];
            return axis == 0 ? c.X : axis == 1 ? c.Y : c.Z;
        }

        private static void NthElement(int[] order, Vector3[] centroids, int axis, int low, int high, int nth)
        {
            while (low < high)
            {
                float pivot = Key(centroids, order[(low + high) / 2], axis);
                int i = low, j = high;
                while (i <= j)
                {
                    while (Key(centroids, order[i], axis) < pivot)
                    {
                        ++i;
                    }
                    while (Key(centroids, order[j], axis) > pivot)
                    {
                        --j;
                    }
                    if (i <= j)
                    {
                        int swap = order[i];
                        order[i] = order[j];
                        order[j] = swap;
                        ++i;
                        --j;
                    }
                }
                if (nth <= j)
                {
                    high = j;
                }
                else if (nth >= i)
                {
                    low = i;
                }
                else
                {
                    return;
                }
            }
        }

        private static bool BoxHit(BvhNode node, Vector3 origin, Vector3 inverse, float far)
        {
            float t0 = 0, t1 = far;
            float a = (node.min.X - origin.X) * inverse.X, b = (node.max.X - origin.X) * inverse.X;
            t0 = Math.Max(t0, Math.Min(a, b));
            t1 = Math.Min(t1, Math.Max(a, b));
            a = (node.min.Y - origin.Y) * inverse.Y;
            b = (node.max.Y - origin.Y) * inverse.Y;
            t0 = Math.Max(t0, Math.Min(a, b));
            t1 = Math.Min(t1, Math.Max(a, b));
            a = (node.min.Z - origin.Z) * inverse.Z;
            b = (node.max.Z - origin.Z) * inverse.Z;
            t0 = Math.Max(t0, Math.Min(a, b));
            t1 = Math.Min(t1, Math.Max(a, b));
            return t0 <= t1;
        }

        private bool HitTriangle(int i, Vector3 origin, Vector3 direction, ref float distance, out float u, out float v)
        {
            u = 0;
            v = 0;
            Vector3 e2 = edge2[i];
            Vector3 p = Vector3.Cross(direction, e2);
            float determinant = Vector3.Dot(edge1[i], p);
            if (Math.Abs(determinant) < 1e-12f)
            {
                return false;
            }
            float inverse = 1 / determinant;
            Vector3 s = origin - p0s[i];
            u = Vector3.Dot(s, p) * inverse;
            if (u < 0 || u > 1)
            {
                return false;
            }
            Vector3 q = Vector3.Cross(s, edge1[i]);
            v = Vector3.Dot(direction, q) * inverse;
            if (v < 0 || u + v > 1)
            {
                return false;
            }
            float t = Vector3.Dot(e2, q) * inverse;
            if (t <= 1e-4f || t >= distance)
            {
                return false;
            }
            distance = t;
            return true;
        }

        // PlyInstance Private Types
        private struct BvhNode
        {
            public Vector3 min, max;
            public int offset, count;
        }

        // PlyInstance Private Members
        private readonly BvhNode[] nodes;
        private readonly Vector3[] p0s, edge1, edge2, faceNormals, normals;
        private readonly int[] orderedIndices;
    }
}

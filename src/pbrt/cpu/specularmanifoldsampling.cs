// (not in pbrt-v4) cpu/specularmanifoldsampling.cs
//
// Unbiased specular manifold sampling (Zeltner, Georgiev, Jakob, "Specular Manifold Sampling for Rendering High-Frequency Caustics and
// Glints", ACM Trans. Graph. 39(4), 2020, Algorithm 2), for a chain of one specular vertex.
//
// The manifold walk of manifoldnee.cs (the Newton iteration of the half vector constraint with the reprojection of the vertex on the surface)
// is started from a random seed: a ray from the shading point in a direction drawn uniformly from the cone of the bounding sphere of the
// object that casts the caustic (the "caustic caster" of the paper), the first hit of that ray on the object. Every solution then has a
// nonzero probability p_k to be found, and 1 / p_k is estimated without bias by the number of walks that are needed to find the solution
// again (a geometric distribution; Booth 2007, the series 1 / p = sum over i of (1 - p)^i of the paper's Eq. 6 and 7).
//
// The estimate of a path is divided by the sum of the densities of all the strategies that sample it (the balance heuristic), and the density
// of this strategy is the density of the point of the light times p_k. The reciprocal of that sum is
//   1 / (P + c p_k) = 1 / (P + c) * sum over i of r^i (1 - p_k)^i,   r = c / (P + c),
// so the walk is repeated while a Russian roulette with the probability r goes on, and the number of walks of the series is the factor K of the
// estimate (P is the density of the other strategies, c the density of the strategy for p_k = 1). Where no other strategy samples the path (a
// point light, a distant light) r = 1 and K is the number of trials of Algorithm 2 itself.
//
// What the paper leaves out and this file does not take from it: the paper combines SMS with the other strategies by leaving the caustic
// paths to SMS alone ("determination of suitable probabilities in the more general caustic setting remains an open problem"); the roulette
// above is the series of the balance heuristic for that case, so that an area light is found by the scattering function and by SMS with the weights
// of the balance heuristic and no bias.
//
// Batch specular manifold sampling (Hong, Wang, Xu, Yan, "Batch Specular Manifold Sampling for caustics rendering", The Visual Computer 2025,
// Algorithms 2 to 4) is the option "smsbatch" N > 1: N walks find the solutions of a connection, the identical ones are merged with a counter, and one
// Bernoulli experiment is shared by all of them: the walks go on until every solution has occurred as often as it was counted, and the
// reciprocal of its probability is LAST / O (the time of its last occurrence over its number of occurrences). The estimate is the mean of
// contribution * counter * LAST / O over the N walks. As the paper has it, the caustic paths of the connection are then the connection's alone: the
// strategies that would sample the same path through the specular vertex have no share of it (the series of the balance heuristic above needs the
// reciprocal of a sum, which LAST / O does not estimate).
//
// The number of trials is capped (maxTrials): a path whose p_k is below 1 / maxTrials is estimated low (counted in ManifoldStats "sms-truncated").

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // The object that the solver treats as the same (the material and the area light, as ManifoldSolver.SameObject compares)
    public struct CasterKey : IEquatable<CasterKey>
    {
        public Material material;
        public Light light;

        public CasterKey(Material material, Light light)
        {
            this.material = material;
            this.light = light;
        }

        public bool Matches(SurfaceInteraction intr)
        {
            return ReferenceEquals(material, intr.material) && ReferenceEquals(light, intr.areaLight);
        }

        public bool Equals(CasterKey other)
        {
            return ReferenceEquals(material, other.material) && ReferenceEquals(light, other.light);
        }

        public override bool Equals(object obj)
        {
            return obj is CasterKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(material) * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(light);
        }
    }

    // The boxes of the objects of the scene, in render space (Primitive.CollectCasterBounds)
    public sealed class CasterBoundsBuilder
    {
        public readonly Dictionary<CasterKey, Bounds3f> bounds = new Dictionary<CasterKey, Bounds3f>();
        readonly List<Transform> transforms = new List<Transform>();

        public void PushTransform(Transform renderFromPrimitive)
        {
            transforms.Add(renderFromPrimitive);
        }

        public void PopTransform()
        {
            transforms.RemoveAt(transforms.Count - 1);
        }

        public void AddBounds(Material material, Light areaLight, Bounds3f box)
        {
            // (the objects of the sampler are those whose material can be a smooth conductor or a smooth dielectric: a connection that no surface of the
            // line stops chooses among them, and every other object in the list would be a choice that finds nothing)
            if (material == null || !(material is DielectricMaterial || material.GetType().Name == "ConductorMaterial"))
            {
                return;
            }
            Bounds3f placed = new Bounds3f();
            for (int corner = 0; corner < 8; ++corner)
            {
                Point3f p = box.Corner(corner);
                for (int i = transforms.Count - 1; i >= 0; --i)
                {
                    p = transforms[i].Apply(p);
                }
                placed = Union(placed, p);
            }
            CasterKey key = new CasterKey(material, areaLight);
            if (bounds.TryGetValue(key, out Bounds3f existing))
            {
                placed = Union(existing, placed);
            }
            bounds[key] = placed;
        }

        // The spheres and the cylinders that are the whole of an object (the exact solutions of a mirror on them), in render space
        public readonly Dictionary<CasterKey, AnalyticMirrorShape> analytic = new Dictionary<CasterKey, AnalyticMirrorShape>();
        // The objects that are flat, all their shapes in one plane (the image of a mirror in them), in render space
        public readonly Dictionary<CasterKey, AnalyticPlane> planes = new Dictionary<CasterKey, AnalyticPlane>();
        // The objects that have another shape too, an animated one or a transform that is not a similarity: no exact solutions
        public readonly HashSet<CasterKey> notAnalytic = new HashSet<CasterKey>();

        static bool PlaneOf(Shape shape, out AnalyticPlane plane)
        {
            plane = default(AnalyticPlane);
            if (shape is Triangle triangle)
            {
                return triangle.AnalyticPlane(out plane.point, out plane.normal);
            }
            if (shape is BilinearPatch patch)
            {
                return patch.AnalyticPlane(out plane.point, out plane.normal);
            }
            if (shape is Disk disk)
            {
                return disk.AnalyticPlane(out plane.point, out plane.normal);
            }
            return false;
        }

        void Spoil(CasterKey key)
        {
            analytic.Remove(key);
            planes.Remove(key);
            notAnalytic.Add(key);
        }

        // The triangles of the objects, in render space: three corners and three normals each (for the Bernstein bounds for caustics, bernsteincaustics.cs)
        public readonly Dictionary<CasterKey, List<BoundVector>> trianglePositions = new Dictionary<CasterKey, List<BoundVector>>();
        public readonly Dictionary<CasterKey, List<BoundVector>> triangleNormals = new Dictionary<CasterKey, List<BoundVector>>();
        // (the objects that have a shape that is not a triangle: no bounds)
        public readonly HashSet<CasterKey> notTriangles = new HashSet<CasterKey>();

        void AddTriangle(CasterKey key, Shape shape)
        {
            Point3f[] corners = new Point3f[3];
            Normal3f[] normals = new Normal3f[3];
            if (!(shape is Triangle triangle) || !triangle.Corners(corners, normals))
            {
                notTriangles.Add(key);
                return;
            }
            if (!trianglePositions.TryGetValue(key, out List<BoundVector> positions))
            {
                positions = new List<BoundVector>();
                trianglePositions[key] = positions;
                triangleNormals[key] = new List<BoundVector>();
            }
            List<BoundVector> normalList = triangleNormals[key];
            for (int k = 0; k < 3; ++k)
            {
                Point3f corner = corners[k];
                Normal3f normal = normals[k];
                for (int i = transforms.Count - 1; i >= 0; --i)
                {
                    corner = transforms[i].Apply(corner);
                    normal = transforms[i].Apply(normal);
                }
                positions.Add(new BoundVector(corner));
                normalList.Add(new BoundVector(normal).Normalized());
            }
        }

        public void AddAnalytic(Material material, Light areaLight, Shape shape)
        {
            if (material == null)
            {
                return;
            }
            CasterKey key = new CasterKey(material, areaLight);
            if (material is DielectricMaterial || material.GetType().Name == "ConductorMaterial")
            {
                AddTriangle(key, shape);
            }
            if (notAnalytic.Contains(key))
            {
                return;
            }
            if (PlaneOf(shape, out AnalyticPlane flat))
            {
                if (analytic.ContainsKey(key))
                {
                    Spoil(key);
                    return;
                }
                for (int i = transforms.Count - 1; i >= 0; --i)
                {
                    flat.point = transforms[i].Apply(flat.point);
                    Normal3f moved = Normalize(transforms[i].Apply(new Normal3f(flat.normal.x, flat.normal.y, flat.normal.z)));
                    flat.normal = new Vector3f(moved.x, moved.y, moved.z);
                }
                if (planes.TryGetValue(key, out AnalyticPlane known))
                {
                    // (one plane for all the shapes of the object: the same normal up to the sign, and the point in the plane of the first)
                    Float scale = 1 + Length(new Vector3f(known.point.x, known.point.y, known.point.z));
                    if (Length(Cross(known.normal, flat.normal)) > 1e-5f || Math.Abs(Dot(known.normal, flat.point - known.point)) > 1e-5f * scale)
                    {
                        Spoil(key);
                    }
                }
                else
                {
                    planes[key] = flat;
                }
                return;
            }
            AnalyticMirrorShape placed = default(AnalyticMirrorShape);
            bool ok = analytic.ContainsKey(key) == false && planes.ContainsKey(key) == false;
            if (ok && shape is Sphere sphere)
            {
                ok = sphere.AnalyticMirror(out placed);
            }
            else if (ok && shape is Cylinder cylinder)
            {
                ok = cylinder.AnalyticMirror(out placed);
            }
            else
            {
                ok = false;
            }
            for (int i = transforms.Count - 1; i >= 0 && ok; --i)
            {
                Vector3f ex = transforms[i].Apply(new Vector3f(1, 0, 0));
                Vector3f ey = transforms[i].Apply(new Vector3f(0, 1, 0));
                Vector3f ez = transforms[i].Apply(new Vector3f(0, 0, 1));
                Float scale = Length(ex);
                ok = scale > 0 && Math.Abs(Length(ey) - scale) <= 1e-4f * scale && Math.Abs(Length(ez) - scale) <= 1e-4f * scale &&
                     Math.Abs(Dot(ex, ey)) <= 1e-4f * scale * scale && Math.Abs(Dot(ex, ez)) <= 1e-4f * scale * scale &&
                     Math.Abs(Dot(ey, ez)) <= 1e-4f * scale * scale;
                if (ok)
                {
                    placed.center = transforms[i].Apply(placed.center);
                    placed.radius *= scale;
                    placed.zLow *= scale;
                    placed.zHigh *= scale;
                    if (placed.cylinder)
                    {
                        placed.axis = Normalize(transforms[i].Apply(placed.axis));
                    }
                }
            }
            if (ok)
            {
                analytic[key] = placed;
            }
            else
            {
                Spoil(key);
            }
        }

        // The boxes of this builder over the whole motion of an animated primitive, added to `target`
        public void AddMotionTo(CasterBoundsBuilder target, AnimatedTransform motion)
        {
            foreach (KeyValuePair<CasterKey, AnalyticMirrorShape> entry in analytic)
            {
                target.analytic.Remove(entry.Key);
                target.planes.Remove(entry.Key);
                target.notAnalytic.Add(entry.Key);
            }
            foreach (KeyValuePair<CasterKey, AnalyticPlane> entry in planes)
            {
                target.analytic.Remove(entry.Key);
                target.planes.Remove(entry.Key);
                target.notAnalytic.Add(entry.Key);
            }
            foreach (CasterKey key in notAnalytic)
            {
                target.analytic.Remove(key);
                target.planes.Remove(key);
                target.notAnalytic.Add(key);
            }
            foreach (KeyValuePair<CasterKey, Bounds3f> entry in bounds)
            {
                target.AddBounds(entry.Key.material, entry.Key.light, motion.MotionBounds(entry.Value));
            }
        }
    }

    // The sampler of the seeds and the count of the trials
    public sealed partial class SpecularManifoldSampler
    {
        public readonly int maxTrials;
        public readonly Float tolerance;
        // The number of walks of a batch (1: Algorithm 2 of the SMS paper, more: the batch method)
        public readonly int batch;

        // The bounding sphere of each object: the seeds look into its cone
        readonly Dictionary<CasterKey, KeyValuePair<Point3f, Float>> spheres = new Dictionary<CasterKey, KeyValuePair<Point3f, Float>>();
        // The box of each object: the aim of the seed of the solution that a connection finds first where the line to the end does not meet the object
        readonly Dictionary<CasterKey, Bounds3f> boxes = new Dictionary<CasterKey, Bounds3f>();
        // The objects in the order that a connection chooses among them where no surface of the line to the end bends the light
        readonly List<CasterKey> keys = new List<CasterKey>();
        // The objects whose mirror solutions are known exactly (analyticmirror.cs), and whether the material of each is a mirror
        readonly Dictionary<CasterKey, AnalyticMirrorShape> analytic = new Dictionary<CasterKey, AnalyticMirrorShape>();
        // The flat objects (the chains of mirrors with the images in their planes, analyticchains.cs)
        readonly Dictionary<CasterKey, AnalyticPlane> planes = new Dictionary<CasterKey, AnalyticPlane>();
        readonly System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool> mirrorStatus = new System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool>();
        // (the same for the reflection of a smooth dielectric: the object reflects as a mirror does, with the reflectance of its surface)
        readonly System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool> reflectorStatus = new System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool>();

        public int casterCount
        {
            get
            {
                return keys.Count;
            }
        }

        public SpecularManifoldSampler(CasterBoundsBuilder builder, int maxTrials, Float tolerance, int batch)
        {
            this.maxTrials = maxTrials;
            this.tolerance = tolerance;
            this.batch = batch;
            // (the environment variable MAGI_SMS_NOEXACT leaves all the connections to the walks: the comparison of the two)
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAGI_SMS_NOEXACT")))
            {
                foreach (KeyValuePair<CasterKey, AnalyticMirrorShape> entry in builder.analytic)
                {
                    analytic[entry.Key] = entry.Value;
                }
                foreach (KeyValuePair<CasterKey, AnalyticPlane> entry in builder.planes)
                {
                    planes[entry.Key] = entry.Value;
                }
            }
            foreach (KeyValuePair<CasterKey, List<BoundVector>> entry in builder.trianglePositions)
            {
                if (!builder.notTriangles.Contains(entry.Key))
                {
                    trianglePositions[entry.Key] = entry.Value.ToArray();
                    triangleNormals[entry.Key] = builder.triangleNormals[entry.Key].ToArray();
                }
            }
            foreach (KeyValuePair<CasterKey, Bounds3f> entry in builder.bounds)
            {
                Bounds3f box = entry.Value;
                Point3f center = new Point3f(0.5f * (box.pMin.x + box.pMax.x), 0.5f * (box.pMin.y + box.pMax.y), 0.5f * (box.pMin.z + box.pMax.z));
                Float radius = 0.5f * Length(box.Diagonal());
                spheres[entry.Key] = new KeyValuePair<Point3f, Float>(center, radius);
                boxes[entry.Key] = box;
                keys.Add(entry.Key);
            }
        }

        public CasterKey KeyAt(int index)
        {
            return keys[index];
        }

        // Whether the seeds can be drawn for the object of the surface
        public bool Knows(ManifoldSurface caster)
        {
            return spheres.ContainsKey(new CasterKey(caster.intr.material, caster.intr.areaLight));
        }

        public bool Knows(SurfaceInteraction intr)
        {
            return intr != null && spheres.ContainsKey(new CasterKey(intr.material, intr.areaLight));
        }

        // The seed of the walk: the first surface along a ray from x0 whose direction is uniform in the cone of the bounding sphere of the object
        // (the whole sphere of directions where x0 is inside it); false where the ray misses the object (a trial that did not find it)
        bool SampleSeed(ManifoldTracer tracer, Interaction x0, ManifoldSurface caster, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf)
        {
            CasterKey key = new CasterKey(caster.intr.material, caster.intr.areaLight);
            return SampleSeed(tracer, x0, key, rs, out seedIntr, out seedBsdf) && ManifoldSolver.SameObject(seedIntr, caster.intr);
        }

        bool SampleSeed(ManifoldTracer tracer, Interaction x0, CasterKey key, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf)
        {
            return SampleSeed(tracer, x0, key, rs, out seedIntr, out seedBsdf, out Vector3f unusedDirection);
        }

        bool SampleSeed(ManifoldTracer tracer, Interaction x0, CasterKey key, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf, out Vector3f direction)
        {
            return SampleSeed(tracer, x0, key, 1, rs, out seedIntr, out seedBsdf, out direction, out Point3f[] unusedTargets);
        }

        // The seed of a walk for a chain of `length` vertices whose first vertex is on the object `key`: with the probability of "smsphotonshare" (the mixed
        // mode of the photons, photonseeds.cs) from a caustic photon of the object and the length (`targets` are then the vertices of the photon for the rays
        // of the rest of the chain), else uniform in the cone of the object. The mixture is the distribution of the seeds, whatever the walk: the walks of the
        // series that estimates 1 / p(x) are made by the same function.
        bool SampleSeed(ManifoldTracer tracer, Interaction x0, CasterKey key, int length, VolumePathSupport.Services rs, out SurfaceInteraction seedIntr,
                        out BSDF seedBsdf, out Vector3f direction, out Point3f[] targets)
        {
            if (PhotonSeed(tracer, x0, key, length, rs, out seedIntr, out seedBsdf, out direction, out targets, out bool traced))
            {
                return traced;
            }
            Float u0 = rs.GenerateRandomNumber();
            Float u1 = rs.GenerateRandomNumber();
            return SampleSeedFrom(tracer, x0, key, u0, u1, out seedIntr, out seedBsdf, out direction);
        }

        // The seed for the two random numbers
        bool SampleSeedFrom(ManifoldTracer tracer, Interaction x0, CasterKey key, Float u0, Float u1, out SurfaceInteraction seedIntr, out BSDF seedBsdf,
                            out Vector3f direction)
        {
            seedIntr = null;
            seedBsdf = default;
            KeyValuePair<Point3f, Float> sphere = spheres[key];
            Point3f origin = x0.p();
            Vector3f toCenter = sphere.Key - origin;
            Float distance = Length(toCenter);
            if (distance <= 1.0001f * sphere.Value)
            {
                Float z = 1 - 2 * u0;
                Float r = std.sqrt(Math.Max((Float)0, 1 - z * z));
                Float phi = 2 * Pi * u1;
                direction = new Vector3f(r * std.cos(phi), r * std.sin(phi), z);
            }
            else
            {
                Float sin2Max = sphere.Value * sphere.Value / (distance * distance);
                Float cosMax = std.sqrt(Math.Max((Float)0, 1 - sin2Max));
                Float cosTheta = 1 - u0 * (1 - cosMax);
                Float sinTheta = std.sqrt(Math.Max((Float)0, 1 - cosTheta * cosTheta));
                Float phi = 2 * Pi * u1;
                Vector3f axis = toCenter / distance;
                ManifoldSolver.CoordinateSystem(axis, out Vector3f s, out Vector3f t);
                direction = s * (sinTheta * std.cos(phi)) + t * (sinTheta * std.sin(phi)) + axis * cosTheta;
            }
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            return tracer.Trace(ray, Infinity, out seedIntr, out seedBsdf);
        }

        // One walk of a connection where no surface of the line to the end bends the light: the object is the one of the list at `index` (the connection
        // chose it among all with the probability 1 / casterCount), the surface at the seed gives its material to the walk. `caster` is that surface.
        public bool WalkObject(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int index, bool reflect, SampledWavelengths lambda, int maxIterations,
                               VolumePathSupport.Services rs, out ManifoldSurface caster, out ManifoldVertex vtx, out SurfaceInteraction finalIntr,
                               out BSDF finalBsdf, out Float g, out Float det1, out Float det2)
        {
            caster = null;
            vtx = default;
            finalIntr = null;
            finalBsdf = default;
            g = 0;
            det1 = 0;
            det2 = 0;
            CasterKey key = keys[index];
            if (!SampleSeed(tracer, x0, key, rs, out SurfaceInteraction seedIntr, out BSDF seedBsdf) || !key.Matches(seedIntr))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            caster = ManifoldSurface.Create(seedIntr, seedBsdf, lambda, lambda);
            if (caster == null || (reflect && caster.dielectric == null))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            if (reflect)
            {
                // (the reflections of a dielectric object: the surface as a mirror)
                caster = caster.Reflecting();
            }
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            bool solved = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, caster, caster.etaVertex, maxIterations, true, seed, out vtx,
                                                           out finalIntr, out finalBsdf, out g, out det1, out det2);
            ManifoldStats.Count(solved ? "sms-walk-solved" : "sms-walk-failed");
            return solved;
        }

        // One walk from a random seed: the solved vertex, or false where the seed missed the object or the walk did not converge
        public bool Walk(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, int maxIterations, VolumePathSupport.Services rs,
                         out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1, out Float det2)
        {
            vtx = default;
            finalIntr = null;
            finalBsdf = default;
            g = 0;
            det1 = 0;
            det2 = 0;
            if (!SampleSeed(tracer, x0, caster, rs, out SurfaceInteraction seedIntr, out BSDF seedBsdf))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            ManifoldSurface seedSurface = caster.At(seedIntr, seedBsdf);
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            bool solved = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, seedSurface, caster.etaVertex, maxIterations, true, seed, out vtx,
                                                           out finalIntr, out finalBsdf, out g, out det1, out det2);
            ManifoldStats.Count(solved ? "sms-walk-solved" : "sms-walk-failed");
            return solved;
        }


        // ---- The exact solutions of a mirror on a sphere or a cylinder ----

        // Whether the material of the object is a mirror, from a point of its surface (the same at all its points); false where no probe ray finds the object
        bool IsExactMirror(ManifoldTracer tracer, CasterKey key, AnalyticMirrorShape shape)
        {
            return IsExactMirror(tracer, key, shape, false);
        }

        // (`reflect`: the reflection of a smooth dielectric, in the place of a mirror)
        bool IsExactMirror(ManifoldTracer tracer, CasterKey key, AnalyticMirrorShape shape, bool reflect)
        {
            System.Collections.Concurrent.ConcurrentDictionary<CasterKey, bool> status = reflect ? reflectorStatus : mirrorStatus;
            if (status.TryGetValue(key, out bool known))
            {
                return known;
            }
            Vector3f first;
            Vector3f second;
            Vector3f axisOfProbes = shape.cylinder ? shape.axis : new Vector3f(0, 0, 1);
            ManifoldSolver.CoordinateSystem(axisOfProbes, out first, out second);
            Float middle = shape.cylinder ? 0.5f * (shape.zLow + shape.zHigh) : 0;
            Vector3f[] directions = new Vector3f[] { first, second, -first, -second };
            for (int i = 0; i < directions.Length + 2; ++i)
            {
                Vector3f outward = i < directions.Length ? directions[i] : (i == directions.Length ? axisOfProbes : -axisOfProbes);
                if (shape.cylinder && i >= directions.Length)
                {
                    continue;
                }
                Point3f onSurface = shape.center + outward * shape.radius + (shape.cylinder ? shape.axis * middle : new Vector3f(0, 0, 0));
                Float gap = 1e-3f * shape.radius;
                Ray ray = new Ray(onSurface + outward * gap, -outward, 0);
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

        // Whether the connection through the object has its solutions known exactly (a mirror that is a sphere or a cylinder)
        public bool IsExact(ManifoldTracer tracer, CasterKey key)
        {
            return analytic.TryGetValue(key, out AnalyticMirrorShape shape) && IsExactMirror(tracer, key, shape);
        }

        public bool IsExact(ManifoldTracer tracer, ManifoldSurface caster)
        {
            return IsExact(tracer, new CasterKey(caster.intr.material, caster.intr.areaLight));
        }

        // All the solutions of the connection of x0 to the end on the object that x0 sees, as the solver has them: false where they are not known exactly. Each
        // solution is found with probability 1, so the factor of the series of walks is 1 for all of them.
        public bool SolveExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, int maxIterations, List<ManifoldSurface> surfaces,
                               List<ManifoldVertex> vertices, List<SurfaceInteraction> intrs, List<BSDF> bsdfs, List<Float> terms)
        {
            return SolveExact(tracer, x0, ep, key, false, maxIterations, surfaces, vertices, intrs, bsdfs, terms);
        }

        // The points `points` of the object (with the normals of the surface there) that are solutions of the connection: each is found again on the surface
        // by a ray, must be the surface that x0 sees there, and is polished by the solver, which gives its geometric term. `refraction`: the solutions
        // of the refraction of a dielectric (otherwise those of a mirror, or of the reflection of a dielectric with `reflect`). `accepted` gets the
        // indices of the points that are solutions.
        void AcceptPoints(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, bool reflect, bool refraction, int maxIterations,
                          Point3f[] points, Vector3f[] normals, int count, Float size, List<ManifoldSurface> surfaces, List<ManifoldVertex> vertices,
                          List<SurfaceInteraction> intrs, List<BSDF> bsdfs, List<Float> terms, List<int> accepted)
        {
            Point3f from = x0.p();
            for (int i = 0; i < count; ++i)
            {
                // the ray reaches the point from the side that the light comes to it from
                Vector3f outward = normals[i];
                Float side = Dot(outward, from - points[i]) >= 0 ? 1 : -1;
                Float gap = 1e-3f * size;
                Ray ray = new Ray(points[i] + outward * (side * gap), outward * -side, x0.time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction seedIntr, out BSDF seedBsdf) || !key.Matches(seedIntr))
                {
                    ManifoldStats.Count("sms-exact-seed-missed");
                    continue;
                }
                ManifoldSurface surface = tracer.Specular(seedIntr, seedBsdf);
                if (reflect && surface != null && surface.dielectric != null)
                {
                    surface = surface.Reflecting();
                }
                if (surface == null || (refraction ? surface.dielectric == null || surface.reflects : !surface.IsMirror()))
                {
                    ManifoldStats.Count("sms-exact-seed-missed");
                    continue;
                }
                // The solver sees the surface from x0 (the vertex is the first hit of the ray from x0): a solution behind another part of the object is no path
                Vector3f toRoot = Normalize(seedIntr.p() - from);
                Ray visibility = new Ray(ManifoldSolver.RayOrigin(x0, toRoot), toRoot, x0.time);
                if (!tracer.Trace(visibility, Infinity, out SurfaceInteraction visibleIntr, out BSDF visibleBsdf) || !key.Matches(visibleIntr) ||
                    Distance(visibleIntr.p(), seedIntr.p()) > 1e-3f * size)
                {
                    ManifoldStats.Count("sms-exact-occluded");
                    continue;
                }
                // (the solution is the seed: it is not moved off the root, and the solver only polishes it and gives its geometric term)
                ManifoldVertex seed = ManifoldSolver.InitVertex(visibleIntr, surface.etaVertex);
                if (!ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, surface, surface.etaVertex, maxIterations, true, seed, out ManifoldVertex vtx,
                                                      out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1, out Float det2, false) ||
                    Distance(vtx.p, points[i]) > 1e-2f * size)
                {
                    ManifoldStats.Count("sms-exact-polish-failed");
                    continue;
                }
                surfaces.Add(surface.At(finalIntr, finalBsdf));
                vertices.Add(vtx);
                intrs.Add(finalIntr);
                bsdfs.Add(finalBsdf);
                terms.Add(g);
                if (accepted != null)
                {
                    accepted.Add(i);
                }
            }
        }

        // (`reflect`: the reflections of a smooth dielectric object, whose surface reflects as a mirror does: the same solutions, with its reflectance)
        public bool SolveExact(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, bool reflect, int maxIterations, List<ManifoldSurface> surfaces,
                               List<ManifoldVertex> vertices, List<SurfaceInteraction> intrs, List<BSDF> bsdfs, List<Float> terms)
        {
            Point3f from = x0.p();
            Point3f[] points = new Point3f[AnalyticMirrorRoots.MaxRoots];
            Vector3f[] normals = new Vector3f[AnalyticMirrorRoots.MaxRoots];
            int count = 0;
            Float size;
            if (planes.TryGetValue(key, out AnalyticPlane flat) && IsFlatMirror(tracer, key, flat, reflect))
            {
                // (a flat mirror: the one solution is where the line from the image of x0 to the end crosses the plane)
                Float height = Dot(flat.normal, from - flat.point);
                Point3f image = from - flat.normal * (2 * height);
                Vector3f toEnd = ep.isDir ? ep.dir : ep.pos - image;
                Float slope = Dot(flat.normal, toEnd);
                Float along = slope != 0 ? -Dot(flat.normal, image - flat.point) / slope : -1;
                if (along > 0 && (ep.isDir || along < 1))
                {
                    points[0] = image + toEnd * along;
                    normals[0] = flat.normal;
                    count = 1;
                }
                size = Distance(from, points[0]) + 1e-3f;
            }
            else if (analytic.TryGetValue(key, out AnalyticMirrorShape shape) && IsExactMirror(tracer, key, shape, reflect))
            {
                Point3f to = ep.pos;
                if (ep.isDir)
                {
                    Float far = 1e4f * (Distance(from, shape.center) + shape.radius + 1);
                    to = from + ep.dir * far;
                }
                count = AnalyticMirrorRoots.Solve(shape, from, to, points, normals, out bool degenerate);
                if (degenerate)
                {
                    return false;
                }
                size = shape.radius;
            }
            else
            {
                return false;
            }
            AcceptPoints(tracer, x0, ep, key, reflect, false, maxIterations, points, normals, count, size, surfaces, vertices, intrs, bsdfs, terms, null);
            ManifoldStats.Count("sms-exact-solutions", surfaces.Count);
            return true;
        }

        // Whether `found` is one of the exact solutions of the connection (the walks of CountTrials need not estimate its probability: it is 1)
        public bool IsExactSolution(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, Point3f found)
        {
            CasterKey key = new CasterKey(caster.intr.material, caster.intr.areaLight);
            bool reflect = caster.reflects && caster.dielectric != null;
            if (BernsteinCovers(key, ep, x0))
            {
                // (the connection of the Bernstein bounds has all the solutions of the object)
                return true;
            }
            if (planes.TryGetValue(key, out AnalyticPlane flat) && IsFlatMirror(tracer, key, flat, reflect))
            {
                // (a flat mirror has one solution)
                return true;
            }
            if (!analytic.TryGetValue(key, out AnalyticMirrorShape shape) || !IsExactMirror(tracer, key, shape, reflect))
            {
                return false;
            }
            Point3f from = x0.p();
            Point3f to = ep.pos;
            if (ep.isDir)
            {
                Float far = 1e4f * (Distance(from, shape.center) + shape.radius + 1);
                to = from + ep.dir * far;
            }
            Point3f[] points = new Point3f[AnalyticMirrorRoots.MaxRoots];
            Vector3f[] normals = new Vector3f[AnalyticMirrorRoots.MaxRoots];
            int count = AnalyticMirrorRoots.Solve(shape, from, to, points, normals, out bool degenerate);
            if (degenerate)
            {
                return false;
            }
            Float limit = Math.Max(tolerance * Distance(from, found), 1e-3f * shape.radius);
            for (int i = 0; i < count; ++i)
            {
                if (Distance(points[i], found) <= limit)
                {
                    return true;
                }
            }
            return false;
        }

        // ---- The solution of the straight line ----

        // (the environment variable MAGI_SMS_NOFIRST leaves the solution of the line to the walks: the comparison of the two)
        readonly bool firstSolutions = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAGI_SMS_NOFIRST"));

        // The solution that the solver finds from the surface of the object on the straight line from x0 to the end (the solve of manifold next event estimation:
        // no random number in it, so the connection finds this solution with probability 1 and it needs no series of walks). False where the line does not
        // meet the object first or the solve fails. `surface` is the surface of the line.
        public bool FirstSolution(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, bool reflect, int maxIterations, out ManifoldSurface surface,
                                  out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float slack)
        {
            surface = null;
            vtx = default;
            finalIntr = null;
            finalBsdf = default;
            g = 0;
            slack = 0;
            if (!firstSolutions)
            {
                return false;
            }
            Vector3f toEnd = ep.isDir ? ep.dir : ep.pos - x0.p();
            Float reach = ep.isDir ? Infinity : Length(toEnd);
            Vector3f direction = Normalize(toEnd);
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hit, out BSDF hitBsdf) || !key.Matches(hit) || Distance(hit.p(), x0.p()) >= reach)
            {
                // The line does not meet the object first: the seed is where a ray from x0 aimed at the object meets it. The aim is a function of x0, the
                // end and the box of the object alone (no random number), so this solution too is found with probability 1.
                Vector3f aim = AimAt(key, x0.p(), ep, reflect) - x0.p();
                if (!(Length(aim) > 0))
                {
                    return false;
                }
                aim = Normalize(aim);
                Ray aimed = new Ray(ManifoldSolver.RayOrigin(x0, aim), aim, x0.time);
                if (!tracer.Trace(aimed, Infinity, out hit, out hitBsdf) || !key.Matches(hit))
                {
                    return false;
                }
            }
            surface = tracer.Specular(hit, hitBsdf);
            if (surface == null || (reflect && surface.dielectric == null))
            {
                return false;
            }
            if (reflect)
            {
                surface = surface.Reflecting();
            }
            if (!ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, surface, surface.etaVertex, maxIterations, false, default(ManifoldVertex), out vtx,
                                                  out finalIntr, out finalBsdf, out g, out Float det1, out Float det2))
            {
                ManifoldStats.Count("sms-first-solution-none");
                return false;
            }
            slack = ManifoldSolver.LastSolveSlack;
            ManifoldStats.Count("sms-first-solution");
            return true;
        }

        // The point that the seed of FirstSolution is aimed at. For a reflection: where the line from x0 to the image of the end in the middle plane of the
        // box (perpendicular to its thinnest side) crosses that plane, which is the solution itself for a flat object; else the center of the box.
        Point3f AimAt(CasterKey key, Point3f from, ManifoldEndpoint ep, bool reflect)
        {
            Bounds3f box = boxes[key];
            Point3f center = new Point3f(0.5f * (box.pMin.x + box.pMax.x), 0.5f * (box.pMin.y + box.pMax.y), 0.5f * (box.pMin.z + box.pMax.z));
            if (!reflect)
            {
                return center;
            }
            Vector3f size = box.Diagonal();
            Vector3f normal = size.x <= size.y && size.x <= size.z ? new Vector3f(1, 0, 0) : (size.y <= size.z ? new Vector3f(0, 1, 0) : new Vector3f(0, 0, 1));
            Float height = Dot(normal, from - center);
            Vector3f toImage;
            if (ep.isDir)
            {
                toImage = ep.dir - normal * (2 * Dot(normal, ep.dir));
            }
            else
            {
                Float endHeight = Dot(normal, ep.pos - center);
                if (height * endHeight <= 0)
                {
                    return center;
                }
                toImage = ep.pos - normal * (2 * endHeight) - from;
            }
            Float slope = Dot(normal, toImage);
            if (slope * height >= 0)
            {
                return center;
            }
            return from + toImage * (-height / slope);
        }

        // Whether the two points are the same solution of the connection of x0 (`slack`: the error of position of the first)
        public bool SameSolution(Interaction x0, Point3f first, Float slack, Point3f other)
        {
            return Distance(first, other) <= Math.Max(tolerance * Distance(x0.p(), first), 4 * slack);
        }

        bool IsFirstSolution(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, Point3f found, int maxIterations)
        {
            CasterKey key = new CasterKey(caster.intr.material, caster.intr.areaLight);
            return FirstSolution(tracer, x0, ep, key, caster.reflects, maxIterations, out ManifoldSurface surface, out ManifoldVertex vtx, out SurfaceInteraction finalIntr,
                                 out BSDF finalBsdf, out Float g, out Float slack) && SameSolution(x0, vtx.p, slack, found);
        }

        // The factor K of the series: 1, plus one for every walk that does not find the solution `found` again, while the roulette of probability
        // `share` (r of the header; 1 where no other strategy samples the path) goes on. The mean of K is the sum of r^i (1 - p_k)^i.
        public Float CountTrials(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, Point3f found, Float share,
                                 int maxIterations, VolumePathSupport.Services rs)
        {
            return CountTrials(tracer, x0, ep, caster, new Point3f[] { found }, share, maxIterations, rs);
        }

        // (for a chain of 2 or more vertices the walk is the one of WalkChain, with the length of the chain among those of the strategy, and the walk finds
        // the solution again where it has the same length and all its vertices are within the tolerance)
        public Float CountTrials(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, Point3f[] found, Float share,
                                 int maxIterations, VolumePathSupport.Services rs, int maxVertices = 1)
        {
            // (photon driven manifold sampling, photonseeds.cs: where the paths of the object are those of the photons, the walk of the series is that of the
            // photons, and no solution is found by the first solution of the line)
            bool photonProcess = photonCount > 0 && (found.Length > 1 || PhotonWalks(caster));
            if (found.Length == 1 && (IsExactSolution(tracer, x0, ep, caster, found[0]) || (!photonProcess && IsFirstSolution(tracer, x0, ep, caster, found[0], maxIterations))))
            {
                // (the solution is one of those that the connection sums over: found with probability 1)
                ManifoldStats.Count("sms-trials", 1);
                return 1;
            }
            if (found.Length > 1 && FoundIsExact(tracer, x0, ep, found, maxVertices))
            {
                // (the chain is one of those that the connection sums over: found with probability 1)
                ManifoldStats.Count("sms-trials", 1);
                return 1;
            }
            int count = 1;
            Float limit = tolerance * Distance(x0.p(), found[0]);
            // (the solution that was found has its own error of position, the walks that find it again have theirs: a walk finds it again where the two ends are
            // within the larger of the two errors, so a solution that ended off the root near a caustic edge is recognised from both sides)
            Float foundSlack = found.Length == 1 ? ManifoldSolver.LastSolveSlack : 0;
            ManifoldChainVertex[] chainWork = found.Length > 1 || photonProcess ? new ManifoldChainVertex[ManifoldSolver.MaxChainVertices] : null;
            while (true)
            {
                if (share < 1 && rs.GenerateRandomNumber() >= share)
                {
                    break;
                }
                if (count > maxTrials)
                {
                    ManifoldStats.Count("sms-truncated");
                    break;
                }
                bool same = false;
                if (photonProcess)
                {
                    if (WalkPhoton(tracer, x0, ep, maxVertices, maxIterations, rs, chainWork, out int photonLength, out Float photonG) && photonLength == found.Length)
                    {
                        same = true;
                        for (int k = 0; k < photonLength && same; ++k)
                        {
                            same = Distance(chainWork[k].v.p, found[k]) <= (found.Length == 1 ? Math.Max(limit, 4 * Math.Max(foundSlack, ManifoldSolver.LastSolveSlack)) : limit);
                        }
                    }
                }
                else if (found.Length == 1)
                {
                    same = Walk(tracer, x0, ep, caster, maxIterations, rs, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf,
                                out Float g, out Float det1, out Float det2) && Distance(vtx.p, found[0]) <= Math.Max(limit, 4 * Math.Max(foundSlack, ManifoldSolver.LastSolveSlack));
                }
                else if (WalkChain(tracer, x0, ep, maxVertices, maxIterations, rs, chainWork, out int walkLength, out Float chainG) && walkLength == found.Length)
                {
                    same = true;
                    for (int k = 0; k < walkLength && same; ++k)
                    {
                        same = Distance(chainWork[k].v.p, found[k]) <= limit;
                    }
                }
                if (same)
                {
                    break;
                }
                ++count;
            }
            ManifoldStats.Count("sms-trials", count);
            return count;
        }

        // One walk of the chains of 2 or more vertices: the length of the chain among 2 to `maxVertices` and the object of its first vertex among all the
        // objects of the manifold, each with the same probability, the seed from a direction in the cone of the object, the specular walk from the vertex
        // that it meets for the rest of the chain, and the Newton solve of the chain. The solution is the chain in `chain` (`length` vertices); false
        // where a step failed (the walks that fail are the walks of the experiment all the same).
        public bool WalkChain(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int maxVertices, int maxIterations, VolumePathSupport.Services rs,
                              ManifoldChainVertex[] chain, out int length, out Float g)
        {
            length = 0;
            g = 0;
            if (keys.Count == 0 || maxVertices < 2)
            {
                return false;
            }
            int n = 2 + Math.Min((int)(rs.GenerateRandomNumber() * (maxVertices - 1)), maxVertices - 2);
            CasterKey key = keys[Math.Min((int)(rs.GenerateRandomNumber() * keys.Count), keys.Count - 1)];
            if (!SampleSeed(tracer, x0, key, n, rs, out SurfaceInteraction seedIntr, out BSDF seedBsdf, out Vector3f direction, out Point3f[] targets) ||
                !key.Matches(seedIntr))
            {
                ManifoldStats.Count("sms-chain-seed-missed");
                return false;
            }
            return SolveSeededChain(tracer, x0, ep, n, seedIntr, seedBsdf, direction, targets, maxVertices, maxIterations, rs, chain, out length, out g);
        }

        // The chain of `n` vertices from a seed: the first surface that the seed ray met, the other vertices by the specular walk from it (`targets` where the
        // seeds are from a photon: each ray goes toward the vertex of the photon, inside the perturbation cone), then the Newton solve of the chain and its
        // geometric term. The solution is in `chain` (`length` vertices); false where a step failed.
        bool SolveSeededChain(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int n, SurfaceInteraction seedIntr, BSDF seedBsdf, Vector3f direction,
                              Point3f[] targets, int maxVertices, int maxIterations, VolumePathSupport.Services rs, ManifoldChainVertex[] chain, out int length,
                              out Float g)
        {
            length = 0;
            g = 0;
            ManifoldSurface first = tracer.Specular(seedIntr, seedBsdf);
            if (first == null || !ManifoldSolver.ChainVertexInit(first, out chain[0]))
            {
                ManifoldStats.Count("sms-chain-seed-missed");
                return false;
            }
            Vector3f dir = ManifoldSolver.ChainWalkDir(direction, chain[0]);
            for (int k = 1; k < n; ++k)
            {
                Interaction origin = chain[k - 1].surface.intr;
                if (targets != null && k < targets.Length)
                {
                    Vector3f toTarget = targets[k] - origin.p();
                    Float targetDistance = Length(toTarget);
                    if (targetDistance > 1e-6f)
                    {
                        dir = PhotonJitter(toTarget / targetDistance, rs);
                    }
                }
                Ray ray = new Ray(ManifoldSolver.RayOrigin(origin, dir), dir, x0.time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hitIntr, out BSDF hitBsdf))
                {
                    ManifoldStats.Count("sms-chain-seed-short");
                    return false;
                }
                ManifoldSurface hit = tracer.Specular(hitIntr, hitBsdf);
                if (hit == null || !ManifoldSolver.ChainVertexInit(hit, out chain[k]))
                {
                    ManifoldStats.Count("sms-chain-seed-short");
                    return false;
                }
                dir = ManifoldSolver.ChainWalkDir(dir, chain[k]);
            }
            ManifoldJacobianBlock[] blocks = new ManifoldJacobianBlock[ManifoldSolver.MaxChainVertices];
            if (!ManifoldSolver.SolveChain(tracer, x0.time, x0.p(), ep, chain, n, maxIterations, out string failWhy, blocks))
            {
                ManifoldStats.Count("sms-chain-failed");
                return false;
            }
            if (!ManifoldSolver.ChainGeometricTerm(x0.p(), ep, chain, n, blocks, out g, out string geoFail, tracer, x0.time))
            {
                ManifoldStats.Count("sms-chain-geo-failed");
                return false;
            }
            if (ChainIsExact(tracer, x0, ep, chain, n, maxVertices))
            {
                // (the sequence of objects is summed over exactly by SolveExactChains)
                ManifoldStats.Count("sms-chain-exact-skipped");
                return false;
            }
            length = n;
            ManifoldStats.Count("sms-chain-solved");
            return true;
        }

        // The index of the solution of the list that the point is (the walks of one connection end on the same solution within the tolerance), or -1
        int Match(List<Point3f> solutions, Interaction x0, Point3f p)
        {
            for (int i = 0; i < solutions.Count; ++i)
            {
                if (Distance(solutions[i], p) <= Math.Max(tolerance * Distance(x0.p(), solutions[i]), 4 * ManifoldSolver.LastSolveSlack))
                {
                    return i;
                }
            }
            return -1;
        }

        // (with the error of position of each solution of the list, as CountTrials)
        int Match(List<Point3f> solutions, List<Float> slacks, Interaction x0, Point3f p)
        {
            for (int i = 0; i < solutions.Count; ++i)
            {
                if (Distance(solutions[i], p) <= Math.Max(tolerance * Distance(x0.p(), solutions[i]), 4 * Math.Max(slacks[i], ManifoldSolver.LastSolveSlack)))
                {
                    return i;
                }
            }
            return -1;
        }

        // The sampling step of the batch method (Algorithm 2 of the paper): `batch` walks, the solutions that they find merged with a counter
        // (the walks that diverge are solutions of no contribution: they count in the batch only)
        public void SampleBatch(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, int maxIterations,
                                VolumePathSupport.Services rs, List<ManifoldVertex> vertices, List<SurfaceInteraction> intrs, List<BSDF> bsdfs,
                                List<Float> terms, List<int> counts)
        {
            List<Point3f> points = new List<Point3f>();
            List<Float> slacks = new List<Float>();
            for (int i = 0; i < batch; ++i)
            {
                if (!Walk(tracer, x0, ep, caster, maxIterations, rs, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g,
                          out Float det1, out Float det2))
                {
                    continue;
                }
                int index = Match(points, slacks, x0, vtx.p);
                if (index >= 0)
                {
                    counts[index] = counts[index] + 1;
                    continue;
                }
                points.Add(vtx.p);
                slacks.Add(ManifoldSolver.LastSolveSlack);
                vertices.Add(vtx);
                intrs.Add(finalIntr);
                bsdfs.Add(finalBsdf);
                terms.Add(g);
                counts.Add(1);
            }
        }

        // The sampling step of the batch method where the connection chose the object `index` (as WalkObject); `caster` is the surface of the first walk that
        // reached the object
        public void SampleBatchObject(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int index, bool reflect, SampledWavelengths lambda, int maxIterations,
                                      VolumePathSupport.Services rs, out ManifoldSurface caster, List<ManifoldVertex> vertices, List<SurfaceInteraction> intrs,
                                      List<BSDF> bsdfs, List<Float> terms, List<int> counts)
        {
            caster = null;
            List<Point3f> points = new List<Point3f>();
            List<Float> slacks = new List<Float>();
            for (int i = 0; i < batch; ++i)
            {
                if (!WalkObject(tracer, x0, ep, index, reflect, lambda, maxIterations, rs, out ManifoldSurface walkCaster, out ManifoldVertex vtx,
                                out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1, out Float det2))
                {
                    continue;
                }
                if (caster == null)
                {
                    caster = walkCaster;
                }
                int match = Match(points, slacks, x0, vtx.p);
                if (match >= 0)
                {
                    counts[match] = counts[match] + 1;
                    continue;
                }
                points.Add(vtx.p);
                slacks.Add(ManifoldSolver.LastSolveSlack);
                vertices.Add(vtx);
                intrs.Add(finalIntr);
                bsdfs.Add(finalBsdf);
                terms.Add(g);
                counts.Add(1);
            }
        }

        // The series of walks of CountTrials for several solutions of one connection at once: the walks and the draws of the roulette are the same for all, each
        // solution has its own share, ends the series at its first walk that finds it or at the first draw above its share, and has the count of walks until then
        public void SharedTrials(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, List<Point3f> solutions, List<Float> shares,
                                 int maxIterations, VolumePathSupport.Services rs, Float[] trials)
        {
            bool[] done = new bool[solutions.Count];
            int open = solutions.Count;
            int count = 1;
            while (true)
            {
                Float draw = rs.GenerateRandomNumber();
                for (int i = 0; i < solutions.Count; ++i)
                {
                    if (!done[i] && shares[i] < 1 && draw >= shares[i])
                    {
                        trials[i] = count;
                        done[i] = true;
                        --open;
                    }
                }
                if (open == 0)
                {
                    break;
                }
                if (count > maxTrials)
                {
                    ManifoldStats.Count("sms-truncated");
                    for (int i = 0; i < solutions.Count; ++i)
                    {
                        if (!done[i])
                        {
                            trials[i] = count;
                        }
                    }
                    break;
                }
                if (Walk(tracer, x0, ep, caster, maxIterations, rs, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g,
                         out Float det1, out Float det2))
                {
                    int index = Match(solutions, x0, vtx.p);
                    if (index >= 0 && !done[index])
                    {
                        trials[index] = count;
                        done[index] = true;
                        --open;
                    }
                }
                if (open == 0)
                {
                    break;
                }
                ++count;
            }
            ManifoldStats.Count("sms-trials", count);
        }

        // The Bernoulli experiment of the batch method (Algorithm 3 of the paper), shared by all the solutions: walks until each solution has occurred as
        // often as its counter says; the reciprocal probability of a solution is the time of its last occurrence over its occurrences
        public void InverseProbabilities(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, List<Point3f> solutions,
                                         List<int> counts, int maxIterations, VolumePathSupport.Services rs, Float[] inverse)
        {
            int[] occurrences = new int[solutions.Count];
            long[] last = new long[solutions.Count];
            long time = 1;
            while (true)
            {
                if (Walk(tracer, x0, ep, caster, maxIterations, rs, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g,
                         out Float det1, out Float det2))
                {
                    int index = Match(solutions, x0, vtx.p);
                    // a solution stops counting at its own counter: the time of its counter-th occurrence over the counter is unbiased for 1/p, while the
                    // time of a later occurrence (the experiment goes on for the other solutions) is not
                    if (index >= 0 && occurrences[index] < counts[index])
                    {
                        last[index] = time;
                        ++occurrences[index];
                    }
                }
                bool found = true;
                for (int i = 0; i < solutions.Count; ++i)
                {
                    if (occurrences[i] < counts[i])
                    {
                        found = false;
                    }
                }
                if (found)
                {
                    break;
                }
                if (time >= maxTrials)
                {
                    ManifoldStats.Count("sms-truncated");
                    break;
                }
                ++time;
            }
            for (int i = 0; i < solutions.Count; ++i)
            {
                inverse[i] = occurrences[i] > 0 ? (Float)last[i] / occurrences[i] : (Float)time;
            }
            ManifoldStats.Count("sms-trials", time);
        }
    }
}

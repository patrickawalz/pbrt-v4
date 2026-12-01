// Tests of the time slices of the AnimatedPrimitive: the same hits as without them, and what they save.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using testing;

namespace pbrt
{
    public static unsafe class AnimatedPrimitiveSliceTests
    {
        private static Primitive Cluster(ref RNG rng)
        {
            Transform id = new Transform();
            List<Primitive> spheres = new List<Primitive>();
            for (int i = 0; i < 60; ++i)
            {
                Float x = -1 + 2 * rng.Uniform<Float>();
                Float y = -1 + 2 * rng.Uniform<Float>();
                Float z = -1 + 2 * rng.Uniform<Float>();
                Transform t = Translate(new Vector3f(x, y, z));
                spheres.Add(new SimplePrimitive(new Sphere(t, Inverse(t), false, 0.15f, -0.15f, 0.15f, 360), null));
            }
            return new BVHAggregate(spheres);
        }

        // 300 clusters that orbit about the z axis by 270 degrees in three segments (the screw motion) at radii of 2 to 30
        private static BVHAggregate Scene(int slicesPerSegment, MotionInterpolation interpolation)
        {
            int saved = AnimatedPrimitive.timeSlicesPerSegment;
            AnimatedPrimitive.timeSlicesPerSegment = slicesPerSegment;
            try
            {
                RNG rng = new RNG(7);
                Primitive cluster = Cluster(ref rng);
                List<Primitive> prims = new List<Primitive>();
                for (int i = 0; i < 300; ++i)
                {
                    Float radius = 2 + 28 * rng.Uniform<Float>();
                    Float height = -3 + 6 * rng.Uniform<Float>();
                    Float phase = 360 * rng.Uniform<Float>();
                    Transform start = Rotate(phase, new Vector3f(0, 0, 1)) * Translate(new Vector3f(radius, 0, height));
                    Transform[] keys = new Transform[4];
                    Float[] times = new Float[4];
                    for (int k = 0; k < 4; ++k)
                    {
                        keys[k] = Rotate(90f * k, new Vector3f(0, 0, 1)) * start;
                        times[k] = k;
                    }
                    prims.Add(new AnimatedPrimitive(cluster, AnimatedTransform.Create(keys, times, interpolation)));
                }
                return new BVHAggregate(prims);
            }
            finally
            {
                AnimatedPrimitive.timeSlicesPerSegment = saved;
            }
        }

        private static Ray[] Rays(int n)
        {
            RNG rng = new RNG(11);
            Ray[] rays = new Ray[n];
            for (int i = 0; i < n; ++i)
            {
                Float x = -32 + 64 * rng.Uniform<Float>();
                Float y = -32 + 64 * rng.Uniform<Float>();
                Float time = 3 * rng.Uniform<Float>();
                rays[i] = new Ray(new Point3f(x, y, -50), new Vector3f(0, 0, 1), time);
            }
            return rays;
        }

        private static double Run(BVHAggregate bvh, Ray[] rays, Float[] hits, bool[] anyHit)
        {
            double best = double.MaxValue;
            for (int rep = 0; rep < 3; ++rep)
            {
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < rays.Length; ++i)
                {
                    pstd.optional<ShapeIntersection> si = bvh.Intersect(rays[i], Infinity);
                    hits[i] = si.has_value() ? si.value().tHit : -1;
                }
                double closest = sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                for (int i = 0; i < rays.Length; ++i)
                    anyHit[i] = bvh.IntersectP(rays[i], Infinity);
                best = Math.Min(best, closest + sw.Elapsed.TotalMilliseconds);
            }
            return best;
        }

        [TEST("AnimatedPrimitiveSlices", "SameHitsAndWhatTheySave")]
        public static void SameHitsAndWhatTheySave()
        {
            Ray[] rays = Rays(20000);
            foreach (MotionInterpolation interpolation in new MotionInterpolation[] { MotionInterpolation.Screw, MotionInterpolation.Decomposed })
            {
                Float[] reference = new Float[rays.Length];
                bool[] referenceAny = new bool[rays.Length];
                double referenceTime = Run(Scene(0, interpolation), rays, reference, referenceAny);
                int nHits = 0;
                for (int i = 0; i < rays.Length; ++i)
                    if (reference[i] >= 0)
                        ++nHits;
                Console.WriteLine($"[SLICES] {interpolation}: {nHits} of {rays.Length} rays hit; no slices {referenceTime:F0} ms (closest hit and any hit of every ray)");
                foreach (int slices in new int[] { 1, 2, 4, 8, 16, 32 })
                {
                    Float[] hits = new Float[rays.Length];
                    bool[] anyHit = new bool[rays.Length];
                    double time = Run(Scene(slices, interpolation), rays, hits, anyHit);
                    int different = 0;
                    for (int i = 0; i < rays.Length; ++i)
                        if (hits[i] != reference[i] || anyHit[i] != referenceAny[i])
                            ++different;
                    Console.WriteLine($"[SLICES] {interpolation}: {slices} per segment {time:F0} ms ({referenceTime / time:F2} times as fast), {different} rays differ");
                    EXPECT_EQ(0, different);
                }
            }
        }
    }
}

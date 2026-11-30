// (not in pbrt-v4) simdtriangle_test.cs
//
// Tests of the packets of triangles (simdtriangle.cs): the same hits as the triangles one by one, with the same distances and coordinates,
// by themselves and in a SimdBVHAggregate, against BVHAggregate.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using testing;

namespace pbrt
{
    public static unsafe class SimdTriangleTests
    {
        // A cloud of small triangles, some that share edges (a grid), and some without area
        private static pstd.vector<Shape> MakeTriangles(int count, ulong seed)
        {
            RNG rng = new RNG(seed);
            pstd.vector<int> indices = new pstd.vector<int>();
            pstd.vector<Point3f> points = new pstd.vector<Point3f>();
            for (int t = 0; t < count; ++t)
            {
                Point3f at = new Point3f(rng.Uniform<Float>(), rng.Uniform<Float>(), rng.Uniform<Float>());
                Float size = 0.01f + 0.08f * rng.Uniform<Float>();
                for (int k = 0; k < 3; ++k)
                {
                    indices.push_back((int)points.size());
                    points.push_back(at + size * new Vector3f(2 * rng.Uniform<Float>() - 1, 2 * rng.Uniform<Float>() - 1, 2 * rng.Uniform<Float>() - 1));
                }
                if (t % 50 == 7)
                {
                    // (without area)
                    points[points.size() - 1] = points[points.size() - 2];
                }
            }
            int grid = 12;
            int first = (int)points.size();
            for (int y = 0; y <= grid; ++y)
            {
                for (int x = 0; x <= grid; ++x)
                {
                    points.push_back(new Point3f(-0.5f + 2 * x / (Float)grid, -0.1f + 0.05f * ((x + y) % 3), -0.5f + 2 * y / (Float)grid));
                }
            }
            for (int y = 0; y < grid; ++y)
            {
                for (int x = 0; x < grid; ++x)
                {
                    int a = first + y * (grid + 1) + x, b = a + 1, c = a + grid + 1, d = c + 1;
                    foreach (int corner in new int[] { a, b, d, a, d, c })
                    {
                        indices.push_back(corner);
                    }
                }
            }
            TriangleMesh mesh = new TriangleMesh(new Transform(), false, indices, points, new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(),
                                                 new pstd.vector<Point2f>(), new pstd.vector<int>(), null);
            return Triangle.CreateTriangles(mesh, null);
        }

        private static Ray[] MakeRays(int count, ulong seed)
        {
            RNG rng = new RNG(seed);
            Ray[] rays = new Ray[count];
            for (int i = 0; i < count; ++i)
            {
                Point3f from = new Point3f(0.5f, 0.5f, 0.5f) + 2.5f * SampleUniformSphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                Point3f to = new Point3f(rng.Uniform<Float>(), rng.Uniform<Float>(), rng.Uniform<Float>());
                if (i % 5 == 0)
                {
                    from = new Point3f(rng.Uniform<Float>(), rng.Uniform<Float>(), rng.Uniform<Float>());
                }
                Vector3f d = to - from;
                if (i % 97 == 0)
                {
                    d = new Vector3f(0, i % 2 == 0 ? -1 : 1, 0);
                }
                rays[i] = new Ray(from, d);
            }
            return rays;
        }

        // One by one against the packets: the nearest hit has the same distance and the same triangle
        [TEST("SimdTriangle", "SameHitsAsTriangles")]
        public static void SameHitsAsTriangles()
        {
            foreach (int count in new int[] { 1, 3, 4, 5, 37, 1000 })
            {
                pstd.vector<Shape> triangles = MakeTriangles(count, (ulong)count);
                List<Primitive> scalar = new List<Primitive>();
                for (ulong s = 0; s < triangles.size(); ++s)
                {
                    scalar.Add(new SimplePrimitive(triangles[s], null, 0));
                }
                pstd.vector<Shape> packets = SimdTriangleMesh.Pack(triangles);
                List<Primitive> simd = new List<Primitive>();
                for (ulong s = 0; s < packets.size(); ++s)
                {
                    simd.Add(new SimdTrianglePrimitive((SimdTrianglePacket)packets[s], null, null, null, 0));
                }
                Ray[] rays = MakeRays(20000, 3);
                RNG rng = new RNG(8);
                int hits = 0, differences = 0;
                for (int i = 0; i < rays.Length; ++i)
                {
                    Float tMax = i % 3 == 0 ? 0.2f + 1.2f * rng.Uniform<Float>() : Infinity;
                    pstd.optional<ShapeIntersection> expected = default, found = default;
                    bool anyExpected = false, anyFound = false;
                    foreach (Primitive primitive in scalar)
                    {
                        pstd.optional<ShapeIntersection> hit = primitive.Intersect(rays[i], expected ? expected.value().tHit : tMax);
                        if (hit)
                        {
                            expected = hit;
                        }
                        anyExpected |= primitive.IntersectP(rays[i], tMax);
                    }
                    foreach (Primitive primitive in simd)
                    {
                        pstd.optional<ShapeIntersection> hit = primitive.Intersect(rays[i], found ? found.value().tHit : tMax);
                        if (hit)
                        {
                            found = hit;
                        }
                        anyFound |= primitive.IntersectP(rays[i], tMax);
                    }
                    hits += expected ? 1 : 0;
                    if ((bool)expected != (bool)found || anyExpected != anyFound)
                    {
                        ++differences;
                    }
                    else if (expected && (expected.value().tHit != found.value().tHit || expected.value().intr.p() != found.value().intr.p()))
                    {
                        ++differences;
                    }
                }
                CHECK_EQ(differences, 0);
                if (count >= 37)
                {
                    CHECK_GT(hits, 100);
                }
            }
        }

        // In a SimdBVHAggregate (the nearest hit made at the end) and in a BVHAggregate: the same as the triangles in a BVHAggregate
        [TEST("SimdTriangle", "SameHitsInBVH")]
        public static void SameHitsInBVH()
        {
            pstd.vector<Shape> triangles = MakeTriangles(30000, 5);
            List<Primitive> scalar = new List<Primitive>();
            for (ulong s = 0; s < triangles.size(); ++s)
            {
                scalar.Add(new SimplePrimitive(triangles[s], null, 0));
            }
            pstd.vector<Shape> packets = SimdTriangleMesh.Pack(triangles);
            List<Primitive> simd = new List<Primitive>();
            for (ulong s = 0; s < packets.size(); ++s)
            {
                simd.Add(new SimdTrianglePrimitive((SimdTrianglePacket)packets[s], null, null, null, 0));
            }
            BVHAggregate reference = new BVHAggregate(scalar, 4);
            BVHAggregate packetBvh = new BVHAggregate(simd, 4);
            SimdBVHAggregate packetSimdBvh = new SimdBVHAggregate(simd, 4);
            Ray[] rays = MakeRays(20000, 9);
            RNG rng = new RNG(4);
            int hits = 0, differences = 0;
            for (int i = 0; i < rays.Length; ++i)
            {
                Float tMax = i % 3 == 0 ? 0.2f + 1.2f * rng.Uniform<Float>() : Infinity;
                pstd.optional<ShapeIntersection> expected = reference.Intersect(rays[i], tMax);
                pstd.optional<ShapeIntersection> first = packetBvh.Intersect(rays[i], tMax);
                pstd.optional<ShapeIntersection> second = packetSimdBvh.Intersect(rays[i], tMax);
                hits += expected ? 1 : 0;
                if ((bool)expected != (bool)first || (bool)expected != (bool)second)
                {
                    ++differences;
                }
                else if (expected && (expected.value().tHit != first.value().tHit || expected.value().tHit != second.value().tHit ||
                                      expected.value().intr.p() != second.value().intr.p() || expected.value().intr.n != second.value().intr.n))
                {
                    ++differences;
                }
                bool any = reference.IntersectP(rays[i], tMax);
                if (any != packetBvh.IntersectP(rays[i], tMax) || any != packetSimdBvh.IntersectP(rays[i], tMax))
                {
                    ++differences;
                }
            }
            CHECK_EQ(differences, 0);
            CHECK_GT(hits, 1000);
            packetSimdBvh.Dispose();
        }

        // The time of a ray: the triangles one by one and in packets, in a SimdBVHAggregate, on 400,000 triangles
        [TEST("SimdTriangle", "Speed")]
        public static void Speed()
        {
            pstd.vector<Shape> triangles = MakeTriangles(400000, 21);
            List<Primitive> scalar = new List<Primitive>();
            for (ulong s = 0; s < triangles.size(); ++s)
            {
                scalar.Add(new SimplePrimitive(triangles[s], null, 0));
            }
            pstd.vector<Shape> packets = SimdTriangleMesh.Pack(triangles);
            List<Primitive> simd = new List<Primitive>();
            for (ulong s = 0; s < packets.size(); ++s)
            {
                simd.Add(new SimdTrianglePrimitive((SimdTrianglePacket)packets[s], null, null, null, 0));
            }
            Primitive[] aggregates = { new SimdBVHAggregate(scalar, 4), new SimdBVHAggregate(simd, 4), new SimdBVHAggregate(simd, 1) };
            string[] names = { "triangles", "packets, leaf 4", "packets, leaf 1" };
            Ray[] rays = MakeRays(300000, 5);
            for (int which = 0; which < aggregates.Length; ++which)
            {
                double nearest = double.MaxValue, any = double.MaxValue;
                for (int pass = 0; pass < 4; ++pass)
                {
                    Stopwatch watch = Stopwatch.StartNew();
                    for (int i = 0; i < rays.Length; ++i)
                    {
                        aggregates[which].Intersect(rays[i]);
                    }
                    nearest = Math.Min(nearest, watch.Elapsed.TotalMilliseconds * 1e6 / rays.Length);
                    watch.Restart();
                    for (int i = 0; i < rays.Length; ++i)
                    {
                        aggregates[which].IntersectP(rays[i]);
                    }
                    any = Math.Min(any, watch.Elapsed.TotalMilliseconds * 1e6 / rays.Length);
                }
                Console.WriteLine("simd triangles, " + names[which] + ": nearest " + nearest.ToString("f0") + " ns a ray, any " + any.ToString("f0") + " ns");
            }
        }
    }
}

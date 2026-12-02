// (not in pbrt-v4) deformation_test.cs
//
// Tests of the deformation motion blur of triangle meshes (TriangleMesh.motionP, see docs/deformation-motion-blur.md): the hit at a
// ray time is that of the triangle with its vertices interpolated between the keys, the bounds hold the triangle at every time,
// and a mesh without keys is unchanged.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class DeformationTests
    {
        private static TriangleMesh MakeMesh(Point3f[][] keys, Float[] times)
        {
            Transform identity = new Transform();
            pstd.vector<int> indices = new pstd.vector<int>(new List<int> { 0, 1, 2 });
            pstd.vector<Point3f> p = new pstd.vector<Point3f>(new List<Point3f>(keys[0]));
            TriangleMesh mesh = new TriangleMesh(identity, false, indices, p, new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(),
                                                 new pstd.vector<Point2f>(), new pstd.vector<int>(), new Allocator());
            if (keys.Length > 1)
            {
                mesh.motionP = keys;
                mesh.motionTimes = times;
                mesh.motionP[0] = mesh.p;
            }
            return mesh;
        }

        [TEST("Deformation", "HitsAtTheInterpolatedVertices")]
        public static void HitsAtTheInterpolatedVertices()
        {
            // a triangle that is swept across the x axis, turned over and stretched in three keys (not evenly spaced)
            Point3f[][] keys =
            {
                new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) },
                new Point3f[] { new Point3f(2, 0, 0.5f), new Point3f(3, 0, 0.5f), new Point3f(2, 2, 0.5f) },
                new Point3f[] { new Point3f(5, 1, 0), new Point3f(5, 3, 0), new Point3f(3, 1, 1) },
            };
            Float[] times = { 0f, 0.25f, 1f };
            TriangleMesh mesh = MakeMesh(keys, times);
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];

            RNG rng = new RNG();
            int hits = 0, misses = 0, mismatches = 0;
            for (int i = 0; i < 100000; ++i)
            {
                Float time = -0.2f + 1.4f * rng.Uniform<Float>();
                // the vertices by hand
                Point3f[] v = new Point3f[3];
                Float tc = Math.Max(0f, Math.Min(1f, time));
                int seg = tc < 0.25f ? 0 : 1;
                Float dt = (tc - times[seg]) / (times[seg + 1] - times[seg]);
                for (int j = 0; j < 3; ++j)
                    v[j] = (1 - dt) * keys[seg][j] + dt * keys[seg + 1][j];
                Point3f o = new Point3f(-1 + 7 * rng.Uniform<Float>(), -1 + 5 * rng.Uniform<Float>(), 3);
                Ray ray = new Ray(o, new Vector3f(0, 0, -1), time);
                pstd.optional<TriangleIntersection> expected = pbrt.IntersectTriangle(ray, pbrt.Infinity, v[0], v[1], v[2]);
                pstd.optional<ShapeIntersection> actual = triangle.Intersect(ray, pbrt.Infinity);
                bool shadow = triangle.IntersectP(ray, pbrt.Infinity);
                if (expected.has_value() != actual.has_value() || expected.has_value() != shadow)
                {
                    ++mismatches;
                    continue;
                }
                if (expected.has_value())
                {
                    ++hits;
                    if (expected.value().t != actual.value().tHit)
                        ++mismatches;
                }
                else
                    ++misses;
            }
            Console.WriteLine("[DEFORM] 100000 rays at random times: " + hits + " hits, " + misses + " misses, " + mismatches + " mismatches");
            EXPECT_EQ(0, mismatches);
            EXPECT_GT(hits, 1000);
            EXPECT_GT(misses, 1000);
        }

        [TEST("Deformation", "BoundsHoldTheTriangleAtEveryTime")]
        public static void BoundsHoldTheTriangleAtEveryTime()
        {
            Point3f[][] keys =
            {
                new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) },
                new Point3f[] { new Point3f(-3, 2, 1), new Point3f(4, -1, 0.5f), new Point3f(0, 6, -2) },
            };
            TriangleMesh mesh = MakeMesh(keys, new Float[] { 0f, 1f });
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
            Bounds3f bounds = triangle.Bounds();
            int outside = 0;
            for (int i = 0; i <= 200; ++i)
            {
                Float time = i / 200f;
                for (int j = 0; j < 3; ++j)
                {
                    Point3f v = (1 - time) * keys[0][j] + time * keys[1][j];
                    if (v.x < bounds.pMin.x || v.y < bounds.pMin.y || v.z < bounds.pMin.z || v.x > bounds.pMax.x || v.y > bounds.pMax.y ||
                        v.z > bounds.pMax.z)
                        ++outside;
                }
            }
            EXPECT_EQ(0, outside);
            // and exactly the box of the keys, not bigger
            EXPECT_EQ(-3f, (float)bounds.pMin.x);
            EXPECT_EQ(4f, (float)bounds.pMax.x);
            EXPECT_EQ(-2f, (float)bounds.pMin.z);
            EXPECT_EQ(6f, (float)bounds.pMax.y);
        }

        [TEST("Deformation", "AMeshWithoutKeysIsUnchanged")]
        public static void AMeshWithoutKeysIsUnchanged()
        {
            Point3f[][] keys = { new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) } };
            TriangleMesh mesh = MakeMesh(keys, null);
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
            for (Float time = -1; time <= 2; time += 0.5f)
            {
                pstd.optional<ShapeIntersection> hit = triangle.Intersect(new Ray(new Point3f(0.25f, 0.25f, 1), new Vector3f(0, 0, -1), time), pbrt.Infinity);
                EXPECT_TRUE(hit.has_value());
                EXPECT_EQ(1f, (float)hit.value().tHit);
            }
        }
    }
}

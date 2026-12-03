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

        [TEST("Deformation", "ShadingNormalsFollowTheKeys")]
        public static void ShadingNormalsFollowTheKeys()
        {
            Transform identity = new Transform();
            pstd.vector<int> indices = new pstd.vector<int>(new List<int> { 0, 1, 2 });
            Point3f[] a = { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) };
            Normal3f[] n0 = { new Normal3f(0, 0, 1), new Normal3f(0, 0, 1), new Normal3f(0, 0, 1) };
            Normal3f[] n1 = { new Normal3f(1, 0, 0), new Normal3f(1, 0, 0), new Normal3f(0, 1, 0) };
            TriangleMesh mesh = new TriangleMesh(identity, false, indices, new pstd.vector<Point3f>(new List<Point3f>(a)),
                                                 new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(new List<Normal3f>(n0)),
                                                 new pstd.vector<Point2f>(), new pstd.vector<int>(), new Allocator());
            mesh.motionP = new Point3f[][] { mesh.p, a };
            mesh.motionTimes = new Float[] { 0f, 1f };
            mesh.motionN = new Normal3f[][] { mesh.n, n1 };
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
            int wrong = 0;
            for (int i = 0; i <= 10; ++i)
            {
                Float time = i / 10f;
                Point3f o = new Point3f(0.2f, 0.3f, 1);
                pstd.optional<ShapeIntersection> hit = triangle.Intersect(new Ray(o, new Vector3f(0, 0, -1), time), pbrt.Infinity);
                EXPECT_TRUE(hit.has_value());
                // the normals of the vertices at the time, interpolated at the hit (barycentrics 0.5, 0.2, 0.3 of the vertices 0, 1, 2)
                Float b0 = 0.5f, b1 = 0.2f, b2 = 0.3f;
                Vector3f e = new Vector3f(0, 0, 0);
                Normal3f v0 = (1 - time) * n0[0] + time * n1[0], v1 = (1 - time) * n0[1] + time * n1[1], v2 = (1 - time) * n0[2] + time * n1[2];
                Normal3f ns = pbrt.Normalize(b0 * v0 + b1 * v1 + b2 * v2);
                Normal3f got = hit.value().intr.shading.n;
                if (pbrt.Length((Vector3f)(got - ns)) > 1e-5f)
                    ++wrong;
            }
            EXPECT_EQ(0, wrong);
        }

        [TEST("Deformation", "AreaAndSamplingFollowTheTime")]
        public static void AreaAndSamplingFollowTheTime()
        {
            Point3f[][] keys =
            {
                new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) },
                new Point3f[] { new Point3f(0, 0, 0), new Point3f(3, 0, 0), new Point3f(0, 2, 0) },
            };
            TriangleMesh mesh = MakeMesh(keys, new Float[] { 0f, 1f });
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
            EXPECT_EQ(0.5f, (float)triangle.Area());
            EXPECT_EQ(1.5f, (float)triangle.Area(0.5f));
            EXPECT_EQ(3f, (float)triangle.Area(1.5f));
            EXPECT_EQ(1.75f, (float)((Triangle)triangle).MeanArea());

            RNG rng = new RNG();
            int bad = 0, pdfMismatch = 0;
            for (int i = 0; i < 2000; ++i)
            {
                Float time = rng.Uniform<Float>();
                Float sx = 1 + 2 * time, sy = 1 + time;
                pstd.optional<ShapeSample> ss = triangle.Sample(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), time);
                if (!ss || ss.value().intr.time != time || Math.Abs(ss.value().pdf * 0.5f * sx * sy - 1) > 1e-5f)
                    ++bad;
                else
                {
                    Point3f q = ss.value().intr.p();
                    if (q.x < -1e-5f || q.y < -1e-5f || q.x / sx + q.y / sy > 1 + 1e-5f)
                        ++bad;
                }
                // the density of the sample from a point, as the density of the direction to it
                Point3f from = new Point3f(-1 + 3 * rng.Uniform<Float>(), -1 + 3 * rng.Uniform<Float>(), 0.5f + 2 * rng.Uniform<Float>());
                ShapeSampleContext ctx = new ShapeSampleContext(new Point3fi(from), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), time);
                pstd.optional<ShapeSample> cs = triangle.Sample(ctx, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                if (cs && cs.value().pdf > 0)
                {
                    Vector3f wi = pbrt.Normalize(cs.value().intr.p() - from);
                    Float pdf = triangle.PDF(ctx, wi);
                    if (Math.Abs(pdf - cs.value().pdf) > 2e-3f * cs.value().pdf)
                        ++pdfMismatch;
                }
            }
            Console.WriteLine("[DEFORM] sampling: " + bad + " bad samples, " + pdfMismatch + " density mismatches");
            EXPECT_EQ(0, bad);
            EXPECT_EQ(0, pdfMismatch);
        }

        [TEST("Deformation", "NormalBoundsHoldTheNormalAtEveryTime")]
        public static void NormalBoundsHoldTheNormalAtEveryTime()
        {
            RNG rng = new RNG();
            int outside = 0, bounded = 0, sphere = 0;
            Triangle.Init(new Allocator());
            for (int trial = 0; trial < 300; ++trial)
            {
                Point3f[][] keys = new Point3f[3][];
                keys[0] = new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) };
                Float wobble = trial < 150 ? 0.2f : 1.0f;
                for (int k = 1; k < 3; ++k)
                {
                    keys[k] = new Point3f[3];
                    for (int j = 0; j < 3; ++j)
                        keys[k][j] = keys[0][j] + new Vector3f(wobble * (rng.Uniform<Float>() - 0.5f), wobble * (rng.Uniform<Float>() - 0.5f),
                                                               wobble * (rng.Uniform<Float>() - 0.5f));
                }
                TriangleMesh mesh = MakeMesh(keys, new Float[] { 0f, 0.4f, 1f });
                Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
                DirectionCone cone = triangle.NormalBounds();
                if (cone.cosTheta <= -1)
                    ++sphere;
                else
                    ++bounded;
                for (int i = 0; i <= 200; ++i)
                {
                    Float time = i / 200f;
                    mesh.Points(0, 1, 2, time, out Point3f p0, out Point3f p1, out Point3f p2);
                    Vector3f n = pbrt.Normalize(pbrt.Cross(p1 - p0, p2 - p0));
                    if (pbrt.Dot(n, cone.w) < cone.cosTheta - 1e-4f)
                        ++outside;
                }
            }
            Console.WriteLine("[DEFORM] normal bounds: " + bounded + " cones, " + sphere + " entire spheres, " + outside + " normals outside");
            EXPECT_EQ(0, outside);
            EXPECT_GT(bounded, 100);
        }

        // A triangle mesh whose vertices move by velocities and accelerations
        private static TriangleMesh MakeVelocityMesh(Point3f[] p, Vector3f[] velocity, Vector3f[] acceleration, Float velocityTime, Float open,
                                                     Float close)
        {
            TriangleMesh mesh = MakeMesh(new Point3f[][] { p }, null);
            mesh.velocity = velocity;
            mesh.acceleration = acceleration;
            mesh.velocityTime = velocityTime;
            mesh.shutterOpen = open;
            mesh.shutterClose = close;
            return mesh;
        }

        [TEST("Deformation", "VelocitiesHitAtTheMovedVertices")]
        public static void VelocitiesHitAtTheMovedVertices()
        {
            Point3f[] p = { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) };
            Vector3f[] v = { new Vector3f(2, 0, 0.5f), new Vector3f(3, 0, 0.5f), new Vector3f(2, 1, 0.5f) };
            Vector3f[] a = { new Vector3f(0, 1, 0), new Vector3f(0, 2, 0), new Vector3f(1, 0, 0) };
            // the positions are those at the time 0.25, and the shutter is 0 to 1
            TriangleMesh mesh = MakeVelocityMesh(p, v, a, 0.25f, 0f, 1f);
            Triangle.Init(new Allocator());
            Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
            RNG rng = new RNG();
            int hits = 0, mismatches = 0;
            for (int i = 0; i < 100000; ++i)
            {
                Float time = -0.2f + 1.4f * rng.Uniform<Float>();
                Float s = Math.Min(Math.Max(time, 0f), 1f) - 0.25f;
                Point3f[] q = new Point3f[3];
                for (int j = 0; j < 3; ++j)
                    q[j] = p[j] + s * v[j] + (0.5f * s * s) * a[j];
                Point3f o = new Point3f(-1 + 6 * rng.Uniform<Float>(), -1 + 4 * rng.Uniform<Float>(), 3);
                Ray ray = new Ray(o, new Vector3f(0, 0, -1), time);
                pstd.optional<TriangleIntersection> expected = pbrt.IntersectTriangle(ray, pbrt.Infinity, q[0], q[1], q[2]);
                pstd.optional<ShapeIntersection> actual = triangle.Intersect(ray, pbrt.Infinity);
                if (expected.has_value() != actual.has_value() || (expected.has_value() && expected.value().t != actual.value().tHit))
                    ++mismatches;
                else if (expected.has_value())
                    ++hits;
            }
            Console.WriteLine("[DEFORM] velocities, 100000 rays: " + hits + " hits, " + mismatches + " mismatches");
            EXPECT_EQ(0, mismatches);
            EXPECT_GT(hits, 1000);
        }

        [TEST("Deformation", "VelocityBoundsAndNormalBoundsHold")]
        public static void VelocityBoundsAndNormalBoundsHold()
        {
            RNG rng = new RNG();
            Triangle.Init(new Allocator());
            int outsideBox = 0, outsideCone = 0, cones = 0;
            for (int trial = 0; trial < 300; ++trial)
            {
                Point3f[] p = { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) };
                Vector3f[] v = new Vector3f[3], a = new Vector3f[3];
                Float scale = trial < 150 ? 0.3f : 2f;
                for (int j = 0; j < 3; ++j)
                {
                    v[j] = new Vector3f(scale * (rng.Uniform<Float>() - 0.5f), scale * (rng.Uniform<Float>() - 0.5f), scale * (rng.Uniform<Float>() - 0.5f));
                    a[j] = new Vector3f(scale * (rng.Uniform<Float>() - 0.5f), scale * (rng.Uniform<Float>() - 0.5f), scale * (rng.Uniform<Float>() - 0.5f));
                }
                Float open = 0.1f + 0.2f * rng.Uniform<Float>(), close = 0.6f + 0.4f * rng.Uniform<Float>();
                TriangleMesh mesh = MakeVelocityMesh(p, v, a, 0.5f * rng.Uniform<Float>(), open, close);
                Shape triangle = Triangle.CreateTriangles(mesh, new Allocator())[0];
                Bounds3f bounds = triangle.Bounds();
                DirectionCone cone = triangle.NormalBounds();
                if (cone.cosTheta > -1)
                    ++cones;
                for (int i = 0; i <= 200; ++i)
                {
                    Float time = open + (close - open) * i / 200f;
                    mesh.Points(0, 1, 2, time, out Point3f q0, out Point3f q1, out Point3f q2);
                    foreach (Point3f q in new Point3f[] { q0, q1, q2 })
                        if (q.x < bounds.pMin.x - 1e-5f || q.y < bounds.pMin.y - 1e-5f || q.z < bounds.pMin.z - 1e-5f || q.x > bounds.pMax.x + 1e-5f ||
                            q.y > bounds.pMax.y + 1e-5f || q.z > bounds.pMax.z + 1e-5f)
                            ++outsideBox;
                    Vector3f n = pbrt.Normalize(pbrt.Cross(q1 - q0, q2 - q0));
                    if (pbrt.Dot(n, cone.w) < cone.cosTheta - 1e-4f)
                        ++outsideCone;
                }
            }
            Console.WriteLine("[DEFORM] velocity bounds: " + outsideBox + " points outside the box, " + cones + " cones, " + outsideCone + " normals outside");
            EXPECT_EQ(0, outsideBox);
            EXPECT_EQ(0, outsideCone);
            EXPECT_GT(cones, 100);
        }

        [TEST("Deformation", "BilinearPatchesFollowTheVertices")]
        public static void BilinearPatchesFollowTheVertices()
        {
            Point3f[] a = { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0), new Point3f(1.2f, 1, 0.3f) };
            Point3f[] b = { new Point3f(2, 0, 0.5f), new Point3f(3, 0.5f, 0), new Point3f(2.5f, 1.5f, 0), new Point3f(3, 2, 1) };
            Transform identity = new Transform();
            BilinearPatchMesh mesh = new BilinearPatchMesh(identity, false, new pstd.vector<int>(new List<int> { 0, 1, 2, 3 }),
                                                           new pstd.vector<Point3f>(new List<Point3f>(a)), new pstd.vector<Normal3f>(),
                                                           new pstd.vector<Point2f>(), new pstd.vector<int>(), null, new Allocator());
            VertexMotion motion = new VertexMotion();
            motion.positions = mesh.p;
            motion.keys = new Point3f[][] { mesh.p, b };
            motion.times = new Float[] { 0f, 1f };
            mesh.motion = motion;
            BilinearPatch.Init(new Allocator());
            Shape patch = BilinearPatch.CreatePatches(mesh, new Allocator())[0];
            Bounds3f bounds = patch.Bounds();
            RNG rng = new RNG();
            int hits = 0, mismatches = 0, outside = 0;
            for (int i = 0; i < 50000; ++i)
            {
                Float time = rng.Uniform<Float>();
                Point3f[] q = new Point3f[4];
                for (int j = 0; j < 4; ++j)
                    q[j] = (1 - time) * a[j] + time * b[j];
                Point3f o = new Point3f(-0.5f + 4 * rng.Uniform<Float>(), -0.5f + 3 * rng.Uniform<Float>(), 3);
                Ray ray = new Ray(o, new Vector3f(0, 0, -1), time);
                pstd.optional<BilinearIntersection> expected = pbrt.IntersectBilinearPatch(ray, pbrt.Infinity, q[0], q[1], q[2], q[3]);
                pstd.optional<ShapeIntersection> actual = patch.Intersect(ray, pbrt.Infinity);
                if (expected.has_value() != actual.has_value() || patch.IntersectP(ray, pbrt.Infinity) != expected.has_value() ||
                    (expected.has_value() && expected.value().t != actual.value().tHit))
                    ++mismatches;
                else if (expected.has_value())
                {
                    ++hits;
                    Point3f h = actual.value().intr.p();
                    if (h.x < bounds.pMin.x - 1e-4f || h.y < bounds.pMin.y - 1e-4f || h.x > bounds.pMax.x + 1e-4f || h.y > bounds.pMax.y + 1e-4f)
                        ++outside;
                }
            }
            Console.WriteLine("[DEFORM] bilinear patch, 50000 rays: " + hits + " hits, " + mismatches + " mismatches, " + outside + " hits outside the bounds");
            EXPECT_EQ(0, mismatches);
            EXPECT_EQ(0, outside);
            EXPECT_GT(hits, 1000);
        }

        [TEST("Deformation", "BilinearPatchAreaAndSamplingFollowTheTime")]
        public static void BilinearPatchAreaAndSamplingFollowTheTime()
        {
            Allocator alloc = new Allocator();
            Transform identity = new Transform();
            BilinearPatch.Init(alloc);
            for (int shape = 0; shape < 2; ++shape)
            {
                // shape 0: a rectangle that grows from 1x1 to 3x2; shape 1: a patch that is not a rectangle
                Point3f[] a, b;
                if (shape == 0)
                {
                    a = new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0), new Point3f(1, 1, 0) };
                    b = new Point3f[] { new Point3f(0, 0, 0), new Point3f(3, 0, 0), new Point3f(0, 2, 0), new Point3f(3, 2, 0) };
                }
                else
                {
                    a = new Point3f[] { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0), new Point3f(1.2f, 1, 0.3f) };
                    b = new Point3f[] { new Point3f(2, 0, 0.5f), new Point3f(3, 0.5f, 0), new Point3f(2.5f, 1.5f, 0), new Point3f(3, 2, 1) };
                }
                BilinearPatchMesh mesh = new BilinearPatchMesh(identity, false, new pstd.vector<int>(new List<int> { 0, 1, 2, 3 }),
                                                               new pstd.vector<Point3f>(new List<Point3f>(a)), new pstd.vector<Normal3f>(),
                                                               new pstd.vector<Point2f>(), new pstd.vector<int>(), null, alloc);
                VertexMotion motion = new VertexMotion();
                motion.positions = mesh.p;
                motion.keys = new Point3f[][] { mesh.p, b };
                motion.times = new Float[] { 0f, 1f };
                mesh.motion = motion;
                BilinearPatch patch = (BilinearPatch)BilinearPatch.CreatePatches(mesh, alloc)[0];
                if (shape == 0)
                {
                    EXPECT_EQ(1f, (float)patch.Area());
                    EXPECT_EQ(3f, (float)patch.Area(0.5f));
                    EXPECT_EQ(6f, (float)patch.Area(1f));
                    EXPECT_EQ(3.5f, (float)patch.MeanArea());
                }
                RNG rng = new RNG();
                int bad = 0, pdfMismatch = 0, offPatch = 0;
                for (int i = 0; i < 2000; ++i)
                {
                    Float time = rng.Uniform<Float>();
                    pstd.optional<ShapeSample> ss = patch.Sample(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), time);
                    if (!ss || ss.value().intr.time != time)
                    {
                        ++bad;
                        continue;
                    }
                    if (shape == 0 && Math.Abs(ss.value().pdf * patch.Area(time) - 1) > 1e-4f)
                        ++bad;
                    // the sampled point lies on the patch at that time
                    Point3f q = ss.value().intr.p();
                    Ray ray = new Ray(new Point3f(q.x, q.y, q.z + 1f), new Vector3f(0, 0, -1), time);
                    if (shape == 0)
                    {
                        Float sx = 1 + 2 * time, sy = 1 + time;
                        if (q.x < -1e-4f || q.y < -1e-4f || q.x > sx + 1e-4f || q.y > sy + 1e-4f || Math.Abs(q.z) > 1e-4f)
                            ++offPatch;
                    }
                    else if (!patch.IntersectP(new Ray(new Point3f(q.x, q.y, q.z + 5f), new Vector3f(0, 0, -1), time), pbrt.Infinity))
                        ++offPatch;
                    Point3f from = new Point3f(-1 + 5 * rng.Uniform<Float>(), -1 + 4 * rng.Uniform<Float>(), 0.5f + 2 * rng.Uniform<Float>());
                    ShapeSampleContext ctx = new ShapeSampleContext(new Point3fi(from), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), time);
                    pstd.optional<ShapeSample> cs = patch.Sample(ctx, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                    if (cs && cs.value().pdf > 0)
                    {
                        Vector3f wi = pbrt.Normalize(cs.value().intr.p() - from);
                        // a warped patch can hide the sampled point behind another part of itself; the density is then at the first hit
                        pstd.optional<ShapeIntersection> first = patch.Intersect(ctx.SpawnRay(wi));
                        if (!first || pbrt.Distance(first.value().intr.p(), cs.value().intr.p()) > 1e-3f)
                            continue;
                        Float pdf = patch.PDF(ctx, wi);
                        if (Math.Abs(pdf - cs.value().pdf) > 5e-3f * cs.value().pdf)
                            ++pdfMismatch;
                    }
                }
                Console.WriteLine("[DEFORM] bilinear shape " + shape + ": " + bad + " bad samples, " + offPatch + " off the patch, " + pdfMismatch + " density mismatches");
                EXPECT_EQ(0, bad);
                EXPECT_EQ(0, offPatch);
                EXPECT_EQ(0, pdfMismatch);
            }
        }

        [TEST("Deformation", "CurvesFollowTheControlPoints")]
        public static void CurvesFollowTheControlPoints()
        {
            Point3f[] a = { new Point3f(0, 0, 0), new Point3f(1, 1, 0), new Point3f(2, -1, 0), new Point3f(3, 0, 0) };
            Vector3f[] velocity = { new Vector3f(0, 1, 0), new Vector3f(0.5f, -1, 0.5f), new Vector3f(0, 1.5f, -0.5f), new Vector3f(1, 0, 0) };
            Vector3f[] acceleration = { new Vector3f(0, -1, 0), new Vector3f(0, 2, 0), new Vector3f(0, -2, 0), new Vector3f(0, 1, 0) };
            Transform identity = new Transform();
            Allocator alloc = new Allocator();
            for (int mode = 0; mode < 2; ++mode)
            {
                VertexMotion motion = new VertexMotion();
                motion.positions = a;
                Point3f[] b = new Point3f[4];
                if (mode == 0)
                {
                    for (int j = 0; j < 4; ++j)
                        b[j] = a[j] + 1.5f * velocity[j];
                    motion.keys = new Point3f[][] { a, b };
                    motion.times = new Float[] { 0f, 1f };
                }
                else
                {
                    motion.velocity = velocity;
                    motion.acceleration = acceleration;
                }
                Shape moving = Curve.CreateCurve(identity, identity, false, new pstd.span<Point3f>(a), 0.3f, 0.3f, CurveType.Flat, default, 0, alloc, motion)[0];
                Bounds3f bounds = moving.Bounds();
                RNG rng = new RNG();
                int hits = 0, mismatches = 0, outside = 0;
                for (int i = 0; i < 3000; ++i)
                {
                    Float time = rng.Uniform<Float>();
                    Point3f[] q = new Point3f[4];
                    for (int j = 0; j < 4; ++j)
                        q[j] = mode == 0 ? (1 - time) * a[j] + time * b[j] : a[j] + time * velocity[j] + (0.5f * time * time) * acceleration[j];
                    Shape stillCurve = Curve.CreateCurve(identity, identity, false, new pstd.span<Point3f>(q), 0.3f, 0.3f, CurveType.Flat, default, 0, alloc)[0];
                    Bounds3f stillBounds = stillCurve.Bounds();
                    if (stillBounds.pMin.x < bounds.pMin.x - 1e-4f || stillBounds.pMin.y < bounds.pMin.y - 1e-4f || stillBounds.pMax.x > bounds.pMax.x + 1e-4f ||
                        stillBounds.pMax.y > bounds.pMax.y + 1e-4f || stillBounds.pMin.z < bounds.pMin.z - 1e-4f || stillBounds.pMax.z > bounds.pMax.z + 1e-4f)
                        ++outside;
                    for (int r = 0; r < 20; ++r)
                    {
                        Point3f o = new Point3f(-0.5f + 4.5f * rng.Uniform<Float>(), -1.5f + 3 * rng.Uniform<Float>(), 3);
                        Ray ray = new Ray(o, new Vector3f(0, 0, -1), time);
                        pstd.optional<ShapeIntersection> expected = stillCurve.Intersect(ray, pbrt.Infinity);
                        pstd.optional<ShapeIntersection> actual = moving.Intersect(ray, pbrt.Infinity);
                        if (expected.has_value() != actual.has_value() || (expected.has_value() && Math.Abs(expected.value().tHit - actual.value().tHit) > 1e-4f))
                            ++mismatches;
                        else if (expected.has_value())
                            ++hits;
                    }
                }
                Console.WriteLine("[DEFORM] curve " + (mode == 0 ? "keys" : "velocities") + ": " + hits + " hits, " + mismatches + " mismatches, " + outside + " bounds outside");
                EXPECT_EQ(0, mismatches);
                EXPECT_EQ(0, outside);
                EXPECT_GT(hits, 200);
            }
        }
    }
}

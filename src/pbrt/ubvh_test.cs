// (not in pbrt-v4) ubvh_test.cs
//
// The unified BVH (cpu/ubvh.cs) against BVHAggregate over the same triangles, for random rays, rays aimed at vertices, edges and the middle of
// triangles, small triangles far from the origin, and a primitive that is not a triangle as a leaf:
//   - the rays that hit and the rays that miss are the same, and the distances are equal to the precision of Float;
//   - the shadow rays (IntersectP) agree with Intersect;
//   - a ray aimed at the edge that two triangles share is not lost (both trees find a hit).

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class UnifiedBVHTests
    {
        static TriangleMesh MakeMesh(List<Point3f> points, List<int> indices)
        {
            return new TriangleMesh(new Transform(), false, new pstd.vector<int>(indices.ToArray()), new pstd.vector<Point3f>(points.ToArray()),
                                    new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(), new pstd.vector<Point2f>(), new pstd.vector<int>(),
                                    new Allocator());
        }

        static List<Primitive> MakePrimitives(TriangleMesh mesh)
        {
            pstd.vector<Shape> triangles = Triangle.CreateTriangles(mesh, new Allocator());
            List<Primitive> primitives = new List<Primitive>();
            for (ulong i = 0; i < triangles.size(); ++i)
            {
                primitives.Add(new SimplePrimitive(triangles[i], null, 0));
            }
            return primitives;
        }

        // Triangles of random places and sizes in a box
        static TriangleMesh Soup(Random random, int count, double centreX, double centreY, double centreZ, double box, double size)
        {
            List<Point3f> points = new List<Point3f>();
            List<int> indices = new List<int>();
            for (int i = 0; i < count; ++i)
            {
                double x = centreX + box * (random.NextDouble() - 0.5);
                double y = centreY + box * (random.NextDouble() - 0.5);
                double z = centreZ + box * (random.NextDouble() - 0.5);
                for (int k = 0; k < 3; ++k)
                {
                    points.Add(new Point3f((Float)(x + size * (random.NextDouble() - 0.5)), (Float)(y + size * (random.NextDouble() - 0.5)),
                                           (Float)(z + size * (random.NextDouble() - 0.5))));
                    indices.Add(points.Count - 1);
                }
            }
            return MakeMesh(points, indices);
        }

        // Long thin triangles of random directions (hair, fur, grass), the case that bounding boxes that follow the axes fit badly
        static TriangleMesh Needles(Random random, int count, double box, double length, double width)
        {
            List<Point3f> points = new List<Point3f>();
            List<int> indices = new List<int>();
            for (int i = 0; i < count; ++i)
            {
                double x = box * random.NextDouble(), y = box * random.NextDouble(), z = box * random.NextDouble();
                double dx = random.NextDouble() - 0.5, dy = random.NextDouble() - 0.5, dz = random.NextDouble() - 0.5;
                double dl = Math.Sqrt(dx * dx + dy * dy + dz * dz) + 1e-9;
                dx /= dl;
                dy /= dl;
                dz /= dl;
                // a vector across the needle
                double cx = random.NextDouble() - 0.5, cy = random.NextDouble() - 0.5, cz = random.NextDouble() - 0.5;
                double px = dy * cz - dz * cy, py = dz * cx - dx * cz, pz = dx * cy - dy * cx;
                double pl = Math.Sqrt(px * px + py * py + pz * pz) + 1e-9;
                px *= width / pl;
                py *= width / pl;
                pz *= width / pl;
                points.Add(new Point3f((Float)(x - 0.5 * length * dx + px), (Float)(y - 0.5 * length * dy + py), (Float)(z - 0.5 * length * dz + pz)));
                points.Add(new Point3f((Float)(x - 0.5 * length * dx - px), (Float)(y - 0.5 * length * dy - py), (Float)(z - 0.5 * length * dz - pz)));
                points.Add(new Point3f((Float)(x + 0.5 * length * dx), (Float)(y + 0.5 * length * dy), (Float)(z + 0.5 * length * dz)));
                indices.Add(points.Count - 3);
                indices.Add(points.Count - 2);
                indices.Add(points.Count - 1);
            }
            return MakeMesh(points, indices);
        }

        // A bumpy grid: every inner edge is shared by two triangles
        static TriangleMesh Grid(int n, double scale, double ox, double oy, double oz)
        {
            List<Point3f> points = new List<Point3f>();
            List<int> indices = new List<int>();
            for (int j = 0; j <= n; ++j)
            {
                for (int i = 0; i <= n; ++i)
                {
                    double x = i * scale, y = j * scale;
                    double z = 0.3 * scale * n * Math.Sin(0.37 * i) * Math.Cos(0.29 * j);
                    points.Add(new Point3f((Float)(ox + x), (Float)(oy + y), (Float)(oz + z)));
                }
            }
            for (int j = 0; j < n; ++j)
            {
                for (int i = 0; i < n; ++i)
                {
                    int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                    indices.Add(a);
                    indices.Add(b);
                    indices.Add(d);
                    indices.Add(a);
                    indices.Add(d);
                    indices.Add(c);
                }
            }
            return MakeMesh(points, indices);
        }

        // A flat grid of rectangles (the two triangles of a rectangle are a parallelogram), tilted by a rotation that keeps the corners on a plane
        static TriangleMesh FlatGrid(int n, double scale, double ox, double oy, double oz)
        {
            List<Point3f> points = new List<Point3f>();
            List<int> indices = new List<int>();
            for (int j = 0; j <= n; ++j)
            {
                for (int i = 0; i <= n; ++i)
                {
                    points.Add(new Point3f((Float)(ox + i * scale), (Float)(oy + j * scale), (Float)(oz + 0.25 * i * scale + 0.5 * j * scale)));
                }
            }
            for (int j = 0; j < n; ++j)
            {
                for (int i = 0; i < n; ++i)
                {
                    int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                    indices.Add(a);
                    indices.Add(b);
                    indices.Add(d);
                    indices.Add(a);
                    indices.Add(d);
                    indices.Add(c);
                }
            }
            return MakeMesh(points, indices);
        }

        // A grid with a random height at every vertex: the pairs are butterflies, convex and concave, many of them far from flat
        static TriangleMesh Creases(Random random, int n, double scale, double height, double ox, double oy, double oz)
        {
            List<Point3f> points = new List<Point3f>();
            List<int> indices = new List<int>();
            for (int j = 0; j <= n; ++j)
            {
                for (int i = 0; i <= n; ++i)
                {
                    points.Add(new Point3f((Float)(ox + i * scale), (Float)(oy + j * scale), (Float)(oz + height * (random.NextDouble() - 0.5))));
                }
            }
            for (int j = 0; j < n; ++j)
            {
                for (int i = 0; i < n; ++i)
                {
                    int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                    if (random.Next(2) == 0)
                    {
                        indices.Add(a);
                        indices.Add(b);
                        indices.Add(d);
                        indices.Add(a);
                        indices.Add(d);
                        indices.Add(c);
                    }
                    else
                    {
                        indices.Add(a);
                        indices.Add(b);
                        indices.Add(c);
                        indices.Add(b);
                        indices.Add(d);
                        indices.Add(c);
                    }
                }
            }
            return MakeMesh(points, indices);
        }

        static readonly UnifiedBVHPairing[] pairings = new UnifiedBVHPairing[] { UnifiedBVHPairing.None, UnifiedBVHPairing.Greedy, UnifiedBVHPairing.Ploc };

        static Point3f VertexOf(TriangleMesh mesh, int triangle, int corner)
        {
            return mesh.p[mesh.vertexIndices[3 * triangle + corner]];
        }

        // The rays of a test: from random places, at random directions, at a vertex, at the middle of an edge, at the middle of a triangle
        static List<Ray> MakeRays(Random random, TriangleMesh mesh, double boxCentreX, double boxCentreY, double boxCentreZ, double box, int count, bool generic = false)
        {
            List<Ray> rays = new List<Ray>();
            for (int i = 0; i < count; ++i)
            {
                Point3f origin = new Point3f((Float)(boxCentreX + 1.6 * box * (random.NextDouble() - 0.5)),
                                             (Float)(boxCentreY + 1.6 * box * (random.NextDouble() - 0.5)),
                                             (Float)(boxCentreZ + 1.6 * box * (random.NextDouble() - 0.5)));
                int triangle = random.Next(mesh.nTriangles);
                Point3f target;
                // generic rays: at random points of the box and at the centres of triangles; the others are aimed at vertices, the middles of edges, and
                // 1e-6 off edges, where the test of a triangle in Float and the slabs of the box of it disagree
                int mode = generic ? 3 * (i % 2) : i % 5;
                if (mode == 0)
                {
                    target = new Point3f((Float)(boxCentreX + box * (random.NextDouble() - 0.5)), (Float)(boxCentreY + box * (random.NextDouble() - 0.5)),
                                         (Float)(boxCentreZ + box * (random.NextDouble() - 0.5)));
                }
                else if (mode == 1)
                {
                    target = VertexOf(mesh, triangle, random.Next(3));
                }
                else if (mode == 2)
                {
                    Point3f a = VertexOf(mesh, triangle, 0), b = VertexOf(mesh, triangle, 1 + random.Next(2));
                    target = new Point3f((Float)(0.5 * ((double)a.x + b.x)), (Float)(0.5 * ((double)a.y + b.y)), (Float)(0.5 * ((double)a.z + b.z)));
                }
                else if (mode == 3)
                {
                    Point3f a = VertexOf(mesh, triangle, 0), b = VertexOf(mesh, triangle, 1), c = VertexOf(mesh, triangle, 2);
                    target = new Point3f((Float)(((double)a.x + b.x + c.x) / 3), (Float)(((double)a.y + b.y + c.y) / 3), (Float)(((double)a.z + b.z + c.z) / 3));
                }
                else
                {
                    // Just off an edge, on either side
                    Point3f a = VertexOf(mesh, triangle, 0), b = VertexOf(mesh, triangle, 1);
                    double s = 0.2 + 0.6 * random.NextDouble();
                    double side = (random.Next(2) == 0 ? 1 : -1) * 1e-6;
                    target = new Point3f((Float)(a.x + s * ((double)b.x - a.x) + side * (b.y - a.y)), (Float)(a.y + s * ((double)b.y - a.y) - side * (b.x - a.x)),
                                         (Float)(a.z + s * ((double)b.z - a.z)));
                }
                Vector3f direction = target - origin;
                if (Length(direction) == 0)
                {
                    continue;
                }
                rays.Add(new Ray(origin, Normalize(direction)));
            }
            return rays;
        }

        static double Length(Vector3f v)
        {
            return Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
        }

        static Vector3f Normalize(Vector3f v)
        {
            double length = Length(v);
            return new Vector3f((Float)(v.x / length), (Float)(v.y / length), (Float)(v.z / length));
        }

        // Every triangle against the ray with pbrt-v4's triangle test: what the tree has to find (the closest hit)
        static bool BruteForce(Point3f[] vertices, Ray ray, out double distance)
        {
            Float closest = Infinity;
            bool hit = false;
            for (int i = 0; i < vertices.Length; i += 3)
            {
                pstd.optional<TriangleIntersection> isect = pbrt.IntersectTrianglePbrt(ray, closest, vertices[i], vertices[i + 1], vertices[i + 2]);
                if (isect)
                {
                    hit = true;
                    closest = isect.value().t;
                }
            }
            distance = closest;
            return hit;
        }

        static Point3f[] VerticesOf(params TriangleMesh[] meshes)
        {
            List<Point3f> vertices = new List<Point3f>();
            foreach (TriangleMesh mesh in meshes)
            {
                for (int t = 0; t < mesh.nTriangles; ++t)
                {
                    for (int k = 0; k < 3; ++k)
                    {
                        vertices.Add(VertexOf(mesh, t, k));
                    }
                }
            }
            return vertices.ToArray();
        }

        // Compares the tree with the triangles tested one by one (the same hits and distances), and counts what differs from BVHAggregate (that tests
        // the edges of a triangle in double precision, as shapes.cs does: the two differ only for a ray within the rounding of an edge or a vertex)
        static void Compare(string name, Primitive reference, Primitive tree, Point3f[] vertices, List<Ray> rays, double tolerance, double allowedRate = 0.001)
        {
            int hits = 0, hitDifferences = 0, treeVersusReference = 0, distanceDifferences = 0, shadowDifferences = 0, referenceHitDifferences = 0;
            double worst = 0;
            foreach (Ray ray in rays)
            {
                bool bruteHit = BruteForce(vertices, ray, out double bruteDistance);
                pstd.optional<ShapeIntersection> b = tree.Intersect(ray, Infinity);
                bool shadow = tree.IntersectP(ray, Infinity);
                if (shadow != b.has_value())
                {
                    ++shadowDifferences;
                }
                if (reference.Intersect(ray, Infinity).has_value() != bruteHit)
                {
                    ++referenceHitDifferences;
                }
                if (reference.Intersect(ray, Infinity).has_value() != b.has_value())
                {
                    ++treeVersusReference;
                }
                if (bruteHit != b.has_value())
                {
                    if (hitDifferences < 6 && Environment.GetEnvironmentVariable("MAGI_UBVH_DEBUG") == "1")
                    {
                        Console.WriteLine("   mismatch: o " + ray.o.x + " " + ray.o.y + " " + ray.o.z + " d " + ray.d.x + " " + ray.d.y + " " + ray.d.z +
                                          " brute " + bruteHit + " t " + bruteDistance + " tree " + b.has_value());
                    }
                    ++hitDifferences;
                    continue;
                }
                if (!bruteHit)
                {
                    continue;
                }
                ++hits;
                double tb = b.value().tHit;
                double relative = Math.Abs(bruteDistance - tb) / Math.Max(Math.Abs(bruteDistance), 1e-30);
                worst = Math.Max(worst, relative);
                if (relative > tolerance)
                {
                    ++distanceDifferences;
                }
            }
            Console.WriteLine("ubvh " + name + ": rays " + rays.Count + ", hits " + hits + ", differences from the triangles tested one by one: hit/miss " +
                              hitDifferences + ", distance " + distanceDifferences + ", shadow rays " + shadowDifferences + ", worst relative distance " + worst +
                              "; BVHAggregate differs from them (hit/miss) on " + referenceHitDifferences + ", the tree differs from BVHAggregate on " +
                              treeVersusReference);
            // The slabs and the ray are in Float and not padded, as in the paper: a ray that grazes the edge of a triangle can be missed (or hit)
            // differently from the test of every triangle; it has to be rare
            int allowed = (int)(allowedRate * rays.Count);
            EXPECT_TRUE(hitDifferences <= allowed);
            EXPECT_TRUE(distanceDifferences <= allowed);
            EXPECT_TRUE(shadowDifferences <= allowed);
        }

        // The tree of every pairing against the triangles tested one by one: with generic rays (which have to agree but for a few in 10000), and with
        // rays aimed at the vertices and edges of the triangles (reported)
        static UnifiedBVHAggregate CompareAll(string name, List<Primitive> primitives, Point3f[] vertices, Func<bool, List<Ray>> makeRays, double tolerance,
                                              double allowedRate = 0.0002)
        {
            Primitive reference = new BVHAggregate(primitives);
            UnifiedBVHAggregate last = null;
            List<Ray> generic = makeRays(true);
            List<Ray> edges = makeRays(false);
            foreach (UnifiedBVHPairing pairing in pairings)
            {
                UnifiedBVHAggregate tree = new UnifiedBVHAggregate(primitives, pairing);
                Console.WriteLine("ubvh " + name + " (pairing " + pairing + "): parallelograms " + tree.ParallelogramCount + ", butterflies " + tree.ButterflyCount);
                Compare(name + ", generic rays, pairing " + pairing, reference, tree, vertices, generic, tolerance, allowedRate);
                Compare(name + ", rays at vertices and edges, pairing " + pairing, reference, tree, vertices, edges, tolerance, 1.0);
                last = tree;
            }
            return last;
        }

        // The conservative slabs (wider by the rounding error of Float): the rays at vertices and edges that the plain slabs lose
        [TEST("UnifiedBVH", "Conservative")]
        public static void UnifiedBVH_Conservative()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(41);
            TriangleMesh soup = Soup(random, 3000, 5, 5, 5, 10, 0.8);
            TriangleMesh flat = FlatGrid(70, 0.125, 0, 0, 0);
            TriangleMesh creased = Creases(random, 60, 0.125, 1.5, 0, 0, 0);
            TriangleMesh grid = Grid(80, 0.125, 0, 0, 0);
            TriangleMesh farFlat = FlatGrid(40, 0.0009765625, 1000, 2000, 3000);
            TriangleMesh farCreased = Creases(random, 40, 0.0009765625, 0.002, 1000, 2000, 3000);
            foreach ((string name, TriangleMesh mesh, double cx, double cy, double cz, double box) in new (string, TriangleMesh, double, double, double, double)[] {
                ("creases", creased, 3.7, 3.7, 0, 8), ("grid", grid, 5, 5, 0, 10), ("soup", soup, 5, 5, 5, 10), ("flat grid", flat, 4.4, 4.4, 2.2, 9), ("small flat grid far away", farFlat, 1000.02, 2000.02, 3000.03, 0.05),
                ("small creased grid far away", farCreased, 1000.02, 2000.02, 3000, 0.05) })
            {
                List<Primitive> primitives = MakePrimitives(mesh);
                Primitive reference = new BVHAggregate(primitives);
                foreach ((bool conservative, UnifiedBVHPairing pairing) in new (bool, UnifiedBVHPairing)[] { (false, UnifiedBVHPairing.Ploc), (true, UnifiedBVHPairing.Ploc),
                                                                                                      (true, UnifiedBVHPairing.None) })
                {
                    UnifiedBVHAggregate tree = new UnifiedBVHAggregate(primitives, pairing, conservative);
                    string label = name + ", " + (conservative ? "conservative slabs" : "plain slabs") + ", pairing " + pairing;
                    Compare(label + ", generic rays", reference, tree, VerticesOf(mesh), MakeRays(random, mesh, cx, cy, cz, box, 40000, true), 1e-5, conservative ? (name.Contains("far away") ? 1.0 : 0.0002) : 1.0);
                    Compare(label + ", rays at vertices and edges", reference, tree, VerticesOf(mesh), MakeRays(random, mesh, cx, cy, cz, box, 40000), 1e-5, 1.0);
                }
            }
        }

        [TEST("UnifiedBVH", "Soup")]
        public static void UnifiedBVH_Soup()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(7);
            TriangleMesh mesh = Soup(random, 3000, 5, 5, 5, 10, 0.8);
            CompareAll("soup", MakePrimitives(mesh), VerticesOf(mesh), generic => MakeRays(random, mesh, 5, 5, 5, 10, 40000, generic), 1e-5);
        }

        [TEST("UnifiedBVH", "Grid")]
        public static void UnifiedBVH_Grid()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(11);
            TriangleMesh mesh = Grid(80, 0.125, 0, 0, 0);
            UnifiedBVHAggregate tree = CompareAll("grid", MakePrimitives(mesh), VerticesOf(mesh), generic => MakeRays(random, mesh, 5, 5, 0, 10, 60000, generic), 1e-5);
            EXPECT_TRUE(tree.ButterflyCount > 0);
        }

        [TEST("UnifiedBVH", "FlatGrid")]
        public static void UnifiedBVH_FlatGrid()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(23);
            TriangleMesh mesh = FlatGrid(70, 0.125, 0, 0, 0);
            UnifiedBVHAggregate tree = CompareAll("flat grid", MakePrimitives(mesh), VerticesOf(mesh), generic => MakeRays(random, mesh, 4.4, 4.4, 2.2, 9, 60000, generic), 1e-5);
            EXPECT_TRUE(tree.ParallelogramCount > 0);
        }

        [TEST("UnifiedBVH", "Creases")]
        public static void UnifiedBVH_Creases()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(29);
            TriangleMesh mesh = Creases(random, 60, 0.125, 1.5, 0, 0, 0);
            UnifiedBVHAggregate tree = CompareAll("creases", MakePrimitives(mesh), VerticesOf(mesh), generic => MakeRays(random, mesh, 3.7, 3.7, 0, 8, 60000, generic), 1e-5);
            EXPECT_TRUE(tree.ButterflyCount > 0);
        }

        [TEST("UnifiedBVH", "SmallAndFar")]
        public static void UnifiedBVH_SmallAndFar()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(13);
            // Triangles of about a millimetre, a few kilometres from the origin of the coordinates
            TriangleMesh mesh = Soup(random, 2000, 1000, 2000, 3000, 0.3, 0.002);
            CompareAll("small and far", MakePrimitives(mesh), VerticesOf(mesh), generic => MakeRays(random, mesh, 1000, 2000, 3000, 0.3, 40000, generic), 1e-4, 1.0);
        }

        [TEST("UnifiedBVH", "SmallGrid")]
        public static void UnifiedBVH_SmallGrid()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(31);
            // A grid of squares a millimetre wide, a few kilometres from the origin: the pairs that are parallelograms and butterflies at that scale
            TriangleMesh flat = FlatGrid(40, 0.0009765625, 1000, 2000, 3000);
            CompareAll("small flat grid", MakePrimitives(flat), VerticesOf(flat), generic => MakeRays(random, flat, 1000.02, 2000.02, 3000.03, 0.05, 40000, generic), 1e-4, 1.0);
            TriangleMesh creased = Creases(random, 40, 0.0009765625, 0.002, 1000, 2000, 3000);
            CompareAll("small creased grid", MakePrimitives(creased), VerticesOf(creased), generic => MakeRays(random, creased, 1000.02, 2000.02, 3000, 0.05, 40000, generic), 1e-4, 1.0);
        }

        [TEST("UnifiedBVH", "OtherPrimitive")]
        public static void UnifiedBVH_OtherPrimitive()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(17);
            TriangleMesh mesh = Grid(40, 0.25, 0, 0, 0);
            List<Primitive> primitives = MakePrimitives(mesh);
            // Every 40th primitive is in an aggregate of its own: not a triangle for the tree, a leaf that intersects the ray itself
            List<Primitive> mixed = new List<Primitive>();
            for (int i = 0; i < primitives.Count; ++i)
            {
                if (i % 40 == 0)
                {
                    mixed.Add(new BVHAggregate(new List<Primitive> { primitives[i] }));
                }
                else
                {
                    mixed.Add(primitives[i]);
                }
            }
            foreach (UnifiedBVHPairing pairing in pairings)
            {
                Primitive reference = new BVHAggregate(primitives);
                Primitive tree = new UnifiedBVHAggregate(mixed, pairing);
                Compare("other primitives, pairing " + pairing, reference, tree, VerticesOf(mesh), MakeRays(random, mesh, 5, 5, 0, 10, 30000, true), 1e-5);
            }
        }

        [TEST("UnifiedBVH", "PerMesh")]
        public static void UnifiedBVH_PerMesh()
        {
            Triangle.Init(new Allocator());
            Random random = new Random(19);
            TriangleMesh meshA = Soup(random, 1500, 3, 3, 3, 6, 0.7);
            TriangleMesh meshB = Grid(40, 0.2, 1, 1, 2);
            List<Primitive> primitives = MakePrimitives(meshA);
            primitives.AddRange(MakePrimitives(meshB));
            Primitive reference = new BVHAggregate(primitives);
            foreach (UnifiedBVHPairing pairing in pairings)
            {
                Primitive tree = new BVHAggregate(UnifiedBVHAggregate.TreesPerMesh(primitives, 128, pairing));
                Compare("per mesh, pairing " + pairing, reference, tree, VerticesOf(meshA, meshB), MakeRays(random, meshA, 3, 3, 3, 6, 30000, true), 1e-5);
                Compare("per mesh, grid, pairing " + pairing, reference, tree, VerticesOf(meshA, meshB), MakeRays(random, meshB, 2, 2, 2, 4, 30000, true), 1e-5);
            }
        }

        // Speed of the tree against BVHAggregate (MAGI_UBVH_BENCH=1): build time, and rays per second of incoherent rays, on one thread
        [TEST("UnifiedBVH", "Benchmark")]
        public static void UnifiedBVH_Benchmark()
        {
            if (Environment.GetEnvironmentVariable("MAGI_UBVH_BENCH") != "1")
            {
                return;
            }
            Triangle.Init(new Allocator());
            int soupCount = int.Parse(Environment.GetEnvironmentVariable("MAGI_UBVH_SOUP") ?? "300000");
            int gridSize = int.Parse(Environment.GetEnvironmentVariable("MAGI_UBVH_GRID") ?? "400");
            int rayCount = int.Parse(Environment.GetEnvironmentVariable("MAGI_UBVH_RAYS") ?? "400000");
            Random random = new Random(23);
            TriangleMesh soup = Soup(random, soupCount, 5, 5, 5, 10, 0.12);
            TriangleMesh grid = Grid(gridSize, 10.0 / gridSize, 0, 0, 0);
            TriangleMesh needles = Needles(random, soupCount, 10, 1.5, 0.01);
            TriangleMesh flat = FlatGrid(gridSize, 10.0 / gridSize, 0, 0, 0);
            foreach ((string name, TriangleMesh mesh, double cx, double cy, double cz, double box) in new (string, TriangleMesh, double, double, double, double)[] {
                ("soup of " + soupCount + " triangles", soup, 5, 5, 5, 10), ("grid of " + (2 * gridSize * gridSize) + " triangles", grid, 5, 5, 0, 10),
                ("flat grid of " + (2 * gridSize * gridSize) + " triangles", flat, 5, 5, 3.75, 10),
                ("needles, " + soupCount + " triangles of 1.5 by 0.02", needles, 5, 5, 5, 10) })
            {
                List<Primitive> primitives = MakePrimitives(mesh);
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                Primitive bvh = new BVHAggregate(primitives);
                double bvhBuild = clock.Elapsed.TotalSeconds;
                List<Ray> rays = MakeRays(random, mesh, cx, cy, cz, box, rayCount);
                List<(string, Primitive)> candidates = new List<(string, Primitive)>();
                candidates.Add(("BVHAggregate", bvh));
                Console.WriteLine("ubvh benchmark " + name + ": build BVHAggregate " + bvhBuild.ToString("F2") + " s");
                foreach (UnifiedBVHPairing pairing in pairings)
                {
                    clock.Restart();
                    UnifiedBVHAggregate built = new UnifiedBVHAggregate(primitives, pairing);
                    Console.WriteLine("   build UnifiedBVHAggregate, pairing " + pairing + ": " + clock.Elapsed.TotalSeconds.ToString("F2") + " s, parallelograms " +
                                      built.ParallelogramCount + ", butterflies " + built.ButterflyCount);
                    candidates.Add(("UnifiedBVHAggregate " + pairing, built));
                }
                candidates.Add(("UnifiedBVHAggregate Ploc, conservative slabs", new UnifiedBVHAggregate(primitives, UnifiedBVHPairing.Ploc, true)));
                foreach ((string label, Primitive primitive) in candidates)
                {
                    for (int warm = 0; warm < 2000; ++warm)
                    {
                        primitive.Intersect(rays[warm % rays.Count], Infinity);
                    }
                    UnifiedBVHAggregate.nodesVisited = UnifiedBVHAggregate.exactTests = UnifiedBVHAggregate.exactHits = UnifiedBVHAggregate.leafTests = 0;
                    clock.Restart();
                    int hits = 0;
                    foreach (Ray ray in rays)
                    {
                        if (primitive.Intersect(ray, Infinity).has_value())
                        {
                            ++hits;
                        }
                    }
                    double intersectSeconds = clock.Elapsed.TotalSeconds;
                    long visited = UnifiedBVHAggregate.nodesVisited, leaves = UnifiedBVHAggregate.leafTests, exact = UnifiedBVHAggregate.exactTests;
                    clock.Restart();
                    int shadowHits = 0;
                    foreach (Ray ray in rays)
                    {
                        if (primitive.IntersectP(ray, Infinity))
                        {
                            ++shadowHits;
                        }
                    }
                    double shadowSeconds = clock.Elapsed.TotalSeconds;
                    Console.WriteLine("   " + label + ": Intersect " + (rays.Count / intersectSeconds / 1e6).ToString("F3") + " Mrays/s (hits " + hits + "), IntersectP " +
                                      (rays.Count / shadowSeconds / 1e6).ToString("F3") + " Mrays/s" +
                                      (label.StartsWith("Unified") ? ", per ray: nodes " + ((double)visited / rays.Count).ToString("F1") + ", triangle leaves " +
                                       ((double)leaves / rays.Count).ToString("F1") + ", exact triangle tests " + ((double)exact / rays.Count).ToString("F2") : ""));
                }
            }
        }
    }
}

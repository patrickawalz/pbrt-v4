// (not in pbrt-v4) shapes_solids_test.cs
//
// Tests of the closed solids of shapes_solids.cs (box, hemisphere, sphericalcap, ellipsoid, spheroid, frustum, tube, capsule, ellipticcylinder,
// wedge, lens, roundcone) against independent references: the solid written out again as a membership test and marched along rays (first hit and
// the side the normal points to), Crofton's formula for the area, the closed form areas where there is one, and random directions for the
// solid angle sampling.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class SolidTests
    {
        private sealed class Solid
        {
            public string name;
            public string shape;
            public List<ParsedParameter> parameters;
            public Func<double, double, double, bool> inside;   // object space membership
            public double area;                                 // closed form, negative where there is none
        }

        private static ParsedParameter Param(string type, string name, params Float[] values)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = type;
            p.name = name;
            foreach (Float v in values)
            {
                p.floats.push_back(v);
            }
            return p;
        }

        private static ParsedParameter StringParam(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = "string";
            p.name = name;
            p.strings.push_back(value);
            return p;
        }

        private static double RoundConeDistance(double x, double y, double z, double r0, double r1, double length)
        {
            // convex in t: |p - c(t)| - r(t)
            double lo = 0, hi = 1;
            for (int i = 0; i < 80; ++i)
            {
                double m1 = lo + (hi - lo) / 3, m2 = hi - (hi - lo) / 3;
                double f1 = Math.Sqrt(x * x + y * y + Sq(z - m1 * length)) - (r0 + m1 * (r1 - r0));
                double f2 = Math.Sqrt(x * x + y * y + Sq(z - m2 * length)) - (r0 + m2 * (r1 - r0));
                if (f1 < f2)
                {
                    hi = m2;
                }
                else
                {
                    lo = m1;
                }
            }
            double t = 0.5 * (lo + hi);
            return Math.Sqrt(x * x + y * y + Sq(z - t * length)) - (r0 + t * (r1 - r0));
        }

        private static List<Solid> Solids()
        {
            List<Solid> list = new List<Solid>();
            list.Add(new Solid
            {
                name = "box", shape = "box", parameters = new List<ParsedParameter> { Param("float", "hx", 1), Param("float", "hy", 0.7f), Param("float", "hz", 0.5f) },
                inside = (double x, double y, double z) => Math.Abs(x) < 1 && Math.Abs(y) < 0.7 && Math.Abs(z) < 0.5, area = 8 * (0.7 + 0.5 + 0.35)
            });
            list.Add(new Solid
            {
                name = "hemisphere", shape = "hemisphere", parameters = new List<ParsedParameter> { Param("float", "radius", 1) },
                inside = (double x, double y, double z) => z > 0 && x * x + y * y + z * z < 1, area = 3 * Math.PI
            });
            list.Add(new Solid
            {
                name = "spherical cap", shape = "sphericalcap", parameters = new List<ParsedParameter> { Param("float", "radius", 1), Param("float", "height", 0.6f) },
                inside = (double x, double y, double z) => z > 0 && x * x + y * y + Sq(z + 0.4) < 1, area = 2.04 * Math.PI
            });
            list.Add(new Solid
            {
                name = "ellipsoid", shape = "ellipsoid", parameters = new List<ParsedParameter> { Param("float", "rx", 1), Param("float", "ry", 0.6f), Param("float", "rz", 0.8f) },
                inside = (double x, double y, double z) => x * x + Sq(y / 0.6) + Sq(z / 0.8) < 1, area = -1
            });
            list.Add(new Solid
            {
                name = "spheroid", shape = "spheroid", parameters = new List<ParsedParameter> { Param("float", "radius", 0.7f), Param("float", "halfheight", 1.1f) },
                inside = (double x, double y, double z) => (x * x + y * y) / 0.49 + z * z / 1.21 < 1, area = -1
            });
            list.Add(new Solid
            {
                name = "frustum", shape = "frustum", parameters = new List<ParsedParameter> { Param("float", "radius0", 0.8f), Param("float", "radius1", 0.4f), Param("float", "halfheight", 0.7f) },
                inside = (double x, double y, double z) => Math.Abs(z) < 0.7 && Math.Sqrt(x * x + y * y) < 0.8 + (z + 0.7) / 1.4 * (0.4 - 0.8),
                area = Math.PI * (0.64 + 0.16) + Math.PI * (0.8 + 0.4) * Math.Sqrt(1.4 * 1.4 + 0.16)
            });
            list.Add(new Solid
            {
                name = "tube", shape = "tube", parameters = new List<ParsedParameter> { Param("float", "outerradius", 1), Param("float", "innerradius", 0.6f), Param("float", "halfheight", 0.7f) },
                inside = (double x, double y, double z) => Math.Abs(z) < 0.7 && x * x + y * y < 1 && x * x + y * y > 0.36,
                area = 2 * Math.PI * (1 + 0.6) * 1.4 + 2 * Math.PI * (1 - 0.36)
            });
            list.Add(new Solid
            {
                name = "capsule", shape = "capsule", parameters = new List<ParsedParameter> { Param("float", "radius", 0.5f), Param("float", "halfheight", 0.7f) },
                inside = (double x, double y, double z) => Math.Abs(z) < 0.7 ? x * x + y * y < 0.25 : x * x + y * y + Sq(Math.Abs(z) - 0.7) < 0.25,
                area = 2 * Math.PI * 0.5 * 1.4 + 4 * Math.PI * 0.25
            });
            list.Add(new Solid
            {
                name = "elliptic cylinder", shape = "ellipticcylinder", parameters = new List<ParsedParameter> { Param("float", "rx", 1), Param("float", "ry", 0.6f), Param("float", "halfheight", 0.7f) },
                inside = (double x, double y, double z) => Math.Abs(z) < 0.7 && x * x + Sq(y / 0.6) < 1, area = -1
            });
            list.Add(new Solid
            {
                name = "cylinder wedge", shape = "wedge", parameters = new List<ParsedParameter> { StringParam("base", "cylinder"), Param("float", "radius", 1), Param("float", "halfheight", 0.7f), Param("float", "phimax", 120) },
                inside = (double x, double y, double z) =>
                {
                    double phi = Math.Atan2(y, x);
                    if (phi < 0)
                    {
                        phi += 2 * Math.PI;
                    }
                    return Math.Abs(z) < 0.7 && x * x + y * y < 1 && phi < 120 * Math.PI / 180;
                },
                area = (120.0 / 360) * (2 * Math.PI * 1.4 + 2 * Math.PI) + 2 * 1.4
            });
            list.Add(new Solid
            {
                name = "sphere wedge", shape = "wedge", parameters = new List<ParsedParameter> { StringParam("base", "sphere"), Param("float", "radius", 1), Param("float", "phimax", 200) },
                inside = (double x, double y, double z) =>
                {
                    double phi = Math.Atan2(y, x);
                    if (phi < 0)
                    {
                        phi += 2 * Math.PI;
                    }
                    return x * x + y * y + z * z < 1 && phi < 200 * Math.PI / 180;
                },
                area = (200.0 / 360) * 4 * Math.PI + 2 * 0.5 * Math.PI
            });
            list.Add(new Solid
            {
                name = "lens", shape = "lens", parameters = new List<ParsedParameter> { Param("float", "radius", 1), Param("float", "halfthickness", 0.3f) },
                inside = (double x, double y, double z) =>
                {
                    double R = (1 + 0.09) / 0.6;
                    return x * x + y * y + Sq(z + (R - 0.3)) < R * R && x * x + y * y + Sq(z - (R - 0.3)) < R * R;
                },
                area = 2 * 2 * Math.PI * ((1 + 0.09) / 0.6) * 0.3
            });
            list.Add(new Solid
            {
                name = "round cone", shape = "roundcone", parameters = new List<ParsedParameter> { Param("float", "radius0", 0.6f), Param("float", "radius1", 0.3f), Param("float", "length", 1.2f) },
                inside = (double x, double y, double z) => RoundConeDistance(x, y, z, 0.6, 0.3, 1.2) < 0, area = -1
            });
            return list;
        }

        private static double Sq(double x)
        {
            return x * x;
        }

        private static Shape Make(Solid solid, Transform t, Transform ti, bool reverse)
        {
            ParameterDictionary dict = new ParameterDictionary(solid.parameters, RGBColorSpace.sRGB);
            pstd.vector<Shape> shapes = Shape.Create(solid.shape, t, ti, reverse, dict, new Dictionary<string, FloatTexture>(), null, new Allocator());
            EXPECT_EQ(1, shapes.size());
            return shapes[0];
        }

        private static bool Inside(Solid solid, Transform ti, Point3f p)
        {
            Point3f o = ti.Apply(p);
            return solid.inside(o.x, o.y, o.z);
        }

        // The first change of the membership along the ray, by marching and bisection
        private static bool March(Solid solid, Transform ti, Ray ray, double tFar, out double tHit)
        {
            const int steps = 4000;
            tHit = 0;
            double previousT = 0;
            bool previous = Inside(solid, ti, ray.o);
            for (int i = 1; i <= steps; ++i)
            {
                double t = tFar * i / steps;
                bool current = Inside(solid, ti, ray.o + (Float)t * ray.d);
                if (current != previous)
                {
                    double lo = previousT, hi = t;
                    for (int k = 0; k < 60; ++k)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (Inside(solid, ti, ray.o + (Float)mid * ray.d) == previous)
                        {
                            lo = mid;
                        }
                        else
                        {
                            hi = mid;
                        }
                    }
                    tHit = 0.5 * (lo + hi);
                    return true;
                }
                previousT = t;
            }
            return false;
        }

        private static readonly int[] Which = { 0, 1, 3, 4 };

        [TEST("Solid", "HitsNormalsAndUvs")]
        public static void HitsNormalsAndUvs()
        {
            Transform[] transforms = QuadricTests.Transforms();
            foreach (Solid solid in Solids())
            {
                foreach (int which in Which)
                {
                    bool reverse = which == 1;
                    Transform t = transforms[which], ti = Inverse(t);
                    Shape shape = Make(solid, t, ti, reverse);
                    string label = solid.name + " " + QuadricTests.TransformNames[which];
                    Bounds3f objectBounds = Make(solid, new Transform(), new Transform(), false).Bounds();
                    Point3f center = QuadricTests.Center(objectBounds);
                    Float radius = QuadricTests.Radius(objectBounds);
                    Random rng = new Random(77 + which);
                    int total = 0, mismatches = 0, wrongSide = 0, badUv = 0, notTangent = 0, pMismatch = 0;
                    for (int i = 0; i < 1200; ++i)
                    {
                        Point3f o = center + (Float)(1.6 + 1.5 * rng.NextDouble()) * radius * QuadricTests.RandomDirection(rng);
                        if (i % 2 == 1)
                        {
                            // from inside the solid (the rays of a dielectric): rejection sampling of a point of the solid
                            for (int attempt = 0; attempt < 200; ++attempt)
                            {
                                Point3f candidate = new Point3f(Lerp((Float)rng.NextDouble(), objectBounds.pMin.x, objectBounds.pMax.x),
                                                                Lerp((Float)rng.NextDouble(), objectBounds.pMin.y, objectBounds.pMax.y),
                                                                Lerp((Float)rng.NextDouble(), objectBounds.pMin.z, objectBounds.pMax.z));
                                if (solid.inside(candidate.x, candidate.y, candidate.z))
                                {
                                    o = candidate;
                                    break;
                                }
                            }
                        }
                        Point3f target = new Point3f(Lerp((Float)rng.NextDouble(), objectBounds.pMin.x, objectBounds.pMax.x),
                                                     Lerp((Float)rng.NextDouble(), objectBounds.pMin.y, objectBounds.pMax.y),
                                                     Lerp((Float)rng.NextDouble(), objectBounds.pMin.z, objectBounds.pMax.z));
                        Vector3f d = Normalize(target - o);
                        Ray ray = new Ray(t.Apply(o), Normalize(t.Apply(d)));
                        double tRef;
                        double tFar = (double)Length(t.Apply(o) - t.Apply(center)) + 2.5 * radius * 1.8;
                        bool refHit = March(solid, ti, ray, tFar, out tRef);
                        pstd.optional<ShapeIntersection> si = shape.Intersect(ray);
                        ++total;
                        if (shape.IntersectP(ray) != si.has_value())
                        {
                            ++pMismatch;
                        }
                        if (si.has_value() != refHit)
                        {
                            ++mismatches;
                            continue;
                        }
                        if (!refHit)
                        {
                            continue;
                        }
                        SurfaceInteraction intr = si.value().intr;
                        if (std.abs(si.value().tHit - tRef) > 2e-3 * Math.Max(1.0, tRef))
                        {
                            ++mismatches;
                            continue;
                        }
                        // the geometric normal points out of the solid; reverseOrientation and a transform that swaps the handedness each turn it into the solid
                        // (pbrt's convention, that of the sphere)
                        Float step = 2e-3f * radius * 1.8f;
                        Vector3f n = new Vector3f(intr.n.x, intr.n.y, intr.n.z);
                        bool alongInside = Inside(solid, ti, intr.p() + step * n);
                        bool againstInside = Inside(solid, ti, intr.p() - step * n);
                        if (alongInside == againstInside)
                        {
                            continue;   // within a step of an edge
                        }
                        if (alongInside != (reverse != t.SwapsHandedness()))
                        {
                            ++wrongSide;
                        }
                        if (!(intr.uv.x >= 0 && intr.uv.x <= 1 && intr.uv.y >= 0 && intr.uv.y <= 1))
                        {
                            ++badUv;
                        }
                        Vector3f dpdu = Normalize(intr.dpdu), dpdv = Normalize(intr.dpdv);
                        if (std.abs(Dot(dpdu, n)) > 1e-2f || std.abs(Dot(dpdv, n)) > 1e-2f)
                        {
                            ++notTangent;
                        }
                    }
                    EXPECT_EQ(0, pMismatch, label + " IntersectP vs Intersect");
                    EXPECT_LT(mismatches, 1 + total / 200, label + " hit/miss or distance mismatches of " + total);
                    EXPECT_EQ(0, wrongSide, label + " normals on the wrong side");
                    EXPECT_EQ(0, badUv, label + " uv outside [0, 1]^2");
                    EXPECT_EQ(0, notTangent, label + " dpdu or dpdv not tangent to the surface");
                }
            }
        }

        // The uv of a box is exact: u along the first edge and v along the second edge of the face, from 0 to 1
        [TEST("Solid", "BoxUvIsExact")]
        public static void BoxUvIsExact()
        {
            Solid box = Solids()[0];
            Shape shape = Make(box, new Transform(), new Transform(), false);
            Random rng = new Random(5);
            for (int i = 0; i < 400; ++i)
            {
                Point3f o = new Point3f(Lerp((Float)rng.NextDouble(), -3, 3), Lerp((Float)rng.NextDouble(), -3, 3), Lerp((Float)rng.NextDouble(), -3, 3));
                Point3f target = new Point3f(Lerp((Float)rng.NextDouble(), -0.9f, 0.9f), Lerp((Float)rng.NextDouble(), -0.6f, 0.6f), Lerp((Float)rng.NextDouble(), -0.4f, 0.4f));
                pstd.optional<ShapeIntersection> si = shape.Intersect(new Ray(o, Normalize(target - o)));
                if (!si.has_value())
                {
                    continue;
                }
                Point3f p = si.value().intr.p();
                Normal3f n = si.value().intr.n;
                Vector3f half = new Vector3f(1, 0.7f, 0.5f);
                // the axis of the face and the two others in the order of the faces of the builder
                Float u, v;
                if (std.abs(n.x) > 0.5f)
                {
                    u = (p.y + half.y) / (2 * half.y);
                    v = (p.z + half.z) / (2 * half.z);
                    if (n.x < 0)
                    {
                        Float swap = u;
                        u = v;
                        v = swap;
                    }
                }
                else if (std.abs(n.y) > 0.5f)
                {
                    u = (p.z + half.z) / (2 * half.z);
                    v = (p.x + half.x) / (2 * half.x);
                    if (n.y < 0)
                    {
                        Float swap = u;
                        u = v;
                        v = swap;
                    }
                }
                else
                {
                    u = (p.x + half.x) / (2 * half.x);
                    v = (p.y + half.y) / (2 * half.y);
                    if (n.z < 0)
                    {
                        Float swap = u;
                        u = v;
                        v = swap;
                    }
                }
                EXPECT_NEAR(u, si.value().intr.uv.x, 1e-4, "box u");
                EXPECT_NEAR(v, si.value().intr.uv.y, 1e-4, "box v");
                EXPECT_NEAR(1.0, Length(new Vector3f(n.x, n.y, n.z)), 1e-5, "box normal length");
            }
        }

        // The rays of a dielectric: spawned from a hit point of the surface into the solid, they must hit the far side where the solid is left
        [TEST("Solid", "SpawnedRaysFromTheSurface")]
        public static void SpawnedRaysFromTheSurface()
        {
            Transform[] transforms = QuadricTests.Transforms();
            foreach (Solid solid in Solids())
            {
                foreach (int which in new int[] { 0, 2, 3 })
                {
                    Transform t = transforms[which], ti = Inverse(t);
                    Shape shape = Make(solid, t, ti, false);
                    string label = solid.name + " " + QuadricTests.TransformNames[which];
                    Bounds3f objectBounds = Make(solid, new Transform(), new Transform(), false).Bounds();
                    Point3f center = QuadricTests.Center(objectBounds);
                    Float radius = QuadricTests.Radius(objectBounds);
                    Random rng = new Random(909 + which);
                    int tested = 0, wrong = 0;
                    for (int i = 0; i < 6000; ++i)
                    {
                        Point3f o = center + 2.5f * radius * QuadricTests.RandomDirection(rng);
                        Point3f target = new Point3f(Lerp((Float)rng.NextDouble(), objectBounds.pMin.x, objectBounds.pMax.x),
                                                     Lerp((Float)rng.NextDouble(), objectBounds.pMin.y, objectBounds.pMax.y),
                                                     Lerp((Float)rng.NextDouble(), objectBounds.pMin.z, objectBounds.pMax.z));
                        Ray outside = new Ray(t.Apply(o), t.Apply(Normalize(target - o)));
                        pstd.optional<ShapeIntersection> si = shape.Intersect(outside);
                        if (!si.has_value())
                        {
                            continue;
                        }
                        SurfaceInteraction intr = si.value().intr;
                        Vector3f n = new Vector3f(intr.n.x, intr.n.y, intr.n.z);
                        Vector3f d = QuadricTests.RandomDirection(rng);
                        if (Dot(d, n) > 0)
                        {
                            d = -d;
                        }
                        Ray inside = intr.SpawnRay(d);
                        double tRef;
                        double tFar = 4.0 * radius * 1.8 / Length(d);
                        bool refHit = March(solid, ti, new Ray(intr.p() + 1e-3f * radius * d, d), tFar, out tRef);
                        pstd.optional<ShapeIntersection> hit = shape.Intersect(inside);
                        ++tested;
                        if (hit.has_value() != refHit)
                        {
                            ++wrong;
                        }
                    }
                    // grazing rays account for a few in a thousand on every solid, the box included
                    EXPECT_LT(wrong, 1 + tested / 300, label + " rays spawned into the solid that differ from the reference, of " + tested);
                }
            }
        }

        // A ray from inside a closed solid must leave it: aimed 1e-4 to either side of the circle where two faces meet, none may slip through the seam
        // (rays aimed exactly at the circle fall on the edge of both faces and can miss both, a measure zero set that no render meets)
        [TEST("Solid", "SeamsAreWatertight")]
        public static void SeamsAreWatertight()
        {
            Transform[] transforms = QuadricTests.Transforms();
            // name of the solid, z of the seam circle and its radius (object space), a point inside
            Tuple<string, double, double>[] seams = { Tuple.Create("capsule", 0.7, 0.5), Tuple.Create("capsule", -0.7, 0.5), Tuple.Create("frustum", 0.7, 0.4), Tuple.Create("frustum", -0.7, 0.8),
                                                      Tuple.Create("tube", 0.7, 1.0), Tuple.Create("tube", -0.7, 0.6) };
            Dictionary<string, Solid> byShape = new Dictionary<string, Solid>();
            foreach (Solid solid in Solids())
            {
                byShape[solid.shape] = solid;
            }
            foreach (Tuple<string, double, double> seam in seams)
            {
                Solid solid = byShape[seam.Item1];
                foreach (int which in new int[] { 0, 1, 2, 3 })
                {
                    Transform t = transforms[which], ti = Inverse(t);
                    Shape shape = Make(solid, t, ti, false);
                    Random rng = new Random(321 + which);
                    int leaks = 0;
                    const int n = 200000;
                    for (int i = 0; i < n; ++i)
                    {
                        double phi = 2 * Math.PI * rng.NextDouble();
                        Point3f target = new Point3f((Float)(seam.Item3 * Math.Cos(phi)), (Float)(seam.Item3 * Math.Sin(phi)), (Float)(seam.Item2 + (i % 2 == 0 ? 1e-4 : -1e-4)));
                        Point3f origin = new Point3f(0, 0, 0);
                        if (seam.Item1 == "tube")
                        {
                            origin = new Point3f((Float)(0.8 * Math.Cos(phi + 0.3)), (Float)(0.8 * Math.Sin(phi + 0.3)), 0);
                        }
                        Point3f o = t.Apply(origin);
                        Vector3f d = t.Apply(target) - o;
                        Ray ray = new Ray(o, d);
                        if (!shape.Intersect(ray, 1.0f + 1e-3f).has_value())
                        {
                            ++leaks;
                        }
                    }
                    EXPECT_EQ(0, leaks, seam.Item1 + " seam z " + seam.Item2 + " " + QuadricTests.TransformNames[which] + " rays through the seam that hit nothing of " + n);
                }
            }
        }

        [TEST("Solid", "AreaAndAreaSampling")]
        public static void AreaAndAreaSampling()
        {
            Transform[] transforms = QuadricTests.Transforms();
            foreach (Solid solid in Solids())
            {
                foreach (int which in new int[] { 0, 2, 3 })
                {
                    Transform t = transforms[which], ti = Inverse(t);
                    Shape shape = Make(solid, t, ti, false);
                    string label = solid.name + " " + QuadricTests.TransformNames[which];
                    Bounds3f bounds = shape.Bounds();
                    Point3f center = QuadricTests.Center(bounds);
                    Float radius = QuadricTests.Radius(bounds);
                    Func<Point3f, double> g = (Point3f p) => 1.0 + 0.5 * (p.x - center.x) / radius + 0.3 * (p.z - center.z) / radius;
                    double crofton = QuadricTests.CroftonIntegral(shape, (Point3f p) => 1.0, 80000, 11 + which);
                    double weighted = QuadricTests.CroftonIntegral(shape, g, 80000, 31 + which);
                    EXPECT_NEAR(1.0, shape.Area() / crofton, 0.05, label + " Area() vs Crofton");
                    if (solid.area > 0 && which != 3)
                    {
                        double scale = which == 2 ? 1.7 * 1.7 : 1.0;
                        EXPECT_NEAR(1.0, shape.Area() / (solid.area * scale), 1e-3, label + " Area() vs closed form");
                    }
                    Random rng = new Random(9);
                    double sampledArea = 0, sampledWeighted = 0;
                    const int n = 30000;
                    for (int i = 0; i < n; ++i)
                    {
                        pstd.optional<ShapeSample> ss = shape.Sample(new Point2f((Float)rng.NextDouble(), (Float)rng.NextDouble()));
                        ASSERT_TRUE(ss.has_value());
                        sampledArea += 1 / ss.value().pdf;
                        sampledWeighted += g(ss.value().intr.p()) / ss.value().pdf;
                        if (i < 60)
                        {
                            EXPECT_NEAR(1.0, shape.PDF(ss.value().intr) / ss.value().pdf, 5e-3, label + " PDF(Interaction)");
                        }
                    }
                    EXPECT_NEAR(1.0, sampledArea / n / shape.Area(), 0.05, label + " mean 1/pdf vs Area()");
                    EXPECT_NEAR(1.0, sampledWeighted / n / weighted, 0.05, label + " sampled integral vs Crofton");
                }
            }
        }

        [TEST("Solid", "SolidAngleSampling")]
        public static void SolidAngleSampling()
        {
            Transform[] transforms = QuadricTests.Transforms();
            foreach (Solid solid in Solids())
            {
                foreach (int which in Which)
                {
                    Transform t = transforms[which], ti = Inverse(t);
                    Shape shape = Make(solid, t, ti, which == 1);
                    Random rng = new Random(2024 + which);
                    Bounds3f bounds = shape.Bounds();
                    Point3f center = QuadricTests.Center(bounds);
                    Float radius = QuadricTests.Radius(bounds);
                    Point3f[] points = { center + 2.2f * radius * QuadricTests.RandomDirection(rng), center + 1.15f * radius * QuadricTests.RandomDirection(rng),
                                         center + 1.6f * radius * QuadricTests.RandomDirection(rng) };
                    int index = 0;
                    foreach (Point3f p in points)
                    {
                        ++index;
                        string label = solid.name + " " + QuadricTests.TransformNames[which] + " point " + index;
                        // the point must be outside of the solid for the statistics (the ray from it meets the solid from outside)
                        if (Inside(solid, ti, p))
                        {
                            continue;
                        }
                        ShapeSampleContext ctx = new ShapeSampleContext(new Point3fi(p), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), 0);
                        QuadricTests.SolidAngleStatistics stats = QuadricTests.MeasureSolidAngle(shape, ctx, p, rng, 120000, 40000);
                        if (Environment.GetEnvironmentVariable("QUADRIC_VERBOSE") != null)
                        {
                            Console.WriteLine(label + ": " + stats);
                        }
                        EXPECT_LT(std.abs(stats.ZWeighted()), 4.0, label + " distance weighted solid angle by samples vs by directions: " + stats);
                        EXPECT_LT(std.abs(stats.ZPdfIntegral()), 4.0, label + " integral of the pdf vs the visible share of the samples: " + stats);
                        // a sample within about 1e-5 of the edge between two faces can be met first by the neighbour face: allow a few per 40000
                        EXPECT_LT(stats.inconsistent, 1 + stats.checkedPdfs / 5000, label + " Sample pdf differs from PDF(ctx, wi): " + stats);
                    }
                }
            }
        }
    }
}

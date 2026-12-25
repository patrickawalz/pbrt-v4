// Tests of the native (u, v) of the sheets and the curve tubes

using System;
using testing;

namespace pbrt
{
    public static unsafe class SdfUvTests
    {
        private static double WrapDifference(double a, double b)
        {
            double d = a - b;
            return Math.Abs(d - Math.Round(d));
        }

        [TEST("SdfUv", "Sheets")]
        public static void SdfUv_Sheets()
        {
            // A point of each sheet at a known (u, v), moved a little off it along no particular direction: the native (u, v) is
            // that of the point of the sheet (within the spacing of the mesh for the meshed sheets)
            double radius = 0.8, halfWidth = 0.32, neck = 0.45, halfHeight = 0.7;
            SdfNode moebius = SdfSurfaces.Moebius(radius, halfWidth, 0.03);
            SdfNode catenoid = SdfSurfaces.Catenoid(neck, halfHeight, 0.03);
            SdfNode helicoid = SdfSurfaces.Helicoid(0.9, 0.2, 1.5, 0.03);
            SdfNode klein = SdfSurfaces.Klein(0.9, 0.04);
            RNG rng = new RNG(11);
            double worst = 0;
            for (int i = 0; i < 400; ++i)
            {
                double u = 0.03 + 0.94 * rng.Uniform<double>(), v = 0.1 + 0.8 * rng.Uniform<double>();
                double angle = 2 * Math.PI * u, s = (2 * v - 1);
                double ring = radius + halfWidth * s * Math.Cos(angle / 2);
                SdfVector onMoebius = new SdfVector(ring * Math.Cos(angle), halfWidth * s * Math.Sin(angle / 2), ring * Math.Sin(angle));
                CHECK(moebius.NativeUv(onMoebius, out double mu, out double mv));
                worst = Math.Max(worst, Math.Max(WrapDifference(mu, u), Math.Abs(mv - v)));
                double y = -halfHeight + 2 * halfHeight * v, rho = neck * Math.Cosh(y / neck);
                SdfVector onCatenoid = new SdfVector(rho * Math.Cos(angle), y, rho * Math.Sin(angle));
                CHECK(catenoid.NativeUv(onCatenoid, out double cu, out double cv));
                worst = Math.Max(worst, Math.Max(WrapDifference(cu, u), Math.Abs(cv - v)));
                double hu = (u * 2 - 1) * Math.PI * 1.5, hv = 0.9 * s;
                SdfVector onHelicoid = new SdfVector(hv * Math.Cos(hu), 0.2 * hu, hv * Math.Sin(hu));
                CHECK(helicoid.NativeUv(onHelicoid, out double hU, out double hV));
                worst = Math.Max(worst, Math.Max(WrapDifference(hU, u), Math.Abs(hV - v)));
            }
            foreach (string diniMode in new string[] { "search", "exact" })
            {
                SdfNode dini = SdfSurfaces.Dini(0.7, 0.2, 2, 0.03, diniMode);
                double diniWorst = 0;
                for (int i = 0; i < 300; ++i)
                {
                    double u = 0.05 + 0.9 * rng.Uniform<double>(), v = 0.1 + 0.8 * rng.Uniform<double>();
                    double angle = 2 * Math.PI * 2 * u, profile = 0.08 + (2.0 - 0.08) * v;
                    SdfVector onDini = new SdfVector(0.7 * Math.Cos(angle) * Math.Sin(profile), 0.7 * (Math.Cos(profile) + Math.Log(Math.Tan(profile / 2))) + 0.2 * angle, 0.7 * Math.Sin(angle) * Math.Sin(profile));
                    CHECK(dini.NativeUv(onDini, out double du, out double dv));
                    // (the surface crosses itself, so a point can be reached by two (u, v): the check is that the (u, v) given is a point of
                    // the surface that is the point)
                    double gotAngle = 2 * Math.PI * 2 * du, gotProfile = 0.08 + (2.0 - 0.08) * dv;
                    SdfVector got = new SdfVector(0.7 * Math.Cos(gotAngle) * Math.Sin(gotProfile), 0.7 * (Math.Cos(gotProfile) + Math.Log(Math.Tan(gotProfile / 2))) + 0.2 * gotAngle, 0.7 * Math.Sin(gotAngle) * Math.Sin(gotProfile));
                    diniWorst = Math.Max(diniWorst, (got - onDini).Length());
                }
                Console.WriteLine("worst distance of the native (u, v) point of dini ({0}) from the point: {1}", diniMode, diniWorst);
                // (the exact mode keeps the mesh's parameters where its descent does not improve on them, at the cusp: the chords of the mesh)
            CHECK_LE(diniWorst, diniMode == "exact" ? 1e-4 : 1e-6);
            }
            Console.WriteLine("worst native (u, v) error of the sheets: {0}", worst);
            CHECK_LE(worst, 1e-5);
            // The meshed sheet: the nearest point of the mesh is within the spacing of the grid
            double kleinWorst = 0;
            for (int i = 0; i < 200; ++i)
            {
                double u = 0.05 + 0.9 * rng.Uniform<double>(), v = 0.05 + 0.9 * rng.Uniform<double>();
                double a = 2 * Math.PI * u, b = 2 * Math.PI * v;
                double ring = 0.9 + Math.Cos(a / 2) * Math.Sin(b) - Math.Sin(a / 2) * Math.Sin(2 * b);
                SdfVector point = new SdfVector(ring * Math.Cos(a), Math.Sin(a / 2) * Math.Sin(b) + Math.Cos(a / 2) * Math.Sin(2 * b), ring * Math.Sin(a));
                CHECK(klein.NativeUv(point, out double ku, out double kv));
                // (the bottle crosses itself, so the nearest point may be on the other pass: count only where it is the same point)
                SdfVector found = new SdfVector(0, 0, 0);
                double fa = 2 * Math.PI * ku, fb = 2 * Math.PI * kv;
                double fring = 0.9 + Math.Cos(fa / 2) * Math.Sin(fb) - Math.Sin(fa / 2) * Math.Sin(2 * fb);
                found = new SdfVector(fring * Math.Cos(fa), Math.Sin(fa / 2) * Math.Sin(fb) + Math.Cos(fa / 2) * Math.Sin(2 * fb), fring * Math.Sin(fa));
                kleinWorst = Math.Max(kleinWorst, (found - point).Length());
            }
            Console.WriteLine("worst distance of the native (u, v) point of klein from the point: {0}", kleinWorst);
            CHECK_LE(kleinWorst, 0.02);
        }

        [TEST("SdfUv", "Tubes")]
        public static void SdfUv_Tubes()
        {
            SdfNode knot = SdfSurfaces.TorusKnot(2, 3, 0.62, 0.3, 0.13);
            RNG rng = new RNG(13);
            double worst = 0;
            for (int i = 0; i < 300; ++i)
            {
                double t = 2 * Math.PI * rng.Uniform<double>();
                double ring = 0.62 + 0.3 * Math.Cos(3 * t);
                SdfVector onCurve = new SdfVector(ring * Math.Cos(2 * t), -0.3 * Math.Sin(3 * t), ring * Math.Sin(2 * t));
                CHECK(knot.NativeUv(onCurve + new SdfVector(0.01, 0.005, -0.004), out double u, out double v));
                worst = Math.Max(worst, WrapDifference(u, t / (2 * Math.PI)));
                CHECK(v >= 0 && v <= 1);
            }
            Console.WriteLine("worst native u error of the torus knot: {0}", worst);
            CHECK_LE(worst, 4e-3);  // (the offset has a part along the curve, which moves the nearest point by about that over the speed)
        }
    
        [TEST("SdfUv", "DiniFarBound")]
        public static void SdfUv_DiniFarBound()
        {
            SdfNode dini = SdfSurfaces.Dini(0.7, 0.2, 2, 0.03, "search");
            dini.Bounds(out SdfVector lower, out SdfVector upper, out bool grows);
            RNG rng = new RNG(5);
            SdfVector[] points = new SdfVector[4000];
            for (int i = 0; i < points.Length; ++i)
            {
                points[i] = new SdfVector(lower.x + (upper.x - lower.x) * rng.Uniform<double>(), lower.y + (upper.y - lower.y) * rng.Uniform<double>(), lower.z + (upper.z - lower.z) * rng.Uniform<double>());
            }
            double[] exact = new double[points.Length], bounded = new double[points.Length];
            SdfDini.UseFarBound = false;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < points.Length; ++i)
            {
                exact[i] = dini.Evaluate(points[i]);
            }
            double exactMicroseconds = watch.Elapsed.TotalMilliseconds * 1000 / points.Length;
            SdfDini.UseFarBound = true;
            watch.Restart();
            for (int i = 0; i < points.Length; ++i)
            {
                bounded[i] = dini.Evaluate(points[i]);
            }
            double boundedMicroseconds = watch.Elapsed.TotalMilliseconds * 1000 / points.Length;
            double worstAbove = 0, worstBelow = 0;
            int far = 0;
            for (int i = 0; i < points.Length; ++i)
            {
                worstAbove = Math.Max(worstAbove, bounded[i] - exact[i]);
                worstBelow = Math.Max(worstBelow, exact[i] - bounded[i]);
                far += exact[i] - bounded[i] > 1e-12 ? 1 : 0;
            }
            Console.WriteLine("dini far bound: {0} of 4000 points in the box use it, above the exact value by {1}, below it by {2}; {3} microseconds per value against {4} exact",
                              far, worstAbove, worstBelow, boundedMicroseconds, exactMicroseconds);
            CHECK_LE(worstAbove, 1e-12);
            CHECK_LE(worstBelow, 0.2);
        }

        [TEST("SdfUv", "DistanceGrid")]
        public static void SdfUv_DistanceGrid()
        {
            // Far from a meshed sheet the field is the lower bound of the grid: never above the distance to the triangles, within
            // two half diagonals of a cell of it, and the same as it near the sheet
            foreach (string sheet in new string[] { "klein(0.9, 0.04)", "dini(0.7, 0.2, 2, 0.03)", "seashell(0.38, 0.03)", "roman(1.6, 0.03)" })
            {
                SdfNode field = SdfParser.Parse(sheet, new SdfParseContext());
                CHECK(field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows));
                double halfDiagonal = 0.5 * (upper - lower).Length() / 64;
                RNG rng = new RNG(17);
                double worstAbove = 0, worstBelow = 0;
                int near = 0;
                for (int i = 0; i < 3000; ++i)
                {
                    SdfVector p = new SdfVector(lower.x + (upper.x - lower.x) * rng.Uniform<double>(), lower.y + (upper.y - lower.y) * rng.Uniform<double>(),
                                                lower.z + (upper.z - lower.z) * rng.Uniform<double>());
                    SdfParametricSurface.UseDistanceGrid = true;
                    double with = field.Evaluate(p);
                    SdfParametricSurface.UseDistanceGrid = false;
                    double without = field.Evaluate(p);
                    SdfParametricSurface.UseDistanceGrid = true;
                    worstAbove = Math.Max(worstAbove, with - without);
                    worstBelow = Math.Max(worstBelow, without - with);
                    if (without < 4 * halfDiagonal)
                    {
                        ++near;
                        CHECK_LE(Math.Abs(with - without), 1e-12);
                    }
                }
                Console.WriteLine("{0}: grid above by {1}, below by {2} (two half diagonals {3}), {4} near points exact", sheet, worstAbove, worstBelow, 2 * halfDiagonal, near);
                CHECK_LE(worstAbove, 1e-12);
                CHECK_LE(worstBelow, 2 * halfDiagonal + 1e-12);
            }
        }
    
        [TEST("SdfUv", "Solids")]
        public static void SdfUv_Solids()
        {
            // Every shape with a native (u, v) gives one from 0 to 1 (v of the infinite shapes and the outline excepted) anywhere
            string[] shapes = { "sphere(0.7)", "ellipsoid(0.7, 0.4, 0.5)", "torus(0.6, 0.2)", "cappedtorus(60, 0.6, 0.15)", "link(0.3, 0.4, 0.1)",
                                "torusnorm(0.6, 0.2, 4, 4)", "cylinder(0.5, 0.4)", "roundedcylinder(0.5, 0.1, 0.4)", "cappedcone(0.5, 0.6, 0.3)",
                                "cone(0.5, 0.9)", "roundcone(0.3, 0.15, 0.7)", "capsule(-0.3, -0.2, 0, 0.3, 0.4, 0.2, 0.2)", "cutsphere(0.7, 0.2)",
                                "cuthollowsphere(0.7, 0.2, 0.05)", "supershape(6, 1, 1, 1, 3, 1, 1, 1, 0.6)",
                                "extrude(circle(0.4), 0.3)", "extrude(path(\"M -0.8 0 Q 0 1.6 0.8 0 Z\"), 0.2)", "revolve(translate2(circle(0.15), 0.4, 0))",
                                "twist(torus(0.6, 0.2), 1)", "taper(cylinder(0.5, 0.4), 0.3)", "scale(torus(0.6, 0.2), 1, 2, 1)",
                                "translate(sphere(0.5), 0.2, 0.1, 0)" };
            RNG rng = new RNG(23);
            foreach (string shape in shapes)
            {
                SdfNode field = SdfWarpsTests.Parse(shape);
                bool supported = true;
                for (int i = 0; i < 400; ++i)
                {
                    SdfVector p = SdfWarpsTests.Random(ref rng, 1.0);
                    if (!field.NativeUv(p, out double u, out double v))
                    {
                        supported = false;
                        break;
                    }
                    CHECK(u >= 0 && u <= 1);
                    CHECK(v >= 0 && v <= 1);
                }
                Console.WriteLine("{0}: native uv {1}", shape, supported ? "yes" : "NO");
                CHECK(supported);
            }
            // The torus: a point at (u, v) is given back as (u, v)
            SdfNode torus = SdfWarpsTests.Parse("torus(0.6, 0.2)");
            double worst = 0;
            for (int i = 0; i < 300; ++i)
            {
                double u = rng.Uniform<double>(), v = rng.Uniform<double>();
                double a = 2 * Math.PI * u, b = 2 * Math.PI * v, ring = 0.6 + 0.2 * Math.Cos(b);
                CHECK(torus.NativeUv(new SdfVector(ring * Math.Cos(a), 0.2 * Math.Sin(b), ring * Math.Sin(a)), out double gu, out double gv));
                worst = Math.Max(worst, Math.Max(WrapDifference(gu, u), WrapDifference(gv, v)));
            }
            Console.WriteLine("worst error of the native (u, v) of the torus: {0}", worst);
            CHECK_LE(worst, 1e-9);
            // The supershape (u is the longitude about z, v the latitude) and the cylinder (v runs from one cap's center to the other's)
            SdfNode supershape = SdfWarpsTests.Parse("supershape(6, 1, 1, 1, 3, 1, 1, 1, 0.6)");
            CHECK(supershape.NativeUv(new SdfVector(0.1, 0, 0), out double su, out double sv));
            CHECK_LE(Math.Abs(su - 0.5), 1e-12);
            CHECK_LE(Math.Abs(sv - 0.5), 1e-12);
            SdfNode cylinder = SdfWarpsTests.Parse("cylinder(0.5, 0.4)");
            CHECK(cylinder.NativeUv(new SdfVector(0.5, -0.4, 0), out double cu, out double cv));
            CHECK_LE(Math.Abs(cv - 0.5 / 1.8), 1e-12);
            CHECK(cylinder.NativeUv(new SdfVector(0.5, 0.4, 0), out cu, out cv));
            CHECK_LE(Math.Abs(cv - 1.3 / 1.8), 1e-12);
        }
    }
}

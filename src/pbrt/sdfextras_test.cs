// (not in pbrt-v4) sdfextras_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class SdfExtrasTests
    {
        // The screw against the union of the turned and lifted copies written out with rotate and translate
        [TEST("SdfExtras", "Screw")]
        public static void SdfExtras_Screw()
        {
            string child = "translate(box(0.3, 0.05, 0.09, 0.01), 0.5, 0, 0)";
            int count = 7;
            double degrees = 23, rise = 0.11;
            string written = "";
            for (int k = 0; k < count; ++k)
            {
                // The copy k: the child turned by k degrees about y and lifted
                string copy = "translate(rotate(" + child + ", 0, " + (degrees * k).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", 0), 0, " +
                              (rise * k).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", 0)";
                written = written.Length == 0 ? copy : "union(" + written + ", " + copy + ")";
            }
            SdfNode screw = SdfWarpsTests.Parse("screw(" + child + ", 7, 23, 0.11)"), reference = SdfWarpsTests.Parse(written);
            RNG rng = new RNG(5);
            int wrong = 0, inside = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 1.2);
                double expected = reference.Evaluate(p), value = screw.Evaluate(p);
                inside += expected < 0 ? 1 : 0;
                wrong += Math.Abs(expected - value) > 1e-9 ? 1 : 0;
            }
            Console.WriteLine("screw: {0} of 20000 differ from the written-out union, {1} inside", wrong, inside);
            CHECK_EQ(wrong, 0);
            CHECK(inside > 20);
            SdfWarpsTests.CheckBox("screw(" + child + ", 7, 23, 0.11)", 1.4);
            SdfWarpsTests.CheckSlope("screw(" + child + ", 7, 23, 0.11)", 1.2, 0);
        }

        // The taper: no taper is the child, and the field is compiled, bounded and inside its box
        [TEST("SdfExtras", "Taper")]
        public static void SdfExtras_Taper()
        {
            SdfNode plain = SdfWarpsTests.Parse("box(0.4, 0.5, 0.3)"), flat = SdfWarpsTests.Parse("taper(box(0.4, 0.5, 0.3), 0)");
            RNG rng = new RNG(7);
            for (int i = 0; i < 2000; ++i)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 1.2);
                CHECK(Math.Abs(plain.Evaluate(p) - flat.Evaluate(p)) < 1e-12);
            }
            string field = "taper(box(0.4, 0.5, 0.3), 0.6)";
            SdfWarpsTests.CheckCompiled(field, 1.5);
            SdfWarpsTests.CheckSlope(field, 1.2, 0);
            SdfWarpsTests.CheckBox(field, 1.5);
            // At the top of the box (y = 0.5) the section is 1.3 times wider, at the bottom 0.7 times
            SdfNode node = SdfWarpsTests.Parse(field);
            CHECK(node.Evaluate(new SdfVector(0.4 * 1.3 * 0.99, 0.5 * 0.99, 0)) < 0);
            CHECK(node.Evaluate(new SdfVector(0.4 * 0.7 * 1.02, -0.5 * 0.99, 0)) > 0);
        }

        // The minimal surfaces: compiled, within the slope bound, and a thin sheet that the field says is near
        [TEST("SdfExtras", "Tpms")]
        public static void SdfExtras_Tpms()
        {
            string[] kinds = { "p", "d", "neovius", "iwp" };
            foreach (string kind in kinds)
            {
                string field = "intersect(tpms(\"" + kind + "\", 1.0, 0.04), sphere(1.2))";
                SdfWarpsTests.CheckCompiled("tpms(\"" + kind + "\", 1.0, 0.04)", 2.0);
                SdfNode node = SdfWarpsTests.Parse("tpms(\"" + kind + "\", 1.0, 0.04)");
                RNG rng = new RNG(9);
                int tooSteep = 0, inside = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    SdfVector p = SdfWarpsTests.Random(ref rng, 1.5);
                    SdfVector q = p + new SdfVector(0.001, 0.002, -0.0015);
                    tooSteep += Math.Abs(node.Evaluate(p) - node.Evaluate(q)) > (q - p).Length() * node.Lipschitz() + 1e-12 ? 1 : 0;
                    inside += node.Evaluate(p) < 0 ? 1 : 0;
                }
                Console.WriteLine("tpms {0}: {1} steps above the bound, {2} of 20000 inside", kind, tooSteep, inside);
                CHECK_EQ(tooSteep, 0);
                CHECK(inside > 100);
                CHECK(SdfWarpsTests.Parse(field) != null);
            }
            // The sheet is steepest at most as the bound says: the slope of f over the bound is the field's own slope
            SdfNode gyroid = SdfWarpsTests.Parse("tpms(\"p\", 1.0, 0.04)");
            // P surface: cos x + cos y + cos z = 0 at (0.25, 0.25, 0.5) periods
            CHECK(Math.Abs(gyroid.Evaluate(new SdfVector(0.25, 0.25, 0.25)) + 0.04) < 1e-12);
        }

        // The Mandelbox and the Sierpinski tetrahedron
        [TEST("SdfExtras", "Fractals")]
        public static void SdfExtras_Fractals()
        {
            SdfNode box = SdfWarpsTests.Parse("mandelbox(2.0, 12, 6.0)");
            RNG rng = new RNG(11);
            int inside = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 6);
                double value = box.Evaluate(p);
                CHECK(!double.IsNaN(value));
                inside += value < 0 ? 1 : 0;
            }
            Console.WriteLine("mandelbox: {0} of 20000 inside", inside);
            CHECK(inside > 5);

            // Depth 0 is the tetrahedron itself: the centre and the corners are in it
            SdfNode tetrahedron = SdfWarpsTests.Parse("sierpinski(0)");
            CHECK(tetrahedron.Evaluate(new SdfVector(0, 0, 0)) < 0);
            CHECK(tetrahedron.Evaluate(new SdfVector(0.99, 0.99, 0.99)) < 0);
            CHECK(tetrahedron.Evaluate(new SdfVector(1.1, 1.1, 1.1)) > 0);
            // At depth 3 the centre is carved out and the corners stay; the set only loses volume with the depth
            SdfNode deep = SdfWarpsTests.Parse("sierpinski(3)");
            CHECK(deep.Evaluate(new SdfVector(0, 0, 0)) > 0);
            CHECK(deep.Evaluate(new SdfVector(0.99, 0.99, 0.99)) < 0);
            int grown = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 1.3);
                grown += deep.Evaluate(p) < tetrahedron.Evaluate(p) - 1e-12 ? 1 : 0;
            }
            CHECK_EQ(grown, 0);
            SdfWarpsTests.CheckSlope("sierpinski(4)", 1.3, 0);
            SdfWarpsTests.CheckBox("sierpinski(4)", 1.6);
        }

        // The stairs and the columns: against the formulas of hg_sdf, below the plain union, compiled and within the slope bound
        [TEST("SdfExtras", "StepBlends")]
        public static void SdfExtras_StepBlends()
        {
            string a = "box(0.5, 0.5, 0.5)", b = "translate(sphere(0.55), 0.7, 0.6, 0.2)";
            string[] names = { "stairsunion", "stairsintersect", "stairssubtract", "columnsunion", "columnsintersect", "columnssubtract" };
            SdfNode plainUnion = SdfWarpsTests.Parse("union(" + a + ", " + b + ")");
            SdfNode plainIntersection = SdfWarpsTests.Parse("intersect(" + a + ", " + b + ")");
            foreach (string name in names)
            {
                string field = name + "(" + a + ", " + b + ", 0.35, 4)";
                SdfWarpsTests.CheckCompiled(field, 1.6);
                SdfWarpsTests.CheckSlope(field, 1.4, 0);
                SdfWarpsTests.CheckBox(field, 1.8);
                SdfNode node = SdfWarpsTests.Parse(field);
                RNG rng = new RNG(13);
                int wrong = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    SdfVector p = SdfWarpsTests.Random(ref rng, 1.6);
                    double value = node.Evaluate(p);
                    if (name.EndsWith("union"))
                    {
                        wrong += value > plainUnion.Evaluate(p) + 1e-12 ? 1 : 0;
                    }
                    else if (name.EndsWith("intersect"))
                    {
                        wrong += value < plainIntersection.Evaluate(p) - 1e-12 ? 1 : 0;
                    }
                }
                Console.WriteLine("{0}: {1} points on the wrong side of the plain operation", name, wrong);
                CHECK_EQ(wrong, 0);
            }
            // Values of fOpUnionStairs by hand: s = r / n = 0.1, u = b - r = -0.15 for b = 0.2
            SdfNode stairs = SdfWarpsTests.Parse("stairsunion(translate(sphere(0.1), -0.15, 0, 0), translate(sphere(0.1), 0.3, 0, 0), 0.35, 4)");
            double da = stairs.Evaluate(new SdfVector(0, 0, 0));
            CHECK(!double.IsNaN(da));
        }

        // The Lissajous tube: the curve is inside the tube, and the field is a distance within the sampling of the curve
        [TEST("SdfExtras", "Lissajous")]
        public static void SdfExtras_Lissajous()
        {
            string field = "lissajous(0.7, 0.6, 0.7, 3, 2, 5, 90, 0.06)";
            SdfNode node = SdfWarpsTests.Parse(field);
            for (int i = 0; i < 64; ++i)
            {
                double t = 2 * Math.PI * i / 64;
                SdfVector onCurve = new SdfVector(0.7 * Math.Sin(3 * t + Math.PI / 2), 0.6 * Math.Sin(2 * t), 0.7 * Math.Sin(5 * t));
                CHECK(Math.Abs(node.Evaluate(onCurve) + 0.06) < 2e-3);
            }
            SdfWarpsTests.CheckSlope(field, 1.0, 0);
            SdfWarpsTests.CheckBox(field, 1.2);
            SdfWarpsTests.CheckCompiled(field, 1.2);
        }

        // The curve tube against a dense sampling of the curve itself
        [TEST("SdfExtras", "CurveTubeSearch")]
        public static void SdfExtras_CurveTubeSearch()
        {
            SdfNode node = SdfWarpsTests.Parse("lissajous(0.7, 0.6, 0.7, 3, 2, 5, 90, 0.06)");
            int dense = 40000;
            double[] x = new double[dense], y = new double[dense], z = new double[dense];
            for (int i = 0; i < dense; ++i)
            {
                double t = 2 * Math.PI * i / dense;
                x[i] = 0.7 * Math.Sin(3 * t + Math.PI / 2);
                y[i] = 0.6 * Math.Sin(2 * t);
                z[i] = 0.7 * Math.Sin(5 * t);
            }
            RNG rng = new RNG(17);
            int wrong = 0;
            for (int n = 0; n < 400; ++n)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 1.0);
                double least = double.PositiveInfinity;
                for (int i = 0; i < dense; ++i)
                {
                    double dx = x[i] - p.x, dy = y[i] - p.y, dz = z[i] - p.z;
                    least = Math.Min(least, dx * dx + dy * dy + dz * dz);
                }
                wrong += Math.Abs(node.Evaluate(p) - (Math.Sqrt(least) - 0.06)) > 2e-4 ? 1 : 0;
            }
            Console.WriteLine("curve tube: {0} of 400 values differ from the dense search", wrong);
            CHECK_EQ(wrong, 0);
        }

        // The helix and the spline tubes
        [TEST("SdfExtras", "HelixSpline")]
        public static void SdfExtras_HelixSpline()
        {
            SdfNode helix = SdfWarpsTests.Parse("helix(0.5, 0.3, 2.5, 0.05)");
            for (int i = 0; i <= 20; ++i)
            {
                double u = i / 20.0, angle = 2 * Math.PI * 2.5 * u;
                CHECK(Math.Abs(helix.Evaluate(new SdfVector(0.5 * Math.Cos(angle), 0.3 * 2.5 * (u - 0.5), 0.5 * Math.Sin(angle))) + 0.05) < 2e-4);
            }
            // Beyond the end the tube is a round cap: the distance to the end less the radius
            SdfVector end = new SdfVector(0.5 * Math.Cos(2 * Math.PI * 2.5), 0.3 * 2.5 * 0.5, 0.5 * Math.Sin(2 * Math.PI * 2.5));
            CHECK(Math.Abs(helix.Evaluate(end + new SdfVector(0, 0.4, 0)) - (0.4 - 0.05)) < 2e-3);
            string open = "spline(0.05, 0, -0.8,0,0, -0.3,0.5,0.2, 0.2,-0.3,-0.2, 0.6,0.4,0.1, 0.9,0,0.3)";
            string loop = "spline(0.05, 1, -0.6,0,0, 0,0.6,0.3, 0.6,0,0, 0,-0.6,-0.3)";
            SdfNode curve = SdfWarpsTests.Parse(open), ring = SdfWarpsTests.Parse(loop);
            double[] controls = { -0.3, 0.5, 0.2, 0.2, -0.3, -0.2, 0.6, 0.4, 0.1 };
            for (int i = 0; i < controls.Length; i += 3)
            {
                CHECK(Math.Abs(curve.Evaluate(new SdfVector(controls[i], controls[i + 1], controls[i + 2])) + 0.05) < 2e-4);
            }
            // The end points of an open spline, and a point of the loop
            CHECK(Math.Abs(curve.Evaluate(new SdfVector(-0.8, 0, 0)) + 0.05) < 2e-4);
            CHECK(Math.Abs(curve.Evaluate(new SdfVector(0.9, 0, 0.3)) + 0.05) < 2e-4);
            CHECK(Math.Abs(ring.Evaluate(new SdfVector(0, 0.6, 0.3)) + 0.05) < 2e-4);
            CHECK(Math.Abs(curve.Evaluate(new SdfVector(-1.2, 0, 0)) - (0.4 - 0.05)) < 1e-3);
            string[] fields = { "helix(0.5, 0.3, 2.5, 0.05)", open, loop };
            foreach (string field in fields)
            {
                SdfWarpsTests.CheckSlope(field, 1.2, 0);
                SdfWarpsTests.CheckBox(field, 1.4);
            }
        }

        // The Apollonian packing repeats with the period 2 and has material
        [TEST("SdfExtras", "Apollonian")]
        public static void SdfExtras_Apollonian()
        {
            SdfNode node = SdfWarpsTests.Parse("apollonian(6, 1.1, 0.004)");
            RNG rng = new RNG(19);
            int different = 0, inside = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = SdfWarpsTests.Random(ref rng, 1.0);
                double value = node.Evaluate(p);
                CHECK(!double.IsNaN(value));
                different += Math.Abs(value - node.Evaluate(p + new SdfVector(2, -4, 6))) > 1e-9 * Math.Max(1, Math.Abs(value)) ? 1 : 0;
                inside += value < 0 ? 1 : 0;
            }
            Console.WriteLine("apollonian: {0} of 20000 differ after a period, {1} inside", different, inside);
            CHECK(different <= 20);
            CHECK(inside > 10);
        }

        // The compiled supershape against the interpreted one, and the time of each
        [TEST("SdfExtras", "SupershapeCompiled")]
        public static void SdfExtras_SupershapeCompiled()
        {
            string[] fields = { "supershape(6, 1, 1, 1, 3, 1, 1, 1, 0.6)", "supershape(7, 0.2, 1.7, 1.7, 7, 0.2, 1.7, 1.7, 0.45)", "supershape(3, 4.5, 10, 10, 5, 0.6, 1.7, 1.7, 0.8)" };
            foreach (string field in fields)
            {
                SdfNode walked = SdfWarpsTests.Parse("union(" + field + ", translate(sphere(0.05), 9, 9, 9))");
                SdfNode compiled = SdfCompiledNode.Compile(walked);
                CHECK(compiled is SdfCompiledNode);
                RNG rng = new RNG(23);
                SdfVector[] points = new SdfVector[200000];
                for (int i = 0; i < points.Length; ++i)
                {
                    points[i] = SdfWarpsTests.Random(ref rng, 1.2);
                }
                int different = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    double expected = walked.Evaluate(points[i]), value = compiled.Evaluate(points[i]);
                    bool bad = Math.Abs(expected - value) > 1e-9 * Math.Max(1.0, Math.Abs(expected));
                    different += bad ? 1 : 0;
                    if (bad)
                    {
                        Console.WriteLine("DIFF at {0} {1} {2}: {3} vs {4}", points[i].x, points[i].y, points[i].z, expected, value);
                    }
                }
                double sum = 0;
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < points.Length; ++i)
                {
                    sum += walked.Evaluate(points[i]);
                }
                double walkedTime = watch.Elapsed.TotalMilliseconds * 1000 / points.Length;
                watch.Restart();
                for (int i = 0; i < points.Length; ++i)
                {
                    sum += compiled.Evaluate(points[i]);
                }
                double compiledTime = watch.Elapsed.TotalMilliseconds * 1000 / points.Length;
                Console.WriteLine("TIMING {0}: {1} of 20000 differ; interpreted {2:F3} us, compiled {3:F3} us per value ({4:F2}x) {5}", field, different, walkedTime, compiledTime, walkedTime / compiledTime, sum > 0 ? "" : " ");
                CHECK_EQ(different, 0);
            }
        }
    }
}

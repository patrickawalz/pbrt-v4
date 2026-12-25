// (not in pbrt-v4) sdfprimitives_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class SdfPrimitiveTests
    {
        // An exact distance has a gradient of length 1, and the point p - f(p) grad f(p) is on the surface (the closest point):
        // both are checked at random points, with a few of them allowed to fail where the gradient jumps (the medial axis, the
        // edges). `inside` is a point of the solid, which has to be negative.
        private const int Points = 20000;

        private static void CheckExact(string expression, SdfVector inside, double extent)
        {
            CheckSide(expression, inside, extent, 0);
        }

        // side: -1 looks only at the points inside the solid, 1 only at those outside, 0 at all of them
        private static void CheckSide(string expression, SdfVector inside, double extent, int side)
        {
            Measure(expression, inside, extent, side, out int tested, out int slopes, out int landings, out int tooFar);
            if (slopes > tested / 25 || landings > tested / 100 || tooFar > 0)
            {
                Console.WriteLine("{0} (side {5}): {1} of {2} points with a slope that is not 1, {3} that do not land on the surface, {4} farther than a point of the surface",
                                  expression, slopes, tested, landings, tooFar, side);
            }
            if (tested <= 200)
            {
                Console.WriteLine("{0} (side {1}): only {2} points tested", expression, side, tested);
            }
            CHECK_GT(tested, 200);
            CHECK_LE(slopes, tested / 25);
            CHECK_LE(landings, tested / 100);
            CHECK_EQ(tooFar, 0);
        }

        private static bool Fails(string expression, SdfVector inside, double extent, int side)
        {
            Measure(expression, inside, extent, side, out int tested, out int slopes, out int landings, out int tooFar);
            return slopes > tested / 25 || landings > tested / 100 || tooFar > 0;
        }

        // The sides that a field claims to be exact on are exact
        private static void CheckClaims(string expression, SdfVector inside, double extent, bool exactInside, bool exactOutside)
        {
            SdfNode field = SdfParser.Parse(expression, new SdfParseContext());
            CHECK_EQ(field.IsExactInside(), exactInside);
            CHECK_EQ(field.IsExactOutside(), exactOutside);
            if (exactInside)
            {
                CheckSide(expression, inside, extent, -1);
            }
            if (exactOutside)
            {
                CheckSide(expression, inside, extent, 1);
            }
        }

        private static void Measure(string expression, SdfVector inside, double extent, out int slopes, out int landings, out int tooFar)
        {
            Measure(expression, inside, extent, 0, out int tested, out slopes, out landings, out tooFar);
        }

        private static void Measure(string expression, SdfVector inside, double extent, int side, out int tested, out int slopes,
                                    out int landings, out int tooFar)
        {
            System.Collections.Generic.List<SdfVector> cloud = new System.Collections.Generic.List<SdfVector>();
            SdfParseContext context = new SdfParseContext();
            context.domainRadius = extent * Math.Sqrt(3);
            SdfNode field = SdfParser.Parse(expression, context);
            CHECK_LT(field.Evaluate(inside), 0);
            CHECK_GT(field.Evaluate(new SdfVector(3 * extent, 2.7 * extent, -3.3 * extent)), 0);
            RNG rng = new RNG(11);
            int count = Points;
            tested = 0;
            slopes = 0;
            landings = 0;
            for (int i = 0; i < count; ++i)
            {
                SdfVector p = new SdfVector(extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1),
                                            extent * (2 * rng.Uniform<double>() - 1));
                double value = field.Evaluate(p);
                bool counted = side == 0 || (side < 0) == (value < 0);
                tested += counted ? 1 : 0;
                SdfVector gradient = field.Gradient(p, 1e-6);
                double slope = gradient.Length();
                if (Math.Abs(slope - 1) > 1e-3)
                {
                    slopes += counted ? 1 : 0;
                    continue;
                }
                SdfVector landed = p - gradient * (value / (slope * slope));
                if (Math.Abs(field.Evaluate(landed)) > 1e-4 * Math.Max(1.0, Math.Abs(value)))
                {
                    landings += counted ? 1 : 0;
                }
                else
                {
                    cloud.Add(landed);
                }
            }

            // The distance is never more than the distance to a point of the surface: against the points that landed on it
            tooFar = 0;
            for (int i = 0; i < 4000; ++i)
            {
                SdfVector p = new SdfVector(extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1),
                                            extent * (2 * rng.Uniform<double>() - 1));
                double signed = field.Evaluate(p);
                if (side != 0 && (side < 0) != (signed < 0))
                {
                    continue;
                }
                double value = Math.Abs(signed), nearest = double.PositiveInfinity;
                foreach (SdfVector point in cloud)
                {
                    nearest = Math.Min(nearest, (p - point).Length());
                }
                if (value > nearest + 1e-3)
                {
                    ++tooFar;
                }
            }
        }

        // The check tells a bound from an exact distance: the ellipsoid (a first-order estimate) and a smooth union fail it
        [TEST("SdfPrimitives", "CheckSeesABound")]
        public static void SdfPrimitives_CheckSeesABound()
        {
            Measure("ellipsoid(0.8, 0.3, 0.5)", new SdfVector(0, 0, 0), 1.2, out int slopes, out int landings, out int tooFar);
            CHECK_GT(slopes, Points / 25);
            Measure("smoothunion(sphere(0.5), translate(sphere(0.4), 0.6, 0, 0), 0.3)", new SdfVector(0, 0, 0), 1.2, out slopes, out landings, out tooFar);
            CHECK_GT(slopes + landings, Points / 100);
        }

        // The exact-inside and exact-outside flags: every side that a field claims is exact, and the sides that the minimum and
        // the maximum are known to get wrong are not claimed (and are seen to be wrong)
        [TEST("SdfPrimitives", "ExactSides")]
        public static void SdfPrimitives_ExactSides()
        {
            SdfVector origin = new SdfVector(0, 0, 0);
            CheckClaims("sphere(0.6)", origin, 1.2, true, true);
            CheckClaims("box(0.6, 0.4, 0.5, 0.1)", origin, 1.2, true, true);
            CheckClaims("torus(0.6, 0.2)", new SdfVector(0.6, 0, 0), 1.2, true, true);
            CheckClaims("cylinder(0.4, 0.5)", origin, 1.2, true, true);
            CheckClaims("capsule(-0.4,0,0, 0.4,0.2,0, 0.2)", origin, 1.2, true, true);
            CheckClaims("cone(0.5, 0.8)", new SdfVector(0, 0.3, 0), 1.2, true, true);
            CheckClaims("octahedron(0.7)", origin, 1.2, true, true);
            CheckClaims("ellipsoid(0.8, 0.3, 0.5)", origin, 1.2, false, false);

            string two = "sphere(0.5), translate(sphere(0.5), 0.5, 0, 0)";
            CheckClaims("union(" + two + ")", origin, 1.2, false, true);
            CHECK(Fails("union(" + two + ")", origin, 1.2, -1));
            CheckClaims("intersect(" + two + ")", new SdfVector(0.25, 0, 0), 1.2, true, false);
            CHECK(Fails("intersect(" + two + ")", new SdfVector(0.25, 0, 0), 1.2, 1));
            CheckClaims("subtract(box(0.6, 0.6, 0.6), translate(sphere(0.5), 0.6, 0.6, 0))", origin, 1.2, true, false);
            CHECK(Fails("subtract(box(0.6, 0.6, 0.6), translate(sphere(0.5), 0.6, 0.6, 0))", origin, 1.2, 1));

            CheckClaims("offset(box(0.5, 0.4, 0.3), 0.1)", origin, 1.2, false, true);
            CheckClaims("offset(box(0.5, 0.4, 0.3), -0.1)", origin, 1.2, true, false);
            CheckClaims("shell(sphere(0.6), 0.1)", new SdfVector(0.6, 0, 0), 1.2, false, true);
            CheckClaims("rotate(box(0.5, 0.4, 0.3), 20, 30, 40)", origin, 1.2, true, true);
            CheckClaims("translate(scale(box(0.5, 0.4, 0.3), 1.5), 0.1, 0, 0)", origin, 1.2, true, true);
            CheckClaims("scale(box(0.5, 0.4, 0.3), 1, 2, 1)", origin, 1.2, false, false);
            CheckClaims("label(union(" + two + "), 1)", origin, 1.2, false, true);
            CheckClaims("smoothunion(" + two + ", 0.2)", origin, 1.2, false, false);
        }

        // The closed-form gradient is the central difference, but for the few points next to a crease
        private static void CheckGradient(string expression, double extent)
        {
            SdfParseContext context = new SdfParseContext();
            context.domainRadius = extent * Math.Sqrt(3);
            SdfNode field = SdfParser.Parse(expression, context);
            RNG rng = new RNG(5);
            int different = 0;
            double worst = 0;
            for (int i = 0; i < Points; ++i)
            {
                SdfVector p = new SdfVector(extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1),
                                            extent * (2 * rng.Uniform<double>() - 1));
                double error = (field.AnalyticGradient(p, 1e-6) - field.Gradient(p, 1e-6)).Length();
                if (error > 1e-4)
                {
                    ++different;
                    worst = Math.Max(worst, error);
                }
            }
            if (different > Points / 200)
            {
                Console.WriteLine("{0}: the gradient differs at {1} of {2} points (by up to {3})", expression, different, Points, worst);
            }
            CHECK_LE(different, Points / 200);
        }

        [TEST("SdfPrimitives", "AnalyticGradients")]
        public static void SdfPrimitives_AnalyticGradients()
        {
            string two = "box(0.5, 0.3, 0.4, 0.05), translate(torus(0.4, 0.15), 0.3, 0.2, 0)";
            CheckGradient("sphere(0.6)", 1.2);
            CheckGradient("box(0.6, 0.4, 0.5)", 1.2);
            CheckGradient("box(0.6, 0.4, 0.5, 0.1)", 1.2);
            CheckGradient("torus(0.6, 0.2)", 1.2);
            CheckGradient("cylinder(0.4, 0.5)", 1.2);
            CheckGradient("capsule(-0.4,0,0, 0.4,0.2,0, 0.2)", 1.2);
            CheckGradient("plane(0.3, 1, 0.2, 0.1)", 1.2);
            CheckGradient("ellipsoid(0.8, 0.3, 0.5)", 1.2);
            CheckGradient("octahedron(0.7)", 1.2);
            CheckGradient("link(0.3, 0.4, 0.1)", 1.2);
            CheckGradient("roundedcylinder(0.5, 0.1, 0.4)", 1.2);
            CheckGradient("cappedcone(0.5, 0.6, 0.2)", 1.2);
            CheckGradient("cappedcone(0.5, 0.2, 0.6)", 1.2);
            CheckGradient("roundcone(0.4, 0.15, 0.6)", 1.2);
            CheckGradient("infinitecylinder(0.4)", 1.2);
            CheckGradient("union(" + two + ")", 1.2);
            CheckGradient("intersect(" + two + ")", 1.2);
            CheckGradient("subtract(" + two + ")", 1.2);
            CheckGradient("smoothunion(" + two + ", 0.2)", 1.2);
            CheckGradient("smoothunion(" + two + ", 0.2, \"cubic\")", 1.2);
            CheckGradient("smoothunion(" + two + ", 0.2, \"exp\")", 1.2);
            CheckGradient("smoothintersect(" + two + ", 0.2)", 1.2);
            CheckGradient("smoothsubtract(" + two + ", 0.2)", 1.2);
            CheckGradient("smoothsubtract(" + two + ", 0.2, \"exp\")", 1.2);
            CheckGradient("offset(box(0.5, 0.3, 0.4), 0.1)", 1.2);
            CheckGradient("shell(torus(0.5, 0.3), 0.1)", 1.2);
            CheckGradient("rotate(translate(box(0.5, 0.3, 0.4), 0.1, 0.2, -0.1), 20, 30, 40)", 1.2);
            CheckGradient("scale(torus(0.4, 0.15), 1.5)", 1.2);
            CheckGradient("scale(torus(0.4, 0.15), 1, 2, 1.5)", 1.2);
            CheckGradient("twist(box(0.5, 0.3, 0.4), 1.5)", 1.2);
            CheckGradient("bend(box(0.6, 0.2, 0.3), 0.8)", 1.2);
            CheckGradient("repeat(sphere(0.2), 0.6, 0.6, 0.6)", 1.2);
            CheckGradient("mirror(translate(box(0.3, 0.2, 0.2), 0.1, 0, 0), \"x\")", 1.2);
            CheckGradient("elongate(torus(0.3, 0.1), 0.2, 0.1, 0)", 1.2);
            CheckGradient("label(sphere(0.5), 1)", 1.2);
            // A node without a closed form (the cone) below one with: the difference of its own subtree fills in
            CheckGradient("union(cone(0.4, 0.6), translate(sphere(0.3), 0.4, 0, 0))", 1.2);
        }

        // The box of a field holds every point of its surface (found by walking random points down the gradient), is not much
        // larger than the surface, and where the field says that it grows with the distance to the box, it does
        private static void CheckBounds(string expression, double extent)
        {
            SdfParseContext context = new SdfParseContext();
            context.domainRadius = extent * Math.Sqrt(3);
            SdfNode field = SdfParser.Parse(expression, context);
            bool bounded = field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows);
            CHECK(bounded);
            RNG rng = new RNG(3);
            int found = 0, outside = 0, below = 0;
            SdfVector least = new SdfVector(1e30, 1e30, 1e30), most = new SdfVector(-1e30, -1e30, -1e30);
            for (int i = 0; i < Points; ++i)
            {
                SdfVector p = new SdfVector(extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1),
                                            extent * (2 * rng.Uniform<double>() - 1));
                double toBox = SdfExtent.Distance(p, lower, upper);
                if (grows && toBox > 0 && field.Evaluate(p) < toBox - 1e-9)
                {
                    ++below;
                }
                for (int step = 0; step < 40 && Math.Abs(field.Evaluate(p)) > 1e-9; ++step)
                {
                    SdfVector gradient = field.Gradient(p, 1e-6);
                    double squared = gradient.LengthSquared();
                    if (squared < 1e-12)
                    {
                        break;
                    }
                    p = p - gradient * (field.Evaluate(p) / squared);
                }
                if (Math.Abs(field.Evaluate(p)) > 1e-9 || Math.Abs(p.x) > 4 * extent || Math.Abs(p.y) > 4 * extent || Math.Abs(p.z) > 4 * extent)
                {
                    continue;
                }
                ++found;
                least = new SdfVector(Math.Min(least.x, p.x), Math.Min(least.y, p.y), Math.Min(least.z, p.z));
                most = new SdfVector(Math.Max(most.x, p.x), Math.Max(most.y, p.y), Math.Max(most.z, p.z));
                if (SdfExtent.Distance(p, lower, upper) > 1e-7)
                {
                    ++outside;
                }
            }
            double slack = 0;
            for (int axis = 0; axis < 3; ++axis)
            {
                slack = Math.Max(slack, Math.Max(least[axis] - lower[axis], upper[axis] - most[axis]));
            }
            if (outside > 0 || below > 0 || slack > 0.5 * extent || found <= Points / 50)
            {
                Console.WriteLine("{0}: {1} of {2} surface points outside the box, {3} points below the distance to it, slack {4}",
                                  expression, outside, found, below, slack);
            }
            // (a field that is flat far from its surface, such as the metaballs, only lets the nearby points walk to it)
            CHECK_GT(found, Points / 50);
            CHECK_EQ(outside, 0);
            CHECK_EQ(below, 0);
            CHECK_LT(slack, 0.5 * extent);
        }

        private static void CheckUnbounded(string expression)
        {
            SdfNode field = SdfParser.Parse(expression, new SdfParseContext());
            CHECK(!field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows));
        }

        [TEST("SdfPrimitives", "Bounds")]
        public static void SdfPrimitives_Bounds()
        {
            string two = "box(0.5, 0.3, 0.4, 0.05), translate(torus(0.4, 0.15), 0.3, 0.2, 0)";
            string[] expressions = {
                "sphere(0.6)", "box(0.6, 0.4, 0.5, 0.1)", "torus(0.6, 0.2)", "cylinder(0.4, 0.5)", "capsule(-0.4,0,0, 0.4,0.2,0, 0.2)",
                "cone(0.5, 0.8)", "ellipsoid(0.8, 0.3, 0.5)", "octahedron(0.7)", "menger(2)",
                "boxframe(0.7, 0.5, 0.6, 0.08)", "cappedtorus(60, 0.6, 0.15)", "link(0.3, 0.4, 0.1)", "hexprism(0.5, 0.3)",
                "triprism(0.5, 0.3)", "roundedcylinder(0.5, 0.1, 0.4)", "cappedcone(0.5, 0.6, 0.2)", "roundcone(0.4, 0.15, 0.6)",
                "roundcone(0.15, 0.4, 0.6)", "solidangle(35, 0.8)", "cutsphere(0.7, 0.2)", "cuthollowsphere(0.6, 0.2, 0.06)",
                "deathstar(0.7, 0.5, 0.8)", "rhombus(0.6, 0.4, 0.2, 0.05)", "pyramid(0.8)",
                "triangle(-0.5,0,0.2, 0.6,0.1,-0.3, 0,0.5,0.4, 0.05)", "quad(-0.5,0,-0.5, 0.5,0,-0.5, 0.5,0,0.5, -0.5,0,0.5, 0.05)",
                "union(" + two + ")", "intersect(" + two + ")", "subtract(" + two + ")", "intersect(infinitecylinder(0.4), box(0.8, 0.6, 0.8))",
                "intersect(plane(0, 1, 0, 0.1), sphere(0.7))",
                "smoothunion(" + two + ", 0.2)", "smoothunion(" + two + ", 0.2, \"cubic\")", "smoothunion(" + two + ", 0.2, \"exp\")",
                "smoothintersect(" + two + ", 0.2)", "smoothsubtract(" + two + ", 0.2)", "mix(" + two + ", 0.4)",
                "offset(box(0.5, 0.3, 0.4), 0.1)", "offset(box(0.5, 0.3, 0.4), -0.1)", "shell(torus(0.5, 0.3), 0.1)",
                "offset(smoothunion(" + two + ", 0.2), 0.1)",
                "rotate(translate(box(0.5, 0.3, 0.4), 0.1, 0.2, -0.1), 20, 30, 40)", "scale(torus(0.4, 0.15), 1.5)",
                "scale(torus(0.4, 0.15), 1, 2, 1.5)", "twist(box(0.5, 0.3, 0.4), 1.5)", "bend(box(0.6, 0.2, 0.3), 0.8)",
                "repeat(sphere(0.2), 0.6, 0.6, 0.6, 1)", "mirror(translate(box(0.3, 0.2, 0.2), 0.2, 0, 0), \"x\")",
                "elongate(torus(0.3, 0.1), 0.2, 0.1, 0)", "displace(sphere(0.6), 0.05, 4, 3)", "label(sphere(0.5), 1)",
                "metaballs(0.3, 0,0,0,0.5,1, 0.4,0.1,0,0.4,1)", "inset(sphere(0.7), box(0.3, 0.3, 2), 0.1)",
                "ink(sphere(0.7), box(0.3, 0.3, 2), 0.05)" };
            foreach (string expression in expressions)
            {
                CheckBounds(expression, 1.2);
            }
            CheckUnbounded("plane(0, 1, 0, 0)");
            CheckUnbounded("infinitecylinder(0.4)");
            CheckUnbounded("repeat(sphere(0.2), 0.6, 0.6, 0.6)");
            CheckUnbounded("union(sphere(0.5), plane(0, 1, 0, 0))");
            CheckUnbounded("gyroid(0.5, 0.05)");
            // A field that is not known to grow with the distance has no box once its surface is moved outward
            CheckUnbounded("offset(ellipsoid(0.8, 0.3, 0.5), 0.1)");
        }

        // The outlines: the sign against an inside test written by hand (on a grid, so that many points are level with a corner
        // of the outline, where a ray-crossing count is easy to get wrong), then the exact distance, the gradient and the box of
        // the solids over them
        private static int WrongSigns(SdfContour contour, Func<double, double, bool> inside)
        {
            int wrong = 0;
            for (int i = -60; i <= 60; ++i)
            {
                for (int j = -60; j <= 60; ++j)
                {
                    double x = 0.02 * i, y = 0.02 * j, distance = contour.Distance(x, y);
                    // A point on the outline may fall to either side
                    if (Math.Abs(distance) > 1e-9 && (distance < 0) != inside(x, y))
                    {
                        ++wrong;
                    }
                }
            }
            return wrong;
        }

        [TEST("SdfPrimitives", "OutlineSigns")]
        public static void SdfPrimitives_OutlineSigns()
        {
            CHECK_EQ(WrongSigns(SdfShapes2D.Circle(0.5), (double x, double y) => x * x + y * y < 0.25), 0);
            CHECK_EQ(WrongSigns(SdfShapes2D.Rectangle(0.6, 0.4, 0), (double x, double y) => Math.Abs(x) < 0.6 && Math.Abs(y) < 0.4), 0);
            CHECK_EQ(WrongSigns(SdfShapes2D.Cross(0.8, 0.2), (double x, double y) => (Math.Abs(x) < 0.8 && Math.Abs(y) < 0.2) ||
                                                                                      (Math.Abs(x) < 0.2 && Math.Abs(y) < 0.8)), 0);
            double a = 50 * Math.PI / 180;
            CHECK_EQ(WrongSigns(SdfShapes2D.Pie(a, 0.8), (double x, double y) => x * x + y * y < 0.64 && Math.Atan2(Math.Abs(x), y) < a), 0);
            CHECK_EQ(WrongSigns(SdfShapes2D.Vesica(0.8, 0.4), (double x, double y) => (x - 0.4) * (x - 0.4) + y * y < 0.64 &&
                                                                                       (x + 0.4) * (x + 0.4) + y * y < 0.64), 0);
            // A thick arc is the set of the points within the half width of the middle arc
            CHECK_EQ(WrongSigns(SdfShapes2D.Arc(a, 0.6, 0.12), (double x, double y) =>
            {
                double angle = Math.Atan2(Math.Abs(x), y), radius = Math.Sqrt(x * x + y * y);
                if (angle <= a)
                {
                    return Math.Abs(radius - 0.6) < 0.12;
                }
                double ex = Math.Abs(x) - 0.6 * Math.Sin(a), ey = y - 0.6 * Math.Cos(a);
                return ex * ex + ey * ey < 0.12 * 0.12;
            }), 0);
            CHECK_EQ(WrongSigns(SdfShapes2D.RegularPolygon(8, 0.6), (double x, double y) =>
            {
                for (int side = 0; side < 8; ++side)
                {
                    if (x * Math.Cos(0.25 * Math.PI * side) + y * Math.Sin(0.25 * Math.PI * side) >= 0.6)
                    {
                        return false;
                    }
                }
                return true;
            }), 0);
            // A square with a round hole, and the same turned and moved
            SdfContour holed = SdfShapes2D.Path("M -0.6 -0.6 L 0.6 -0.6 L 0.6 0.6 L -0.6 0.6 Z M 0.3 0 A -0.3 0 1 A 0.3 0 1", out string error);
            CHECK(holed != null && holed.IsClosed());
            CHECK_EQ(WrongSigns(holed, (double x, double y) => Math.Abs(x) < 0.6 && Math.Abs(y) < 0.6 && x * x + y * y > 0.09), 0);
            SdfContour moved = holed.Transformed(0.5 * Math.PI, 0.2, 0.1);
            CHECK_EQ(WrongSigns(moved, (double x, double y) => Math.Abs(x - 0.2) < 0.6 && Math.Abs(y - 0.1) < 0.6 &&
                                                               (x - 0.2) * (x - 0.2) + (y - 0.1) * (y - 0.1) > 0.09), 0);
            // Under a parabola: the Bezier from (-0.8, 0) to (0.8, 0) with the control point (0, 1.6) is y = 0.8 - 1.25 x^2
            SdfContour parabola = SdfShapes2D.Path("M -0.8 0 Q 0 1.6 0.8 0 Z", out error);
            CHECK_EQ(WrongSigns(parabola, (double x, double y) => y > 0 && y < 0.8 - 1.25 * x * x), 0);
        }

        [TEST("SdfPrimitives", "Outlines")]
        public static void SdfPrimitives_Outlines()
        {
            SdfVector origin = new SdfVector(0, 0, 0);
            string blade = "path(\"M -0.7 -0.2 Q 0 -0.6 0.7 -0.2 A 0.7 0.2 1 Q 0 0.7 -0.7 0.2 L -0.4 0 Z\")";
            string holed = "path(\"M -0.6 -0.5 L 0.6 -0.5 L 0.6 0.5 L -0.6 0.5 Z M 0.25 0 A -0.25 0 1 A 0.25 0 1\")";
            string profile = "path(\"M 0 -0.6 L 0.5 -0.6 L 0.5 -0.4 Q 0.1 -0.2 0.2 0.2 A 0.4 0.5 0.4 L 0 0.7\")";
            string[] solids = {
                "extrude(circle(0.5), 0.3)", "extrude(rect(0.6, 0.4), 0.3)", "extrude(rect(0.6, 0.4, 0.15), 0.3)",
                "extrude(polygon(-0.6,-0.4, 0.6,-0.4, 0.1,0, 0.6,0.5, -0.6,0.5), 0.3)", "extrude(ngon(5, 0.5), 0.3)",
                "extrude(octagon(0.5), 0.3)", "extrude(cross(0.7, 0.2), 0.3)", "extrude(pie(50, 0.8), 0.3)",
                "extrude(arc(60, 0.6, 0.12), 0.3)", "extrude(arc(130, 0.6, 0.12), 0.3)", "extrude(horseshoe(90, 0.45, 0.4, 0.1), 0.3)",
                "extrude(vesica(0.8, 0.4), 0.3)", "extrude(" + blade + ", 0.25)", "extrude(" + holed + ", 0.3)",
                "extrude(rotate2(translate2(cross(0.5, 0.15), 0.1, 0.05), 30), 0.3)",
                "revolve(circle(0.2), 0.6)", "revolve(rect(0.15, 0.3, 0.05), 0.5)", "revolve(translate2(cross(0.25, 0.08), 0.6, 0))",
                "revolve(arc(120, 0.2, 0.05), 0.6)", "lathe(" + profile + ")" };
            SdfVector[] inside = {
                origin, origin, origin, new SdfVector(-0.3, 0, 0), origin, origin, origin, new SdfVector(0, 0.4, 0),
                new SdfVector(0, 0.6, 0), new SdfVector(0, 0.6, 0), new SdfVector(0, 0.45, 0), origin, origin, new SdfVector(0.45, 0, 0),
                new SdfVector(0.1, 0.05, 0),
                new SdfVector(0.6, 0, 0), new SdfVector(0.5, 0, 0), new SdfVector(0.6, 0, 0), new SdfVector(0.6, 0.2, 0), origin };
            for (int i = 0; i < solids.Length; ++i)
            {
                CheckClaims(solids[i], inside[i], 1.2, true, true);
                CheckGradient(solids[i], 1.2);
                CheckBounds(solids[i], 1.2);
            }
            // Grown outlines are exact on the side that they grew toward; one that crosses the axis of a revolution is not exact
            CheckClaims("extrude(offset2(cross(0.5, 0.15), 0.1), 0.3)", origin, 1.2, false, true);
            CheckClaims("extrude(offset2(cross(0.6, 0.25), -0.1), 0.3)", origin, 1.2, true, false);
            CheckClaims("revolve(rect(0.5, 0.3))", origin, 1.2, false, false);
            CheckBounds("extrude(offset2(cross(0.5, 0.15), 0.1), 0.3)", 1.2);

            // The exclusive or is exact on both sides, and a | b ^ c reads from the left
            string two = "sphere(0.5), translate(box(0.4, 0.3, 0.3), 0.4, 0, 0)";
            CheckClaims("xor(" + two + ")", new SdfVector(-0.3, 0, 0), 1.2, true, true);
            CheckGradient("xor(" + two + ")", 1.2);
            CheckBounds("xor(" + two + ")", 1.2);
            CheckClaims("sphere(0.5) ^ translate(box(0.4, 0.3, 0.3), 0.4, 0, 0)", new SdfVector(-0.3, 0, 0), 1.2, true, true);

            // The changed metric: bounds of the distance (a gradient that is never longer than 1), with their boxes
            foreach (string expression in new string[] { "torusnorm(0.6, 0.2, 2, 8)", "torusnorm(0.6, 0.2, 8, 8)", "ballnorm(0.6, 4)" })
            {
                SdfNode field = SdfParser.Parse(expression, new SdfParseContext());
                CHECK(!field.IsExactInside() && !field.IsExactOutside());
                RNG rng = new RNG(9);
                double steepest = 0;
                for (int i = 0; i < Points; ++i)
                {
                    SdfVector p = new SdfVector(1.2 * (2 * rng.Uniform<double>() - 1), 1.2 * (2 * rng.Uniform<double>() - 1),
                                                1.2 * (2 * rng.Uniform<double>() - 1));
                    steepest = Math.Max(steepest, field.Gradient(p, 1e-6).Length());
                }
                CHECK_LE(steepest, 1 + 1e-6);
                CheckBounds(expression, 1.2);
            }
        }

        // A chain of unions compiled as a hierarchy that skips the operands that are too far gives the values of the plain chain,
        // bit for bit (the smooth unions are compiled as before)
        [TEST("SdfPrimitives", "CulledUnions")]
        public static void SdfPrimitives_CulledUnions()
        {
            string[] kinds = { "union(A, B)", "smoothunion(A, B, 0.08)", "smoothunion(A, B, 0.15, \"cubic\")", "smoothunion(A, B, 0.1, \"exp\")" };
            foreach (string kind in kinds)
            {
                RNG rng = new RNG(61);
                string chain = "";
                for (int i = 0; i < (kind == kinds[0] ? 150 : 24); ++i)
                {
                    double x = 2 * rng.Uniform<double>() - 1, y = 2 * rng.Uniform<double>() - 1, z = 2 * rng.Uniform<double>() - 1;
                    string part = i % 4 == 0 ? "torus(0.15, 0.05)" : (i % 4 == 1 ? "box(0.1, 0.06, 0.08)" : (i % 4 == 2 ? "sphere(0.12)" : "ellipsoid(0.2, 0.1, 0.1)"));
                    part = "translate(" + part + ", " + x.ToString("F3") + ", " + y.ToString("F3") + ", " + z.ToString("F3") + ")";
                    // One operand without an end, which is never skipped
                    if (i == 9)
                    {
                        part = "plane(0, 1, 0, 1.4)";
                    }
                    chain = i == 0 ? part : kind.Replace("A", chain).Replace("B", part);
                }
                SdfNode field = SdfParser.Parse(chain, new SdfParseContext());
                SdfNode plain = SdfCompiledNode.Compile(field), culled = SdfCompiledNode.Compile(field, true);
                int different = 0;
                for (int i = 0; i < 200000; ++i)
                {
                    SdfVector p = new SdfVector(1.6 * (2 * rng.Uniform<double>() - 1), 1.6 * (2 * rng.Uniform<double>() - 1),
                                                1.6 * (2 * rng.Uniform<double>() - 1));
                    different += plain.Evaluate(p) != culled.Evaluate(p) ? 1 : 0;
                }
                if (different > 0)
                {
                    Console.WriteLine("{0}: {1} of 200000 values differ", kind, different);
                }
                CHECK_EQ(different, 0);
            }
        }

        [TEST("SdfPrimitives", "ExactDistances")]
        public static void SdfPrimitives_ExactDistances()
        {
            CheckExact("boxframe(0.7, 0.5, 0.6, 0.08)", new SdfVector(0.66, 0.46, 0), 1.2);
            CheckExact("cappedtorus(60, 0.6, 0.15)", new SdfVector(0, 0.6, 0), 1.2);
            CheckExact("link(0.3, 0.4, 0.1)", new SdfVector(0.4, 0, 0), 1.2);
            CheckExact("hexprism(0.5, 0.3)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("triprism(0.5, 0.3)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("roundedcylinder(0.5, 0.1, 0.4)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("cappedcone(0.5, 0.6, 0.2)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("roundcone(0.4, 0.15, 0.6)", new SdfVector(0, 0.3, 0), 1.2);
            CheckExact("solidangle(35, 0.8)", new SdfVector(0, 0.5, 0), 1.2);
            CheckExact("cutsphere(0.7, 0.2)", new SdfVector(0, 0.5, 0), 1.2);
            CheckExact("cuthollowsphere(0.6, 0.2, 0.06)", new SdfVector(0, -0.6, 0), 1.2);
            CheckExact("deathstar(0.7, 0.5, 0.8)", new SdfVector(-0.3, 0, 0), 1.2);
            CheckExact("rhombus(0.6, 0.4, 0.2, 0.05)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("pyramid(0.8)", new SdfVector(0, 0.2, 0), 1.2);
            CheckExact("triangle(-0.5,0,0.2, 0.6,0.1,-0.3, 0,0.5,0.4, 0.05)", new SdfVector(0.03, 0.2, 0.1), 1.2);
            CheckExact("quad(-0.5,0,-0.5, 0.5,0,-0.5, 0.5,0,0.5, -0.5,0,0.5, 0.05)", new SdfVector(0, 0, 0), 1.2);
            CheckExact("intersect(infinitecylinder(0.4), box(3, 3, 3))", new SdfVector(0, 0, 0), 1.2);
            CheckExact("intersect(infinitecone(30), box(3, 3, 3))", new SdfVector(0, -0.5, 0), 1.2);
        }

        // The new solids: the claims of exactness, inside and outside (the knot and the ellipsoid by their own search)
        [TEST("SdfPrimitives", "ShapesExact")]
        public static void SdfPrimitives_ShapesExact()
        {
            SdfVector origin = new SdfVector(0, 0, 0);
            CheckClaims("tetrahedron(0.9)", origin, 1.2, true, true);
            CheckClaims("dodecahedron(0.9)", origin, 1.2, true, true);
            CheckClaims("icosahedron(0.9)", origin, 1.2, true, true);
            CheckClaims("tetrahedron(0.9, 0.1)", origin, 1.2, true, true);
            CheckClaims("icosahedron(0.9, 0.08)", origin, 1.2, true, true);
            CheckClaims("ngonprism(5, 0.4, 0.3, 0.1, 0.05)", origin, 1.2, true, true);
            CheckClaims("ngonprism(8, 0.5, 0.4)", origin, 1.2, true, true);
            CheckClaims("roundedpyramid(0.5, 0.9, 0.08)", new SdfVector(0, 0.2, 0), 1.2, true, true);
            CheckClaims("polyhedron(0.03, 1,0,0,0.5, -1,0,0,0.4, 0,1,0,0.45, 0,-1,0,0.3, 0,0,1,0.5, 0,0,-1,0.4, 1,1,1,0.9)", origin, 1.2, true, true);
            CheckClaims("roundedbox(0.6, 0.4, 0.5, 0.05, 0.15, 0.25, 0.35, 0.05)", origin, 1.2, true, true);
            CheckClaims("exactellipsoid(0.8, 0.3, 0.5)", origin, 1.2, true, true);
            CheckClaims("exactellipsoid(0.9, 0.9, 0.4)", origin, 1.2, true, true);
            CheckClaims("cappedconeab(-0.4,0.1,0, 0.4,-0.2,0.2, 0.45,0.3)", new SdfVector(0, -0.05, 0.1), 1.2, true, true);
            CheckClaims("roundconeab(-0.4,0,0, 0.4,0.2,0.1, 0.3,0.15)", new SdfVector(-0.4, 0, 0), 1.2, true, true);
            CheckClaims("torusknot(2, 3, 0.55, 0.25, 0.1)", new SdfVector(0.8, 0, 0), 1.0, true, true);
        }

        // Edges with different radii: still an exact distance
        [TEST("SdfPrimitives", "RoundedBoxCorners")]
        public static void SdfPrimitives_RoundedBoxCorners()
        {
            CheckExact("roundedbox(0.6, 0.4, 0.5, 0.05, 0.15, 0.25, 0.35, 0.05)", new SdfVector(0, 0, 0), 1.2);
            SdfNode field = SdfParser.Parse("roundedbox(0.6, 0.4, 0.5, 0.05, 0.15, 0.25, 0.35, 0.05)", new SdfParseContext());
            // The edge at (+x, +y) has the radius 0.05 and the one at (-x, -y) the radius 0.35: the corners of the box are further
            // from the shape at the larger radius
            double small = field.Evaluate(new SdfVector(0.6, 0.4, 0)), large = field.Evaluate(new SdfVector(-0.6, -0.4, 0));
            CHECK_GT(large, small + 0.05);
        }

        // The shapes that are others with new names or new limits agree with them
        [TEST("SdfPrimitives", "ShapesAgree")]
        public static void SdfPrimitives_ShapesAgree()
        {
            string[][] pairs = {
                new string[] { "ngonprism(6, 0.5, 0.3)", "hexprism(0.5, 0.3)" },
                new string[] { "roundedpyramid(0.5, 0.8, 0)", "pyramid(0.8)" },
                new string[] { "roundedbox(0.6, 0.4, 0.5, 0.1, 0.1, 0.1, 0.1, 0.1)", "box(0.6, 0.4, 0.5, 0.1)" },
                new string[] { "exactellipsoid(0.7, 0.7, 0.7)", "sphere(0.7)" },
                new string[] { "cappedconeab(0,-0.5,0, 0,0.5,0, 0.6, 0.2)", "cappedcone(0.5, 0.6, 0.2)" },
                new string[] { "roundconeab(0,0,0, 0,0.6,0, 0.4, 0.15)", "roundcone(0.4, 0.15, 0.6)" },
            };
            RNG rng = new RNG(19);
            for (int pair = 0; pair < pairs.Length; ++pair)
            {
                SdfNode first = SdfParser.Parse(pairs[pair][0], new SdfParseContext()), second = SdfParser.Parse(pairs[pair][1], new SdfParseContext());
                int different = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    SdfVector p = new SdfVector(1.4 * (2 * rng.Uniform<double>() - 1), 1.4 * (2 * rng.Uniform<double>() - 1), 1.4 * (2 * rng.Uniform<double>() - 1));
                    different += Math.Abs(first.Evaluate(p) - second.Evaluate(p)) > 1e-9 ? 1 : 0;
                }
                if (different > 0)
                {
                    Console.WriteLine("{0} and {1} differ at {2} points", pairs[pair][0], pairs[pair][1], different);
                }
                CHECK_EQ(different, 0);
            }
        }

        // The compiled forms give the values of the nodes that are walked
        [TEST("SdfPrimitives", "ShapesCompile")]
        public static void SdfPrimitives_ShapesCompile()
        {
            string[] fields = {
                "tetrahedron(0.9)", "dodecahedron(0.9, 0.05)", "icosahedron(0.9)", "ngonprism(5, 0.4, 0.3, 0.1, 0.05)", "ngonprism(7, 0.5, 0.3)",
                "roundedpyramid(0.5, 0.9, 0.08)", "roundedbox(0.6, 0.4, 0.5, 0.05, 0.15, 0.25, 0.35, 0.05)",
                "cappedcone(0.5, 0.6, 0.2)", "cappedcone(0.5, 0.2, 0.6)", "roundcone(0.4, 0.15, 0.6)", "roundcone(0.15, 0.4, 0.6)",
                "cappedconeab(-0.4,0.1,0, 0.4,-0.2,0.2, 0.45,0.3)", "roundconeab(-0.4,0,0, 0.4,0.2,0.1, 0.3,0.15)",
                "union(union(dodecahedron(0.5), translate(exactellipsoid(0.4, 0.2, 0.3), 0.6, 0, 0)), translate(torusknot(2, 3, 0.3, 0.1, 0.04), -0.7, 0, 0))" };
            foreach (string field in fields)
            {
                // (next to a sphere that is far away, so that there are two nodes to compile)
                SdfNode walked = SdfParser.Parse("union(" + field + ", translate(sphere(0.05), 3, 3, 3))", new SdfParseContext());
                SdfNode compiled = SdfCompiledNode.Compile(walked);
                CHECK(compiled is SdfCompiledNode);
                RNG rng = new RNG(23);
                int different = 0;
                for (int i = 0; i < 30000; ++i)
                {
                    SdfVector p = new SdfVector(1.3 * (2 * rng.Uniform<double>() - 1), 1.3 * (2 * rng.Uniform<double>() - 1), 1.3 * (2 * rng.Uniform<double>() - 1));
                    double expected = walked.Evaluate(p), value = compiled.Evaluate(p);
                    different += Math.Abs(expected - value) > 1e-11 * Math.Max(1.0, Math.Abs(expected)) ? 1 : 0;
                }
                if (different > 0)
                {
                    Console.WriteLine("{0}: {1} of 30000 compiled values differ", field, different);
                }
                CHECK_EQ(different, 0);
            }
        }

        // The boxes of the new shapes hold their surfaces
        [TEST("SdfPrimitives", "ShapesBounds")]
        public static void SdfPrimitives_ShapesBounds()
        {
            string[] expressions = { "tetrahedron(0.9)", "dodecahedron(0.8, 0.05)", "icosahedron(0.9)", "ngonprism(5, 0.4, 0.3, 0.1, 0.05)",
                                     "roundedpyramid(0.5, 0.9, 0.08)", "roundedbox(0.6, 0.4, 0.5, 0.05, 0.15, 0.25, 0.35, 0.05)",
                                     "exactellipsoid(0.8, 0.3, 0.5)", "cappedconeab(-0.4,0.1,0, 0.4,-0.2,0.2, 0.45,0.3)",
                                     "roundconeab(-0.4,0,0, 0.4,0.2,0.1, 0.3,0.15)", "torusknot(2, 3, 0.55, 0.25, 0.07)" };
            foreach (string expression in expressions)
            {
                CheckBounds(expression, 1.2);
            }
        }

        // The supershape: the sign, the box, and that the gradient never exceeds the bound that is given for it (so that a
        // step of |f| / Lipschitz never crosses the surface)
        [TEST("SdfPrimitives", "Supershape")]
        public static void SdfPrimitives_Supershape()
        {
            string[] shapes = { "supershape(6, 1, 1, 1, 3, 1, 1, 1, 0.5)", "supershape(5, 0.3, 1.7, 1.7, 3, 0.5, 1.7, 1.7, 0.4)",
                                "supershape(4, 12, 15, 20, 4, 12, 15, 20, 0.5)", "supershape(7, 0.2, 1.7, 1.7, 7, 0.2, 1.7, 1.7, 0.3)" };
            foreach (string shape in shapes)
            {
                SdfNode field = SdfParser.Parse(shape, new SdfParseContext());
                CHECK(field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows));
                CHECK_LT(field.Evaluate(new SdfVector(0, 0, 0)), 0);
                CHECK_GT(field.Evaluate(new SdfVector(3, 0.2, 0.1)), 0);
                double bound = field.Lipschitz();
                RNG rng = new RNG(29);
                int steeper = 0, wrongSign = 0;
                double steepest = 0;
                for (int i = 0; i < 40000; ++i)
                {
                    SdfVector a = new SdfVector(upper.x * 1.5 * (2 * rng.Uniform<double>() - 1), upper.y * 1.5 * (2 * rng.Uniform<double>() - 1),
                                                upper.z * 1.5 * (2 * rng.Uniform<double>() - 1));
                    SdfVector b = a + new SdfVector(2 * rng.Uniform<double>() - 1, 2 * rng.Uniform<double>() - 1, 2 * rng.Uniform<double>() - 1) * (1e-3 * (1 + 100 * rng.Uniform<double>()));
                    double slope = Math.Abs(field.Evaluate(a) - field.Evaluate(b)) / (a - b).Length();
                    steepest = Math.Max(steepest, slope);
                    steeper += slope > bound ? 1 : 0;
                    // (a point farther than the box is outside)
                    wrongSign += SdfExtent.Distance(a, lower, upper) > 0 && field.Evaluate(a) <= 0 ? 1 : 0;
                }
                Console.WriteLine("{0}: gradient at most {1:F3} for the bound {2:F3}", shape, steepest, bound);
                CHECK_EQ(steeper, 0);
                CHECK_EQ(wrongSign, 0);
            }
        }

        // The sheets: the distance of the node against the nearest of a much finer grid of points of the surface itself
        [TEST("SdfPrimitives", "Sheets")]
        public static void SdfPrimitives_Sheets()
        {
            string[] sheets = { "mobius(0.6, 0.25, 0.02)", "klein(0.5, 0.02)", "helicoid(0.7, 0.15, 2, 0.02)", "catenoid(0.3, 0.5, 0.02)", "roman(1.2, 0.02)",
                                "dini(0.4, 0.15, 2, 0.02)", "dini(0.4, 0.15, 2, 0.02, \"exact\")", "dini(0.4, 0.15, 2, 0.02, \"search\")", "seashell(0.3, 0.02)" };
            SdfParametricSurface.UseDistanceGrid = false;
            SdfDini.UseFarBound = false;
            foreach (string sheet in sheets)
            {
                SdfNode field = SdfParser.Parse(sheet, new SdfParseContext());
                CHECK(field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows));
                SdfVector[] cloud = SheetPoints(sheet);
                RNG rng = new RNG(31);
                int tooSmall = 0, tooLarge = 0, tested = 0;
                for (int i = 0; i < 300; ++i)
                {
                    SdfVector p = new SdfVector(lower.x + (upper.x - lower.x) * rng.Uniform<double>(), lower.y + (upper.y - lower.y) * rng.Uniform<double>(),
                                                lower.z + (upper.z - lower.z) * rng.Uniform<double>());
                    double nearest = double.PositiveInfinity;
                    foreach (SdfVector point in cloud)
                    {
                        nearest = Math.Min(nearest, (p - point).Length());
                    }
                    double value = field.Evaluate(p) + 0.02;
                    ++tested;
                    // Never below the true distance (which the cloud is above by its spacing), and not far above the cloud's
                    tooSmall += value < nearest - 0.03 ? 1 : 0;
                    tooLarge += value > nearest + 5e-3 ? 1 : 0;
                    if (value > nearest + 5e-3 && tooLarge < 4)
                    {
                        Console.WriteLine("  {0} against {1} at ({2:F3}, {3:F3}, {4:F3})", value, nearest, p.x, p.y, p.z);
                    }
                }
                Console.WriteLine("{0}: {1} below and {2} above the nearest of a fine grid, of {3}", sheet, tooSmall, tooLarge, tested);
                CHECK_EQ(tooSmall, 0);
                CHECK_LE(tooLarge, tested / 50);
            }
            SdfParametricSurface.UseDistanceGrid = true;
            SdfDini.UseFarBound = true;
        }

        private static SdfVector[] SheetPoints(string sheet)
        {
            // The same surface on a grid four times as fine in each direction, taken from the node through its expression with
            // the thickness taken off (a fine copy of the same sheet)
            if (sheet.StartsWith("catenoid("))
            {
                string[] numbers = sheet.Substring(9).TrimEnd(')').Split(',');
                double neck = double.Parse(numbers[0], System.Globalization.CultureInfo.InvariantCulture), half = double.Parse(numbers[1], System.Globalization.CultureInfo.InvariantCulture);
                System.Collections.Generic.List<SdfVector> ring = new System.Collections.Generic.List<SdfVector>();
                for (int i = 0; i <= 480; ++i)
                {
                    for (int j = 0; j <= 160; ++j)
                    {
                        double angle = 2 * Math.PI * i / 480, y = -half + 2 * half * j / 160, radius = neck * Math.Cosh(y / neck);
                        ring.Add(new SdfVector(radius * Math.Cos(angle), y, radius * Math.Sin(angle)));
                    }
                }
                return ring.ToArray();
            }
            if (sheet.StartsWith("mobius(") || sheet.StartsWith("helicoid("))
            {
                bool strip = sheet.StartsWith("mobius(");
                string[] values = sheet.Substring(sheet.IndexOf('(') + 1).TrimEnd(')').Split(',');
                double first = double.Parse(values[0], System.Globalization.CultureInfo.InvariantCulture), second = double.Parse(values[1], System.Globalization.CultureInfo.InvariantCulture);
                double third = double.Parse(values[2], System.Globalization.CultureInfo.InvariantCulture);
                System.Collections.Generic.List<SdfVector> sheetPoints = new System.Collections.Generic.List<SdfVector>();
                for (int i = 0; i <= 960; ++i)
                {
                    for (int j = 0; j <= 160; ++j)
                    {
                        double s = j / 160.0 * 2 - 1;
                        if (strip)
                        {
                            double u = 2 * Math.PI * i / 960, ring = first + second * s * Math.Cos(u / 2);
                            sheetPoints.Add(new SdfVector(ring * Math.Cos(u), second * s * Math.Sin(u / 2), ring * Math.Sin(u)));
                        }
                        else
                        {
                            double u = (i / 960.0 * 2 - 1) * Math.PI * third, v = first * s;
                            sheetPoints.Add(new SdfVector(v * Math.Cos(u), second * u, v * Math.Sin(u)));
                        }
                    }
                }
                return sheetPoints.ToArray();
            }
            if (sheet.StartsWith("dini("))
            {
                string[] values = sheet.Substring(5).TrimEnd(')').Split(',');
                double da = double.Parse(values[0], System.Globalization.CultureInfo.InvariantCulture), db = double.Parse(values[1], System.Globalization.CultureInfo.InvariantCulture);
                double dturns = double.Parse(values[2], System.Globalization.CultureInfo.InvariantCulture);
                System.Collections.Generic.List<SdfVector> diniPoints = new System.Collections.Generic.List<SdfVector>();
                for (int i = 0; i <= 1280; ++i)
                {
                    for (int j = 0; j <= 640; ++j)
                    {
                        double u = 2 * Math.PI * dturns * i / 1280, v = 0.08 + (2.0 - 0.08) * j / 640;
                        diniPoints.Add(new SdfVector(da * Math.Cos(u) * Math.Sin(v), da * (Math.Cos(v) + Math.Log(Math.Tan(v / 2))) + db * u, da * Math.Sin(u) * Math.Sin(v)));
                    }
                }
                return diniPoints.ToArray();
            }
            string fine = sheet;
            SdfNode node = SdfParser.Parse(fine, new SdfParseContext());
            System.Reflection.FieldInfo surface = node.GetType().GetField("surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            SdfSurfaceFunction function = (SdfSurfaceFunction)surface.GetValue(node);
            double u0 = (double)node.GetType().GetField("u0", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(node);
            double u1 = (double)node.GetType().GetField("u1", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(node);
            double v0 = (double)node.GetType().GetField("v0", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(node);
            double v1 = (double)node.GetType().GetField("v1", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(node);
            System.Collections.Generic.List<SdfVector> points = new System.Collections.Generic.List<SdfVector>();
            for (int i = 0; i <= 480; ++i)
            {
                for (int j = 0; j <= 160; ++j)
                {
                    points.Add(function(u0 + (u1 - u0) * i / 480, v0 + (v1 - v0) * j / 160));
                }
            }
            return points.ToArray();
        }

        // What one evaluation of each new shape costs (not a check, but it must stay in the range that sphere tracing can afford)
        [TEST("SdfPrimitives", "ShapeSpeed")]
        public static void SdfPrimitives_ShapeSpeed()
        {
            string[] fields = { "torus(0.6, 0.2)", "dodecahedron(0.9)", "exactellipsoid(0.8, 0.3, 0.5)", "torusknot(2, 3, 0.55, 0.25, 0.1)",
                                "mobius(0.6, 0.25, 0.02)", "klein(0.5, 0.02)", "helicoid(0.7, 0.15, 2, 0.02)", "catenoid(0.3, 0.5, 0.02)",
                                "dini(0.4, 0.15, 2, 0.02)", "dini(0.4, 0.15, 2, 0.02, \"exact\")", "dini(0.4, 0.15, 2, 0.02, \"search\")", "seashell(0.3, 0.02)", "supershape(6, 1, 1, 1, 3, 1, 1, 1, 0.5)" };
            foreach (string field in fields)
            {
                SdfNode node = SdfParser.Parse(field, new SdfParseContext());
                RNG rng = new RNG(41);
                SdfVector[] points = new SdfVector[20000];
                for (int i = 0; i < points.Length; ++i)
                {
                    points[i] = new SdfVector(1.2 * (2 * rng.Uniform<double>() - 1), 1.2 * (2 * rng.Uniform<double>() - 1), 1.2 * (2 * rng.Uniform<double>() - 1));
                }
                double sum = 0;
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < points.Length; ++i)
                {
                    sum += node.Evaluate(points[i]);
                }
                watch.Stop();
                Console.WriteLine("{0}: {1:F2} microseconds per evaluation ({2:F3})", field, watch.Elapsed.TotalMilliseconds * 1000 / points.Length, sum);
            }
        }
    }
}

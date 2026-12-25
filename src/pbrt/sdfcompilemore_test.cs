// (not in pbrt-v4) sdfcompilemore_test.cs
//
// The compiled form of each shape against its interpreted value, and the time of both

using System;
using testing;

namespace pbrt
{
    public static unsafe class SdfCompileMoreTests
    {
        private static readonly string[] Fields =
        {
            "extrude(circle(0.4), 0.3)", "extrude(rect(0.4, 0.3, 0.1), 0.2)", "extrude(polygon(-0.5,-0.4, 0.5,-0.3, 0.2,0.5, -0.4,0.3), 0.25)",
            "extrude(path(\"M -0.8 0 Q 0 1.6 0.8 0 Z\"), 0.2)", "extrude(path(\"M -0.6 -0.6 L 0.6 -0.6 L 0.6 0.6 L -0.6 0.6 Z M 0.3 0 A -0.3 0 1 A 0.3 0 1\"), 0.2)",
            "extrude(pie(50, 0.6), 0.2)", "extrude(arc(60, 0.5, 0.1), 0.2)", "extrude(vesica(0.5, 0.2), 0.2)", "extrude(horseshoe(50, 0.4, 0.2, 0.08), 0.2)",
            "revolve(translate2(circle(0.15), 0.4, 0))", "revolve(translate2(rect(0.1, 0.2, 0.03), 0.4, 0.1))", "circle(0.4)", "ngon(6, 0.4)",
            "noiseweight(3, 3, 0.5)",
            "cone(0.5, 1.0)", "octahedron(0.8)", "ellipsoid(0.7, 0.4, 0.5)", "boxframe(0.6, 0.5, 0.4, 0.08)", "hexprism(0.5, 0.3)",
            "triprism(0.5, 0.3)", "infinitecylinder(0.4)", "infinitecone(25)", "rhombus(0.6, 0.4, 0.2, 0.05)", "roundedcylinder(0.5, 0.1, 0.4)",
            "link(0.4, 0.4, 0.12)", "ballnorm(0.7, 4)", "ballnorm(0.7, 2)", "torusnorm(0.6, 0.2, 2, 8)", "cappedtorus(60, 0.5, 0.15)",
            "cutsphere(0.7, 0.3)", "cuthollowsphere(0.7, 0.3, 0.05)", "deathstar(0.7, 0.4, 0.8)", "pyramid(1.0)",
            "quad(-0.5,0,-0.5, 0.5,0,-0.4, 0.6,0.2,0.5, -0.4,0.1,0.6, 0.05)", "triangle(-0.5,0,-0.5, 0.6,0.1,-0.4, 0,0.7,0.5, 0.04)",
            "solidangle(35, 0.8)", "gyroid(0.8, 0.05)", "metaballs(0.4, -0.3,0,0,0.6,1, 0.3,0.1,0,0.5,1, 0,0.4,0.3,0.45,0.8)",
            "apollonian(6, 1.1, 0.003)", "sierpinski(5)", "mandelbox(2.0, 5, 6.0)", "julia(-0.2, 0.6, 0.2, 0.2)",
            "rotate_t(box(0.5, 0.2, 0.3), 10, 20, 30)",
            "stairsunion(box(0.5, 0.5, 0.5), translate(sphere(0.55), 0.7, 0.6, 0.2), 0.35, 4)",
            "stairsintersect(box(0.5, 0.5, 0.5), sphere(0.62), 0.2, 4)", "stairssubtract(box(0.5, 0.5, 0.5), sphere(0.62), 0.2, 4)",
            "columnsunion(box(0.5, 0.5, 0.5), translate(sphere(0.55), 0.7, 0.6, 0.2), 0.35, 5)",
            "columnsintersect(box(0.5, 0.5, 0.5), sphere(0.62), 0.2, 4)", "columnssubtract(box(0.5, 0.5, 0.5), sphere(0.62), 0.2, 4)",
        };

        [TEST("SdfCompileMore", "CompiledValues")]
        public static void SdfCompileMore_CompiledValues()
        {
            int failures = 0;
            SdfTime.Current = 0.37;
            foreach (string field in Fields)
            {
                SdfNode walked = SdfWarpsTests.Parse("union(" + field + ", translate(sphere(0.05), 9, 9, 9))");
                SdfNode compiled = SdfCompiledNode.Compile(walked);
                CHECK(compiled is SdfCompiledNode);
                RNG rng = new RNG(29);
                SdfVector[] points = new SdfVector[100000];
                for (int i = 0; i < points.Length; ++i)
                {
                    points[i] = SdfWarpsTests.Random(ref rng, 1.2);
                }
                int different = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    double expected = walked.Evaluate(points[i]), value = compiled.Evaluate(points[i]);
                    different += Math.Abs(expected - value) > 1e-9 * Math.Max(1.0, Math.Abs(expected)) ? 1 : 0;
                }
                double sum = 0;
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                for (int pass = 0; pass < 3; ++pass)
                {
                    for (int i = 0; i < points.Length; ++i)
                    {
                        sum += walked.Evaluate(points[i]);
                    }
                }
                double walkedTime = watch.Elapsed.TotalMilliseconds * 1000 / (3 * points.Length);
                watch.Restart();
                for (int pass = 0; pass < 3; ++pass)
                {
                    for (int i = 0; i < points.Length; ++i)
                    {
                        sum += compiled.Evaluate(points[i]);
                    }
                }
                double compiledTime = watch.Elapsed.TotalMilliseconds * 1000 / (3 * points.Length);
                Console.WriteLine("BENCH {0,-62} differ {1,5}  interpreted {2:F3} us  compiled {3:F3} us  {4:F2}x{5}", field.Length > 62 ? field.Substring(0, 62) : field, different, walkedTime, compiledTime, walkedTime / compiledTime, sum > 0 ? "" : " ");
                failures += different > 0 ? 1 : 0;
            }
            CHECK_EQ(failures, 0);
        }
    }
}

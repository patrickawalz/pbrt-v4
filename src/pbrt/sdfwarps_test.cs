// (not in pbrt-v4) sdfwarps_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class SdfWarpsTests
    {
        internal static SdfNode Parse(string expression)
        {
            SdfParseContext context = new SdfParseContext();
            context.domainRadius = 3;
            return SdfParser.Parse(expression, context);
        }

        internal static SdfVector Random(ref RNG rng, double extent)
        {
            return new SdfVector(extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1), extent * (2 * rng.Uniform<double>() - 1));
        }

        // The compiled form (next to a sphere far away, so that two nodes are compiled) against the field as it is walked
        internal static void CheckCompiled(string field, double extent)
        {
            SdfNode walked = Parse("union(" + field + ", translate(sphere(0.05), 9, 9, 9))");
            SdfNode compiled = SdfCompiledNode.Compile(walked);
            CHECK(compiled is SdfCompiledNode);
            RNG rng = new RNG(41);
            int different = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = Random(ref rng, extent);
                double expected = walked.Evaluate(p), value = compiled.Evaluate(p);
                different += Math.Abs(expected - value) > 1e-10 * Math.Max(1.0, Math.Abs(expected)) ? 1 : 0;
            }
            if (different > 0)
            {
                Console.WriteLine("{0}: {1} of 20000 compiled values differ", field, different);
            }
            CHECK_EQ(different, 0);
        }

        // No step of the field is longer than its Lipschitz bound allows, and the analytic gradient is the slope of the field
        internal static void CheckSlope(string field, double extent, double minimumRadius)
        {
            SdfNode node = Parse(field);
            RNG rng = new RNG(43);
            int tooSteep = 0, badGradient = 0, tested = 0;
            for (int i = 0; i < 6000; ++i)
            {
                SdfVector p = Random(ref rng, extent);
                if (p.Length() < minimumRadius)
                {
                    continue;
                }
                ++tested;
                SdfVector q = p + new SdfVector(0.002, -0.003, 0.0025);
                tooSteep += Math.Abs(node.Evaluate(p) - node.Evaluate(q)) > (q - p).Length() * node.Lipschitz() + 1e-12 ? 1 : 0;
                SdfVector analytic = node.AnalyticGradient(p, 1e-4), numeric = node.Gradient(p, 1e-6);
                badGradient += (analytic - numeric).Length() > 2e-3 * Math.Max(1.0, numeric.Length()) ? 1 : 0;
            }
            Console.WriteLine("{0}: {1} steps above the bound, {2} gradients off, of {3} points", field, tooSteep, badGradient, tested);
            CHECK_EQ(tooSteep, 0);
            CHECK(badGradient <= tested / 100);
        }

        // The box holds the solid: a point outside it is outside the field
        internal static void CheckBox(string field, double extent)
        {
            SdfNode node = Parse(field);
            bool boxed = node.Bounds(out SdfVector lower, out SdfVector upper, out bool grows);
            CHECK(boxed);
                        RNG rng = new RNG(47);
            int inside = 0, wrong = 0;
            for (int i = 0; i < 100000; ++i)
            {
                SdfVector p = Random(ref rng, extent);
                bool inBox = p.x >= lower.x && p.x <= upper.x && p.y >= lower.y && p.y <= upper.y && p.z >= lower.z && p.z <= upper.z;
                if (!inBox)
                {
                    wrong += node.Evaluate(p) <= 0 ? 1 : 0;
                }
                else
                {
                    ++inside;
                }
            }
            Console.WriteLine("{0}: {1} points inside its box, {2} of the ones outside are in the solid", field, inside, wrong);
            CHECK(inside > 20);
            CHECK_EQ(wrong, 0);
        }

        // The round, the bevelled and the root blends
        [TEST("SdfWarps", "BlendKinds")]
        public static void SdfWarps_BlendKinds()
        {
            // The formulas of hg_sdf (fOpUnionRound, fOpUnionChamfer) at a few values
            double k = 0.4;
            CHECK(Math.Abs(SdfBlend.SmoothMin(0.1, 0.2, k, SdfBlendKind.Circular) -
                           (Math.Max(k, 0.1) - Math.Sqrt((k - 0.1) * (k - 0.1) + (k - 0.2) * (k - 0.2)))) < 1e-14);
            CHECK(Math.Abs(SdfBlend.SmoothMin(0.1, 0.2, k, SdfBlendKind.Chamfer) - Math.Min(0.1, (0.1 + 0.2 - k) * Math.Sqrt(0.5))) < 1e-14);
            CHECK(Math.Abs(SdfBlend.SmoothMin(0.3, 0.3, k, SdfBlendKind.Root) - (0.3 - 0.5 * k)) < 1e-14);
            // The blend is the plain minimum far from the surfaces, the round and the bevelled one exactly
            CHECK(Math.Abs(SdfBlend.SmoothMin(1.0, 2.0, k, SdfBlendKind.Circular) - 1.0) < 1e-14);
            CHECK(Math.Abs(SdfBlend.SmoothMin(1.0, 2.0, k, SdfBlendKind.Chamfer) - 1.0) < 1e-14);
            // The smooth maximum is minus the minimum of the negatives: the round intersection of hg_sdf (fOpIntersectionRound)
            double u = Math.Max(k + 0.1, 0), v = Math.Max(k + 0.2, 0);
            CHECK(Math.Abs(SdfBlend.SmoothMax(0.1, 0.2, k, SdfBlendKind.Circular) - (Math.Min(-k, Math.Max(0.1, 0.2)) + Math.Sqrt(u * u + v * v))) < 1e-14);
            CHECK(Math.Abs(SdfBlend.SmoothMax(0.1, 0.2, k, SdfBlendKind.Chamfer) - Math.Max(Math.Max(0.1, 0.2), (0.1 + 0.2 + k) * Math.Sqrt(0.5))) < 1e-14);

            string[] kinds = { "root", "round", "chamfer" };
            foreach (string kind in kinds)
            {
                string a = "box(0.5, 0.5, 0.5)", b = "translate(sphere(0.55), 0.7, 0.6, 0.2)";
                string[] fields = { "smoothunion(" + a + ", " + b + ", 0.35, \"" + kind + "\")", "smoothintersect(" + a + ", " + b + ", 0.35, \"" + kind + "\")",
                                    "smoothsubtract(" + a + ", " + b + ", 0.35, \"" + kind + "\")" };
                foreach (string field in fields)
                {
                    CheckCompiled(field, 1.6);
                    CheckSlope(field, 1.4, 0);
                }
                // The blended solid holds the plain union and is held by the plain intersection
                SdfNode plainUnion = Parse("union(" + a + ", " + b + ")"), blendUnion = Parse(fields[0]);
                SdfNode plainIntersection = Parse("intersect(" + a + ", " + b + ")"), blendIntersection = Parse(fields[1]);
                RNG rng = new RNG(51);
                int unionShrunk = 0, intersectionGrown = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    SdfVector p = Random(ref rng, 1.6);
                    unionShrunk += blendUnion.Evaluate(p) > plainUnion.Evaluate(p) + 1e-12 ? 1 : 0;
                    intersectionGrown += blendIntersection.Evaluate(p) < plainIntersection.Evaluate(p) - 1e-12 ? 1 : 0;
                }
                CHECK_EQ(unionShrunk, 0);
                CHECK_EQ(intersectionGrown, 0);
                CheckBox(fields[0], 2.2);
            }
            // The round and the bevelled blends are steeper than their operands by sqrt(2)
            CHECK(Math.Abs(Parse("smoothunion(sphere(1), sphere(1), 0.3, \"round\")").Lipschitz() - Math.Sqrt(2)) < 1e-12);
            CHECK(Math.Abs(Parse("smoothunion(sphere(1), sphere(1), 0.3, \"poly\")").Lipschitz() - 1) < 1e-12);
        }

        // Shear, the wave and the swirl
        [TEST("SdfWarps", "ShearWaveSwirl")]
        public static void SdfWarps_ShearWaveSwirl()
        {
            // A sheared box: its corner (0.5, 0.5, 0) goes to (0.75, 0.5, 0)
            SdfNode shear = Parse("shear(box(0.5, 0.5, 0.5), 0.5)");
            CHECK(Math.Abs(shear.Evaluate(new SdfVector(0.75, 0.5, 0.5))) < 1e-12);
            CHECK(shear.Evaluate(new SdfVector(0.6, 0.4, 0)) < 0);
            CHECK(shear.Evaluate(new SdfVector(0.6, -0.4, 0)) > 0);
            // The wave: the sphere is moved along y by 0.2 sin(2 pi x / 2), so its center at x = 0.5 is at y = 0.2
            SdfNode wave = Parse("wave(sphere(0.3), \"y\", \"x\", 0.2, 2)");
            CHECK(wave.Evaluate(new SdfVector(0, 0, 0)) < 0 && Math.Abs(wave.Evaluate(new SdfVector(0, 0.3, 0)) ) < 1e-12);
            SdfNode shifted = Parse("sphere(0.3)");
            CHECK(Math.Abs(wave.Evaluate(new SdfVector(0.5, 0.9, 0.1)) - shifted.Evaluate(new SdfVector(0.5, 0.9 - 0.2 * Math.Sin(Math.PI * 0.5), 0.1))) < 1e-12);
            // The swirl turns nothing at the axis and nothing beyond its radius
            SdfNode box = Parse("translate(box(0.2, 0.3, 0.1), 0, 0, 0)");
            SdfNode swirl = Parse("swirl(box(0.2, 0.3, 0.1), 90, 1.0)");
            CHECK(Math.Abs(swirl.Evaluate(new SdfVector(0, 0.1, 0)) - box.Evaluate(new SdfVector(0, 0.1, 0))) < 1e-12);
            CHECK(Math.Abs(swirl.Evaluate(new SdfVector(1.5, 0.1, 0.4)) - box.Evaluate(new SdfVector(1.5, 0.1, 0.4))) < 1e-12);
            // At r = radius / 2 the angle is 90 (1 / 2)^2 = 22.5 degrees
            SdfVector at = new SdfVector(0.5, 0.2, 0);
            double angle = -22.5 * Math.PI / 180;
            CHECK(Math.Abs(swirl.Evaluate(at) - box.Evaluate(new SdfVector(Math.Cos(angle) * 0.5, 0.2, -Math.Sin(angle) * 0.5))) < 1e-12);

            string[] fields = { "shear(box(0.4, 0.3, 0.2), 0.5, 0.2, 0.1, 0, 0.3, 0.2)", "wave(torus(0.6, 0.2), \"y\", \"x\", 0.25, 1.5, 30)",
                                "wave(box(0.5, 0.5, 0.5), \"z\", \"y\", 0.2, 1)", "swirl(box(0.7, 0.2, 0.2), 150, 1.2)",
                                "swirl(torus(0.5, 0.15), -200, 1.0)" };
            foreach (string field in fields)
            {
                CheckCompiled(field, 1.5);
                CheckSlope(field, 1.4, 0);
                CheckBox(field, 2.2);
            }
        }

        // The inversion: the sphere of radius 0.5 about (2, 0, 0) inverted in the unit sphere is the sphere of radius
        // 0.5 / (4 - 0.25) about (2 / 3.75, 0, 0)
        [TEST("SdfWarps", "Inversion")]
        public static void SdfWarps_Inversion()
        {
            SdfNode field = Parse("invert(translate(sphere(0.5), 2, 0, 0))");
            double radius = 0.5 / 3.75, center = 2 / 3.75;
            CHECK(Math.Abs(field.Evaluate(new SdfVector(center + radius, 0, 0))) < 1e-9);
            CHECK(Math.Abs(field.Evaluate(new SdfVector(center - radius, 0, 0))) < 1e-9);
            CHECK(field.Evaluate(new SdfVector(center, 0, 0)) < 0);
            CHECK(field.Evaluate(new SdfVector(1.0, 0, 0)) > 0);
            // Near the surface the field is the distance to it
            double near = field.Evaluate(new SdfVector(center + radius + 0.01, 0, 0));
            CHECK(near > 0.009 && near < 0.011);
            CHECK(field.Evaluate(new SdfVector(0, 0, 0)) > 0);
            bool boxed = field.Bounds(out SdfVector lower, out SdfVector upper, out bool grows);
            CHECK(boxed);
            CHECK(lower.x <= center - radius + 1e-9 && upper.x >= center + radius - 1e-9);

            string[] fields = { "invert(translate(box(0.4, 0.3, 0.2), 1.6, 0.3, 0.2), 1.0, 0, 0, 0)",
                                "invert(translate(sphere(0.5), 1.5, 0, 0), 0.8, 0.1, 0.2, 0.3)" };
            foreach (string text in fields)
            {
                CheckCompiled(text, 1.6);
                CheckBox(text, 2.0);
                // The slope is bounded away from the center of the inversion
                CheckSlope(text, 1.5, 0.15);
            }
        }

        // The union of the copies of a child that a polar symmetry makes, written out
        private static SdfNode PolarUnion(string child, int sides, bool mirrored)
        {
            SdfNode union = null;
            for (int i = 0; i < sides; ++i)
            {
                SdfNode turned = Parse("rotate(" + child + ", 0, " + (360.0 * i / sides).ToString("R") + ", 0)");
                union = union == null ? turned : new SdfUnion(union, turned);
                if (mirrored)
                {
                    union = new SdfUnion(union, new ReflectedZ(turned));
                }
            }
            return union;
        }

        // A field with z reflected, the mirror image of the shape in the xy plane
        private sealed class ReflectedZ : SdfNode
        {
            public ReflectedZ(SdfNode child)
            {
                this.child = child;
            }

            public override double Evaluate(SdfVector p)
            {
                return child.Evaluate(new SdfVector(p.x, p.y, -p.z));
            }

            private readonly SdfNode child;
        }

        [TEST("SdfWarps", "PolarSymmetry")]
        public static void SdfWarps_PolarSymmetry()
        {
            string[] children = { "translate(box(0.12, 0.15, 0.3), 0.55, 0.1, 0.2)", "translate(sphere(0.3), 0.5, 0, 0.1)",
                                  "translate(rotate(box(0.4, 0.05, 0.1), 0, 0, 20), 0.3, 0, 0.15)" };
            foreach (string child in children)
            {
                foreach (int sides in new int[] { 1, 3, 5, 8 })
                {
                    foreach (bool mirrored in new bool[] { false, true })
                    {
                        SdfNode symmetry = Parse((mirrored ? "kaleido(" : "polar(") + child + ", " + sides + ")");
                        SdfNode written = PolarUnion(child, sides, mirrored);
                        RNG rng = new RNG(53);
                        int different = 0;
                        for (int i = 0; i < 4000; ++i)
                        {
                            SdfVector p = Random(ref rng, 1.4);
                            different += Math.Abs(symmetry.Evaluate(p) - written.Evaluate(p)) > 1e-9 ? 1 : 0;
                        }
                        if (different > 0)
                        {
                            Console.WriteLine("{0}, {1} sides{2}: {3} of 4000 values differ from the written out union", child, sides, mirrored ? " mirrored" : "", different);
                        }
                        CHECK_EQ(different, 0);
                    }
                }
            }
            CheckBox("kaleido(translate(box(0.12, 0.15, 0.3), 0.55, 0.1, 0.2), 6)", 1.6);
            CheckCompiled("kaleido(translate(box(0.12, 0.15, 0.3), 0.55, 0.1, 0.2), 6)", 1.4);
            CheckCompiled("polar(translate(sphere(0.3), 0.5, 0, 0.1), 5)", 1.4);
            CheckSlope("kaleido(translate(box(0.12, 0.15, 0.3), 0.55, 0.1, 0.2), 6)", 1.4, 0);
        }

        // The value of a mirrored repeat from its definition: the least of the child over the images of the point by the reflections
        // in the walls (which are at the half periods) written out
        private static double MirroredTruth(SdfNode child, SdfVector p, double px, double py, double pz)
        {
            double best = double.PositiveInfinity;
            int range = 5;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int mx = px > 0 ? -range : 0; mx <= (px > 0 ? range : 0); ++mx)
                {
                    double ux = px > 0 ? sx * p.x + (sx > 0 ? 2 * mx * px : (2 * mx + 1) * px) : p.x;
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        for (int my = py > 0 ? -range : 0; my <= (py > 0 ? range : 0); ++my)
                        {
                            double uy = py > 0 ? sy * p.y + (sy > 0 ? 2 * my * py : (2 * my + 1) * py) : p.y;
                            for (int sz = -1; sz <= 1; sz += 2)
                            {
                                for (int mz = pz > 0 ? -range : 0; mz <= (pz > 0 ? range : 0); ++mz)
                                {
                                    double uz = pz > 0 ? sz * p.z + (sz > 0 ? 2 * mz * pz : (2 * mz + 1) * pz) : p.z;
                                    best = Math.Min(best, child.Evaluate(new SdfVector(ux, uy, uz)));
                                    if (pz <= 0)
                                    {
                                        break;
                                    }
                                }
                                if (pz <= 0)
                                {
                                    break;
                                }
                            }
                        }
                        if (py <= 0)
                        {
                            break;
                        }
                    }
                }
                if (px <= 0)
                {
                    break;
                }
            }
            return best;
        }

        [TEST("SdfWarps", "MirrorRepeat")]
        public static void SdfWarps_MirrorRepeat()
        {
            string child = "translate(box(0.3, 0.2, 0.25), 0.4, 0.1, 0.05)";
            SdfNode childNode = Parse(child);
            double[][] periods = { new double[] { 1, 0, 0 }, new double[] { 1, 1, 0 }, new double[] { 1, 1.2, 0.9 } };
            foreach (double[] period in periods)
            {
                SdfNode repeat = Parse("mirrorrepeat(" + child + ", " + period[0] + ", " + period[1] + ", " + period[2] + ")");
                RNG rng = new RNG(59);
                int wrong = 0, capped = 0, tested = 0;
                for (int i = 0; i < 6000; ++i)
                {
                    SdfVector p = Random(ref rng, 3.0);
                    double truth = MirroredTruth(childNode, p, period[0], period[1], period[2]), value = repeat.Evaluate(p);
                    ++tested;
                    // Never above the value of the written out copies, and the same where they are near
                    if (value > truth + 1e-9 || (truth < 0.25 && Math.Abs(value - truth) > 1e-9))
                    {
                        ++wrong;
                    }
                    capped += value < truth - 1e-9 ? 1 : 0;
                }
                Console.WriteLine("mirrorrepeat {0}, {1}, {2}: {3} wrong of {4}, {5} capped", period[0], period[1], period[2], wrong, tested, capped);
                CHECK_EQ(wrong, 0);
            }
            // The mirror image is the same solid across a wall: x -> 1 - x is a reflection in the wall at 0.5
            SdfNode wall = Parse("mirrorrepeat(" + child + ", 1, 0, 0)");
            for (int i = 0; i < 100; ++i)
            {
                SdfVector p = new SdfVector(0.01 * i - 0.2, 0.1, 0.02);
                CHECK(Math.Abs(wall.Evaluate(p) - wall.Evaluate(new SdfVector(1 - p.x, p.y, p.z))) < 1e-9);
            }
            CheckSlope("mirrorrepeat(" + child + ", 1, 1.2, 0.9)", 2.5, 0);
            CheckCompiled("mirrorrepeat(" + child + ", 1, 1.2, 0.9)", 2.5);
        }

        [TEST("SdfWarps", "Lattice")]
        public static void SdfWarps_Lattice()
        {
            string child = "translate(box(0.3, 0.2, 0.25), 0.05, 0.02, 0)";
            SdfNode childNode = Parse(child);
            // (counts, A, B, C): a brick bond (every row moved half a cell), a skewed stack and a stack that steps up
            double[][] lattices = {
                new double[] { 5, 4, 1,  1, 0, 0,  0.5, 1, 0,  0, 0, 1 },
                new double[] { 3, 3, 3,  1, 0.2, 0,  0.1, 1, 0.3,  0, 0.2, 1.2 },
                new double[] { 1, 6, 1,  1, 0, 0,  0.1, 0.45, 0.05,  0, 0, 1 },
                new double[] { 4, 1, 1,  0.8, 0.1, 0,  0, 1, 0,  0, 0, 1 } };
            foreach (double[] lattice in lattices)
            {
                string text = "lattice(" + child + ", " + lattice[0] + ", " + lattice[1] + ", " + lattice[2];
                for (int i = 3; i < 12; ++i)
                {
                    text += ", " + lattice[i].ToString("R");
                }
                SdfNode field = Parse(text + ")");
                RNG rng = new RNG(61);
                int wrong = 0, tested = 0;
                for (int n = 0; n < 6000; ++n)
                {
                    SdfVector p = Random(ref rng, 3.0);
                    double truth = double.PositiveInfinity;
                    for (int i = 0; i < (int)lattice[0]; ++i)
                    {
                        for (int j = 0; j < (int)lattice[1]; ++j)
                        {
                            for (int k = 0; k < (int)lattice[2]; ++k)
                            {
                                SdfVector cell = new SdfVector(i * lattice[3] + j * lattice[6] + k * lattice[9], i * lattice[4] + j * lattice[7] + k * lattice[10],
                                                               i * lattice[5] + j * lattice[8] + k * lattice[11]);
                                truth = Math.Min(truth, childNode.Evaluate(p - cell));
                            }
                        }
                    }
                    double value = field.Evaluate(p);
                    ++tested;
                    if (value > truth + 1e-9 || (truth < 0.3 && Math.Abs(value - truth) > 1e-9))
                    {
                        ++wrong;
                    }
                }
                Console.WriteLine("{0}: {1} wrong of {2}", text, wrong, tested);
                CHECK_EQ(wrong, 0);
                CheckBox(text + ")", 6);
            }
            CheckSlope("lattice(" + child + ", 3, 3, 3, 1, 0.2, 0, 0.1, 1, 0.3, 0, 0.2, 1.2)", 3.0, 0);
            CheckCompiled("lattice(" + child + ", 5, 4, 1, 1, 0, 0, 0.5, 1, 0, 0, 0, 1)", 3.0);
        }
    }
}

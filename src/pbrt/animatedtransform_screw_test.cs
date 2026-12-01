// Tests of the screw interpolation of the NKeyAnimatedTransform (MotionInterpolation "screw") and of the split of AnimatedTransform
// into TwoKeyAnimatedTransform and NKeyAnimatedTransform. See docs/animated-transforms.md.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class AnimatedTransformScrewTests
    {
        private static void Log(string line)
        {
            Console.WriteLine("[SCREW] " + line);
        }

        private static Vector3f RandomAxis(ref RNG rng)
        {
            Float v = rng.Uniform<Float>();
            Float u = rng.Uniform<Float>();
            return SampleUniformSphere(new Point2f(u, v));
        }

        private static Point3f RandomPoint(ref RNG rng, Float range)
        {
            Float z = -range + 2 * range * rng.Uniform<Float>();
            Float y = -range + 2 * range * rng.Uniform<Float>();
            Float x = -range + 2 * range * rng.Uniform<Float>();
            return new Point3f(x, y, z);
        }

        // The exact screw motion D(s) x = c + Rot(a, s angle) (x - c) + s slide a, in double precision
        private static Point3f ExactScrew(Point3f x, Vector3f a, double angle, Point3f c, double slide, double s)
        {
            double phi = s * angle;
            double cos = Math.Cos(phi), sin = Math.Sin(phi);
            double ax = a.x, ay = a.y, az = a.z;
            double dx = x.x - c.x, dy = x.y - c.y, dz = x.z - c.z;
            double dot = ax * dx + ay * dy + az * dz;
            double cx = ay * dz - az * dy, cy = az * dx - ax * dz, cz = ax * dy - ay * dx;
            double rx = dx * cos + cx * sin + ax * dot * (1 - cos);
            double ry = dy * cos + cy * sin + ay * dot * (1 - cos);
            double rz = dz * cos + cz * sin + az * dot * (1 - cos);
            return new Point3f((Float)(c.x + rx + s * slide * ax), (Float)(c.y + ry + s * slide * ay),
                               (Float)(c.z + rz + s * slide * az));
        }

        // The key at the end of a screw motion applied to the key k0
        private static Transform ScrewKey(Transform k0, Vector3f a, double angle, Point3f c, double slide)
        {
            Vector3f cv = new Vector3f(c.x, c.y, c.z);
            return Translate(a * (Float)slide) * Translate(cv) * Rotate((Float)(angle * 180 / Math.PI), a) * Translate(-cv) * k0;
        }

        [TEST("AnimatedTransformScrew", "TheClassFollowsTheKeysAndTheMode")]
        public static void TheClassFollowsTheKeysAndTheMode()
        {
            Transform a = Translate(new Vector3f(1, 0, 0));
            Transform b = Translate(new Vector3f(2, 0, 0));
            Transform c = Translate(new Vector3f(3, 0, 0));
            ASSERT_TRUE(AnimatedTransform.Create() is TwoKeyAnimatedTransform);
            ASSERT_TRUE(AnimatedTransform.Create(a) is TwoKeyAnimatedTransform);
            ASSERT_TRUE(AnimatedTransform.Create(a, 0, b, 1) is TwoKeyAnimatedTransform);
            ASSERT_TRUE(AnimatedTransform.Create(new Transform[] { a, b }, new Float[] { 0, 1 }) is TwoKeyAnimatedTransform);
            ASSERT_TRUE(AnimatedTransform.Create(new Transform[] { a, b, c }, new Float[] { 0, 1, 2 }) is NKeyAnimatedTransform);
            AnimatedTransform screw2 = AnimatedTransform.Create(new Transform[] { a, b }, new Float[] { 0, 1 },
                                                                MotionInterpolation.Screw);
            ASSERT_TRUE(screw2 is NKeyAnimatedTransform);
            EXPECT_EQ(2, screw2.KeyCount);
            EXPECT_EQ(MotionInterpolation.Screw, ((NKeyAnimatedTransform)screw2).Interpolation);
            // The same checks as for two keys
            bool threw = false;
            try
            {
                AnimatedTransform.Create(new Transform[] { a, b }, new Float[] { 1, 1 });
            }
            catch (ArgumentException)
            {
                threw = true;
            }
            EXPECT_TRUE(threw);
        }

        [TEST("AnimatedTransformScrew", "AnOrbitFollowsTheCircleWithTwoKeys")]
        public static void AnOrbitFollowsTheCircleWithTwoKeys()
        {
            // A body at (5, 0, 0) that turns by 90 degrees about the z axis through the origin: its origin moves on a circle
            // of radius 5. The decomposed interpolation takes the chord (the middle is at radius 3.5), the screw the circle.
            Transform k0 = Translate(new Vector3f(5, 0, 0));
            Transform k1 = Rotate(90f, new Vector3f(0, 0, 1)) * k0;
            AnimatedTransform screw = AnimatedTransform.Create(new Transform[] { k0, k1 }, new Float[] { 0, 1 },
                                                               MotionInterpolation.Screw);
            AnimatedTransform decomposed = AnimatedTransform.Create(k0, 0, k1, 1);
            Float worstScrew = 0;
            for (int i = 1; i < 20; ++i)
            {
                Float s = i / 20f;
                Point3f p = screw.Apply(new Point3f(0, 0, 0), s);
                Float angle = s * Pi / 2;
                Point3f expected = new Point3f(5 * std.cos(angle), 5 * std.sin(angle), 0);
                worstScrew = std.max(worstScrew, Distance(p, expected));
            }
            Log($"orbit: worst distance of the screw from the circle {worstScrew}");
            EXPECT_LT(worstScrew, 2e-5f);
            Point3f middle = decomposed.Apply(new Point3f(0, 0, 0), 0.5f);
            Float radius = std.sqrt(middle.x * middle.x + middle.y * middle.y);
            Log($"orbit: the decomposed interpolation is at radius {radius} in the middle");
            EXPECT_LT(radius, 4f);
        }

        [TEST("AnimatedTransformScrew", "MatchesTheExactHelix")]
        public static void MatchesTheExactHelix()
        {
            RNG rng = new RNG();
            double worst = 0;
            for (int i = 0; i < 300; ++i)
            {
                Vector3f axis = RandomAxis(ref rng);
                double angle = 0.02 + 3.0 * rng.Uniform<Float>();
                Point3f pivot = RandomPoint(ref rng, 5);
                double slide = -4 + 8 * rng.Uniform<Float>();
                Transform k0 = Translate(new Vector3f(rng.Uniform<Float>() * 4, rng.Uniform<Float>() * 4, rng.Uniform<Float>() * 4)) *
                               Rotate(rng.Uniform<Float>() * 360, RandomAxis(ref rng));
                Transform k1 = ScrewKey(k0, axis, angle, pivot, slide);
                Float t0 = -1 + rng.Uniform<Float>();
                Float t1 = t0 + 0.5f + rng.Uniform<Float>();
                AnimatedTransform at = AnimatedTransform.Create(new Transform[] { k0, k1 }, new Float[] { t0, t1 },
                                                                MotionInterpolation.Screw);
                for (int j = 0; j < 12; ++j)
                {
                    double s = (j + 0.5) / 12;
                    Point3f p = RandomPoint(ref rng, 5);
                    Point3f got = at.Apply(p, (Float)(t0 + s * (t1 - t0)));
                    Point3f expected = ExactScrew(k0.Apply(p), axis, angle, pivot, slide, s);
                    worst = Math.Max(worst, (double)Distance(got, expected));
                }
            }
            Log($"helix: worst distance from the exact screw motion over 3600 points {worst}");
            EXPECT_LT(worst, 3e-4);
        }

        [TEST("AnimatedTransformScrew", "KeysAreReachedAtTheirTimes")]
        public static void KeysAreReachedAtTheirTimes()
        {
            RNG rng = new RNG();
            double worst = 0;
            for (int i = 0; i < 100; ++i)
            {
                Transform k0 = Translate(new Vector3f(1, 2, 3)) * Rotate(rng.Uniform<Float>() * 360, RandomAxis(ref rng));
                Transform k1 = ScrewKey(k0, RandomAxis(ref rng), 0.1 + 2.5 * rng.Uniform<Float>(), RandomPoint(ref rng, 4),
                                        -2 + 4 * rng.Uniform<Float>());
                Transform k2 = ScrewKey(k1, RandomAxis(ref rng), 0.1 + 2.5 * rng.Uniform<Float>(), RandomPoint(ref rng, 4),
                                        -2 + 4 * rng.Uniform<Float>());
                AnimatedTransform at = AnimatedTransform.Create(new Transform[] { k0, k1, k2 }, new Float[] { 0, 1, 3 },
                                                                MotionInterpolation.Screw);
                Point3f p = RandomPoint(ref rng, 5);
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 0f), k0.Apply(p)));
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 1f), k1.Apply(p)));
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 3f), k2.Apply(p)));
                // Just before a key and just after it
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 0.99999f), k1.Apply(p)));
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 1.00001f), k1.Apply(p)));
                worst = Math.Max(worst, (double)Distance(at.Apply(p, 2.99998f), k2.Apply(p)));
            }
            Log($"keys: worst distance at and next to the key times {worst}");
            EXPECT_LT(worst, 2e-3);
        }

        [TEST("AnimatedTransformScrew", "WithoutRotationItIsTheLinearMotion")]
        public static void WithoutRotationItIsTheLinearMotion()
        {
            Transform k0 = Translate(new Vector3f(1, 2, 3)) * Scale(1f, 2f, 1f);
            Transform k1 = Translate(new Vector3f(4, -1, 2)) * Scale(2f, 1f, 3f);
            AnimatedTransform screw = AnimatedTransform.Create(new Transform[] { k0, k1 }, new Float[] { 0, 1 },
                                                               MotionInterpolation.Screw);
            AnimatedTransform decomposed = AnimatedTransform.Create(k0, 0, k1, 1);
            RNG rng = new RNG();
            Float worst = 0;
            for (int i = 0; i < 50; ++i)
            {
                Float s = rng.Uniform<Float>();
                Point3f p = RandomPoint(ref rng, 3);
                worst = std.max(worst, Distance(screw.Apply(p, s), decomposed.Apply(p, s)));
            }
            Log($"no rotation: worst distance of the screw from the decomposed interpolation {worst}");
            EXPECT_LT(worst, 1e-5f);
        }

        [TEST("AnimatedTransformScrew", "AboutTheOriginItIsTheSlerp")]
        public static void AboutTheOriginItIsTheSlerp()
        {
            // Two rotations without a translation: the rotation about a fixed axis through the origin is the slerp
            RNG rng = new RNG();
            Float worst = 0;
            for (int i = 0; i < 60; ++i)
            {
                Transform k0 = Rotate(rng.Uniform<Float>() * 360, RandomAxis(ref rng));
                Transform k1 = Rotate(rng.Uniform<Float>() * 360, RandomAxis(ref rng));
                AnimatedTransform screw = AnimatedTransform.Create(new Transform[] { k0, k1 }, new Float[] { 0, 1 },
                                                                   MotionInterpolation.Screw);
                AnimatedTransform decomposed = AnimatedTransform.Create(k0, 0, k1, 1);
                for (int j = 0; j < 8; ++j)
                {
                    Float s = rng.Uniform<Float>();
                    Point3f p = RandomPoint(ref rng, 3);
                    worst = std.max(worst, Distance(screw.Apply(p, s), decomposed.Apply(p, s)));
                }
            }
            Log($"rotation about the origin: worst distance of the screw from the slerp {worst}");
            EXPECT_LT(worst, 3e-5f);
        }

        // A random animation of keys (rotation, translation, a scale that may change) with the screw interpolation
        private static AnimatedTransform RandomScrew(ref RNG rng, bool withScale)
        {
            int nKeys = 2 + (int)rng.Uniform<uint32_t>(4);
            Transform[] keys = new Transform[nKeys];
            Float[] times = new Float[nKeys];
            keys[0] = Translate(new Vector3f(rng.Uniform<Float>() * 4, rng.Uniform<Float>() * 4, rng.Uniform<Float>() * 4)) *
                      Rotate(rng.Uniform<Float>() * 360, RandomAxis(ref rng));
            times[0] = 0;
            for (int k = 1; k < nKeys; ++k)
            {
                Transform next = ScrewKey(keys[k - 1], RandomAxis(ref rng), 0.05 + 2.8 * rng.Uniform<Float>(), RandomPoint(ref rng, 6),
                                          -3 + 6 * rng.Uniform<Float>());
                if (withScale && (k % 2) == 1)
                    next = next * Scale(0.5f + rng.Uniform<Float>(), 0.5f + rng.Uniform<Float>(), 0.5f + rng.Uniform<Float>());
                keys[k] = next;
                times[k] = times[k - 1] + 0.25f + rng.Uniform<Float>();
            }
            return AnimatedTransform.Create(keys, times, MotionInterpolation.Screw);
        }

        [TEST("AnimatedTransformScrew", "InverseIsConsistent")]
        public static void InverseIsConsistent()
        {
            RNG rng = new RNG();
            Float worst = 0;
            for (int i = 0; i < 60; ++i)
            {
                AnimatedTransform at = RandomScrew(ref rng, (i % 2) == 1);
                for (int j = 0; j < 10; ++j)
                {
                    Float time = at.startTime + (at.endTime - at.startTime) * rng.Uniform<Float>();
                    Point3f p = RandomPoint(ref rng, 3);
                    worst = std.max(worst, Distance(at.ApplyInverse(at.Apply(p, time), time), p));
                }
            }
            Log($"inverse: worst round trip distance {worst}");
            EXPECT_LT(worst, 2e-3f);
        }

        [TEST("AnimatedTransformScrew", "BoundsAreExact")]
        public static void BoundsAreConservativeAndTight()
        {
            RNG rng = new RNG();
            Float worstOutside = 0;
            double sumRatio = 0;
            double worstRatio = 0;
            int nAnimations = 40;
            for (int i = 0; i < nAnimations; ++i)
            {
                AnimatedTransform at = RandomScrew(ref rng, (i % 2) == 1);
                Point3f centre = RandomPoint(ref rng, 3);
                Vector3f half = new Vector3f(0.2f + rng.Uniform<Float>(), 0.2f + rng.Uniform<Float>(), 0.2f + rng.Uniform<Float>());
                Bounds3f box = new Bounds3f(centre - half, centre + half);
                Bounds3f bounds = at.MotionBounds(box);
                Bounds3f sampled = new Bounds3f();
                bool first = true;
                for (int j = 0; j < 20000; ++j)
                {
                    Float time = at.startTime + (at.endTime - at.startTime) * rng.Uniform<Float>();
                    if (j < 4)
                        time = j == 0 ? at.startTime : (j == 1 ? at.endTime : time);
                    Point3f corner = box.Corner((int)(j % 8));
                    Point3f inside = new Point3f(Lerp(rng.Uniform<Float>(), box.pMin.x, box.pMax.x),
                                                 Lerp(rng.Uniform<Float>(), box.pMin.y, box.pMax.y),
                                                 Lerp(rng.Uniform<Float>(), box.pMin.z, box.pMax.z));
                    Point3f a = at.Apply(corner, time);
                    Point3f b = at.Apply(inside, time);
                    worstOutside = std.max(worstOutside, std.max(Outside(bounds, a), Outside(bounds, b)));
                    sampled = first ? new Bounds3f(a) : Union(sampled, a);
                    first = false;
                }
                double ratio = BoxVolume(bounds) / BoxVolume(sampled);
                sumRatio += ratio;
                worstRatio = Math.Max(worstRatio, ratio);
            }
            Log($"bounds: worst distance of a sampled point outside {worstOutside}; volume of the bounds over the volume of the " +
                $"sampled bounds, mean {sumRatio / nAnimations}, worst {worstRatio}");
            EXPECT_LT(worstOutside, 2e-5f);
            EXPECT_LT(sumRatio / nAnimations, 1.02);
            EXPECT_LT(worstRatio, 1.1);
        }

        private static Float Outside(Bounds3f b, Point3f p)
        {
            Float d = 0;
            d = std.max(d, b.pMin.x - p.x);
            d = std.max(d, b.pMin.y - p.y);
            d = std.max(d, b.pMin.z - p.z);
            d = std.max(d, p.x - b.pMax.x);
            d = std.max(d, p.y - b.pMax.y);
            d = std.max(d, p.z - b.pMax.z);
            return d;
        }

        private static double BoxVolume(Bounds3f b)
        {
            return (double)(b.pMax.x - b.pMin.x) * (double)(b.pMax.y - b.pMin.y) * (double)(b.pMax.z - b.pMin.z);
        }

        private static BasicScene ParseScene(string text)
        {
            BasicScene scene = new BasicScene();
            BasicSceneBuilder builder = new BasicSceneBuilder(scene);
            pbrt.ParseString(builder, text);
            return scene;
        }

        [TEST("AnimatedTransformScrew", "TheDirectiveSelectsTheInterpolation")]
        public static void TheDirectiveSelectsTheInterpolation()
        {
            RenderingCoordinateSystem saved = Options.renderingSpace;
            try
            {
                string tail = "Film \"rgb\" \"integer xresolution\" 8 \"integer yresolution\" 8\nSampler \"independent\"\n" +
                              "Camera \"perspective\"\nWorldBegin\n";
                // Default: two keys are the pbrt-v4 transformation, three keys the N key one
                AnimatedTransform two = ParseScene("Option \"rendercoordsys\" \"world\"\nTransformTimes 0 1\n" +
                                                   "ActiveTransform EndTime\nTranslate 1 0 0\nActiveTransform All\n" + tail)
                    .GetCamera().GetCameraTransform().RenderFromCamera();
                ASSERT_TRUE(two is TwoKeyAnimatedTransform);
                AnimatedTransform three = ParseScene("Option \"rendercoordsys\" \"world\"\n" +
                                                     "MotionBegin [ 0 1 2 ]\n Translate 0 0 0\n Translate 1 0 0\n Translate 2 0 0\nMotionEnd\n" + tail)
                    .GetCamera().GetCameraTransform().RenderFromCamera();
                ASSERT_TRUE(three is NKeyAnimatedTransform);
                EXPECT_EQ(MotionInterpolation.Decomposed, ((NKeyAnimatedTransform)three).Interpolation);

                // "screw": two keys become an N key transformation with the screw interpolation
                AnimatedTransform screwTwo = ParseScene("Option \"rendercoordsys\" \"world\"\nMotionInterpolation \"screw\"\n" +
                                                        "TransformTimes 0 1\nActiveTransform EndTime\nRotate 90 0 0 1\nActiveTransform All\n" + tail)
                    .GetCamera().GetCameraTransform().RenderFromCamera();
                ASSERT_TRUE(screwTwo is NKeyAnimatedTransform);
                EXPECT_EQ(2, screwTwo.KeyCount);
                EXPECT_EQ(MotionInterpolation.Screw, ((NKeyAnimatedTransform)screwTwo).Interpolation);
                AnimatedTransform screwThree = ParseScene("Option \"rendercoordsys\" \"world\"\nMotionInterpolation \"screw\"\n" +
                                                          "MotionBegin [ 0 1 2 ]\n Translate 0 0 0\n Translate 1 0 0\n Translate 2 0 0\nMotionEnd\n" + tail)
                    .GetCamera().GetCameraTransform().RenderFromCamera();
                EXPECT_EQ(MotionInterpolation.Screw, ((NKeyAnimatedTransform)screwThree).Interpolation);

                // An unknown mode is an error
                bool failed = false;
                try
                {
                    ParseScene("MotionInterpolation \"spline\"\n" + tail);
                }
                catch (FatalException e)
                {
                    failed = e.Message.Contains("MotionInterpolation");
                }
                EXPECT_TRUE(failed);
            }
            finally
            {
                Options.renderingSpace = saved;
            }
        }
    }
}

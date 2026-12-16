// (not in pbrt-v4) Tests of the frame-free representation of polarised light (s2l2.cs).

using System;
using testing;

namespace pbrt
{
    public static unsafe class S2L2Tests
    {
        private static double NextUniform(Random random)
        {
            return random.NextDouble();
        }

        private static Vector3f RandomDirection(Random random)
        {
            double z = 2 * NextUniform(random) - 1;
            double phi = 2 * Math.PI * NextUniform(random);
            double radius = Math.Sqrt(Math.Max(0.0, 1 - z * z));
            return new Vector3f((Float)(radius * Math.Cos(phi)), (Float)(radius * Math.Sin(phi)), (Float)z);
        }

        // A frame around a direction, turned about it by an angle (x, y, z right handed as the frames of the Stokes vectors are)
        private static PolarisationFrame FrameAt(Vector3f direction, double turn)
        {
            PolarisationFrame frame = default;
            frame.SetFromZX(direction, new Vector3f(0.3f, -0.5f, 0.8f));
            Vector3f x = frame.x * (Float)Math.Cos(turn) + frame.y * (Float)Math.Sin(turn);
            Vector3f y = pbrt.Cross(frame.z, x);
            return new PolarisationFrame(x, y, frame.z);
        }

        private static StokesVector RandomStokes(Random random)
        {
            SampledSpectrum s0 = new SampledSpectrum(0.0f), s1 = new SampledSpectrum(0.0f), s2 = new SampledSpectrum(0.0f), s3 = new SampledSpectrum(0.0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                s0[i] = (Float)(1 + NextUniform(random));
                s1[i] = (Float)(2 * NextUniform(random) - 1);
                s2[i] = (Float)(2 * NextUniform(random) - 1);
                s3[i] = (Float)(2 * NextUniform(random) - 1);
            }
            return new StokesVector(s0, s1, s2, s3);
        }

        private static S2L2 RandomParameters(Random random)
        {
            StokesVector a = RandomStokes(random), b = RandomStokes(random), c = RandomStokes(random), d = RandomStokes(random);
            S2L2 result = default;
            result.r0 = a.s0;
            result.r1 = a.s1; result.r2 = a.s2; result.r3 = a.s3;
            result.r4 = b.s1; result.r5 = b.s2; result.r6 = b.s3;
            result.r7 = c.s1; result.r8 = c.s2; result.r9 = c.s3;
            result.r10 = d.s1; result.r11 = d.s2;
            return result;
        }

        [TEST("S2L2", "RoundTripInAnyFrame")]
        public static void RoundTripInAnyFrame()
        {
            Random random = new Random(11);
            for (int k = 0; k < 2000; ++k)
            {
                Vector3f direction = RandomDirection(random);
                PolarisationFrame frame = FrameAt(direction, 2 * Math.PI * NextUniform(random));
                StokesVector stokes = RandomStokes(random);
                StokesVector back = S2L2.FromStokes(stokes, frame).ToStokes(frame);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    EXPECT_NEAR(stokes.s0[i], back.s0[i], 1e-6);
                    EXPECT_NEAR(stokes.s1[i], back.s1[i], 2e-5);
                    EXPECT_NEAR(stokes.s2[i], back.s2[i], 2e-5);
                    EXPECT_NEAR(stokes.s3[i], back.s3[i], 1e-6);
                }
            }
        }

        // The parameters of the same light do not depend on the frame it is given in
        [TEST("S2L2", "FrameFree")]
        public static void FrameFree()
        {
            Random random = new Random(12);
            for (int k = 0; k < 2000; ++k)
            {
                Vector3f direction = RandomDirection(random);
                PolarisationFrame first = FrameAt(direction, 2 * Math.PI * NextUniform(random));
                PolarisationFrame second = FrameAt(direction, 2 * Math.PI * NextUniform(random));
                StokesVector stokes = RandomStokes(random);
                StokesVector turned = stokes;
                turned.RotateFrame(second, first);
                S2L2 a = S2L2.FromStokes(stokes, first), b = S2L2.FromStokes(turned, second);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    EXPECT_NEAR(0.0, S2L2.Distance(a, b, i), 5e-5);
                }
            }
        }

        // The norm of the Stokes vector is the one of the parameters
        [TEST("S2L2", "NormPreserved")]
        public static void NormPreserved()
        {
            Random random = new Random(13);
            for (int k = 0; k < 1000; ++k)
            {
                Vector3f direction = RandomDirection(random);
                PolarisationFrame frame = FrameAt(direction, 2 * Math.PI * NextUniform(random));
                StokesVector stokes = RandomStokes(random);
                S2L2 parameters = S2L2.FromStokes(stokes, frame);
                S2L2 zero = default;
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    double expected = Math.Sqrt(stokes.s0[i] * stokes.s0[i] + stokes.s1[i] * stokes.s1[i] + stokes.s2[i] * stokes.s2[i] + stokes.s3[i] * stokes.s3[i]);
                    EXPECT_NEAR(expected, S2L2.Distance(parameters, zero, i), 2e-5);
                }
            }
        }

        // The Stokes vector that parameters give, in a frame that is continuous around a pole (the x axis the projection of a fixed axis), is continuous: the
        // frames of the angles theta and phi are not, and with the wrong spin the light would turn twice around the pole
        [TEST("S2L2", "ContinuousAroundThePoles")]
        public static void ContinuousAroundThePoles()
        {
            Random random = new Random(14);
            Vector3f axis = new Vector3f(1, 0, 0);
            for (int k = 0; k < 40; ++k)
            {
                S2L2 parameters = RandomParameters(random);
                foreach (double pole in new double[] { 1.0, -1.0 })
                {
                    for (int step = 0; step < 4; ++step)
                    {
                        double theta = 2e-3 * (step + 1);
                        StokesVector reference = default;
                        for (int a = 0; a < 16; ++a)
                        {
                            double phi = 2 * Math.PI * a / 16;
                            Vector3f direction = new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)),
                                                              (Float)(pole * Math.Cos(theta)));
                            Vector3f x = pbrt.Normalize(axis - direction * pbrt.Dot(axis, direction));
                            PolarisationFrame frame = new PolarisationFrame(x, pbrt.Cross(direction, x), direction);
                            StokesVector stokes = parameters.ToStokes(frame);
                            if (a == 0)
                            {
                                reference = stokes;
                                continue;
                            }
                            for (int i = 0; i < NSpectrumSamples; ++i)
                            {
                                EXPECT_NEAR(reference.s1[i], stokes.s1[i], 0.05);
                                EXPECT_NEAR(reference.s2[i], stokes.s2[i], 0.05);
                            }
                        }
                    }
                }
            }
        }

        // A rotation of all the rays (their directions and frames) leaves the distance as it is
        [TEST("S2L2", "DistanceIsRotationInvariant")]
        public static void DistanceIsRotationInvariant()
        {
            Random random = new Random(15);
            for (int k = 0; k < 500; ++k)
            {
                // (a rotation: the frame around a random direction as its columns)
                PolarisationFrame rotation = FrameAt(RandomDirection(random), 2 * Math.PI * NextUniform(random));
                PolarisationFrame firstFrame = FrameAt(RandomDirection(random), 2 * Math.PI * NextUniform(random));
                PolarisationFrame secondFrame = FrameAt(RandomDirection(random), 2 * Math.PI * NextUniform(random));
                StokesVector first = RandomStokes(random), second = RandomStokes(random);
                double before = S2L2.Distance(S2L2.FromStokes(first, firstFrame), S2L2.FromStokes(second, secondFrame), 0);
                PolarisationFrame turnedFirst = new PolarisationFrame(rotation.ToWorld(firstFrame.x), rotation.ToWorld(firstFrame.y), rotation.ToWorld(firstFrame.z));
                PolarisationFrame turnedSecond = new PolarisationFrame(rotation.ToWorld(secondFrame.x), rotation.ToWorld(secondFrame.y), rotation.ToWorld(secondFrame.z));
                double after = S2L2.Distance(S2L2.FromStokes(first, turnedFirst), S2L2.FromStokes(second, turnedSecond), 0);
                EXPECT_NEAR(before, after, 2e-4);
            }
        }

        // The interpolation of the parameters is the parameters of the interpolated light
        [TEST("S2L2", "InterpolationIsLinear")]
        public static void InterpolationIsLinear()
        {
            Random random = new Random(16);
            for (int k = 0; k < 500; ++k)
            {
                PolarisationFrame frame = FrameAt(RandomDirection(random), 2 * Math.PI * NextUniform(random));
                StokesVector first = RandomStokes(random), second = RandomStokes(random);
                Float t = (Float)NextUniform(random);
                StokesVector mixed = default;
                mixed.s0 = first.s0 * (1 - t) + second.s0 * t;
                mixed.s1 = first.s1 * (1 - t) + second.s1 * t;
                mixed.s2 = first.s2 * (1 - t) + second.s2 * t;
                mixed.s3 = first.s3 * (1 - t) + second.s3 * t;
                S2L2 interpolated = S2L2.Interpolate(S2L2.FromStokes(first, frame), S2L2.FromStokes(second, frame), t);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    EXPECT_NEAR(0.0, S2L2.Distance(interpolated, S2L2.FromStokes(mixed, frame), i), 5e-5);
                }
            }
        }
    }
}

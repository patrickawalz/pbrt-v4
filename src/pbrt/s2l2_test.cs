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

        // The paper's own experiment: a polarised environment map stored on an equirectangular grid and read at other directions. The light is the polarised sky of
        // the model of Hosek and Wilkie with the sun at right angles to the pole of the grid, where the polarisation is strongest and the frames of the angles theta and
        // phi turn once around the pole. Stored as Stokes vectors in those frames and interpolated as they are, the light at the directions between texels is wrong near
        // the pole; stored as parameters of S2L2 it is not. Both are compared to the light of the model at the direction that is read.
        private static PolarisationFrame GridFrame(Vector3f direction)
        {
            PolarisationFrame frame = default;
            frame.SetFromZX(direction, new Vector3f(0, 0, -1));
            return frame;
        }

        private static StokesVector SkyStokes(HosekSkyLight sky, Vector3f travel, SampledWavelengths lambda)
        {
            return PolarisedEmission.AtInfinity(sky, travel, lambda, new SampledSpectrum(1.0f)).RepresentInDirection(travel, new Vector3f(0, 0, -1)).ToStokesVector();
        }

        private static Vector3f GridDirection(double theta, double phi)
        {
            return new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)), (Float)Math.Cos(theta));
        }

        private static StokesVector Mix(StokesVector a, StokesVector b, Float t)
        {
            StokesVector result = default;
            result.s0 = a.s0 * (1 - t) + b.s0 * t;
            result.s1 = a.s1 * (1 - t) + b.s1 * t;
            result.s2 = a.s2 * (1 - t) + b.s2 * t;
            result.s3 = a.s3 * (1 - t) + b.s3 * t;
            return result;
        }

        [TEST("S2L2", "ResamplesThePolarisedSky")]
        public static void ResamplesThePolarisedSky()
        {
            int width = 128, height = 64;
            double[] albedo = new double[HosekSkyModel.Bands];
            // (the zenith 15 degrees above the pole z of the grid, the sun at 19 degrees above the horizon and 90 degrees from that pole)
            Vector3f zenith = Normalize(new Vector3f(0, (Float)Math.Cos(15 * Math.PI / 180), (Float)Math.Sin(15 * Math.PI / 180)));
            Vector3f toSun = Normalize(new Vector3f(0.94f, 0.342f, 0));
            HosekSkyLight sky = new HosekSkyLight(zenith, toSun, 3, albedo, 1, false, false, false, true);
            sky.Preprocess(new Bounds3f(new Point3f(-1, -1, -1), new Point3f(1, 1, 1)));
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.4f);

            StokesVector[,] stored = new StokesVector[width, height];
            S2L2[,] parameters = new S2L2[width, height];
            for (int j = 0; j < height; ++j)
            {
                for (int i = 0; i < width; ++i)
                {
                    Vector3f travel = GridDirection((j + 0.5) * Math.PI / height, (i + 0.5) * 2 * Math.PI / width);
                    stored[i, j] = SkyStokes(sky, travel, lambda);
                    parameters[i, j] = S2L2.FromStokes(stored[i, j], GridFrame(travel));
                }
            }

            // The bands of the angle from the pole whose sky is above the horizon (travel along -z is light from +z)
            double[] bandEdges = { 0, 10, 30, 60, 91 };
            double[] naiveSum = new double[4], s2l2Sum = new double[4], naiveWorst = new double[4], s2l2Worst = new double[4];
            int[] count = new int[4];
            Random random = new Random(21);
            for (int k = 0; k < 40000; ++k)
            {
                double theta = Math.Acos(1 - 2 * NextUniform(random));
                double phi = 2 * Math.PI * NextUniform(random);
                Vector3f travel = GridDirection(theta, phi);
                // (only light from above the horizon by a few degrees, where the model has polarisation to resample, and from the side of the pole z: travel toward -z)
                Vector3f toSky = -travel;
                if (Dot(toSky, zenith) < 0.1f || toSky.z < 0)
                {
                    continue;
                }
                double fromPole = Math.Acos(Math.Min(1.0, (double)toSky.z)) * 180 / Math.PI;
                int band = 0;
                while (band < 3 && fromPole >= bandEdges[band + 1])
                {
                    ++band;
                }

                // Bilinear: texel centres, wrapped around phi and clamped at the poles
                double u = phi / (2 * Math.PI) * width - 0.5, v = theta / Math.PI * height - 0.5;
                int i0 = (int)Math.Floor(u), j0 = (int)Math.Floor(v);
                Float tu = (Float)(u - i0), tv = (Float)(v - j0);
                int i1 = ((i0 + 1) % width + width) % width;
                i0 = (i0 % width + width) % width;
                int j1 = Math.Min(Math.Max(j0 + 1, 0), height - 1);
                j0 = Math.Min(Math.Max(j0, 0), height - 1);
                StokesVector naive = Mix(Mix(stored[i0, j0], stored[i1, j0], tu), Mix(stored[i0, j1], stored[i1, j1], tu), tv);
                S2L2 mixed = S2L2.Interpolate(S2L2.Interpolate(parameters[i0, j0], parameters[i1, j0], tu), S2L2.Interpolate(parameters[i0, j1], parameters[i1, j1], tu), tv);
                StokesVector frameFree = mixed.ToStokes(GridFrame(travel));

                StokesVector truth = SkyStokes(sky, travel, lambda);
                double naiveError = Math.Sqrt(Square(naive.s1[0] - truth.s1[0]) + Square(naive.s2[0] - truth.s2[0]) + Square(naive.s3[0] - truth.s3[0]));
                double s2l2Error = Math.Sqrt(Square(frameFree.s1[0] - truth.s1[0]) + Square(frameFree.s2[0] - truth.s2[0]) + Square(frameFree.s3[0] - truth.s3[0]));
                naiveSum[band] += naiveError;
                s2l2Sum[band] += s2l2Error;
                naiveWorst[band] = Math.Max(naiveWorst[band], naiveError);
                s2l2Worst[band] = Math.Max(s2l2Worst[band], s2l2Error);
                ++count[band];
            }
            for (int band = 0; band < 4; ++band)
            {
                Console.WriteLine("from the pole " + bandEdges[band] + " .. " + bandEdges[band + 1] + " degrees, " + count[band] + " reads: error of the Stokes vector, mean and worst: Stokes " +
                                  (naiveSum[band] / Math.Max(1, count[band])).ToString("F4") + " " + naiveWorst[band].ToString("F4") + ", S2L2 " +
                                  (s2l2Sum[band] / Math.Max(1, count[band])).ToString("F4") + " " + s2l2Worst[band].ToString("F4"));
                EXPECT_GT(count[band], 100);
            }
            // (near the pole the Stokes vectors turn by twice the angle around it: their interpolation is far off, the one of the parameters is not)
            EXPECT_GT(naiveSum[0] / count[0], 5 * s2l2Sum[0] / count[0]);
            EXPECT_LT(s2l2Sum[0] / count[0], 0.02);
            // (away from the pole both are as good as the grid allows, and the parameters are no worse)
            EXPECT_LT(s2l2Sum[3] / count[3], 1.5 * naiveSum[3] / count[3] + 0.005);
        }

        private static double Square(double value)
        {
            return value * value;
        }
    }
}

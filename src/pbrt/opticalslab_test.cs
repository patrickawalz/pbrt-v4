// (not in pbrt-v4) Tests of the optical slab (opticalslab.cs): the Jones matrix against the integration of its generator, the dispersion of
// quartz, the rotation of the plane of polarisation (its sense, for either side and either direction of the path), the dichroism along the
// axis, the circular dichroism, and the energy of the clear slab.

using System;
using System.Numerics;
using testing;
using static pbrt.pbrt;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    public static unsafe class OpticalSlabTests
    {
        // The generator integrated by Runge and Kutta against the closed form
        [TEST("OpticalSlab", "JonesIsTheExponentialOfTheGenerator")]
        public static void JonesIsTheExponentialOfTheGenerator()
        {
            RNG rng = new RNG(3);
            for (int trial = 0; trial < 20; ++trial)
            {
                double a1 = rng.Uniform<double>() * 0.8, a2 = rng.Uniform<double>() * 0.8, rho = (rng.Uniform<double>() - 0.5) * 2, dc = (rng.Uniform<double>() - 0.5) * 1.5, d = 0.2 + 2 * rng.Uniform<double>();
                Complex j00, j01, j10, j11;
                SlabJones.Exponential(a1, a2, rho, dc, d, out j00, out j01, out j10, out j11);
                Complex g12 = new Complex(rho, dc * 0.25), g21 = -g12;
                Complex g11 = -0.5 * a1, g22 = -0.5 * a2;
                Complex[] y = { 1, 0, 0, 1 };
                int steps = 2000;
                double h = d / steps;
                Func<Complex[], Complex[]> derivative = (Complex[] v) => new Complex[] { g11 * v[0] + g12 * v[2], g11 * v[1] + g12 * v[3], g21 * v[0] + g22 * v[2], g21 * v[1] + g22 * v[3] };
                for (int i = 0; i < steps; ++i)
                {
                    Complex[] k1 = derivative(y);
                    Complex[] k2 = derivative(Add(y, k1, h / 2));
                    Complex[] k3 = derivative(Add(y, k2, h / 2));
                    Complex[] k4 = derivative(Add(y, k3, h));
                    for (int c = 0; c < 4; ++c)
                    {
                        y[c] += h / 6 * (k1[c] + 2 * k2[c] + 2 * k3[c] + k4[c]);
                    }
                }
                double worst = Math.Max(Math.Max((y[0] - j00).Magnitude, (y[1] - j01).Magnitude), Math.Max((y[2] - j10).Magnitude, (y[3] - j11).Magnitude));
                EXPECT_LT(worst, 1e-9);
            }
        }

        private static Complex[] Add(Complex[] y, Complex[] k, double h)
        {
            Complex[] r = new Complex[4];
            for (int c = 0; c < 4; ++c)
            {
                r[c] = y[c] + h * k[c];
            }
            return r;
        }

        // Quartz: 21.72, 48.9, 41.5, 25.5, 16.5 degrees per mm at 589.3, 404.7, 435.8, 546.1, 670.8 nm
        [TEST("OpticalSlab", "QuartzDispersion")]
        public static void QuartzDispersion()
        {
            double[] wavelengths = { 404.7, 435.8, 546.1, 589.3, 670.8 };
            double[] expected = { 48.9, 41.5, 25.5, 21.72, 16.5 };
            for (int i = 0; i < wavelengths.Length; ++i)
            {
                double rho = OpticalSlabMaterial.RotationDegrees(21.72, 132, wavelengths[i]);
                Console.WriteLine($"quartz {wavelengths[i]} nm: {rho:F2} deg/mm against {expected[i]}");
                EXPECT_NEAR(expected[i], rho, 0.006 * expected[i] + 0.05);
            }
        }

        private static SampledSpectrum S(float v) { return new SampledSpectrum(v); }

        private static OpticalSlabBxDF Slab(float thickness, float rotationDegrees, float a1, float a2, float dichroism, float axisDegrees)
        {
            return new OpticalSlabBxDF(1.55f, thickness, S(rotationDegrees * (float)Math.PI / 180), S(a1), S(a2), S(dichroism), axisDegrees * (float)Math.PI / 180);
        }

        // The light that goes through the slab: the Stokes vector that leaves (in the frame of its direction and the reference), for the one
        // that arrives in a polarisation of the Stokes vector in the frame of the same direction and reference
        private static StokesVector Through(OpticalSlabBxDF slab, Vector3f wo, TransportMode mode, StokesVector input, Vector3f reference, out Vector3f travel)
        {
            BSDF bsdf = new BSDF(new Normal3f(0, 0, 1), new Vector3f(1, 0, 0), slab);
            Attenuation A;
            bool polarised;
            pstd.optional<BSDFSample> bs = bsdf.Sample_f(wo, 0.9999f, new Point2f(0.5f, 0.5f), mode, BxDFReflTransFlags.Transmission, out polarised, out A);
            EXPECT_TRUE((bool)bs && polarised);
            // (the light travels from wi to wo for the radiance, from wo to wi for the importance)
            travel = mode == TransportMode.Radiance ? wo : -wo;
            PolarisedLightSystem.Light light = new PolarisedLightSystem.Light(input).InDirection(travel, reference);
            PolarisedLightSystem.Light result = A * light;
            // (the matrix has a first element of 1: the value of the sample carries the rest)
            StokesVector stokes = result.RepresentInDirection(travel, reference).ToStokesVector();
            return stokes * S(bs.value().f[0] * std.abs(wo.z));
        }

        private static StokesVector Stokes(double s0, double s1, double s2, double s3)
        {
            return new StokesVector(S((float)s0), S((float)s1), S((float)s2), S((float)s3));
        }

        // Dextrorotatory: the plane of polarisation turns clockwise as seen facing the source, which is the angle -theta from the first
        // axis of the frame (x) to the second (y) with the direction of the path as z. Light polarised along x leaves with
        // (cos 2 theta, -sin 2 theta); for either azimuth of the path, the side of the slab, and either way of tracing the light
        [TEST("OpticalSlab", "RotationTurnsThePlane")]
        public static void RotationTurnsThePlane()
        {
            float degrees = 30;
            OpticalSlabBxDF slab = Slab(2, degrees / 2, 0, 0, 0, 17);
            double theta = degrees * Math.PI / 180;
            Vector3f up = new Vector3f(0.2f, 0.9f, 0.1f);
            foreach (float phi in new float[] { 0.3f, 1.7f, 3.0f, 4.4f })
            {
                foreach (int mirrored in new int[] { 0, 1 })
                {
                    foreach (TransportMode mode in new TransportMode[] { TransportMode.Radiance, TransportMode.Importance })
                    {
                        Vector3f wo = CombineTests.Direction(0.9995f, phi);
                        if (mirrored == 1)
                        {
                            wo = new Vector3f(wo.x, wo.y, -wo.z);
                        }
                        Vector3f travel;
                        StokesVector output = Through(slab, wo, mode, Stokes(1, 1, 0, 0), up, out travel);
                        double i = output.s0[0];
                        Console.WriteLine($"rotation phi {phi} side {mirrored} {mode}: Q {output.s1[0] / i:F4} U {output.s2[0] / i:F4} V {output.s3[0] / i:F4} (expected {Math.Cos(2 * theta):F4} {-Math.Sin(2 * theta):F4} 0)");
                        EXPECT_NEAR(Math.Cos(2 * theta), output.s1[0] / i, 4e-3);
                        EXPECT_NEAR(-Math.Sin(2 * theta), output.s2[0] / i, 4e-3);
                        EXPECT_NEAR(0, output.s3[0] / i, 4e-3);
                    }
                }
            }
        }

        // Light polarised along the first axis loses exp(-a1 d), along the second exp(-a2 d), whatever the azimuth of the path (the
        // axis is in the slab, not in the frame of the light); unpolarised light keeps the mean
        [TEST("OpticalSlab", "DichroismFollowsTheAxis")]
        public static void DichroismFollowsTheAxis()
        {
            float axisDegrees = 40;
            OpticalSlabBxDF slab = Slab(2, 0, 0.5f, 0.1f, 0, axisDegrees);
            double faces = 0;
            Vector3f up = new Vector3f(0.3f, 0.8f, 0.2f);
            foreach (float phi in new float[] { 0.2f, 2.0f, 3.9f })
            {
                Vector3f wo = CombineTests.Direction(0.9998f, phi);
                PolarisationFrame frame = default;
                frame.SetFromZX(wo, up);
                Vector3f axis1 = new Vector3f((float)Math.Cos(axisDegrees * Math.PI / 180), (float)Math.Sin(axisDegrees * Math.PI / 180), 0);
                double psi = Math.Atan2(Dot(axis1, frame.y), Dot(axis1, frame.x));
                Vector3f travel;
                double along = Through(slab, wo, TransportMode.Radiance, Stokes(1, Math.Cos(2 * psi), Math.Sin(2 * psi), 0), up, out travel).s0[0];
                double across = Through(slab, wo, TransportMode.Radiance, Stokes(1, -Math.Cos(2 * psi), -Math.Sin(2 * psi), 0), up, out travel).s0[0];
                double unpolarised = Through(slab, wo, TransportMode.Radiance, Stokes(1, 0, 0, 0), up, out travel).s0[0];
                Float Fs, Fp, Ds, Dp;
                FrDielectricPolarised(0.9998f, 1.55f, out Fs, out Fp, out Ds, out Dp);
                faces = (1 - Fs) * (1 - Fs);
                Console.WriteLine($"dichroism phi {phi}: along {along / faces:F4} (expected {Math.Exp(-1):F4}), across {across / faces:F4} ({Math.Exp(-0.2):F4}), unpolarised {unpolarised / faces:F4} ({0.5 * (Math.Exp(-1) + Math.Exp(-0.2)):F4})");
                EXPECT_NEAR(Math.Exp(-1.0), along / faces, 3e-3);
                EXPECT_NEAR(Math.Exp(-0.2), across / faces, 3e-3);
                EXPECT_NEAR(0.5 * (Math.Exp(-1.0) + Math.Exp(-0.2)), unpolarised / faces, 3e-3);
            }
        }

        // Circular dichroism alpha_left - alpha_right = dc: left light (V = +1) keeps exp(-dc d / 2), right light exp(+dc d / 2)
        [TEST("OpticalSlab", "CircularDichroism")]
        public static void CircularDichroism()
        {
            OpticalSlabBxDF slab = Slab(2, 0, 0, 0, 0.3f, 0);
            Vector3f up = new Vector3f(0, 1, 0), wo = CombineTests.Direction(0.9998f, 1.1f);
            Float Fs, Fp, Ds, Dp;
            FrDielectricPolarised(0.9998f, 1.55f, out Fs, out Fp, out Ds, out Dp);
            double faces = (1 - Fs) * (1 - Fs);
            Vector3f travel;
            StokesVector left = Through(slab, wo, TransportMode.Radiance, Stokes(1, 0, 0, 1), up, out travel);
            StokesVector right = Through(slab, wo, TransportMode.Radiance, Stokes(1, 0, 0, -1), up, out travel);
            Console.WriteLine($"circular dichroism: left {left.s0[0] / faces:F4} (expected {Math.Exp(-0.3):F4}) V {left.s3[0] / left.s0[0]:F4}, right {right.s0[0] / faces:F4} ({Math.Exp(0.3):F4})");
            // (the reflections between the faces add 0.2 percent)
            EXPECT_NEAR(Math.Exp(-0.3), left.s0[0] / faces, 8e-3);
            EXPECT_NEAR(Math.Exp(0.3), right.s0[0] / faces, 8e-3);
            EXPECT_NEAR(1, left.s3[0] / left.s0[0], 3e-3);
            EXPECT_NEAR(-1, right.s3[0] / right.s0[0], 3e-3);
        }

        // The scalar value of a render without polarisation is the first element of the matrix, and the clear slab keeps the energy
        [TEST("OpticalSlab", "ClearSlabKeepsTheEnergy")]
        public static void ClearSlabKeepsTheEnergy()
        {
            OpticalSlabBxDF slab = Slab(3, 40, 0, 0, 0, 0);
            foreach (float cosine in new float[] { 1f, 0.8f, 0.5f, 0.2f })
            {
                Vector3f wo = CombineTests.Direction(cosine == 1f ? 0.99999f : cosine, 0.7f);
                pstd.optional<BSDFSample> r = slab.Sample_f(wo, 0.0001f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                pstd.optional<BSDFSample> t = slab.Sample_f(wo, 0.9999f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                double total = r.value().f[0] * std.abs(wo.z) + t.value().f[0] * std.abs(wo.z);
                Console.WriteLine($"clear slab cosine {cosine}: reflected {r.value().f[0] * std.abs(wo.z):F4} transmitted {t.value().f[0] * std.abs(wo.z):F4} total {total:F4}");
                EXPECT_NEAR(1.0, total, 3e-3);
            }
        }

        // Slabs one behind the other (a polariser, a plate, an analyser) on the path of one ray: the light goes through all of them, and the plate that does not
        // rotate or absorb does not change the crossing of the polarisers
        [TEST("OpticalSlab", "SlabsInRowKeepTheFrames")]
        public static void SlabsInRowKeepTheFrames()
        {
            OpticalSlabBxDF polariser = Slab(0.1f, 0, 60, 0, 0, 0), analyser = Slab(0.1f, 0, 60, 0, 0, 90);
            foreach (float phi in new float[] { 0.3f, 2.2f })
            {
                foreach (float cosine in new float[] { 0.99999f, 0.9995f, 0.98f })
                {
                    Vector3f wo = CombineTests.Direction(cosine, phi);
                    foreach (float rotation in new float[] { 0f, 20f })
                    {
                        OpticalSlabBxDF plate = Slab(1, rotation, 0, 0, 0, 0);
                        PolarisedLightSystem.Light light = new PolarisedLightSystem.Light(Stokes(1, 0, 0, 0)).InDirection(wo, new Vector3f(0.2f, 0.9f, 0.1f));
                        double scalar = 1;
                        foreach (OpticalSlabBxDF slab in new OpticalSlabBxDF[] { analyser, plate, polariser })
                        {
                            BSDF bsdf = new BSDF(new Normal3f(0, 0, 1), new Vector3f(1, 0, 0), slab);
                            Attenuation A;
                            bool polarised;
                            pstd.optional<BSDFSample> bs = bsdf.Sample_f(wo, 0.9999f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.Transmission, out polarised, out A);
                            EXPECT_TRUE((bool)bs);
                            scalar *= bs.value().f[0] * std.abs(wo.z) / (float)std.abs(bs.value().wi.z);
                            light = A * light;
                        }
                        double leak = light.ToStokesVector().s0[0] * scalar;
                        double expected = Math.Pow(Math.Sin(rotation * Math.PI / 180), 2) * 0.5 * 0.9111 * 0.9111 * 0.9111;
                        Console.WriteLine($"row phi {phi} cos {cosine} rotation {rotation}: {leak:E4} (expected about {expected:E4})");
                    }
                }
            }
        }
    }
}
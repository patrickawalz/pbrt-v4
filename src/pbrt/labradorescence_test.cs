// (not in pbrt-v4) Tests of the labradorescence material (labradorescence.cs).

using System;
using testing;

namespace pbrt
{
    public static unsafe class LabradorescenceTests
    {
        // The intensity of the sum of the reflections of equation 3, with the random thicknesses of equation 6 (Gaussian, standard
        // deviation sigma), over 2 N r^2: the quantity that equation 9 is the closed form of
        static double MonteCarlo(double lambda, double na, double nb, double da, double db, double sigmaA, double sigmaB, int pairs, int trials, Random random)
        {
            double pa = 2 * Math.PI / lambda * 2 * na, pb = 2 * Math.PI / lambda * 2 * nb;
            double total = 0;
            for (int trial = 0; trial < trials; ++trial)
            {
                double real = 0, imaginary = 0, phase = 0;
                for (int plane = 0; plane < 2 * pairs; ++plane)
                {
                    double sign = plane % 2 == 0 ? 1 : -1;
                    real += sign * Math.Cos(phase);
                    imaginary += sign * Math.Sin(phase);
                    double thickness = plane % 2 == 0 ? da + Gaussian(random) * sigmaA : db + Gaussian(random) * sigmaB;
                    phase += (plane % 2 == 0 ? pa : pb) * thickness;
                }
                total += real * real + imaginary * imaginary;
            }
            return total / trials / (2 * pairs);
        }

        static double Gaussian(Random random)
        {
            double a = 1 - random.NextDouble(), b = random.NextDouble();
            return Math.Sqrt(-2 * Math.Log(a)) * Math.Cos(2 * Math.PI * b);
        }

        // The closed form against the exact expectation of equation 3 (equation 7 for every interface, no sampling noise), for the
        // parameter sets of the paper's figure 6, over the visible spectrum and at two angles
        [TEST("Labradorescence", "EquationAgainstExactSum")]
        public static void EquationAgainstExactSum()
        {
            double[][] sets = new double[][] { new double[] { 72, 67, 16, 16 }, new double[] { 90, 60, 20, 16 }, new double[] { 152, 60, 20, 16 }, new double[] { 70, 60, 60, 50 } };
            int interfaces = 6000;
            double worstDerived = 0, worstPrinted = 0;
            foreach (double[] set in sets)
            {
                foreach (double cosine in new double[] { 1.0, 0.8 })
                {
                    for (double lambda = 400; lambda <= 700; lambda += 20)
                    {
                        double r2;
                        double derived = LabradorescenceModel.Intensity(lambda, cosine, 1.56, 1.53, 1.58, set[0], set[1], set[2], set[3], false, out r2);
                        double printed = LabradorescenceModel.Intensity(lambda, cosine, 1.56, 1.53, 1.58, set[0], set[1], set[2], set[3], true, out r2);
                        double sine2 = (1 - cosine * cosine) * 1.56 * 1.56;
                        double ca = Math.Sqrt(1.53 * 1.53 - sine2), cb = Math.Sqrt(1.58 * 1.58 - sine2);
                        double pa = 2 * Math.PI / lambda * 2 * ca, pb = 2 * Math.PI / lambda * 2 * cb;
                        System.Numerics.Complex ua = System.Numerics.Complex.Exp(new System.Numerics.Complex(-0.5 * pa * set[2] * pa * set[2], pa * set[0]));
                        System.Numerics.Complex ub = System.Numerics.Complex.Exp(new System.Numerics.Complex(-0.5 * pb * set[3] * pb * set[3], pb * set[1]));
                        System.Numerics.Complex running = System.Numerics.Complex.Zero;
                        double total = 0;
                        for (int k = 1; k < interfaces; ++k)
                        {
                            System.Numerics.Complex step = (k % 2 == 1) ? ua : ub;
                            double previousSign = ((k - 1) % 2 == 0) ? 1.0 : -1.0;
                            running = step * (running + previousSign);
                            total += ((k % 2 == 0) ? 1.0 : -1.0) * running.Real;
                        }
                        double exact = (interfaces + 2 * total) / interfaces;
                        double scale = Math.Max(exact, 0.2);
                        worstDerived = Math.Max(worstDerived, Math.Abs(derived - exact) / scale);
                        worstPrinted = Math.Max(worstPrinted, Math.Abs(printed - exact) / scale);
                    }
                }
            }
            Console.Error.WriteLine("MEASURE labradorescence worst relative difference to the exact sum: closed form " + worstDerived + ", equation 9 as printed " + worstPrinted);
            EXPECT_LT(worstDerived, 0.01, "the closed form is the expectation of equation 3");
            EXPECT_GT(worstPrinted, 0.2, "equation 9 as printed is not");
        }

        // Equation 9 against the sum that it comes from, at normal incidence (p = 2 pi / lambda 2 n)
        [TEST("Labradorescence", "EquationAgainstSum")]
        public static void EquationAgainstSum()
        {
            Random random = new Random(7);
            double[][] cases = new double[][]
            {
                new double[] { 550, 70, 60, 8, 6 }, new double[] { 550, 72, 67, 16, 16 }, new double[] { 550, 100, 80, 25, 20 },
                new double[] { 550, 60, 60, 10, 10 }, new double[] { 450, 72, 67, 16, 16 }, new double[] { 650, 90, 85, 30, 12 }
            };
            double worstDerived = 0, worstPrinted = 0;
            foreach (double[] c in cases)
            {
                double sum = MonteCarlo(c[0], 1.53, 1.58, c[1], c[2], c[3], c[4], 400, 1500, random);
                // At normal incidence the host does not matter: the angle that the layers see is 0
                double derived = LabradorescenceModel.Intensity(c[0], 1, 1.56, 1.53, 1.58, c[1], c[2], c[3], c[4], false, out double r2);
                double printed = LabradorescenceModel.Intensity(c[0], 1, 1.56, 1.53, 1.58, c[1], c[2], c[3], c[4], true, out double _);
                // (the sum has the 1/N edge terms of a finite stack that the closed form leaves out, and the noise of the trials)
                double derivedError = Math.Abs(derived - sum) / Math.Max(sum, 0.05);
                double printedError = Math.Abs(printed - sum) / Math.Max(sum, 0.05);
                Console.Error.WriteLine("MEASURE labradorescence lambda " + c[0] + " da " + c[1] + " db " + c[2] + " sum " + sum + " derived " + derived + " printed " + printed);
                worstDerived = Math.Max(worstDerived, derivedError);
                worstPrinted = Math.Max(worstPrinted, printedError);
            }
            Console.Error.WriteLine("MEASURE labradorescence worst relative difference to the sum: derived " + worstDerived + ", printed " + worstPrinted);
            EXPECT_LT(worstDerived, 0.1, "the closed form follows the sum of equations 3 to 8");
            EXPECT_GT(worstPrinted, 0.3, "equation 9 as printed does not");
        }

        // Bragg's law (equation 1): the peak is at 2 (na da + nb db) / m at normal incidence, goes to longer wavelengths with the
        // thickness, and the variance makes the colour fade (figure 4 and 8 of the paper)
        [TEST("Labradorescence", "PeakFollowsBraggsLaw")]
        public static void PeakFollowsBraggsLaw()
        {
            double na = 1.53, nb = 1.58;
            double previous = 0;
            foreach (double scale in new double[] { 0.8, 1.0, 1.2, 1.4 })
            {
                double da = 140 * scale, db = 130 * scale;
                double bestLambda = 0, best = 0;
                for (double lambda = 380; lambda <= 800; lambda += 0.5)
                {
                    double R = LabradorescenceModel.Reflectance(lambda, 1, 1.56, na, nb, da, db, 4, 4, 30, false);
                    if (R > best)
                    {
                        best = R;
                        bestLambda = lambda;
                    }
                }
                double expected = 2 * (na * da + nb * db);
                // (the peak is at one of the orders m of 2 (na da + nb db) / m that is in the visible range)
                double nearest = double.MaxValue;
                for (int order = 1; order <= 3; ++order)
                {
                    double candidate = expected / order;
                    if (Math.Abs(candidate - bestLambda) < Math.Abs(nearest - bestLambda))
                    {
                        nearest = candidate;
                    }
                }
                Console.Error.WriteLine("MEASURE labradorescence thickness scale " + scale + " peak at " + bestLambda + " nm, Bragg " + nearest + " nm, R " + best);
                EXPECT_LT(Math.Abs(bestLambda - nearest) / nearest, 0.03, "the peak is at the wavelength of Bragg's law");
                previous = bestLambda;
            }
            // The peak moves to longer wavelengths with the thickness of one kind of lamella, at one order
            double peakThin = Peak(70, 60, 8, 8), peakThick = Peak(80, 60, 8, 8);
            EXPECT_GT(peakThick, peakThin, "thicker lamellae: longer wavelengths");
            // The variance lowers and widens the peak
            double sharp = LabradorescenceModel.Reflectance(peakThin, 1, 1.56, na, nb, 70, 60, 4, 4, 30, false);
            double fuzzy = LabradorescenceModel.Reflectance(peakThin, 1, 1.56, na, nb, 70, 60, 40, 40, 30, false);
            EXPECT_GT(sharp, 2 * fuzzy, "a variance of the thickness fades the colour");
            // Oblique light: shorter wavelengths (the colour shifts to blue away from the normal)
            double normalPeak = Peak(100, 90, 8, 8), obliquePeak = PeakAt(100, 90, 8, 8, 0.7);
            EXPECT_LT(obliquePeak, normalPeak, "away from the normal the peak is at shorter wavelengths");
        }

        static double Peak(double da, double db, double sa, double sb)
        {
            return PeakAt(da, db, sa, sb, 1);
        }

        static double PeakAt(double da, double db, double sa, double sb, double cosine)
        {
            double bestLambda = 0, best = -1;
            for (double lambda = 380; lambda <= 800; lambda += 0.5)
            {
                double R = LabradorescenceModel.Reflectance(lambda, cosine, 1.56, 1.53, 1.58, da, db, sa, sb, 30, false);
                if (R > best)
                {
                    best = R;
                    bestLambda = lambda;
                }
            }
            return bestLambda;
        }

        static LamellaBottomBxDF Bottom(Float alpha, Vector3f normal, Float body, bool sggx = false)
        {
            LamellaParameters parameters = new LamellaParameters();
            parameters.hostEta = 1.56;
            parameters.na = 1.53;
            parameters.nb = 1.58;
            parameters.da = 72;
            parameters.db = 67;
            parameters.sigmaA = 16;
            parameters.sigmaB = 16;
            parameters.lamellae = 300;
            SampledSpectrum wavelengths = new SampledSpectrum(0f);
            wavelengths[0] = 450; wavelengths[1] = 500; wavelengths[2] = 560; wavelengths[3] = 620;
            return new LamellaBottomBxDF(new TrowbridgeReitzDistribution(alpha, alpha), wavelengths, parameters, normal, new SampledSpectrum(body), sggx, alpha);
        }

        // The coloured reflection and the body: reciprocal, never more than it gets, and sampling, f and the density agree, with
        // the lamellae parallel to the surface and tilted
        [TEST("Labradorescence", "BottomBxDF")]
        public static void BottomBxDFChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            Vector3f[] normals = new Vector3f[] { new Vector3f(0, 0, 1), Normalize(new Vector3f(0.4f, 0.2f, 1)), Normalize(new Vector3f(-0.5f, 0.1f, 0.6f)) };
            Float[] alphas = new Float[] { 0.1f, 0.3f };
            foreach (Vector3f normal in normals)
            {
                foreach (Float alpha in alphas)
                {
                    string name = "LamellaBottom alpha " + alpha + " normal " + normal.x + " " + normal.y + " " + normal.z;
                    BxDFCheckResult result = BxDFCheck.Run(Bottom(alpha, normal, 0.1f), name, options);
                    // (a tilted plane sends some of the light below the surface, where it is lost: the density is below 1)
                    BxDFCheck.Expect(result, name, 2e-3, 1.005, 5, normal.z > 0.99f ? 0.9f : 0.1f);
                }
            }
        }

        // The same with the lamellae as SGGX plates (the single scattering of their half-space)
        [TEST("Labradorescence", "BottomSggx")]
        public static void BottomSggxChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            Vector3f[] normals = new Vector3f[] { new Vector3f(0, 0, 1), Normalize(new Vector3f(0.4f, 0.2f, 1)), Normalize(new Vector3f(-0.5f, 0.1f, 0.6f)) };
            foreach (Vector3f normal in normals)
            {
                foreach (Float alpha in new Float[] { 0.1f, 0.3f })
                {
                    string name = "LamellaBottom SGGX alpha " + alpha + " normal " + normal.x + " " + normal.y + " " + normal.z;
                    BxDFCheckResult result = BxDFCheck.Run(Bottom(alpha, normal, 0.1f, true), name, options);
                    BxDFCheck.Expect(result, name, 2e-3, 1.005, 5, normal.z > 0.99f ? 0.5f : 0.05f);
                }
            }
        }

        // The whole thing under the surface of the stone: the layered walk of a smooth and a rough surface over the lamellae
        [TEST("Labradorescence", "Stack")]
        public static void StackChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.repeats = 4;
            options.samples = 40000;
            options.pairs = 600;
            foreach (Float surface in new Float[] { 0f, 0.15f })
            {
                StackBxDF stack = new StackBxDF(new DielectricBxDF(1.56f, new TrowbridgeReitzDistribution(surface, surface)), Bottom(0.15f, new Vector3f(0, 0, 1), 0.1f),
                                                1e-4f, new SampledSpectrum(0f), 0, 10, 1, true);
                string name = "Labradorescence stack surface alpha " + surface;
                BxDFCheckResult result = BxDFCheck.Run(stack, name, options);
                EXPECT_EQ(0, result.invalid, name + ": negative or non finite values");
                EXPECT_LT(result.albedoMax, 1.02, name + ": albedo above one");
                // The coated diffuse of pbrt, the same walk over a lobe of known behaviour: what the estimate's own non-reciprocity is
                StackBxDF coated = new StackBxDF(new DielectricBxDF(1.56f, new TrowbridgeReitzDistribution(surface, surface)), new DiffuseBxDF(new SampledSpectrum(0.3f)),
                                                 1, new SampledSpectrum(0f), 0, 10, 1, true);
                BxDFCheck.Run(coated, "Coated diffuse for comparison, surface alpha " + surface, options);
            }
        }

        // The polarised evaluation: the matrix is there, finite, and the coloured reflection is not polarised (the first element
        // of its matrix is all there is of it) while the surface keeps the matrix of its Fresnel reflection
        [TEST("Labradorescence", "Polarised")]
        public static void PolarisedMatrices()
        {
            StackBxDF stack = new StackBxDF(new DielectricBxDF(1.56f, new TrowbridgeReitzDistribution(0.05f, 0.05f)), Bottom(0.15f, new Vector3f(0, 0, 1), 0.1f),
                                            1e-4f, new SampledSpectrum(0f), 0, 10, 1, true);
            BSDF bsdf = new BSDF(new Normal3f(0, 0, 1), new Normal3f(0, 0, 1), new Vector3f(1, 0, 0), stack);
            Vector3f wo = Normalize(new Vector3f(0.3f, 0.1f, 0.9f)), wi = Normalize(new Vector3f(-0.3f, -0.1f, 0.9f));
            int found = 0;
            for (int i = 0; i < 200; ++i)
            {
                SampledSpectrum value = bsdf.f(wo, wi, TransportMode.Radiance, out bool polarised, out PolarisedLightSystem.Attenuation matrix);
                EXPECT_FALSE(value.HasNaNs(), "f is a number");
                if (polarised)
                {
                    ++found;
                    EXPECT_FALSE(matrix.GetMuellerMatrix().Get(0, 0).HasNaNs(), "the matrix is a number");
                }
            }
            EXPECT_GT(found, 0, "the stack gives a Mueller matrix");
        }

        // The table of zones
        [TEST("Labradorescence", "ZoneMap")]
        public static void ZoneMap()
        {
            FloatTexture constant = new FloatConstantTexture(0f);
            FloatZoneMapTexture smooth = new FloatZoneMapTexture(constant, new Float[] { 0.5f, 0.7f, 0.8f, 0.9f }, new Float[] { 70, 72, 80, 90 }, false);
            EXPECT_EQ(70f, smooth.Map(0.1f));
            EXPECT_EQ(70f, smooth.Map(0.5f));
            EXPECT_LT(Math.Abs(smooth.Map(0.6f) - 71), 1e-4);
            EXPECT_LT(Math.Abs(smooth.Map(0.75f) - 76), 1e-4);
            EXPECT_EQ(90f, smooth.Map(0.95f));
            FloatZoneMapTexture sharp = new FloatZoneMapTexture(constant, new Float[] { 0.5f, 0.7f, 0.8f, 0.9f }, new Float[] { 70, 72, 80, 90 }, true);
            EXPECT_EQ(70f, sharp.Map(0.69f));
            EXPECT_EQ(72f, sharp.Map(0.7f));
            EXPECT_EQ(72f, sharp.Map(0.79f));
            EXPECT_EQ(80f, sharp.Map(0.85f));
            EXPECT_EQ(70f, smooth.MinValue());
            EXPECT_EQ(90f, smooth.MaxValue());
        }
    }
}

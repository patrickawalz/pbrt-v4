// (not in pbrt-v4) Tests of ugp_scene.cs, ugp_material.cs and ugp_io.cs: the integral of the density along a ray against quadrature and its inverse,
// the probabilities of the free flight, the sweep over overlapping Gaussians, the transmittance with Russian roulette, the kd-tree against brute
// force, the SGGX distribution, the stochastic scattering, and the round trips of the scene files.

using System;
using System.Collections.Generic;
using System.IO;
using testing;

namespace pbrt
{
    public static unsafe class UgpTests
    {
        private static UgpGaussian RandomGaussian(UgpRandom rng, UgpAlpha alpha)
        {
            UgpVector mu = new UgpVector(rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5);
            UgpVector scale = new UgpVector(0.02 + 0.2 * rng.Next(), 0.02 + 0.2 * rng.Next(), 0.02 + 0.2 * rng.Next());
            UgpQuaternion q = new UgpQuaternion(rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5).Normalized();
            return new UgpGaussian(mu, q, scale, 0.5 + 20.0 * rng.Next(), alpha);
        }

        private static UgpRay RandomRay(UgpRandom rng)
        {
            UgpVector origin = new UgpVector(2.0 * rng.Next() - 1.0, 2.0 * rng.Next() - 1.0, 2.0 * rng.Next() - 1.0);
            UgpVector target = new UgpVector(rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5);
            return new UgpRay(origin, (target - origin).Normalized(), 0.0, double.PositiveInfinity);
        }

        private static UgpAsset AssetOf(List<UgpGaussian> gaussians)
        {
            UgpAsset asset = new UgpAsset();
            foreach (UgpGaussian gaussian in gaussians)
            {
                asset.gaussians.Add(gaussian);
                asset.materials.Add(new UgpMaterial());
            }
            return asset;
        }

        // A Gaussian of the given scale on the x axis with the intensity such that a ray along +x from x = -3 is stopped in it with the probability
        private static UgpGaussian StoppingGaussian(double x, double scale, double probability, out UgpRay ray)
        {
            UgpGaussian gaussian = new UgpGaussian(new UgpVector(x, 0, 0), UgpQuaternion.Identity, new UgpVector(scale, scale, scale), 1.0, UgpAlpha.Raw);
            ray = new UgpRay(new UgpVector(-3, 0, 0), new UgpVector(1, 0, 0), 0.0, double.PositiveInfinity);
            double t0, t1;
            gaussian.IntersectEllipsoid(ray, out t0, out t1);
            UgpRay segment = new UgpRay(ray.origin, ray.direction, t0, t1);
            gaussian.intensityScale = probability / gaussian.StopProbability(segment);
            return gaussian;
        }

        [TEST("Ugp", "RayIntegralMatchesQuadrature")]
        public static void RayIntegralMatchesQuadrature()
        {
            UgpRandom rng = new UgpRandom(7, 1);
            int checkedRays = 0;
            for (int trial = 0; trial < 200; ++trial)
            {
                UgpGaussian gaussian = RandomGaussian(rng, UgpAlpha.Raw);
                UgpRay ray = RandomRay(rng);
                ray.tmin = 0.2 * rng.Next();
                ray.tmax = ray.tmin + 0.5 + 2.0 * rng.Next();
                double exact = gaussian.RayIntegral(ray, true);
                // Simpson's rule
                int steps = 4000;
                double h = (ray.tmax - ray.tmin) / steps;
                double sum = gaussian.Eval(ray.At(ray.tmin), true) + gaussian.Eval(ray.At(ray.tmax), true);
                for (int i = 1; i < steps; ++i)
                {
                    sum += gaussian.Eval(ray.At(ray.tmin + i * h), true) * (i % 2 == 1 ? 4.0 : 2.0);
                }
                double numeric = sum * h / 3.0;
                EXPECT_NEAR(numeric, exact, 1e-6 * Math.Max(1.0, Math.Abs(numeric)));
                if (exact > 1e-3)
                {
                    ++checkedRays;
                }
            }
            EXPECT_GT(checkedRays, 5);
        }

        [TEST("Ugp", "InvertRayIntegral")]
        public static void InvertRayIntegral()
        {
            UgpRandom rng = new UgpRandom(11, 1);
            int checkedRays = 0;
            for (int trial = 0; trial < 300; ++trial)
            {
                UgpGaussian gaussian = RandomGaussian(rng, UgpAlpha.Raw);
                UgpRay ray = RandomRay(rng);
                double t0, t1;
                if (!gaussian.IntersectEllipsoid(ray, out t0, out t1))
                {
                    continue;
                }
                ray.tmin = t0;
                ray.tmax = t1;
                double total = gaussian.RayIntegral(ray, true);
                if (total < 1e-4)
                {
                    continue;
                }
                double target = total * (0.1 + 0.8 * rng.Next());
                double t = gaussian.InvertRayIntegral(ray, target, true);
                UgpRay part = new UgpRay(ray.origin, ray.direction, t0, t);
                EXPECT_NEAR(gaussian.RayIntegral(part, true), target, 1e-6 * Math.Max(total, 1.0));
                ++checkedRays;
            }
            EXPECT_GT(checkedRays, 20);
        }

        [TEST("Ugp", "ViewScaleFactor")]
        public static void ViewScaleFactor()
        {
            // An isotropic Gaussian of standard deviation s is seen as a disc with 2 pi s^2 from every direction
            UgpGaussian gaussian = new UgpGaussian(new UgpVector(0, 0, 0), UgpQuaternion.Identity, new UgpVector(0.3, 0.3, 0.3), 1.0, UgpAlpha.Scale);
            EXPECT_NEAR(2.0 * Math.PI * 0.09, gaussian.ViewScaleFactor(new UgpVector(1, 2, 3)), 1e-12);
            // An axis aligned ellipsoid seen along z has the area of its x and y scales
            UgpGaussian flat = new UgpGaussian(new UgpVector(0, 0, 0), UgpQuaternion.Identity, new UgpVector(0.2, 0.5, 0.01), 1.0, UgpAlpha.Scale);
            EXPECT_NEAR(2.0 * Math.PI * 0.2 * 0.5, flat.ViewScaleFactor(new UgpVector(0, 0, 1)), 1e-12);
        }

        [TEST("Ugp", "FreeFlightProbabilities")]
        public static void FreeFlightProbabilities()
        {
            UgpRay ray;
            List<UgpGaussian> gaussians = new List<UgpGaussian>();
            double[] positions = { 0.0, 0.35, 0.8 };
            double[] probabilities = { 0.15, 0.25, 0.1 };
            for (int i = 0; i < 3; ++i)
            {
                gaussians.Add(StoppingGaussian(positions[i], 0.12, probabilities[i], out ray));
            }
            UgpScene scene = new UgpScene(AssetOf(gaussians));
            ray = new UgpRay(new UgpVector(-3, 0, 0), new UgpVector(1, 0, 0), 0.0, double.PositiveInfinity);
            int samples = 200000;
            int[] counts = new int[3];
            int misses = 0;
            UgpRandom rng = new UgpRandom(3, 1);
            for (int s = 0; s < samples; ++s)
            {
                UgpFreeFlight flight = scene.SampleFreeFlight(ray, rng.Next(), rng.Next());
                if (flight.hit)
                {
                    ++counts[flight.primitive];
                }
                else
                {
                    ++misses;
                }
            }
            for (int i = 0; i < 3; ++i)
            {
                double p = probabilities[i];
                EXPECT_NEAR(p, (double)counts[i] / samples, 5.0 * Math.Sqrt(p * (1.0 - p) / samples));
            }
            EXPECT_NEAR(1.0 - 0.5, (double)misses / samples, 5.0 * Math.Sqrt(0.25 / samples));
        }

        [TEST("Ugp", "FreeFlightOverlappingGaussians")]
        public static void FreeFlightOverlappingGaussians()
        {
            // Two identical Gaussians whose probabilities add up to more than one: the sweep must stop the ray surely, and (by symmetry) in either
            UgpRay ray;
            List<UgpGaussian> gaussians = new List<UgpGaussian>();
            gaussians.Add(StoppingGaussian(0.0, 0.2, 0.8, out ray));
            gaussians.Add(StoppingGaussian(0.0, 0.2, 0.8, out ray));
            UgpScene scene = new UgpScene(AssetOf(gaussians));
            int samples = 100000;
            int[] counts = new int[2];
            int misses = 0;
            UgpRandom rng = new UgpRandom(5, 1);
            for (int s = 0; s < samples; ++s)
            {
                UgpFreeFlight flight = scene.SampleFreeFlight(ray, rng.Next(), rng.Next());
                if (flight.hit)
                {
                    ++counts[flight.primitive];
                }
                else
                {
                    ++misses;
                }
            }
            EXPECT_EQ(0, misses);
            EXPECT_NEAR(0.5, (double)counts[0] / samples, 0.01);
        }

        [TEST("Ugp", "TransmittanceIsLinearAndRussianRouletteIsUnbiased")]
        public static void TransmittanceIsLinearAndRussianRouletteIsUnbiased()
        {
            UgpRay ray;
            List<UgpGaussian> gaussians = new List<UgpGaussian>();
            double[] positions = { 0.0, 0.6, 1.2, 1.8, 2.4 };
            double[] probabilities = { 0.2, 0.2, 0.2, 0.2, 0.12 };
            for (int i = 0; i < 5; ++i)
            {
                gaussians.Add(StoppingGaussian(positions[i], 0.1, probabilities[i], out ray));
            }
            UgpScene scene = new UgpScene(AssetOf(gaussians));
            ray = new UgpRay(new UgpVector(-3, 0, 0), new UgpVector(1, 0, 0), 0.0, double.PositiveInfinity);
            EXPECT_NEAR(0.08, scene.EvalTransmittance(ray, null), 1e-9);
            UgpRandom rng = new UgpRandom(9, 1);
            int samples = 200000;
            double sum = 0.0;
            for (int s = 0; s < samples; ++s)
            {
                sum += scene.EvalTransmittance(ray, rng);
            }
            // the estimate with the roulette: the variance of the weight 0.08 / 0.25 on a quarter of the paths
            EXPECT_NEAR(0.08, sum / samples, 0.004);
        }

        [TEST("Ugp", "KdTreeAgainstBruteForce")]
        public static void KdTreeAgainstBruteForce()
        {
            UgpAsset asset = UgpScenes.CreateRandom(400, new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), 0.2, new UgpVector(0, 0, 1), 0.5, true, 0.5, 0.0, 1);
            UgpScene scene = new UgpScene(asset);
            UgpRandom rng = new UgpRandom(13, 1);
            int rays = 300;
            for (int r = 0; r < rays; ++r)
            {
                UgpRay ray = RandomRay(rng);
                double sum = 0.0;
                for (int i = 0; i < asset.Count; ++i)
                {
                    double t0, t1;
                    if (asset.gaussians[i].IntersectEllipsoid(ray, out t0, out t1))
                    {
                        sum += asset.gaussians[i].StopProbability(new UgpRay(ray.origin, ray.direction, t0, t1));
                    }
                }
                double accumulated = 0.0;
                scene.IntersectAll(ray, delegate (int index, double t0, double t1, UgpGaussian p)
                {
                    accumulated += p.StopProbability(new UgpRay(ray.origin, ray.direction, t0, t1));
                    return true;
                }, null);
                EXPECT_NEAR(sum, accumulated, 1e-9 * Math.Max(1.0, sum));
                EXPECT_NEAR(Math.Max(1.0 - sum, 0.0), scene.EvalTransmittance(ray, null), 1e-9 * Math.Max(1.0, sum));
            }
        }

        [TEST("Ugp", "SggxIsNormalisedAndSampledAsItsVisibleNormals")]
        public static void SggxIsNormalisedAndSampledAsItsVisibleNormals()
        {
            UgpSggx[] distributions =
            {
                UgpSggx.FromDirection(new UgpVector(1, 2, 3).Normalized(), 0.4, true),
                UgpSggx.FromDirection(new UgpVector(-2, 1, 1).Normalized(), 0.3, false)
            };
            UgpRandom rng = new UgpRandom(17, 1);
            foreach (UgpSggx sggx in distributions)
            {
                UgpVector wi = new UgpVector(0.3, -0.5, 0.8).Normalized();
                int samples = 400000;
                double integralD = 0.0, integralDvis = 0.0, expectation = 0.0;
                for (int s = 0; s < samples; ++s)
                {
                    UgpVector w = UgpMath.SampleUniformSphere(rng.Next(), rng.Next());
                    // the projected area of the distribution: the integral of D times the clamped cosine is sigma
                    integralD += sggx.EvalD(w) * UgpMath.Saturate(wi.Dot(w));
                    double dvis = sggx.EvalDvis(wi, w);
                    integralDvis += dvis;
                    expectation += dvis * w.z;
                }
                double sphere = 4.0 * Math.PI;
                EXPECT_NEAR(sggx.Sigma(wi), integralD * sphere / samples, 0.03 * sggx.Sigma(wi));
                EXPECT_NEAR(1.0, integralDvis * sphere / samples, 0.03);
                double sampled = 0.0;
                for (int s = 0; s < samples; ++s)
                {
                    sampled += sggx.SampleDvis(wi, rng.Next(), rng.Next()).z;
                }
                EXPECT_NEAR(expectation * sphere / samples, sampled / samples, 0.01);
            }
        }

        [TEST("Ugp", "MaterialSampleAgreesWithEval")]
        public static void MaterialSampleAgreesWithEval()
        {
            UgpClosure closure = new UgpClosure();
            closure.basecolor = new UgpVector(0.6, 0.4, 0.2);
            closure.ax = closure.ay = 0.6;
            closure.roughness = 0.77;
            closure.metallic = 0.3;
            closure.ior = 1.5;
            closure.specularR0Multiplier = 0.5;
            UgpMaterial[] materials =
            {
                new UgpMaterial(UgpSggx.FromDirection(new UgpVector(0, 0.6, 0.8), 0.5, true), closure),
                new UgpMaterial(UgpSggx.FromDeltaNormal(new UgpVector(0, 0, 1)), closure)
            };
            UgpRandom rng = new UgpRandom(19, 1);
            foreach (UgpMaterial material in materials)
            {
                UgpVector wo = new UgpVector(0.4, 0.2, 0.7).Normalized();
                int samples = 300000;
                UgpVector uniform = UgpVector.Zero, importance = UgpVector.Zero;
                for (int s = 0; s < samples; ++s)
                {
                    UgpVector wi = UgpMath.SampleUniformSphere(rng.Next(), rng.Next());
                    uniform = uniform + material.Eval(wo, wi, rng) * (4.0 * Math.PI / samples);
                }
                for (int s = 0; s < samples; ++s)
                {
                    UgpVector wi;
                    importance = importance + material.Sample(wo, out wi, rng.Next(), rng.Next(), rng.Next(), rng.Next(), rng.Next()) * (1.0 / samples);
                }
                for (int c = 0; c < 3; ++c)
                {
                    EXPECT_NEAR(uniform[c], importance[c], 0.05 * Math.Max(uniform[c], 0.05));
                }
            }
        }

        // The estimates of Eval and of Sample agree on every cap of directions, for closures of the random scene (the closure of the test above is
        // one case; the tolerance here is a share of one percent)
        // (the released code does not pass this: its Eval leaves out the retro reflection of the diffuse lobe, the diffuse transmission and the refraction
        // of a distribution of normals, takes refraction half vectors that no refraction has, and its Sample leaves out densities of lobes that it draws
        // on the other side of the surface; each of them is a few percent to a third)
        [TEST("Ugp", "MaterialSampleAgreesWithEvalOnCaps")]
        public static void MaterialSampleAgreesWithEvalOnCaps()
        {
            UgpRandom rng = new UgpRandom(31, 1);
            UgpVector[] caps = { new UgpVector(0, 0, 1), new UgpVector(0.6, -0.6, 0.5).Normalized(), new UgpVector(-0.7, 0.1, -0.7).Normalized() };
            // (name, metallic, ior, alpha, delta normal)
            object[][] cases =
            {
                new object[] { "delta diffuse+dielectric", 0.0, 1.5, 0.8, true },
                new object[] { "delta metallic", 1.0, 1.5, 0.8, true },
                new object[] { "sggx metallic", 1.0, 1.5, 0.8, false },
                new object[] { "sggx dielectric", 0.0, 1.5, 0.8, false },
                new object[] { "sggx dielectric alpha 0.2", 0.0, 1.5, 0.2, false },
                new object[] { "sggx no specular", 0.0, 1.0, 0.8, false },
                new object[] { "delta transmission", 0.0, 1.5, 0.5, true, 0.8, 0.0 },
                new object[] { "delta diffuse transmission", 0.0, 1.5, 0.5, true, 0.0, 0.7 },
                new object[] { "sggx transmission", 0.0, 1.5, 0.5, false, 0.8, 0.0 },
                new object[] { "sggx diffuse transmission", 0.0, 1.5, 0.5, false, 0.0, 0.7 },
            };
            foreach (object[] test in cases)
            {
                UgpClosure closure = new UgpClosure();
                closure.basecolor = new UgpVector(0.8, 0.5, 0.3);
                closure.ax = closure.ay = (double)test[3];
                closure.roughness = Math.Sqrt((double)test[3]);
                closure.metallic = (double)test[1];
                closure.ior = (double)test[2];
                closure.specularR0Multiplier = 0.5;
                closure.specularTransmission = test.Length > 5 ? (double)test[5] : 0.0;
                closure.diffuseTransmission = test.Length > 6 ? (double)test[6] : 0.0;
                closure.diffuseTransmissionForward = 0.3;
                UgpSggx sggx = (bool)test[4] ? UgpSggx.FromDeltaNormal(new UgpVector(0, 0, 1)) : UgpSggx.FromDirection(new UgpVector(0, 0, 1), 0.4, true);
                UgpMaterial material = new UgpMaterial(sggx, closure);
                UgpVector wo = new UgpVector(-0.3, 0.8, 0.5).Normalized();
                int samples = 400000;
                double[] uniform = new double[caps.Length], importance = new double[caps.Length];
                for (int s = 0; s < samples; ++s)
                {
                    UgpVector wi = UgpMath.SampleUniformSphere(rng.Next(), rng.Next());
                    UgpVector value = material.Eval(wo, wi, rng);
                    for (int c = 0; c < caps.Length; ++c)
                    {
                        if (wi.Dot(caps[c]) > 0.8)
                        {
                            uniform[c] += value.x * (4.0 * Math.PI / samples);
                        }
                    }
                }
                for (int s = 0; s < samples; ++s)
                {
                    UgpVector wi;
                    UgpVector weight = material.Sample(wo, out wi, rng.Next(), rng.Next(), rng.Next(), rng.Next(), rng.Next());
                    for (int c = 0; c < caps.Length; ++c)
                    {
                        if (wi.Dot(caps[c]) > 0.8)
                        {
                            importance[c] += weight.x / samples;
                        }
                    }
                }
                for (int c = 0; c < caps.Length; ++c)
                {
                    EXPECT_NEAR(importance[c], uniform[c], Math.Max(0.05 * uniform[c], 0.0004));
                }
            }
        }

        [TEST("Ugp", "SphereMappingRoundTrip")]
        public static void SphereMappingRoundTrip()
        {
            UgpRandom rng = new UgpRandom(23, 1);
            for (int i = 0; i < 2000; ++i)
            {
                UgpVector d = UgpMath.SampleUniformSphere(rng.Next(), rng.Next());
                double u, v;
                UgpSphereMapping.SphereToSquare(d, out u, out v);
                UgpVector back = UgpSphereMapping.SquareToSphere(u, v);
                EXPECT_LT((back - d).Norm(), 2e-3);
            }
        }

        private static string TemporaryPath(string name)
        {
            return Path.Combine(Path.GetTempPath(), "ugp_test_" + name);
        }

        [TEST("Ugp", "PlyRoundTrip")]
        public static void PlyRoundTrip()
        {
            UgpClosure emitter = UgpScenes.PrincipledClosure(new UgpVector(0.5, 0.5, 0.5), 0.5, 0.0, 1.5, 0.5, new UgpVector(3, 2, 1));
            UgpAsset asset = UgpScenes.CreateRandom(50, new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), 5.0, new UgpVector(0, 1, 0), 0.5, true, 0.4, 0.2, 2);
            UgpScenes.Append(asset, UgpScenes.CreateEllipsoid(new UgpVector(0, 0, 2), UgpQuaternion.Identity, new UgpVector(0.1, 0.2, 0.3), 1.0, 0.0, new UgpVector(0, 0, 1), emitter));
            string path = TemporaryPath("round.ply");
            UgpScenes.SavePly(asset, path);
            UgpAsset loaded = UgpScenes.LoadPly(path, UgpAlpha.Raw, new UgpVector(1, 1, 1), null);
            File.Delete(path);
            ASSERT_EQ(asset.Count, loaded.Count);
            EXPECT_EQ(1, loaded.lights.Count);
            EXPECT_EQ(asset.Count - 1, loaded.lights[0].primitive);
            for (int i = 0; i < asset.Count; ++i)
            {
                EXPECT_LT((asset.gaussians[i].mu - loaded.gaussians[i].mu).Norm(), 1e-6);
                EXPECT_NEAR(asset.gaussians[i].intensityScale, loaded.gaussians[i].intensityScale, 1e-5 * asset.gaussians[i].intensityScale);
                EXPECT_NEAR(asset.materials[i].closure.ax, loaded.materials[i].closure.ax, 1e-6);
                EXPECT_NEAR(asset.materials[i].sggx.xz, loaded.materials[i].sggx.xz, 1e-6);
            }
        }

        [TEST("Ugp", "GsrcRoundTrip")]
        public static void GsrcRoundTrip()
        {
            UgpClosure emitter = UgpScenes.PrincipledClosure(new UgpVector(0.5, 0.5, 0.5), 0.5, 0.0, 1.5, 0.5, new UgpVector(3, 2, 1));
            UgpAsset asset = UgpScenes.CreateRandom(300, new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), 5.0, new UgpVector(0, 1, 0), 0.5, true, 0.4, 0.2, 3);
            UgpAsset delta = UgpScenes.CreateRandom(40, new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), 5.0, new UgpVector(0.3, 0.4, 0.5).Normalized(), 0.0, true, 0.4, 0.2, 4);
            UgpScenes.Append(asset, delta);
            UgpScenes.Append(asset, UgpScenes.CreateEllipsoid(new UgpVector(0, 0, 0.5), UgpQuaternion.Identity, new UgpVector(0.1, 0.1, 0.1), 1.0, 0.0, new UgpVector(0, 0, 1), emitter));
            string path = TemporaryPath("round.gsrc");
            UgpScenes.WriteGsrc(asset, path, 256);
            UgpAsset loaded = UgpScenes.LoadGsrc(path, null);
            File.Delete(path);
            ASSERT_EQ(asset.Count, loaded.Count);
            EXPECT_EQ(1, loaded.lights.Count);
            for (int i = 0; i < asset.Count; ++i)
            {
                UgpGaussian a = asset.gaussians[i], b = loaded.gaussians[i];
                EXPECT_LT((a.mu - b.mu).Norm(), 1e-3 * 3.5);
                EXPECT_NEAR(a.intensityScale, b.intensityScale, 1e-5 * a.intensityScale);
                for (int d = 0; d < 3; ++d)
                {
                    EXPECT_LT(Math.Abs(a.scale[d] - b.scale[d]) / a.scale[d], 1e-3);
                }
                double dot = a.quaternion.w * b.quaternion.w + a.quaternion.x * b.quaternion.x + a.quaternion.y * b.quaternion.y + a.quaternion.z * b.quaternion.z;
                EXPECT_LT(1.0 - Math.Abs(dot), 1e-4);
                EXPECT_LT(Math.Abs(asset.materials[i].closure.basecolor.x - loaded.materials[i].closure.basecolor.x), 1.0 / 255.0);
                EXPECT_EQ(asset.materials[i].sggx.IsDelta(), loaded.materials[i].sggx.IsDelta());
                if (asset.materials[i].sggx.IsDelta())
                {
                    EXPECT_LT((asset.materials[i].sggx.DeltaNormal() - loaded.materials[i].sggx.DeltaNormal()).Norm(), 2e-3);
                }
            }
        }

        [TEST("Ugp", "SimilarityTransform")]
        public static void SimilarityTransform()
        {
            UgpQuaternion q = new UgpQuaternion(0.3, 0.5, -0.2, 0.7).Normalized();
            UgpMatrix r = q.ToMatrix();
            UgpMatrix linear = UgpMatrix.FromRows(r.Row(0) * 2.0, r.Row(1) * 2.0, r.Row(2) * 2.0);
            UgpSimilarity transform = new UgpSimilarity(linear, new UgpVector(1, 2, 3));
            EXPECT_NEAR(2.0, transform.scale, 1e-12);
            UgpQuaternion recovered = transform.rotation;
            double dot = q.w * recovered.w + q.x * recovered.x + q.y * recovered.y + q.z * recovered.z;
            EXPECT_NEAR(1.0, Math.Abs(dot), 1e-12);
            UgpGaussian gaussian = new UgpGaussian(new UgpVector(0.1, 0.2, 0.3), UgpQuaternion.Identity, new UgpVector(0.1, 0.05, 0.02), 1.0, UgpAlpha.Raw);
            UgpVector mu = gaussian.mu;
            UgpQuaternion rotation = gaussian.quaternion;
            UgpVector scale = gaussian.scale;
            transform.ApplyToParameters(ref mu, ref rotation, ref scale);
            UgpGaussian moved = new UgpGaussian(mu, rotation, scale, 1.0, UgpAlpha.Raw);
            // the density of the moved Gaussian at the moved point is that of the original at the original, over the scale cubed
            UgpVector x = new UgpVector(0.15, 0.1, 0.35);
            EXPECT_NEAR(gaussian.Eval(x, false) / 8.0, moved.Eval(transform.Point(x), false), 1e-9);
        }

        // An emissive Gaussian becomes a light with its own light index
        [TEST("Ugp", "EmissiveGaussianIsLight")]
        public static void EmissiveGaussianIsLight()
        {
            UgpAsset asset = UgpScenes.CreateRandom(3, new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), 1.0, new UgpVector(0, 0, 1), 0.5, false, 0.3, 0.0, 7);
            asset.materials[1].closure.emissive = new UgpVector(4, 3, 2);
            UgpAsset moved = UgpScenes.Transform(asset, new UgpSimilarity(UgpMatrix.Identity, new UgpVector(0, 0, 0)));
            EXPECT_EQ(1, moved.lights.Count);
            EXPECT_EQ(0, moved.materials[0].lightIndex < 0 ? 0 : 1);
            EXPECT_EQ(1, moved.lights[0].primitive);
            EXPECT_EQ(0, moved.materials[1].lightIndex);
        }

        private static UgpMesh CubeMesh()
        {
            UgpVector[] positions =
            {
                new UgpVector(-1, -1, -1), new UgpVector(1, -1, -1), new UgpVector(1, 1, -1), new UgpVector(-1, 1, -1),
                new UgpVector(-1, -1, 1), new UgpVector(1, -1, 1), new UgpVector(1, 1, 1), new UgpVector(-1, 1, 1)
            };
            int[] indices =
            {
                0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 1, 2, 6, 1, 6, 5, 3, 0, 4, 3, 4, 7
            };
            UgpClosure closure = UgpScenes.PrincipledClosure(new UgpVector(0.5, 0.4, 0.3), 0.5, 0.0, 1.5, 0.5, UgpVector.Zero);
            return new UgpMesh(positions, indices, null, (triangle, u, v) => closure);
        }

        [TEST("Ugp", "MeshClosestPoint")]
        public static void MeshClosestPoint()
        {
            UgpMesh mesh = CubeMesh();
            UgpRandom rng = new UgpRandom(5, 1);
            for (int i = 0; i < 200; ++i)
            {
                UgpVector p = new UgpVector(rng.Next() * 6 - 3, rng.Next() * 6 - 3, rng.Next() * 6 - 3);
                UgpMeshHit hit = mesh.Closest(p);
                // the distance to a cube of half side one is the distance to the box
                double dx = Math.Max(Math.Abs(p.x) - 1.0, 0.0), dy = Math.Max(Math.Abs(p.y) - 1.0, 0.0), dz = Math.Max(Math.Abs(p.z) - 1.0, 0.0);
                bool outside = Math.Abs(p.x) > 1 || Math.Abs(p.y) > 1 || Math.Abs(p.z) > 1;
                if (outside)
                {
                    EXPECT_NEAR(Math.Sqrt(dx * dx + dy * dy + dz * dz), hit.distance, 1e-9);
                }
                EXPECT_NEAR(0.0, (mesh.Position(hit.triangle, hit.u, hit.v) - hit.point).Norm(), 1e-9);
            }
        }

        [TEST("Ugp", "ConvertMesh")]
        public static void ConvertMesh()
        {
            UgpMesh mesh = CubeMesh();
            UgpConversionSettings settings = new UgpConversionSettings();
            settings.samples = 256;
            int count = 400;
            UgpAsset asset = UgpConversion.FromMesh(mesh, count, settings);
            EXPECT_EQ(count, asset.Count);
            double spacing = Math.Sqrt(24.0 / count);
            int shrunk = 0;
            for (int i = 0; i < count; ++i)
            {
                UgpGaussian g = asset.gaussians[i];
                // the centre is on the surface, the shortest axis is the normal of its face, and the Gaussian is flat
                UgpMeshHit hit = mesh.Closest(g.mu);
                EXPECT_NEAR(0.0, hit.distance, 1e-9);
                EXPECT_NEAR(1.0, Math.Abs(g.normal.Dot(hit.normal)), 1e-6);
                EXPECT_NEAR(0.1 * g.scale.x, g.scale.z, 1e-12);
                EXPECT_TRUE(g.scale.y >= g.scale.x * (1.0 - 1e-9));
                // no sample of the bounding ellipsoid of a Gaussian may lie beyond the edge of its face by more than the extent that was allowed
                double extent = g.scale.x / settings.cutoff;
                EXPECT_TRUE(extent <= 16.0 * spacing * (1.0 + 1e-9));
                if (extent < 16.0 * spacing * 0.999)
                {
                    ++shrunk;
                }
                EXPECT_TRUE(asset.materials[i].sggx.IsDelta());
            }
            // the cube is only two units wide, so all the Gaussians are cut by an edge
            EXPECT_TRUE(shrunk > count / 2);
        }

        [TEST("Ugp", "FitSggx")]
        public static void FitSggx()
        {
            List<UgpVector> same = new List<UgpVector>();
            for (int i = 0; i < 10; ++i)
            {
                same.Add(new UgpVector(0, 0.6, 0.8));
            }
            UgpSggx delta = UgpConversion.FitSggx(same);
            EXPECT_TRUE(delta.IsDelta());
            EXPECT_NEAR(0.6, Math.Abs(delta.DeltaNormal().y), 1e-9);
            List<UgpVector> mixed = new List<UgpVector> { new UgpVector(1, 0, 0), new UgpVector(0, 1, 0), new UgpVector(0, 0, 1), new UgpVector(0, 0, -1) };
            UgpSggx fit = UgpConversion.FitSggx(mixed);
            EXPECT_NEAR(0.25, fit.xx, 1e-12);
            EXPECT_NEAR(0.25, fit.yy, 1e-12);
            EXPECT_NEAR(0.5, fit.zz, 1e-12);
            EXPECT_NEAR(0.0, fit.xz, 1e-12);
        }

        [TEST("Ugp", "MagnitudeFromOpacity")]
        public static void MagnitudeFromOpacity()
        {
            UgpRandom rng = new UgpRandom(3, 1);
            for (int i = 0; i < 20; ++i)
            {
                UgpQuaternion q = new UgpQuaternion(rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5, rng.Next() - 0.5).Normalized();
                UgpGaussian g = new UgpGaussian(new UgpVector(0.1, 0.2, 0.3), q, new UgpVector(0.2 + rng.Next(), 0.1 + rng.Next() * 0.3, 0.01 + rng.Next() * 0.05), 1.0, UgpAlpha.Raw);
                double opacity = 0.2 + 0.7 * rng.Next();
                UgpGaussian converted = new UgpGaussian(g.mu, q, g.scale, UgpConversion.MagnitudeFromOpacity(g, opacity), UgpAlpha.Raw);
                // through the centre along the normal, the Gaussian stops with the opacity (the cutoff at 1% of the peak loses a quarter of a percent)
                UgpRay ray = new UgpRay(g.mu - g.normal * 20.0, g.normal, 0.0, 40.0);
                double t0, t1;
                EXPECT_TRUE(converted.IntersectEllipsoid(ray, out t0, out t1));
                ray.tmin = t0;
                ray.tmax = t1;
                EXPECT_NEAR(opacity, converted.StopProbability(ray), 1e-9);
                // and it is Equation 26 (c = 2 pi sqrt(|Sigma|) alpha) with the factor two of the stop probability of the release, up to the cutoff of the Gaussian
                EXPECT_NEAR(2.0 * opacity * g.ViewScaleFactor(g.normal), converted.intensityScale, 0.005 * converted.intensityScale);
            }
        }

        [TEST("Ugp", "ConvertFrom3dgs")]
        public static void ConvertFrom3dgs()
        {
            UgpMesh mesh = CubeMesh();
            // a reconstruction: flat Gaussians on the faces of the cube with an opacity each
            UgpConversionSettings settings = new UgpConversionSettings();
            settings.samples = 128;
            UgpAsset flat = UgpConversion.FromMesh(mesh, 100, settings);
            UgpAsset reconstruction = new UgpAsset();
            for (int i = 0; i < flat.Count; ++i)
            {
                UgpGaussian g = flat.gaussians[i];
                reconstruction.gaussians.Add(new UgpGaussian(g.mu, g.quaternion, g.scale * 0.2, 0.8, UgpAlpha.Raw));
                reconstruction.materials.Add(new UgpMaterial(UgpSggx.Default(), new UgpClosure()));
            }
            UgpAsset converted = UgpConversion.From3dgs(reconstruction, mesh, settings);
            EXPECT_EQ(100, converted.Count);
            for (int i = 0; i < converted.Count; ++i)
            {
                // the colour is that of the source, the normals of the samples are those of one face (the Gaussians are small)
                EXPECT_NEAR(0.5, converted.materials[i].closure.basecolor.x, 1e-9);
                EXPECT_NEAR(0.4, converted.materials[i].closure.basecolor.y, 1e-9);
                UgpGaussian g = converted.gaussians[i];
                UgpRay ray = new UgpRay(g.mu - g.normal * 5.0, g.normal, 0.0, 10.0);
                double t0, t1;
                EXPECT_TRUE(g.IntersectEllipsoid(ray, out t0, out t1));
                ray.tmin = t0;
                ray.tmax = t1;
                EXPECT_NEAR(0.8, g.StopProbability(ray), 1e-9);
            }
        }
    }
}

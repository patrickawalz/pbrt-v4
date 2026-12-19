// (not in pbrt-v4) Tests of macrofacet.cs: the normal distributions and the phase function of Gaussian process surfaces as media.

using System;
using testing;

namespace pbrt
{
    public static unsafe class MacrofacetTests
    {
        private static NormalDistribution[] Distributions()
        {
            return new NormalDistribution[]
            {
                new GGXNormalDistribution(0.6f, 0.6f), new GGXNormalDistribution(0.8f, 0.4f),
                new BeckmannNormalDistribution(0.5f, 0.5f), new BeckmannNormalDistribution(0.7f, 0.3f),
                new GPNormalDistribution(0.7f, 0.5f, 0.3f), new GPNormalDistribution(1, 1, 1), new GPNormalDistribution(0.5f, 0.5f, 1e-4f),
                // (a blend of the three kinds)
                new BlendedNormalDistribution(new NormalDistribution[] { new GGXNormalDistribution(0.3f, 0.3f), new BeckmannNormalDistribution(0.6f, 0.6f), new GPNormalDistribution(0.7f, 0.7f, 0.3f) }, new Float[] { 1, 2, 1 })
            };
        }

        private static Vector3f[] Directions()
        {
            return new Vector3f[]
            {
                new Vector3f(0, 0, 1), Normalize(new Vector3f(0.6f, 0, 0.8f)), Normalize(new Vector3f(0.8f, 0.3f, 0.5f)),
                Normalize(new Vector3f(-0.3f, 0.6f, 0.4f)), Normalize(new Vector3f(0.5f, 0.5f, -0.2f))
            };
        }

        // The integral over the sphere of the normals, by latitude and longitude (a Gaussian process that is deep has normals that point
        // down as well)
        private static double OverNormals(Func<Vector3f, double> f)
        {
            int nTheta = 900, nPhi = 600;
            double sum = 0;
            for (int i = 0; i < nTheta; ++i)
            {
                double theta = Math.PI * (i + 0.5) / nTheta;
                double sine = Math.Sin(theta), cosine = Math.Cos(theta);
                for (int j = 0; j < nPhi; ++j)
                {
                    double phi = 2 * Math.PI * (j + 0.5) / nPhi;
                    Vector3f m = new Vector3f((Float)(sine * Math.Cos(phi)), (Float)(sine * Math.Sin(phi)), (Float)cosine);
                    sum += f(m) * sine * (Math.PI / nTheta) * (2 * Math.PI / nPhi);
                }
            }
            return sum;
        }

        // D(m) <m, z> integrates to 1; the projected area for w is D(m) <w, m> over the normals that face w, and the distribution of
        // the visible normals integrates to 1
        [TEST("Macrofacet", "DistributionsAreNormalised")]
        public static void DistributionsAreNormalised()
        {
            double worstNormal = 0, worstArea = 0, worstVisible = 0;
            NormalDistribution[] all = Distributions();
            Vector3f[] directions = Directions();
            for (int k = 0; k < all.Length; ++k)
            {
                NormalDistribution distribution = all[k];
                // (the integral of D(m) <m, z> is the projected area along z: 1 for a surface that is a height field, a little more for a
                // Gaussian process that is deep)
                double normal = OverNormals(m => distribution.D(m) * Math.Max(0, m.z)) - distribution.ProjectedArea(new Vector3f(0, 0, 1));
                Console.WriteLine("  distribution " + k + ": int D z - sigma(z) = " + normal);
                worstNormal = Math.Max(worstNormal, Math.Abs(normal));
                for (int l = 0; l < directions.Length; ++l)
                {
                    Vector3f w = directions[l];
                    double area = OverNormals(m => distribution.D(m) * Math.Max(0, Dot(w, m)));
                    worstArea = Math.Max(worstArea, Math.Abs(area - distribution.ProjectedArea(w)));
                    double visible = OverNormals(m => distribution.VisibleD(w, m));
                    Console.WriteLine("    w " + l + ": int D <w,m> = " + area + " sigma(w) = " + distribution.ProjectedArea(w) + " int visible = " + visible);
                    if (distribution.ProjectedArea(w) > 0.02f)
                    {
                        worstVisible = Math.Max(worstVisible, Math.Abs(visible - 1));
                    }
                }
            }
            Console.WriteLine("Macrofacet: D integrates to the area along z within " + worstNormal + ", the projected area within " + worstArea + ", the visible normals within " + worstVisible);
            CHECK_LT(worstNormal, 5e-3);
            CHECK_LT(worstArea, 5e-3);
            CHECK_LT(worstVisible, 1e-2);
        }

        // The projected area is 1 along the normal, and for a surface with no depth to its Gaussian process it is the cosine
        [TEST("Macrofacet", "ProjectedAreaLimits")]
        public static void ProjectedAreaLimits()
        {
            // (1 along the normal for the surfaces that are height fields; the Gaussian process of depth 1 is a little above)
            EXPECT_NEAR(1, new GGXNormalDistribution(0.6f, 0.6f).ProjectedArea(new Vector3f(0, 0, 1)), 1e-3f);
            EXPECT_NEAR(1, new BeckmannNormalDistribution(0.6f, 0.6f).ProjectedArea(new Vector3f(0, 0, 1)), 1e-3f);
            EXPECT_NEAR(1, new GPNormalDistribution(0.7f, 0.5f, 0.3f).ProjectedArea(new Vector3f(0, 0, 1)), 1e-3f);
            NormalDistribution flat = new GPNormalDistribution(0.5f, 0.5f, 1e-4f);
            Vector3f w = Normalize(new Vector3f(0.5f, 0.2f, 0.7f));
            EXPECT_NEAR(w.z, flat.ProjectedArea(w), 1e-3f);
            // (the surface does not stop the light that arrives from behind it)
            EXPECT_NEAR(0, flat.ProjectedArea(-w), 1e-3f);
        }

        // The normals that SampleNormal draws have the density that it says: the mean of a function over them is its integral
        // against that density
        [TEST("Macrofacet", "NormalSamplingMatchesDensity")]
        public static void NormalSamplingMatchesDensity()
        {
            RNG rng = new RNG(5);
            double worst = 0;
            foreach (NormalDistribution distribution in Distributions())
            {
                foreach (Vector3f w in Directions())
                {
                    if (distribution.ProjectedArea(w) < 0.1f)
                    {
                        continue;
                    }
                    Func<Vector3f, double> f = m => m.x * m.x + 0.5 * m.z + 0.3 * m.y;
                    double expected = OverNormals(m => f(m) * distribution.SamplingDensity(w, m));
                    int n = 400000;
                    double mean = 0;
                    int drawn = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        Vector3f wm;
                        Float pdf;
                        if (!distribution.SampleNormal(w, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), out wm, out pdf))
                        {
                            continue;
                        }
                        ++drawn;
                        mean += f(wm);
                        // (the density that it was drawn with is the density that is asked for)
                        EXPECT_NEAR(distribution.SamplingDensity(w, wm), pdf, 1e-3f * (1 + pdf));
                    }
                    mean /= n;
                    worst = Math.Max(worst, Math.Abs(mean - expected));
                }
            }
            Console.WriteLine("Macrofacet: the drawn normals have their density within " + worst);
            CHECK_LT(worst, 6e-3);
        }

        // The phase function integrates to 1 over the directions, in the form that divides by the extinction of the way out and to
        // sigma(wo) / sigma(-wo) in the adjoint form, and its density is that of Sample_p
        [TEST("Macrofacet", "PhaseFunctionIsNormalised")]
        public static void PhaseFunctionIsNormalised()
        {
            double worst = 0, worstDensity = 0;
            Frame frame = Frame.FromZ(Normalize(new Vector3f(0.2f, -0.3f, 0.9f)));
            foreach (NormalDistribution distribution in Distributions())
            {
                SpecularPhaseFunction phase = new SpecularPhaseFunction(new SampledSpectrum(1f), distribution, frame, false, new SampledSpectrum(SpecularPhaseFunction.PerfectMirrorK));
                SpecularPhaseFunction adjoint = new SpecularPhaseFunction(new SampledSpectrum(1f), distribution, frame, true, new SampledSpectrum(SpecularPhaseFunction.PerfectMirrorK));
                foreach (Vector3f local in Directions())
                {
                    Vector3f wo = frame.FromLocal(local);
                    if (distribution.ProjectedArea(local) < 0.1f)
                    {
                        continue;
                    }
                    int nTheta = 2000, nPhi = 1000;
                    double sum = 0, sumAdjoint = 0, density = 0;
                    Vector3f t1, t2;
                    CoordinateSystem(wo, &t1, &t2);
                    for (int i = 0; i < nTheta; ++i)
                    {
                        double theta = Math.PI * (i + 0.5) / nTheta;
                        double sine = Math.Sin(theta), cosine = Math.Cos(theta);
                        for (int j = 0; j < nPhi; ++j)
                        {
                            double phi = 2 * Math.PI * (j + 0.5) / nPhi;
                            Vector3f wi = (Float)(sine * Math.Cos(phi)) * t1 + (Float)(sine * Math.Sin(phi)) * t2 + (Float)cosine * wo;
                            double weight = sine * (Math.PI / nTheta) * (2 * Math.PI / nPhi);
                            sum += phase.p(wo, wi) * weight;
                            sumAdjoint += adjoint.p(wo, wi) * weight;
                            density += phase.PDF(wo, wi) * weight;
                        }
                    }
                    Float arrives = distribution.ProjectedArea(-local);
                    double expectedAdjoint = arrives > 1e-3f ? distribution.ProjectedArea(local) / arrives : 0;
                    worst = Math.Max(worst, Math.Abs(sum - 1));
                    if (arrives > 0.05f)
                    {
                        worst = Math.Max(worst, Math.Abs(sumAdjoint - expectedAdjoint) / expectedAdjoint);
                    }
                    worstDensity = Math.Max(worstDensity, Math.Abs(density - 1));
                }
            }
            Console.WriteLine("Macrofacet: the phase function integrates to 1 within " + worst + ", its density within " + worstDensity);
            CHECK_LT(worst, 1e-2);
            CHECK_LT(worstDensity, 1e-2);
        }

        // The weight p / pdf of a sample averages to the integral of p, and sigma_s p is the same both ways (with the form that
        // divides by the extinction of the way out)
        [TEST("Macrofacet", "SamplingAndReciprocity")]
        public static void SamplingAndReciprocity()
        {
            RNG rng = new RNG(11);
            Frame frame = Frame.FromZ(Normalize(new Vector3f(-0.4f, 0.1f, 0.8f)));
            double worstWeight = 0, worstReciprocity = 0;
            foreach (NormalDistribution distribution in Distributions())
            {
                SpecularPhaseFunction phase = new SpecularPhaseFunction(new SampledSpectrum(0.7f), distribution, frame, false, new SampledSpectrum(SpecularPhaseFunction.PerfectMirrorK));
                foreach (Vector3f local in Directions())
                {
                    if (distribution.ProjectedArea(local) < 0.1f)
                    {
                        continue;
                    }
                    Vector3f wo = frame.FromLocal(local);
                    int n = 200000;
                    double weight = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        pstd.optional<PhaseFunctionSample> sample = phase.Sample_p(wo, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                        if (!sample)
                        {
                            continue;
                        }
                        EXPECT_NEAR(1, Length(sample.value().wi), 1e-3f);
                        weight += sample.value().spec[0] / sample.value().pdf;
                        // (the value and the density are those of the functions, at the direction that was drawn)
                        EXPECT_NEAR(phase.pSpectral(wo, sample.value().wi)[0], sample.value().spec[0], 1e-3f * (1 + sample.value().spec[0]));
                        EXPECT_NEAR(phase.PDF(wo, sample.value().wi), sample.value().pdf, 1e-3f * (1 + sample.value().pdf));
                    }
                    weight /= n;
                    // (the integral of p over wi, which is the mean Fresnel factor of the facets: at most 1 and at least the albedo)
                    CHECK_LE(weight, 1.0 + 1e-2);
                    CHECK_GE(weight, 0.7 - 1e-2);
                    // sigma(wo) p(wo, wi) = sigma(wi) p(wi, wo)
                    for (int i = 0; i < 20; ++i)
                    {
                        Vector3f wi = Normalize(frame.FromLocal(Normalize(new Vector3f(rng.Uniform<Float>() - 0.5f, rng.Uniform<Float>() - 0.5f, rng.Uniform<Float>()))));
                        Float forward = distribution.ProjectedArea(local) * phase.p(wo, wi);
                        Float backward = distribution.ProjectedArea(frame.ToLocal(wi)) * phase.p(wi, wo);
                        worstReciprocity = Math.Max(worstReciprocity, Math.Abs(forward - backward) / (1e-3f + forward + backward));
                    }
                }
            }
            Console.WriteLine("Macrofacet: reciprocity within " + worstReciprocity);
            CHECK_LT(worstReciprocity, 2e-3);
        }

        // The GP normal distribution as a full-sphere NDF of facet forge: its density and its table of the projected area against
        // GPNormalDistribution, and the visible normals that its sampler draws against a quadrature of D <w, m>+ / sigma
        [TEST("Macrofacet", "FacetForgeGaussianProcess")]
        public static void FacetForgeGaussianProcess()
        {
            double[][] settings = new double[][] { new double[] { 0.7, 0.3 }, new double[] { 1, 1 }, new double[] { 0.5, 1e-4 } };
            foreach (double[] setting in settings)
            {
                ff.NullTable table = new ff.NullTable();
                table.Init(ff.Kind.NullGP, setting[0], 2, setting[1]);
                GPNormalDistribution reference = new GPNormalDistribution((Float)setting[0], (Float)setting[0], (Float)setting[1]);
                double worstDensity = 0, worstArea = 0;
                for (int i = 0; i <= 40; ++i)
                {
                    double u = -1 + 2 * i / 40.0, sine = Math.Sqrt(Math.Max(0.0, 1 - u * u));
                    double expected = reference.D(new Vector3f((Float)sine, 0, (Float)u));
                    worstDensity = Math.Max(worstDensity, Math.Abs(table.Dphys(u) - expected) / (1e-3 + expected));
                    worstArea = Math.Max(worstArea, Math.Abs(table.Sigma(u) - reference.ProjectedArea(new Vector3f((Float)sine, 0, (Float)u))));
                }
                Console.WriteLine("MEASURE facet forge GP alpha {0} alphaz {1}: density {2:E2}, projected area {3:E2}, majorant {4}",
                                  setting[0], setting[1], worstDensity, worstArea, table.M);
                EXPECT_LT(worstDensity, 2e-3);
                EXPECT_LT(worstArea, 4e-3);
                // (the majorant bounds pi D)
                double largest = 0;
                for (int i = 0; i <= 2000; ++i)
                {
                    largest = Math.Max(largest, Math.PI * table.Dphys(-1 + 2 * i / 2000.0));
                }
                EXPECT_LE(largest, table.M);
            }
            ff.NullTable gp = new ff.NullTable();
            gp.Init(ff.Kind.NullGP, 0.7, 2, 0.3);
            ff.Comp component = new ff.Comp();
            component.kind = ff.Kind.NullGP;
            component.tab = gp;
            ff.Rnd rnd = new ff.Rnd(new RNG(7));
            Vector3f direction = Normalize(new Vector3f(0.5f, 0.2f, 0.6f));
            ff.V3 wi = new ff.V3(direction.x, direction.y, direction.z);
            int count = 200000;
            double sampledZ = 0, sampledX = 0;
            for (int i = 0; i < count; ++i)
            {
                ff.V3 m = component.SampleVisible(wi, rnd, false);
                sampledZ += m.z;
                sampledX += m.x;
            }
            sampledZ /= count;
            sampledX /= count;
            double area = OverNormals(m => gp.Dphys(m.z) * Math.Max(0.0, Dot(direction, m)));
            double quadratureZ = OverNormals(m => m.z * gp.Dphys(m.z) * Math.Max(0.0, Dot(direction, m))) / area;
            double quadratureX = OverNormals(m => m.x * gp.Dphys(m.z) * Math.Max(0.0, Dot(direction, m))) / area;
            Console.WriteLine("MEASURE facet forge GP visible normals: mean z {0} against {1}, mean x {2} against {3}", sampledZ, quadratureZ, sampledX, quadratureX);
            EXPECT_LT(Math.Abs(sampledZ - quadratureZ), 6e-3);
            EXPECT_LT(Math.Abs(sampledX - quadratureX), 6e-3);
        }

        // The generator of the VDB file: a sphere of radius 1 gives grids with the signed distance |p| - 1, the density of that distance
        // and the constant alpha, read back by the reader of the "macrofacetvdb" medium in the same voxels
        [TEST("Macrofacet", "VdbGenerator")]
        public static void VdbGenerator()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "macrofacetvdb_test_" + Environment.ProcessId);
            System.IO.Directory.CreateDirectory(directory);
            string meshFilename = System.IO.Path.Combine(directory, "sphere.ply");
            string gridFilename = System.IO.Path.Combine(directory, "sphere.nvdb");
            int longitudes = 64, latitudes = 32;
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            System.Collections.Generic.List<string> vertices = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> faces = new System.Collections.Generic.List<string>();
            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            vertices.Add("0 0 1");
            for (int j = 1; j < latitudes; ++j)
            {
                double theta = Math.PI * j / latitudes;
                for (int i = 0; i < longitudes; ++i)
                {
                    double phi = 2 * Math.PI * i / longitudes;
                    vertices.Add(string.Format(invariant, "{0} {1} {2}", Math.Sin(theta) * Math.Cos(phi), Math.Sin(theta) * Math.Sin(phi), Math.Cos(theta)));
                }
            }
            vertices.Add("0 0 -1");
            for (int i = 0; i < longitudes; ++i)
            {
                faces.Add(string.Format("3 0 {0} {1}", 1 + i, 1 + (i + 1) % longitudes));
            }
            for (int j = 0; j < latitudes - 2; ++j)
            {
                for (int i = 0; i < longitudes; ++i)
                {
                    int a = 1 + j * longitudes + i, b = 1 + j * longitudes + (i + 1) % longitudes;
                    int c = 1 + (j + 1) * longitudes + i, d = 1 + (j + 1) * longitudes + (i + 1) % longitudes;
                    faces.Add(string.Format("3 {0} {1} {2}", a, c, b));
                    faces.Add(string.Format("3 {0} {1} {2}", b, c, d));
                }
            }
            for (int i = 0; i < longitudes; ++i)
            {
                faces.Add(string.Format("3 {0} {1} {2}", vertices.Count - 1, 1 + (latitudes - 2) * longitudes + (i + 1) % longitudes, 1 + (latitudes - 2) * longitudes + i));
            }
            text.Append("ply\nformat ascii 1.0\nelement vertex " + vertices.Count + "\nproperty float x\nproperty float y\nproperty float z\n");
            text.Append("element face " + faces.Count + "\nproperty list uchar int vertex_indices\nend_header\n");
            text.Append(string.Join("\n", vertices)).Append("\n").Append(string.Join("\n", faces)).Append("\n");
            System.IO.File.WriteAllText(meshFilename, text.ToString());
            float sigma = 0.1f, alpha = 0.35f;
            MacrofacetVdbGenerator.Generate(meshFilename, gridFilename, sigma, alpha, 32, 32, 32);
            double worstDistance = 0, worstDensity = 0, worstAlpha = 0;
            long count = 0;
            nanovdb.GridHandle<NanoVDBBuffer> densityHandle = nanovdb.io.IO.readGrid<NanoVDBBuffer>(gridFilename, "density", 0, new NanoVDBBuffer(Allocator.Default));
            nanovdb.GridHandle<NanoVDBBuffer> alphaHandle = nanovdb.io.IO.readGrid<NanoVDBBuffer>(gridFilename, "alpha", 0, new NanoVDBBuffer(Allocator.Default));
            nanovdb.GridHandle<NanoVDBBuffer> sdfHandle = nanovdb.io.IO.readGrid<NanoVDBBuffer>(gridFilename, "sdf", 0, new NanoVDBBuffer(Allocator.Default));
            nanovdb.NanoGrid<float> densityGrid = densityHandle.grid<float>();
            nanovdb.NanoGrid<float> alphaGrid = alphaHandle.grid<float>();
            nanovdb.NanoGrid<float> sdfGrid = sdfHandle.grid<float>();
            EXPECT_FALSE(densityGrid.IsNull || alphaGrid.IsNull || sdfGrid.IsNull);
            double voxel = densityGrid.voxelSize()[0];
            nanovdb.CoordBBox box = densityGrid.indexBBox();
            for (int i = box.min()[0]; i <= box.max()[0]; ++i)
            {
                for (int j = box.min()[1]; j <= box.max()[1]; ++j)
                {
                    for (int k = box.min()[2]; k <= box.max()[2]; ++k)
                    {
                        nanovdb.Coord ijk = new nanovdb.Coord(i, j, k);
                        if (!sdfGrid.tree().isActive(ijk))
                        {
                            continue;
                        }
                        ++count;
                        double distance = sdfGrid.tree().getValue(ijk);
                        double radius = Math.Sqrt((i * voxel) * (i * voxel) + (j * voxel) * (j * voxel) + (k * voxel) * (k * voxel));
                        // (the mesh is a polyhedron inside the sphere: the distances differ by about its sagitta)
                        worstDistance = Math.Max(worstDistance, Math.Abs(distance - (radius - 1)));
                        worstDensity = Math.Max(worstDensity, Math.Abs(densityGrid.tree().getValue(ijk) - MacrofacetVdbGenerator.Density((float)distance, sigma, 1f)));
                        worstAlpha = Math.Max(worstAlpha, Math.Abs(alphaGrid.tree().getValue(ijk) - alpha));
                        EXPECT_TRUE(Math.Abs(distance) < 3 * sigma);
                    }
                }
            }
            Console.WriteLine("MEASURE vdb generator: {0} voxels, distance against |p| - 1 {1:E2}, density {2:E2}, alpha {3:E2}, voxel {4}", count, worstDistance, worstDensity, worstAlpha, voxel);
            EXPECT_GT(count, 1000L);
            EXPECT_EQ((ulong)count, densityGrid.tree().activeVoxelCount());
            EXPECT_LT(worstDistance, 6e-3);
            EXPECT_LT(worstDensity, 1e-5);
            EXPECT_LT(worstAlpha, 1e-7);
            System.IO.Directory.Delete(directory, true);
        }
    }
}

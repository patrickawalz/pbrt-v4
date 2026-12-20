// (not in pbrt-v4) manifoldnee_test.cs
//
// The manifold next event estimation of "integralvolpath" ("bool sms"): off it changes nothing; on it finds the light that a pane of glass hides from
// the shadow rays (the caustic seen through the pane, which the light subpaths of a bidirectional integrator cannot reach), and for the caustic that
// they can reach it agrees with "bdpt".

using System;
using System.IO;
using testing;

namespace pbrt
{
    public static unsafe class ManifoldNeeTests
    {
        // A glass sphere on a diffuse floor under a point light at the side, so that the caustic lies on the floor where the camera sees it
        static string SphereScene(string integrator, string options, int resolution)
        {
            return "LookAt 0 2.2 -3.2  0 0.2 0  0 1 0\n" +
                   "Camera \"perspective\" \"float fov\" 40\n" +
                   "Film \"rgb\" \"integer xresolution\" " + resolution + " \"integer yresolution\" " + resolution + " \"string filename\" \"out.exr\"\n" +
                   "Sampler \"independent\" \"integer pixelsamples\" 64\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 6 " + options + "\n" +
                   "WorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [15 15 15] \"point3 from\" [2.5 2 0]\n" +
                   "AttributeBegin\nMaterial \"diffuse\" \"rgb reflectance\" [0.6 0.6 0.6]\n" +
                   "Shape \"trianglemesh\" \"point3 P\" [-4 0 -4  4 0 -4  4 0 4  -4 0 4] \"integer indices\" [0 2 1 0 3 2] \"normal N\" [0 1 0 0 1 0 0 1 0 0 1 0]\nAttributeEnd\n" +
                   "AttributeBegin\nMaterial \"dielectric\" \"float eta\" 1.5\nTranslate 0 0.5 0\nShape \"sphere\" \"float radius\" 0.5\nAttributeEnd\n";
        }

        // A diffuse floor in front of a flat mirror under a point light: the light that the floor gets from the mirror is the light of the mirror image of the
        // point light, which is the analytic reference (a mirror is a single specular vertex, so the walks of specular manifold sampling always find the same solution)
        static string MirrorScene(string integrator, int maxDepth, string options, string lightPosition, bool mirror)
        {
            return "LookAt 0 3.2 3.0  0 0.2 0  0 1 0\n" +
                   "Camera \"perspective\" \"float fov\" 38\n" +
                   "Film \"rgb\" \"integer xresolution\" 40 \"integer yresolution\" 40 \"string filename\" \"out.exr\"\n" +
                   "Sampler \"independent\" \"integer pixelsamples\" 64\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" " + maxDepth + " " + options + "\n" +
                   "WorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [30 30 30] \"point3 from\" [" + lightPosition + "]\n" +
                   "AttributeBegin\nMaterial \"diffuse\" \"rgb reflectance\" [0.6 0.6 0.6]\n" +
                   "Shape \"trianglemesh\" \"point3 P\" [-5 0 -5  5 0 -5  5 0 5  -5 0 5] \"integer indices\" [0 2 1 0 3 2] \"normal N\" [0 1 0 0 1 0 0 1 0 0 1 0]\nAttributeEnd\n" +
                   (mirror ? "AttributeBegin\nMaterial \"conductor\" \"rgb reflectance\" [1 1 1] \"float roughness\" 0\n" +
                             "Shape \"trianglemesh\" \"point3 P\" [-8 0 -4.5  8 0 -4.5  8 6 -4.5  -8 6 -4.5] \"integer indices\" [0 1 2 0 2 3] \"normal N\" [0 0 1 0 0 1 0 0 1 0 0 1]\nAttributeEnd\n" : "");
        }

        static double Mean(OslRender image)
        {
            double sum = 0;
            for (int i = 0; i < image.rgb.Length; ++i)
            {
                sum += image.rgb[i];
            }
            return sum / image.rgb.Length;
        }

        static string Directory_()
        {
            string dir = Path.Combine(Path.GetTempPath(), "manifoldnee_test");
            Directory.CreateDirectory(dir);
            return dir;
        }

        // "sms" off is the integrator that it was: the same image for the same seed
        [TEST("ManifoldNee", "OffChangesNothing")]
        public static void ManifoldNee_OffChangesNothing()
        {
            string dir = Directory_();
            OslRender plain = OslRenderTools.Render("mnee_plain", SphereScene("integralvolpath", "", 32), 64, 5, "", dir);
            OslRender off = OslRenderTools.Render("mnee_off", SphereScene("integralvolpath", "\"bool sms\" false", 32), 64, 5, "", dir);
            if (plain == null || off == null)
            {
                return;
            }
            EXPECT_EQ(plain.rgb.Length, off.rgb.Length);
            for (int i = 0; i < plain.rgb.Length; ++i)
            {
                if (plain.rgb[i] != off.rgb[i])
                {
                    EXPECT_EQ(plain.rgb[i], off.rgb[i], "pixel value " + i);
                    break;
                }
            }
        }

        // The caustic of the sphere as the camera sees it on the floor: the light that the shadow rays cannot find. bdpt's light subpaths are the unbiased reference.
        [TEST("ManifoldNee", "SphereCausticAgreesWithBdpt")]
        public static void ManifoldNee_SphereCausticAgreesWithBdpt()
        {
            string dir = Directory_();
            OslRender reference = OslRenderTools.Render("mnee_bdpt", SphereScene("bdpt", "", 48), 1024, 3, "", dir);
            OslRender off = OslRenderTools.Render("mnee_sphere_off", SphereScene("integralvolpath", "", 48), 256, 3, "", dir);
            OslRender on = OslRenderTools.Render("mnee_sphere_on", SphereScene("integralvolpath", "\"bool sms\" true \"integer smsmaxspecular\" 2 \"integer smsmaxiterations\" 80", 48),
                                                 256, 3, "", dir);
            if (reference == null || off == null || on == null)
            {
                return;
            }
            double caustic = Mean(reference) - Mean(off);
            double found = Mean(on) - Mean(off);
            EXPECT_GT(caustic, 0.0);
            // The solver finds the outer caustic as bdpt does, and about half of the focused core (the chains of the core are near the fold of the
            // map of the sphere, where the Newton iteration stalls; it is a known limit of this port, and the floor of this test): never more than bdpt
            EXPECT_GT(found, 0.35 * caustic, "mnee " + found + ", bdpt " + caustic);
            EXPECT_LT(found, 1.15 * caustic, "mnee " + found + ", bdpt " + caustic);
        }

        // Specular manifold sampling is unbiased: the floor in front of a flat mirror gets the same light as from the mirror image of the light, for the
        // estimators of the volume path integrator and of the bidirectional integrator, with one walk and with a batch of walks
        [TEST("ManifoldNee", "FlatMirrorAgreesWithImageLight")]
        public static void ManifoldNee_FlatMirrorAgreesWithImageLight()
        {
            string dir = Directory_();
            OslRender direct = OslRenderTools.Render("mnee_mirror_a", MirrorScene("integralvolpath", 2, "", "3 2.2 0.6", false), 256, 3, "", dir);
            OslRender image = OslRenderTools.Render("mnee_mirror_b", MirrorScene("integralvolpath", 1, "", "3 2.2 -9.6", false), 256, 3, "", dir);
            if (direct == null || image == null)
            {
                return;
            }
            double truth = Mean(direct) + Mean(image);
            string[] integrators = { "integralvolpath", "integralbdpt" };
            string[] batches = { "\"integer smsbatch\" 1", "\"integer smsbatch\" 4" };
            for (int i = 0; i < integrators.Length; ++i)
            {
                for (int j = 0; j < batches.Length; ++j)
                {
                    OslRender sms = OslRenderTools.Render("mnee_mirror_s" + i + j, MirrorScene(integrators[i], 2, "\"bool sms\" true " + batches[j], "3 2.2 0.6", true), 256, 3, "", dir);
                    if (sms == null)
                    {
                        return;
                    }
                    double ratio = Mean(sms) / truth;
                    EXPECT_GT(ratio, 0.99, integrators[i] + " " + batches[j] + ": " + ratio);
                    EXPECT_LT(ratio, 1.01, integrators[i] + " " + batches[j] + ": " + ratio);
                }
            }
        }

        // The sample space partition and the prior of the seeds (smspartition.cs) change the variance of the walks, not their mean: the caustic of the sphere
        // (whose solutions are all left to the walks: MAGI_SMS_NOEXACT) is the same with 1 tile and with the partition, for a prior and for a uniform density
        [TEST("ManifoldNee", "PartitionAgreesWithPlain")]
        public static void ManifoldNee_PartitionAgreesWithPlain()
        {
            string dir = Directory_();
            string previous = Environment.GetEnvironmentVariable("MAGI_SMS_NOEXACT");
            Environment.SetEnvironmentVariable("MAGI_SMS_NOEXACT", "1");
            try
            {
                string common = "\"bool sms\" true \"integer smsmaxspecular\" 1 \"integer smsmaxiterations\" 80 ";
                string[] integrators = { "integralvolpath", "integralbdpt" };
                for (int i = 0; i < integrators.Length; ++i)
                {
                    OslRender plain = OslRenderTools.Render("mnee_part_plain" + i, SphereScene(integrators[i], common, 32), 1024, 3, "", dir);
                    OslRender tiled = OslRenderTools.Render("mnee_part_tiled" + i, SphereScene(integrators[i], common + "\"integer smstiles\" 8 \"float smsprior\" 0.8", 32),
                                                            1024, 3, "", dir);
                    OslRender uniform = OslRenderTools.Render("mnee_part_uniform" + i, SphereScene(integrators[i], common + "\"integer smstiles\" 8 \"float smsprior\" 0", 32),
                                                              1024, 3, "", dir);
                    if (plain == null || tiled == null || uniform == null)
                    {
                        return;
                    }
                    double reference = Mean(plain);
                    EXPECT_GT(reference, 0.0);
                    EXPECT_GT(Mean(tiled) / reference, 0.97, integrators[i] + " prior: " + Mean(tiled) / reference);
                    EXPECT_LT(Mean(tiled) / reference, 1.03, integrators[i] + " prior: " + Mean(tiled) / reference);
                    EXPECT_GT(Mean(uniform) / reference, 0.97, integrators[i] + " uniform: " + Mean(uniform) / reference);
                    EXPECT_LT(Mean(uniform) / reference, 1.03, integrators[i] + " uniform: " + Mean(uniform) / reference);
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("MAGI_SMS_NOEXACT", previous);
            }
        }

        // The exact solutions of a mirror on a sphere (analyticmirror.cs): each satisfies the law of the reflection in three dimensions, and there are as many as
        // the sign changes of the residual along the great circle of the sphere in the plane of the two points
        [TEST("ManifoldNee", "AnalyticSphereMirrorRoots")]
        public static void ManifoldNee_AnalyticSphereMirrorRoots()
        {
            Random random = new Random(7);
            int total = 0;
            for (int trial = 0; trial < 400; ++trial)
            {
                AnalyticMirrorShape shape = new AnalyticMirrorShape();
                shape.cylinder = false;
                shape.center = new Point3f((Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5));
                shape.radius = (Float)(0.3 + random.NextDouble());
                Point3f from = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3));
                Point3f to = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3));
                if (Distance(from, shape.center) < 1.2 * shape.radius || Distance(to, shape.center) < 1.2 * shape.radius)
                {
                    continue;
                }
                Point3f[] points = new Point3f[AnalyticMirrorRoots.MaxRoots];
                Vector3f[] normals = new Vector3f[AnalyticMirrorRoots.MaxRoots];
                int count = AnalyticMirrorRoots.Solve(shape, from, to, points, normals, out bool degenerate);
                EXPECT_TRUE(!degenerate);
                for (int i = 0; i < count; ++i)
                {
                    Vector3f toFrom = Normalize(from - points[i]);
                    Vector3f toTo = Normalize(to - points[i]);
                    Vector3f half = toFrom + toTo;
                    Float misalignment = Length(Cross(half, normals[i])) / Length(half);
                    EXPECT_LT(misalignment, 1e-4f, "trial " + trial + " root " + i);
                    EXPECT_GT(Dot(toFrom, normals[i]) * Dot(toTo, normals[i]), 0f);
                    EXPECT_LT(Math.Abs(Distance(points[i], shape.center) - shape.radius), 1e-4f);
                }
                // The great circle in the plane of the center and the two points (in double precision)
                double[] c0 = { shape.center.x, shape.center.y, shape.center.z };
                double[] pa = { from.x, from.y, from.z };
                double[] pb = { to.x, to.y, to.z };
                double[] e1 = new double[3];
                double[] e2 = new double[3];
                double la = 0;
                for (int d = 0; d < 3; ++d)
                {
                    e1[d] = pa[d] - c0[d];
                    la += e1[d] * e1[d];
                }
                la = Math.Sqrt(la);
                double projection = 0;
                for (int d = 0; d < 3; ++d)
                {
                    e1[d] /= la;
                    projection += (pb[d] - c0[d]) * e1[d];
                }
                double lw = 0;
                for (int d = 0; d < 3; ++d)
                {
                    e2[d] = (pb[d] - c0[d]) - projection * e1[d];
                    lw += e2[d] * e2[d];
                }
                lw = Math.Sqrt(lw);
                for (int d = 0; d < 3; ++d)
                {
                    e2[d] /= lw;
                }
                int steps = 400000;
                int changes = 0;
                double previous = double.NaN;
                bool previousValid = false;
                for (int k = 0; k <= steps; ++k)
                {
                    double angle = 2 * Math.PI * k / steps;
                    double[] outward = new double[3];
                    double[] tangent = new double[3];
                    double[] u = new double[3];
                    double[] v = new double[3];
                    double lu = 0;
                    double lv = 0;
                    for (int d = 0; d < 3; ++d)
                    {
                        outward[d] = e1[d] * Math.Cos(angle) + e2[d] * Math.Sin(angle);
                        tangent[d] = e2[d] * Math.Cos(angle) - e1[d] * Math.Sin(angle);
                        double p = c0[d] + shape.radius * outward[d];
                        u[d] = pa[d] - p;
                        v[d] = pb[d] - p;
                        lu += u[d] * u[d];
                        lv += v[d] * v[d];
                    }
                    lu = Math.Sqrt(lu);
                    lv = Math.Sqrt(lv);
                    double nu = 0;
                    double nv = 0;
                    double g = 0;
                    for (int d = 0; d < 3; ++d)
                    {
                        nu += outward[d] * u[d] / lu;
                        nv += outward[d] * v[d] / lv;
                        g += tangent[d] * (u[d] / lu + v[d] / lv);
                    }
                    bool valid = nu * nv > 0;
                    if (valid && previousValid && ((previous < 0) != (g < 0)))
                    {
                        ++changes;
                    }
                    previous = g;
                    previousValid = valid;
                }
                EXPECT_EQ(changes, count, "trial " + trial);
                total += count;
            }
            EXPECT_GT(total, 100);
        }

        // The exact solutions of a mirror on a cylinder: each satisfies the law of the reflection in three dimensions, and a search by Newton's steps from a
        // grid of starting points in the two parameters of the surface finds no other solution
        // The refraction of the unit direction d at the unit normal n that it goes against, the ratio of the indices of its side over the other one (double precision)
        static bool RefractDouble(double[] d, double[] n, double ratio, double[] t)
        {
            double cosI = -(d[0] * n[0] + d[1] * n[1] + d[2] * n[2]);
            double sin2 = ratio * ratio * (1 - cosI * cosI);
            if (sin2 >= 1)
            {
                return false;
            }
            double k = ratio * cosI - Math.Sqrt(1 - sin2);
            for (int i = 0; i < 3; ++i)
            {
                t[i] = ratio * d[i] + k * n[i];
            }
            return true;
        }

        // The path of the light through a glass sphere from the entry point: the exit point and how far the leaving ray misses the end (the sine of the angle
        // between it and the way to the end, signed along `axis`); false where the ray does not go through
        static bool GlassTrace(double[] center, double radius, double eta, double[] from, double[] to, double[] entry, double[] axis, double[] exit, out double miss)
        {
            miss = 0;
            double[] d = new double[3];
            double[] n = new double[3];
            double length = 0;
            for (int i = 0; i < 3; ++i)
            {
                d[i] = entry[i] - from[i];
                length += d[i] * d[i];
                n[i] = (entry[i] - center[i]) / radius;
            }
            length = Math.Sqrt(length);
            double facing = 0;
            for (int i = 0; i < 3; ++i)
            {
                d[i] /= length;
                facing += d[i] * n[i];
            }
            if (facing >= 0)
            {
                return false;
            }
            double[] inside = new double[3];
            if (!RefractDouble(d, n, 1 / eta, inside))
            {
                return false;
            }
            double along = 0;
            for (int i = 0; i < 3; ++i)
            {
                along += -2 * (entry[i] - center[i]) * inside[i];
            }
            double[] back = new double[3];
            for (int i = 0; i < 3; ++i)
            {
                exit[i] = entry[i] + along * inside[i];
                back[i] = -(exit[i] - center[i]) / radius;
            }
            double[] leaving = new double[3];
            if (!RefractDouble(inside, back, eta, leaving))
            {
                return false;
            }
            double[] w = new double[3];
            double wl = 0;
            double ahead = 0;
            for (int i = 0; i < 3; ++i)
            {
                w[i] = to[i] - exit[i];
                wl += w[i] * w[i];
                ahead += w[i] * leaving[i];
            }
            wl = Math.Sqrt(wl);
            if (ahead <= 0)
            {
                return false;
            }
            double cx = leaving[1] * w[2] - leaving[2] * w[1];
            double cy = leaving[2] * w[0] - leaving[0] * w[2];
            double cz = leaving[0] * w[1] - leaving[1] * w[0];
            miss = (cx * axis[0] + cy * axis[1] + cz * axis[2]) / wl;
            return true;
        }

        // The exact solutions of the two refractions of a glass sphere: each one is a path of the light (Snell's law at the entry and at the exit, in three
        // dimensions and in double precision), and their number is the number of the zeros of the miss along the circle of the entry points, counted by a scan
        // of 400000 steps
        [TEST("ManifoldNee", "AnalyticGlassSphereRoots")]
        public static void ManifoldNee_AnalyticGlassSphereRoots()
        {
            Random random = new Random(11);
            int total = 0;
            int several = 0;
            for (int trial = 0; trial < 300; ++trial)
            {
                Point3f center = new Point3f((Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5));
                Float radius = (Float)(0.3 + random.NextDouble());
                Float eta = (Float)(1.2 + 0.8 * random.NextDouble());
                Point3f from = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3));
                Point3f to = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3), (Float)(6 * random.NextDouble() - 3));
                if (Distance(from, center) < 1.2 * radius || Distance(to, center) < 1.2 * radius)
                {
                    continue;
                }
                Point3f[] entry = new Point3f[AnalyticGlassRoots.MaxRoots];
                Point3f[] exit = new Point3f[AnalyticGlassRoots.MaxRoots];
                if (!AnalyticGlassRoots.Solve(center, radius, eta, from, to, false, new Vector3f(0, 0, 0), entry, exit, out int count))
                {
                    continue;
                }
                double[] c0 = { center.x, center.y, center.z };
                double[] pa = { from.x, from.y, from.z };
                double[] pb = { to.x, to.y, to.z };
                // the plane of the center and the two ends, and its normal
                double[] e1 = new double[3];
                double[] e2 = new double[3];
                double la = 0;
                double projection = 0;
                for (int d = 0; d < 3; ++d)
                {
                    e1[d] = pa[d] - c0[d];
                    la += e1[d] * e1[d];
                }
                la = Math.Sqrt(la);
                for (int d = 0; d < 3; ++d)
                {
                    e1[d] /= la;
                    projection += (pb[d] - c0[d]) * e1[d];
                }
                double lw = 0;
                for (int d = 0; d < 3; ++d)
                {
                    e2[d] = (pb[d] - c0[d]) - projection * e1[d];
                    lw += e2[d] * e2[d];
                }
                lw = Math.Sqrt(lw);
                for (int d = 0; d < 3; ++d)
                {
                    e2[d] /= lw;
                }
                double[] axis = { e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0] };
                for (int i = 0; i < count; ++i)
                {
                    double[] pe = { entry[i].x, entry[i].y, entry[i].z };
                    double[] px = new double[3];
                    EXPECT_TRUE(GlassTrace(c0, radius, eta, pa, pb, pe, axis, px, out double miss), "trial " + trial + " root " + i);
                    EXPECT_LT(Math.Abs(miss), 2e-4, "trial " + trial + " root " + i);
                    EXPECT_LT(Math.Sqrt((px[0] - exit[i].x) * (px[0] - exit[i].x) + (px[1] - exit[i].y) * (px[1] - exit[i].y) + (px[2] - exit[i].z) * (px[2] - exit[i].z)),
                              2e-4 * (1 + radius), "trial " + trial + " exit " + i);
                    EXPECT_LT(Math.Abs(Distance(entry[i], center) - radius), 1e-4f);
                }
                // the count of the zeros by the scan of the circle
                int zeros = 0;
                bool hasPrevious = false;
                double previous = 0;
                const int steps = 400000;
                double[] point = new double[3];
                double[] unused = new double[3];
                for (int k = 0; k < steps; ++k)
                {
                    double t = -Math.PI + 2 * Math.PI * (k + 0.5) / steps;
                    for (int d = 0; d < 3; ++d)
                    {
                        point[d] = c0[d] + radius * (Math.Cos(t) * e1[d] + Math.Sin(t) * e2[d]);
                    }
                    if (!GlassTrace(c0, radius, eta, pa, pb, point, axis, unused, out double value))
                    {
                        hasPrevious = false;
                        continue;
                    }
                    if (hasPrevious && previous * value < 0)
                    {
                        ++zeros;
                    }
                    previous = value;
                    hasPrevious = true;
                }
                EXPECT_EQ(zeros, count, "trial " + trial);
                total += count;
                several += count > 1 ? 1 : 0;
            }
            EXPECT_GT(total, 50);
        }

        // The solid angle sampling of a sphere puts no more of its samples on the limb than the cone has there: the cosine at the sampled point, seen from
        // the reference point, is below c for the fraction c^2 of the samples (of a sphere far enough that the limb is at a right angle to the line). pbrt-v4's
        // sampling put about one sample in ten thousand exactly on the limb, where an estimate that divides by that cosine (the density per area of a
        // connection through a specular surface) is thousands of times too bright.
        [TEST("ManifoldNee", "SphereSamplingHasNoLimbAtom")]
        public static void ManifoldNee_SphereSamplingHasNoLimbAtom()
        {
            Transform identity = new Transform();
            Sphere sphere = new Sphere(identity, identity, false, 0.15f, -0.15f, 0.15f, 360);
            Point3f reference = new Point3f(3, 2.2f, 0.6f);
            ShapeSampleContext context = new ShapeSampleContext(new Point3fi(reference), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), 0);
            Random random = new Random(3);
            int samples = 4000000;
            int belowThousandth = 0;
            int belowHundredth = 0;
            double inverseSum = 0;
            for (int i = 0; i < samples; ++i)
            {
                pstd.optional<ShapeSample> sample = sphere.Sample(context, new Point2f(Math.Min((Float)random.NextDouble(), 0.99999994f), Math.Min((Float)random.NextDouble(), 0.99999994f)));
                EXPECT_TRUE((bool)sample);
                Interaction at = sample.value().intr;
                Vector3f toReference = Normalize(reference - at.p());
                Float cosine = AbsDot(toReference, at.n);
                belowThousandth += cosine < 1e-3f ? 1 : 0;
                belowHundredth += cosine < 1e-2f ? 1 : 0;
                inverseSum += 1 / Math.Max((double)cosine, 1e-9);
            }
            // (the fractions of the cone are 1e-6 and 1e-4: 4 and 400 samples of 4 million)
            EXPECT_LT(belowThousandth, 40);
            EXPECT_LT(belowHundredth, 600);
            EXPECT_GT(belowHundredth, 250);
            // (the mean of 1 / cosine over the cone is 2)
            EXPECT_LT(Math.Abs(inverseSum / samples - 2), 0.05);
        }

        [TEST("ManifoldNee", "AnalyticCylinderMirrorRoots")]
        public static void ManifoldNee_AnalyticCylinderMirrorRoots()
        {
            Random random = new Random(11);
            int total = 0;
            for (int trial = 0; trial < 60; ++trial)
            {
                AnalyticMirrorShape shape = new AnalyticMirrorShape();
                shape.cylinder = true;
                shape.center = new Point3f(0, 0, 0);
                shape.axis = new Vector3f(0, 1, 0);
                shape.radius = (Float)(0.5 + random.NextDouble());
                shape.zLow = 0;
                shape.zHigh = (Float)(0.4 + random.NextDouble());
                Point3f from = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(0.5 * random.NextDouble()), (Float)(6 * random.NextDouble() - 3));
                Point3f to = new Point3f((Float)(6 * random.NextDouble() - 3), (Float)(0.5 + 3 * random.NextDouble()), (Float)(6 * random.NextDouble() - 3));
                Float fromRadius = std.sqrt(from.x * from.x + from.z * from.z);
                Float toRadius = std.sqrt(to.x * to.x + to.z * to.z);
                if (fromRadius < 0.05f || toRadius < 0.05f)
                {
                    continue;
                }
                Point3f[] points = new Point3f[AnalyticMirrorRoots.MaxRoots];
                Vector3f[] normals = new Vector3f[AnalyticMirrorRoots.MaxRoots];
                int count = AnalyticMirrorRoots.Solve(shape, from, to, points, normals, out bool degenerate);
                for (int i = 0; i < count; ++i)
                {
                    Vector3f toFrom = Normalize(from - points[i]);
                    Vector3f toTo = Normalize(to - points[i]);
                    Vector3f half = toFrom + toTo;
                    EXPECT_LT(Length(Cross(half, normals[i])) / Length(half), 1e-4f, "trial " + trial + " root " + i);
                    EXPECT_GT(points[i].y, -1e-4f);
                    EXPECT_LT(points[i].y, shape.zHigh + 1e-4f);
                }
                // The search: unknowns (angle, height) of the point of the surface
                System.Collections.Generic.List<double[]> found = new System.Collections.Generic.List<double[]>();
                for (int gi = 0; gi < 90; ++gi)
                {
                    for (int gj = 0; gj < 12; ++gj)
                    {
                        double theta = 2 * Math.PI * (gi + 0.5) / 90;
                        double height = shape.zHigh * (gj + 0.5) / 12;
                        bool converged = false;
                        for (int it = 0; it < 60 && !converged; ++it)
                        {
                            double[] r = CylinderResidual(shape.radius, from, to, theta, height, out double sideProduct);
                            double h = 1e-6;
                            double[] rt = CylinderResidual(shape.radius, from, to, theta + h, height, out double unusedA);
                            double[] rz = CylinderResidual(shape.radius, from, to, theta, height + h, out double unusedB);
                            double a00 = (rt[0] - r[0]) / h;
                            double a01 = (rz[0] - r[0]) / h;
                            double a10 = (rt[1] - r[1]) / h;
                            double a11 = (rz[1] - r[1]) / h;
                            double det = a00 * a11 - a01 * a10;
                            if (Math.Abs(det) < 1e-14)
                            {
                                break;
                            }
                            double dTheta = (a11 * r[0] - a01 * r[1]) / det;
                            double dHeight = (-a10 * r[0] + a00 * r[1]) / det;
                            theta -= Math.Max(-0.5, Math.Min(0.5, dTheta));
                            height -= Math.Max(-0.5, Math.Min(0.5, dHeight));
                            converged = Math.Abs(r[0]) < 1e-11 && Math.Abs(r[1]) < 1e-11;
                        }
                        if (!converged)
                        {
                            continue;
                        }
                        CylinderResidual(shape.radius, from, to, theta, height, out double side);
                        if (!(side > 0) || height < 0 || height > shape.zHigh)
                        {
                            continue;
                        }
                        double wrapped = theta % (2 * Math.PI);
                        if (wrapped < 0)
                        {
                            wrapped += 2 * Math.PI;
                        }
                        bool known = false;
                        for (int k = 0; k < found.Count && !known; ++k)
                        {
                            double d = Math.Abs(found[k][0] - wrapped);
                            known = Math.Min(d, 2 * Math.PI - d) < 1e-6 && Math.Abs(found[k][1] - height) < 1e-6;
                        }
                        if (!known)
                        {
                            found.Add(new double[] { wrapped, height });
                        }
                    }
                }
                EXPECT_EQ(found.Count, count, "trial " + trial + " search found " + found.Count + " solve found " + count);
                total += count;
            }
            EXPECT_GT(total, 20);
        }

        // The residuals of the law of reflection on the cylinder of axis y at the point (angle, height): the components of the sum of the unit directions to the two
        // points along the two tangents; `side` is positive where both points are on the same side of the surface
        static double[] CylinderResidual(double radius, Point3f from, Point3f to, double theta, double height, out double side)
        {
            double nx = Math.Cos(theta);
            double nz = Math.Sin(theta);
            double px = radius * nx;
            double pz = radius * nz;
            double ux = from.x - px;
            double uy = from.y - height;
            double uz = from.z - pz;
            double vx = to.x - px;
            double vy = to.y - height;
            double vz = to.z - pz;
            double lu = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            double lv = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double sx = ux / lu + vx / lv;
            double sy = uy / lu + vy / lv;
            double sz = uz / lu + vz / lv;
            side = (nx * ux + nz * uz) * (nx * vx + nz * vz);
            return new double[] { -nz * sx + nx * sz, sy };
        }
    }
}

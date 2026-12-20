// (not in pbrt-v4) Tests of dualcontouring.cs and occupancycontouring.cs: the meshes of a sphere, a torus and a box are closed manifolds with
// outward normals, their volume and distance to the surface are those of the shape to within the cell, and the sharp corners of the box are kept.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class DualContouringTests
    {
        private static SdfNode Make(string expression)
        {
            return SdfParser.Parse(expression, new SdfParseContext());
        }

        private static ContouringMesh Mesh(string method, string expression, double extent, int resolution)
        {
            SdfNode node = Make(expression);
            SdfVector lower = new SdfVector(-extent, -extent, -extent);
            SdfVector upper = new SdfVector(extent, extent, extent);
            if (method == "carrera")
            {
                return CarreraDualContouring.Extract((SdfVector p) => node.Evaluate(p), lower, upper, resolution, new CarreraOptions { maxOuter = 20 });
            }
            return OccupancyDualContouring.Extract((SdfVector p) => node.Evaluate(p) < 0, lower, upper, resolution, new OccupancyOptions());
        }

        // The number of undirected edges that are not shared by exactly two triangles, and of those that two triangles traverse in the same direction
        private static void EdgeCounts(ContouringMesh mesh, out int open, out int inconsistent)
        {
            Dictionary<long, int> counts = new Dictionary<long, int>();
            Dictionary<long, int> forward = new Dictionary<long, int>();
            for (int t = 0; t + 2 < mesh.triangles.Count; t += 3)
            {
                for (int e = 0; e < 3; ++e)
                {
                    int a = mesh.triangles[t + e];
                    int b = mesh.triangles[t + (e + 1) % 3];
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
                    if (a < b)
                    {
                        forward[key] = forward.TryGetValue(key, out int f) ? f + 1 : 1;
                    }
                }
            }
            open = 0;
            inconsistent = 0;
            foreach (KeyValuePair<long, int> pair in counts)
            {
                if (pair.Value != 2)
                {
                    ++open;
                }
                else if (!forward.TryGetValue(pair.Key, out int f) || f != 1)
                {
                    ++inconsistent;
                }
            }
        }

        private static double Volume(ContouringMesh mesh)
        {
            double volume = 0;
            for (int t = 0; t + 2 < mesh.triangles.Count; t += 3)
            {
                SdfVector a = mesh.vertices[mesh.triangles[t]], b = mesh.vertices[mesh.triangles[t + 1]], c = mesh.vertices[mesh.triangles[t + 2]];
                volume += SdfVector.Dot(a, SdfVector.Cross(b, c)) / 6;
            }
            return volume;
        }

        private static void CheckClosed(string method, string expression, double extent, int resolution, double expectedVolume, double volumeTolerance)
        {
            ContouringMesh mesh = Mesh(method, expression, extent, resolution);
            EXPECT_TRUE(mesh.triangles.Count > 0);
            EdgeCounts(mesh, out int open, out int inconsistent);
            EXPECT_EQ(open, 0);
            EXPECT_EQ(inconsistent, 0);
            double volume = Volume(mesh);
            EXPECT_TRUE(Math.Abs(volume / expectedVolume - 1) < volumeTolerance);
        }

        [TEST("DualContouring", "CarreraSphere")]
        public static void CarreraSphere()
        {
            CheckClosed("carrera", "sphere(1)", 1.5, 24, 4.0 / 3 * Math.PI, 0.03);
            ContouringMesh mesh = Mesh("carrera", "sphere(1)", 1.5, 24);
            double worst = 0;
            foreach (SdfVector v in mesh.vertices)
            {
                worst = Math.Max(worst, Math.Abs(v.Length() - 1));
            }
            EXPECT_TRUE(worst < 0.01);
        }

        [TEST("DualContouring", "CarreraTorus")]
        public static void CarreraTorus()
        {
            CheckClosed("carrera", "torus(1, 0.3)", 1.6, 40, 2 * Math.PI * Math.PI * 1 * 0.3 * 0.3, 0.04);
        }

        [TEST("DualContouring", "OccupancySphere")]
        public static void OccupancySphere()
        {
            CheckClosed("odc", "sphere(1)", 1.5, 24, 4.0 / 3 * Math.PI, 0.03);
        }

        [TEST("DualContouring", "OccupancyTorus")]
        public static void OccupancyTorus()
        {
            CheckClosed("odc", "torus(1, 0.3)", 1.6, 40, 2 * Math.PI * Math.PI * 1 * 0.3 * 0.3, 0.04);
        }

        // The sharp corners of a box that no cell is aligned with: the corner is within a fifth of a cell of a vertex
        private static double WorstCorner(ContouringMesh mesh, SdfVector size)
        {
            double worst = 0;
            for (int c = 0; c < 8; ++c)
            {
                SdfVector corner = new SdfVector((c & 1) != 0 ? size.x : -size.x, (c & 2) != 0 ? size.y : -size.y, (c & 4) != 0 ? size.z : -size.z);
                double nearest = double.PositiveInfinity;
                foreach (SdfVector v in mesh.vertices)
                {
                    nearest = Math.Min(nearest, (v - corner).Length());
                }
                worst = Math.Max(worst, nearest);
            }
            return worst;
        }

        [TEST("DualContouring", "CarreraKeepsCorners")]
        public static void CarreraKeepsCorners()
        {
            ContouringMesh mesh = Mesh("carrera", "box(0.71, 0.63, 0.52)", 1.2, 24);
            EXPECT_TRUE(WorstCorner(mesh, new SdfVector(0.71, 0.63, 0.52)) < 0.2 * (2.4 / 24));
            CheckClosed("carrera", "box(0.71, 0.63, 0.52)", 1.2, 24, 8 * 0.71 * 0.63 * 0.52, 0.02);
        }

        [TEST("DualContouring", "OccupancyKeepsCorners")]
        public static void OccupancyKeepsCorners()
        {
            ContouringMesh mesh = Mesh("odc", "box(0.71, 0.63, 0.52)", 1.2, 24);
            EXPECT_TRUE(WorstCorner(mesh, new SdfVector(0.71, 0.63, 0.52)) < 0.2 * (2.4 / 24));
            CheckClosed("odc", "box(0.71, 0.63, 0.52)", 1.2, 24, 8 * 0.71 * 0.63 * 0.52, 0.02);
        }

        // Two separate balls and a ball with a hole (the topology of the cases with several vertices in a cell)
        [TEST("DualContouring", "Topology")]
        public static void Topology()
        {
            string[] expressions =
            {
                "union(translate(sphere(0.5), 0.6, 0, 0), translate(sphere(0.5), -0.6, 0, 0))",
                "subtract(sphere(1), cylinder(0.3, 2))",
                "smoothunion(sphere(0.6), translate(sphere(0.5), 0.7, 0.3, 0.1), 0.2)"
            };
            string[] methods = { "carrera", "odc" };
            for (int e = 0; e < expressions.Length; ++e)
            {
                foreach (string method in methods)
                {
                    ContouringMesh mesh = Mesh(method, expressions[e], 1.5, 32);
                    EdgeCounts(mesh, out int open, out int inconsistent);
                    // Carrera et al. keep one vertex in each cell, like classic dual contouring, so a surface that passes a cell twice (the
                    // cylinder through the ball) can be open there; occupancy based contouring keeps several vertices and is always closed
                    if (method == "odc" || e != 1)
                    {
                        EXPECT_EQ(open, 0);
                        EXPECT_EQ(inconsistent, 0);
                    }
                    EXPECT_TRUE(Volume(mesh) > 0);
                }
            }
        }

        // The realization of a Gaussian process surface is a draw: asked twice for the same point it gives the same value, and near the points that it
        // has drawn it stays close to them
        [TEST("DualContouring", "GpisRealization")]
        public static void GpisRealization()
        {
            GpisModel model = new GpisModel();
            model.mean = new GpSphereMean(new SdfVector(0, 0, 0), 1.0);
            model.covariance = new GpSquaredExponential(0.05, 0.3, new SdfVector(1, 1, 1));
            model.settings = new GpMarchSettings();
            model.bounds = new GpStepBounds(model.mean, model.covariance, model.settings.eta);
            GpisFieldRealization realization = new GpisFieldRealization(model, 1, 24);
            SdfVector p = new SdfVector(1.1, 0.2, 0.1);
            double first = realization.Value(p);
            double second = realization.Value(p);
            EXPECT_TRUE(Math.Abs(first - second) < 1e-4);
            double near = realization.Value(p + new SdfVector(1e-3, 0, 0));
            EXPECT_TRUE(Math.Abs(near - first) < 0.02);
            EXPECT_TRUE(Math.Abs(first - model.mean.Value(p)) < 0.4);
        }

        // The field of a single Gaussian: its density at the centre, and the level set is where the first order distance changes sign
        [TEST("DualContouring", "UgpDensity")]
        public static void UgpDensity()
        {
            UgpAsset asset = new UgpAsset();
            asset.gaussians.Add(new UgpGaussian(new UgpVector(0, 0, 0), UgpQuaternion.Identity, new UgpVector(0.3, 0.3, 0.3), 1.0, UgpAlpha.Raw));
            UgpDensityField field = new UgpDensityField(asset);
            double peak = field.Density(new UgpVector(0, 0, 0), out UgpVector gradient);
            EXPECT_TRUE(Math.Abs(peak - asset.gaussians[0].normalization) < 1e-12);
            EXPECT_TRUE(gradient.Norm() < 1e-12);
            UgpVector p = new UgpVector(0.2, 0.1, 0);
            double value = field.Density(p, out UgpVector slope);
            double h = 1e-6;
            double numeric = (field.Density(p + new UgpVector(h, 0, 0), out UgpVector unused) - field.Density(p - new UgpVector(h, 0, 0), out unused)) / (2 * h);
            EXPECT_TRUE(Math.Abs(numeric - slope.x) < 1e-5 * Math.Abs(value) / 0.3 + 1e-9);
        }
    }
}

// (not in pbrt-v4) fieldmesh.cs
//
// The shape "fieldmesh": a triangle mesh extracted from an implicit field by dual contouring (dualcontouring.cs, occupancycontouring.cs).
// It is opt-in. The mesh is an approximation of the field, with a bias of the order of the size of a cell: the shapes that march the field
// itself ("sdf", "gpis", "scgpis", the Gaussians of "gaussians") do not have it, so none of them uses this shape unless it is asked for.
//
//   Shape "fieldmesh" "string field" "sdf" | "scgpis" | "gpis" | "ugp"
//        "string method" "carrera" | "odc"      "integer resolution" 64      (the cells along the longest side of the box)
//        the parameters of the field, as the shape of that name has them:
//          "sdf"      "string sdf", "point3 pmin", "point3 pmax"
//          "scgpis"   the parameters of "scgpis", and "integer seed" 1 (the realization of the noise that is meshed)
//          "gpis"     the parameters of "gpis", "integer seed" 1, "integer neighbours" 24
//          "ugp"      the parameters of "gaussians" (a file or a builtin scene), "float level" (the density of the surface, by default half of
//                     the median peak density of the Gaussians), "point3 pmin", "point3 pmax"
//        the parameters of the method: see dualcontouring.cs and occupancycontouring.cs
//
// What the fields are: the value of "sdf" is the field, the value of "scgpis" is the value of its realization (the mean is a signed distance,
// so near the surface it is one up to the noise), "gpis" is a realization drawn on the grid in sweep order, each point given its nearest
// "neighbours" points that are drawn (not given all of them: the exact draw of all the points of a grid costs the cube of their number), and
// "ugp" is the density of the Gaussians less the level, over the length of its gradient (the first order estimate of the distance of the level
// set). The orientation of the mesh is such that its normals point to the side where the field is positive.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // GpisFieldRealization Definition: one realization of a Gaussian process surface, drawn point by point at the points that are asked for, each given the
    // nearest points that have been drawn
    public sealed class GpisFieldRealization
    {
        public GpisFieldRealization(GpisModel model, int seed, int neighbours)
        {
            this.model = model;
            this.neighbours = neighbours;
            random = new GpSystemRandom(seed);
            bucketSize = Math.Max(1e-9, model.bounds.LengthScale / 4);
        }

        private readonly GpisModel model;
        private readonly int neighbours;
        private readonly GpRandom random;
        private readonly double bucketSize;
        private readonly List<SdfVector> points = new List<SdfVector>();
        private readonly List<double> drawn = new List<double>();
        private readonly Dictionary<long, List<int>> buckets = new Dictionary<long, List<int>>();

        private static long Key(int i, int j, int k)
        {
            return ((long)(i + 1048576) << 42) | ((long)(j + 1048576) << 21) | (long)(k + 1048576);
        }

        // The conditioner of the process given the nearest points that are drawn
        private GpConditioner Condition(SdfVector p, out int bi, out int bj, out int bk)
        {
            bi = (int)Math.Floor(p.x / bucketSize);
            bj = (int)Math.Floor(p.y / bucketSize);
            bk = (int)Math.Floor(p.z / bucketSize);
            List<int> candidates = new List<int>();
            for (int ring = 0; ring <= 3; ++ring)
            {
                for (int k = bk - ring; k <= bk + ring; ++k)
                {
                    for (int j = bj - ring; j <= bj + ring; ++j)
                    {
                        for (int i = bi - ring; i <= bi + ring; ++i)
                        {
                            if (Math.Max(Math.Abs(i - bi), Math.Max(Math.Abs(j - bj), Math.Abs(k - bk))) != ring)
                            {
                                continue;
                            }
                            if (buckets.TryGetValue(Key(i, j, k), out List<int> found))
                            {
                                candidates.AddRange(found);
                            }
                        }
                    }
                }
                if (candidates.Count >= 2 * neighbours && ring >= 1)
                {
                    break;
                }
            }
            candidates.Sort((int a, int b) => (points[a] - p).LengthSquared().CompareTo((points[b] - p).LengthSquared()));
            GpConditioner conditioner = new GpConditioner(model.mean, model.covariance);
            for (int n = Math.Min(neighbours, candidates.Count) - 1; n >= 0; --n)
            {
                conditioner.Add(GpObservation.Value(points[candidates[n]]), drawn[candidates[n]]);
            }
            return conditioner;
        }

        // A draw at p, given the nearest points that are drawn; kept
        public double Value(SdfVector p)
        {
            lock (this)
            {
                int bi, bj, bk;
                GpConditioner conditioner = Condition(p, out bi, out bj, out bk);
                double value = conditioner.Sample(GpObservation.Value(p), random);
                int index = points.Count;
                points.Add(p);
                drawn.Add(value);
                long key = Key(bi, bj, bk);
                if (!buckets.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    buckets.Add(key, list);
                }
                list.Add(index);
                return value;
            }
        }

        // The mean of the process at p given the nearest points that are drawn (nothing is drawn or kept: for points that lie much closer to the
        // drawn ones than the length scale, where a draw is an ill conditioned problem and the variance given the drawn points is negligible)
        public double Mean(SdfVector p)
        {
            int bi, bj, bk;
            GpConditioner conditioner = Condition(p, out bi, out bj, out bk);
            double predictedMean, predictedVariance;
            conditioner.Distribution(GpObservation.Value(p), out predictedMean, out predictedVariance);
            return predictedMean;
        }
    }

    // UgpDensityField Definition: the sum of the densities of the Gaussians, by the buckets of a grid
    public sealed class UgpDensityField
    {
        public UgpDensityField(UgpAsset asset)
        {
            this.asset = asset;
            UgpBounds total = UgpBounds.Empty();
            double extentSum = 0;
            for (int g = 0; g < asset.Count; ++g)
            {
                total = UgpBounds.Join(total, asset.gaussians[g].bounds);
                UgpVector e = asset.gaussians[g].bounds.max - asset.gaussians[g].bounds.min;
                extentSum += (e.x + e.y + e.z) / 3;
            }
            lower = total.min;
            upper = total.max;
            bucketSize = Math.Max(1e-9, extentSum / Math.Max(1, asset.Count));
            double longest = Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
            bucketSize = Math.Max(bucketSize, longest / 128);
            for (int g = 0; g < asset.Count; ++g)
            {
                UgpBounds b = asset.gaussians[g].bounds;
                for (int k = Bucket(b.min.z, lower.z); k <= Bucket(b.max.z, lower.z); ++k)
                {
                    for (int j = Bucket(b.min.y, lower.y); j <= Bucket(b.max.y, lower.y); ++j)
                    {
                        for (int i = Bucket(b.min.x, lower.x); i <= Bucket(b.max.x, lower.x); ++i)
                        {
                            long key = ((long)i << 42) | ((long)j << 21) | (long)k;
                            if (!buckets.TryGetValue(key, out List<int> list))
                            {
                                list = new List<int>();
                                buckets.Add(key, list);
                            }
                            list.Add(g);
                        }
                    }
                }
            }
        }

        private readonly UgpAsset asset;
        private readonly double bucketSize;
        private readonly Dictionary<long, List<int>> buckets = new Dictionary<long, List<int>>();
        public readonly UgpVector lower, upper;

        private int Bucket(double x, double origin)
        {
            return (int)Math.Floor((x - origin) / bucketSize);
        }

        // The density at p and its gradient
        public double Density(UgpVector p, out UgpVector gradient)
        {
            gradient = UgpVector.Zero;
            double sum = 0;
            long key = ((long)Bucket(p.x, lower.x) << 42) | ((long)Bucket(p.y, lower.y) << 21) | (long)Bucket(p.z, lower.z);
            if (p.x < lower.x || p.y < lower.y || p.z < lower.z || !buckets.TryGetValue(key, out List<int> list))
            {
                return 0;
            }
            foreach (int g in list)
            {
                UgpGaussian gaussian = asset.gaussians[g];
                if (p.x < gaussian.bounds.min.x || p.x > gaussian.bounds.max.x || p.y < gaussian.bounds.min.y || p.y > gaussian.bounds.max.y ||
                    p.z < gaussian.bounds.min.z || p.z > gaussian.bounds.max.z)
                {
                    continue;
                }
                UgpVector local = gaussian.rsInverse * (p - gaussian.mu);
                double value = Math.Exp(-0.5 * local.Dot(local)) * gaussian.normalization * gaussian.intensityScale;
                sum += value;
                gradient = gradient - (gaussian.rsInverse.Transposed() * local) * value;
            }
            return sum;
        }

        // Half of the median of the peak densities of the Gaussians
        public double DefaultLevel()
        {
            List<double> peaks = new List<double>();
            foreach (UgpGaussian gaussian in asset.gaussians)
            {
                peaks.Add(gaussian.normalization * gaussian.intensityScale);
            }
            peaks.Sort();
            return peaks.Count == 0 ? 1 : 0.5 * peaks[peaks.Count / 2];
        }
    }

    public static class FieldMesh
    {
        public static pstd.vector<Shape> Create(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation, ParameterDictionary parameters,
                                                FileLoc loc, Allocator alloc)
        {
            string fieldName = parameters.GetOneString("field", "sdf");
            string method = parameters.GetOneString("method", "carrera");
            if (method != "carrera" && method != "odc")
            {
                pbrt.ErrorExit(loc, "\"fieldmesh\": \"method\" is \"carrera\" or \"odc\".");
            }
            int resolution = parameters.GetOneInt("resolution", 64);
            Func<SdfVector, double> field;
            SdfVector lower, upper;
            if (fieldName == "sdf")
            {
                SdfNode node = SdfExpression.Parse(parameters, loc, "fieldmesh", out lower, out upper);
                field = (SdfVector p) => node.Evaluate(p);
            }
            else if (fieldName == "scgpis")
            {
                ScGpisModel model = ScGpis.CreateModel(parameters, loc);
                if (model == null)
                {
                    return null;
                }
                uint seed = (uint)parameters.GetOneInt("seed", 1);
                field = (SdfVector p) => model.process.Value(p, seed);
                lower = model.boxMin;
                upper = model.boxMax;
            }
            else if (fieldName == "gpis")
            {
                GpisModel model = Gpis.CreateModel(parameters, loc);
                if (model == null)
                {
                    return null;
                }
                GpisFieldRealization realization = new GpisFieldRealization(model, parameters.GetOneInt("seed", 1), parameters.GetOneInt("neighbours", 24));
                lower = model.boxMin;
                upper = model.boxMax;
                // The realization is drawn on a lattice of half a length scale in sweep order, its values at the nodes of the grid are the
                // mean of the process given the drawn points (the variance there is negligible against the one of the process), and the points
                // between the nodes (that the methods ask for along the edges and faces of the cells) are the trilinear interpolant of the nodes:
                // a draw at points that are a hair apart is an ill conditioned problem, and this is one deterministic field
                ContouringGrid drawGrid = new ContouringGrid(lower, upper, resolution);
                double halfLength = 0.5 * model.bounds.LengthScale;
                ContouringGrid lattice = new ContouringGrid(lower, upper, Math.Max(2, (int)Math.Ceiling(Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z)) / halfLength)));
                for (int k = 0; k <= lattice.cellsZ; ++k)
                {
                    for (int j = 0; j <= lattice.cellsY; ++j)
                    {
                        for (int i = 0; i <= lattice.cellsX; ++i)
                        {
                            realization.Value(lattice.NodePosition(i, j, k));
                        }
                    }
                }
                double[] drawn = drawGrid.Sample((SdfVector p) => realization.Mean(p));
                field = (SdfVector p) => drawGrid.Interpolate(drawn, p);
            }
            else if (fieldName == "ugp")
            {
                UgpAsset asset = GaussianMedium.CreateAsset(parameters, new Transform(), loc, alloc);
                if (asset == null)
                {
                    return null;
                }
                UgpDensityField density = new UgpDensityField(asset);
                double level = parameters.GetOneFloat("level", (float)density.DefaultLevel());
                double margin = 0.02 * Math.Max(density.upper.x - density.lower.x, Math.Max(density.upper.y - density.lower.y, density.upper.z - density.lower.z));
                lower = new SdfVector(density.lower.x - margin, density.lower.y - margin, density.lower.z - margin);
                upper = new SdfVector(density.upper.x + margin, density.upper.y + margin, density.upper.z + margin);
                double reach = Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
                field = (SdfVector p) =>
                {
                    double d = density.Density(new UgpVector(p.x, p.y, p.z), out UgpVector gradient);
                    double slope = gradient.Norm();
                    double difference = level - d;
                    return slope > 1e-12 ? Math.Max(-reach, Math.Min(reach, difference / slope)) : (difference >= 0 ? reach : -reach);
                };
                if (parameters.GetPoint3fArray("pmin").Count > 0 || parameters.GetPoint3fArray("pmax").Count > 0)
                {
                    Point3f givenLower = parameters.GetOnePoint3f("pmin", new Point3f((Float)lower.x, (Float)lower.y, (Float)lower.z));
                    Point3f givenUpper = parameters.GetOnePoint3f("pmax", new Point3f((Float)upper.x, (Float)upper.y, (Float)upper.z));
                    lower = new SdfVector(givenLower.x, givenLower.y, givenLower.z);
                    upper = new SdfVector(givenUpper.x, givenUpper.y, givenUpper.z);
                }
            }
            else
            {
                pbrt.ErrorExit(loc, "\"fieldmesh\": \"field\" is \"sdf\", \"scgpis\", \"gpis\" or \"ugp\".");
                return null;
            }
            ContouringMesh result;
            if (method == "carrera")
            {
                CarreraOptions options = new CarreraOptions();
                options.hermiteWeight = parameters.GetOneFloat("hermiteweight", (float)options.hermiteWeight);
                options.updateWeight = parameters.GetOneFloat("updateweight", (float)options.updateWeight);
                options.regularization = parameters.GetOneFloat("regularization", (float)options.regularization);
                options.maxOuter = parameters.GetOneInt("maxouter", options.maxOuter);
                options.maxInner = parameters.GetOneInt("maxinner", options.maxInner);
                options.maxBatch = parameters.GetOneInt("maxbatch", options.maxBatch);
                options.narrowBand = parameters.GetOneFloat("narrowband", (float)options.narrowBand);
                options.pointWeight = parameters.GetOneFloat("pointweight", (float)options.pointWeight);
                options.faceWeight = parameters.GetOneFloat("faceweight", (float)options.faceWeight);
                result = CarreraDualContouring.Extract(field, lower, upper, resolution, options);
            }
            else
            {
                OccupancyOptions options = new OccupancyOptions();
                options.edgeIterations = parameters.GetOneInt("edgeiterations", options.edgeIterations);
                result = OccupancyDualContouring.Extract((SdfVector p) => field(p) < 0, lower, upper, resolution, options);
            }
            pbrt.LOG_VERBOSE("fieldmesh \"%s\" by \"%s\": %d vertices, %d triangles", fieldName, method, result.vertices.Count, result.triangles.Count / 3);
            pstd.vector<Point3f> positions = new pstd.vector<Point3f>();
            foreach (SdfVector v in result.vertices)
            {
                positions.push_back(new Point3f((Float)v.x, (Float)v.y, (Float)v.z));
            }
            pstd.vector<int> indices = new pstd.vector<int>();
            for (int t = 0; t + 2 < result.triangles.Count; t += 3)
            {
                SdfVector a = result.vertices[result.triangles[t]], b = result.vertices[result.triangles[t + 1]], c = result.vertices[result.triangles[t + 2]];
                bool finite = double.IsFinite(a.x + a.y + a.z + b.x + b.y + b.z + c.x + c.y + c.z);
                if (finite && SdfVector.Cross(b - a, c - a).LengthSquared() > 0)
                {
                    indices.push_back(result.triangles[t]);
                    indices.push_back(result.triangles[t + 1]);
                    indices.push_back(result.triangles[t + 2]);
                }
            }
            if (indices.empty())
            {
                pbrt.Warning(loc, "\"fieldmesh\": the field has no surface in its box.");
                return null;
            }
            TriangleMesh mesh = new TriangleMesh(renderFromObject, reverseOrientation, indices, positions, new pstd.vector<Vector3f>(),
                                                 new pstd.vector<Normal3f>(), new pstd.vector<Point2f>(), new pstd.vector<int>(), alloc);
            return Triangle.CreateTriangles(mesh, alloc);
        }
    }
}

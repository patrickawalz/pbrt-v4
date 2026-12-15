// (not in pbrt-v4) geometrysampling.cs
//
// Hierarchical geometry sampling: Garcia-Pueyo, Monzon, Jarabo and Munoz 2026, "One-more-vertex Next-Event Estimation with Hierarchical
// Geometry Sampling". A point x_n is sampled on the surfaces of the scene for a path vertex x_s and a point x_e of a light, with a density
// that follows the light that the path x_s, x_n, x_e carries, by a walk down a bounding volume hierarchy of the surfaces whose nodes hold
// statistics of what is below them (section 4):
//
//   - where the surfaces are: their area, and the mean and the covariance of their points (a Gaussian), from which seven points of the
//     unscented transform are taken, or the mean alone for a node that is small as seen from x_s and from x_e;
//   - how they face: the sum of their normals by area, a von Mises-Fisher distribution;
//   - what they are made of: the mean diffuse albedo, the mean reflectance at normal incidence and the mean square roughness.
//
// The weight of a node (eq. 21) is its area times the mean, over those points x', of
//     f_s(x_s -> x') |cos_s|  /  |x_s - x'|^2   *   (rho_d / pi  P(theta_s, theta_e, phi, kappa_n)  +  F G vMF(h | mu_n, kappa_conv))   *   E(x'),
// with E the light that arrives at x' from the light (the emission and the two factors of the geometry at its end of the path), P the fitted polynomial of the cosine-weighted integral of the distribution of the normals (the coefficients are those of the
// authors' code), kappa_conv the harmonic combination of the concentrations of the normals and of the microfacets (eq. 19), F Schlick's
// approximation, G the masking of GGX about the mean normal. A child is taken with the probability of its weight among the two (eq. 8); in
// a leaf a surface is taken by its area and a point of it uniformly. The density of a point is the product (eq. 9), by area.
//
// What differs from the authors' implementation (Mitsuba 0.6, triangles only):
//   - every shape that is not instanced, not animated and has a material and no alpha texture is a primitive (a shape that is not a polygon
//     has its statistics from points sampled on it);
//   - the statistics of a material are measured from its scattering function at normal incidence, once per material (the authors read the
//     parameters of a principled BSDF at every triangle), so that any material of the renderer has them;
//   - the light that arrives at a point of a node is what the light's own sample from that point gives (so that the cone of a spot light,
//     the size of a surface that emits and the like are in the weight);
//   - a surface scatters on both of its sides, so the weight has the distribution of the normals and its mirror image;
//   - the directional part of the weight has a floor (0.01), so that no node with light and surfaces is left with a weight of zero by the
//     fit of the polynomial, and a node without light at its mean is asked at its other points;
//   - the surface of a leaf is found by a search in the running sum of the areas of the leaf, not by an alias table.
// None of these touches the estimate: the weight only decides the density, and the density of the point that was taken is exact.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class Shape
    {
        // The index of the shape among the primitives of the geometry sampler, -1 if it is not one
        public int geometryIndex = -1;
    }

    // GeometryCollector Definition
    // The shapes of the scene that the sampler can take a point on, with their materials
    public sealed class GeometryCollector
    {
        public void Add(Shape shape, Material material)
        {
            if (shape is Triangle triangle && triangle.Deforms())
            {
                return;
            }
            shapes.Add(shape);
            materials.Add(material);
        }

        public readonly List<Shape> shapes = new List<Shape>();
        public readonly List<Material> materials = new List<Material>();
    }

    // GeometrySampler Definition
    public sealed unsafe class GeometrySampler
    {
        // The scattering at the path vertex towards a direction, times the cosine there, as one number
        public delegate double Scatter(Vector3f direction);

        // The light that arrives at a point from the light of the connection, as one number, with its direction there and the square of the
        // distance to the point of the light that it comes from (infinite for a light without a position)
        public delegate double Arriving(Point3f at, out Vector3f toLight, out Point3f lightPoint, out double distanceSquared);

        struct Node
        {
            // (a leaf: count > 0, and the first of its primitives; an inner node: its second child, the first one is the next node)
            public int first, count, second;
            public double area;
            public double meanX, meanY, meanZ, trace;
            // The seven points of the unscented transform and their weights
            public fixed double px[7];
            public fixed double py[7];
            public fixed double pz[7];
            public fixed double weight[7];
            public double normalX, normalY, normalZ, kappaNormal, kappaConvolved, expKappa;
            public double diffuse, reflectance, alpha;
        }

        struct Statistics
        {
            public double area;
            public double sx, sy, sz;
            public double m00, m01, m02, m11, m12, m22;
            public double nx, ny, nz;
            public double diffuse, reflectance, alphaSquared;

            public void Add(in Statistics o)
            {
                area += o.area;
                sx += o.sx;
                sy += o.sy;
                sz += o.sz;
                m00 += o.m00;
                m01 += o.m01;
                m02 += o.m02;
                m11 += o.m11;
                m12 += o.m12;
                m22 += o.m22;
                nx += o.nx;
                ny += o.ny;
                nz += o.nz;
                diffuse += o.diffuse;
                reflectance += o.reflectance;
                alphaSquared += o.alphaSquared;
            }

            // (a point of the weight w: to the sums of the points and of their outer products)
            public void AddPoint(Point3f p, double w)
            {
                sx += w * p.x;
                sy += w * p.y;
                sz += w * p.z;
                m00 += w * p.x * p.x;
                m01 += w * p.x * p.y;
                m02 += w * p.x * p.z;
                m11 += w * p.y * p.y;
                m12 += w * p.y * p.z;
                m22 += w * p.z * p.z;
            }
        }

        // The sampler of the surfaces below `aggregate`, null if there are none. `maxDepth`: the deepest level of the hierarchy (16);
        // `threshold`: a node whose covariance has a trace below this times the square of its distance (to the nearer of the two points)
        // is one point (pi / 100)
        public static GeometrySampler Create(Primitive aggregate, int maxDepth, double threshold)
        {
            GeometryCollector collector = new GeometryCollector();
            aggregate.CollectGeometry(collector);
            if (collector.shapes.Count == 0)
            {
                return null;
            }
            return new GeometrySampler(collector, maxDepth, threshold);
        }

        GeometrySampler(GeometryCollector collector, int maxDepth, double threshold)
        {
            this.maxDepth = maxDepth;
            this.threshold = threshold;
            int n = collector.shapes.Count;
            Shape[] given = collector.shapes.ToArray();
            Statistics[] statistics = new Statistics[n];
            Bounds3f[] boxes = new Bounds3f[n];
            Point3f[] centres = new Point3f[n];
            Dictionary<Material, double[]> measured = new Dictionary<Material, double[]>();
            Point3f[] corners = new Point3f[8];
            for (int i = 0; i < n; ++i)
            {
                boxes[i] = given[i].Bounds();
                centres[i] = boxes[i].pMin + boxes[i].Diagonal() * 0.5f;
                statistics[i] = ShapeStatistics(given[i], corners);
                if (!measured.TryGetValue(collector.materials[i], out double[] m))
                {
                    m = Measure(given[i], collector.materials[i]);
                    measured.Add(collector.materials[i], m);
                }
                statistics[i].diffuse = statistics[i].area * m[0];
                statistics[i].reflectance = statistics[i].area * m[1];
                statistics[i].alphaSquared = statistics[i].area * m[2];
            }
            int[] order = new int[n];
            for (int i = 0; i < n; ++i)
            {
                order[i] = i;
            }
            List<Node> built = new List<Node>();
            List<Statistics> builtStatistics = new List<Statistics>();
            Build(order, 0, n, 0, boxes, centres, statistics, built, builtStatistics);
            nodes = built.ToArray();
            shapes = new Shape[n];
            running = new double[n];
            for (int i = 0; i < n; ++i)
            {
                shapes[i] = given[order[i]];
                shapes[i].geometryIndex = i;
            }
            // The running sum of the areas within each leaf
            for (int k = 0; k < nodes.Length; ++k)
            {
                if (nodes[k].count > 0)
                {
                    double sum = 0;
                    for (int i = nodes[k].first; i < nodes[k].first + nodes[k].count; ++i)
                    {
                        sum += statistics[order[i]].area;
                        running[i] = sum;
                    }
                }
            }
            for (int k = 0; k < nodes.Length; ++k)
            {
                Finish(ref nodes[k], builtStatistics[k]);
            }
        }

        public int Count
        {
            get { return shapes.Length; }
        }

        // The statistics of a shape: of its triangles if it is a polygon, else of points sampled on it
        static Statistics ShapeStatistics(Shape shape, Point3f[] corners)
        {
            Statistics s = default;
            int count = shape.PolygonCorners(corners);
            if (count >= 3)
            {
                for (int k = 1; k + 1 < count; ++k)
                {
                    Point3f a = corners[0], b = corners[k], c = corners[k + 1];
                    Vector3f cross = Cross(b - a, c - a);
                    double area = 0.5 * Length(cross);
                    if (!(area > 0) || double.IsInfinity(area))
                    {
                        continue;
                    }
                    Point3f centroid = a + ((b - a) + (c - a)) / 3;
                    s.area += area;
                    // (the second moment of a triangle: area / 12 (a a^T + b b^T + c c^T + 9 g g^T))
                    Statistics moment = default;
                    moment.AddPoint(a, area / 12);
                    moment.AddPoint(b, area / 12);
                    moment.AddPoint(c, area / 12);
                    moment.AddPoint(centroid, 9 * area / 12);
                    s.m00 += moment.m00;
                    s.m01 += moment.m01;
                    s.m02 += moment.m02;
                    s.m11 += moment.m11;
                    s.m12 += moment.m12;
                    s.m22 += moment.m22;
                    s.sx += area * centroid.x;
                    s.sy += area * centroid.y;
                    s.sz += area * centroid.z;
                    s.nx += 0.5 * cross.x;
                    s.ny += 0.5 * cross.y;
                    s.nz += 0.5 * cross.z;
                }
                return s;
            }
            double whole = shape.Area();
            if (!(whole > 0) || double.IsInfinity(whole))
            {
                return s;
            }
            const int side = 6;
            int taken = 0;
            Statistics points = default;
            for (int i = 0; i < side; ++i)
            {
                for (int j = 0; j < side; ++j)
                {
                    pstd.optional<ShapeSample> sample = shape.Sample(new Point2f((i + 0.5f) / side, (j + 0.5f) / side));
                    if (!sample)
                    {
                        continue;
                    }
                    ++taken;
                    points.AddPoint(sample.value().intr.p(), 1);
                    points.nx += sample.value().intr.n.x;
                    points.ny += sample.value().intr.n.y;
                    points.nz += sample.value().intr.n.z;
                }
            }
            if (taken == 0)
            {
                return s;
            }
            double scale = whole / taken;
            s = points;
            s.area = whole;
            s.sx *= scale;
            s.sy *= scale;
            s.sz *= scale;
            s.m00 *= scale;
            s.m01 *= scale;
            s.m02 *= scale;
            s.m11 *= scale;
            s.m12 *= scale;
            s.m22 *= scale;
            s.nx *= scale;
            s.ny *= scale;
            s.nz *= scale;
            return s;
        }

        // The diffuse albedo, the reflectance at normal incidence of what is not diffuse, and the square of the roughness of a material:
        // from samples of its scattering function for light that arrives along the normal, at a point of the shape. The roughness is the
        // one whose microfacets have the concentration of the half vectors of the samples that are not diffuse (kappa = 2 / alpha^2).
        static double[] Measure(Shape shape, Material material)
        {
            double[] fallback = new double[] { 0.5, 0, 1 };
            pstd.optional<ShapeSample> sample = shape.Sample(new Point2f(0.37f, 0.61f));
            if (!sample)
            {
                return fallback;
            }
            Vector3f normal = (Vector3f)sample.value().intr.n;
            Point3f p = sample.value().intr.p();
            Float reach = 1e-3f * (1 + Length(shape.Bounds().Diagonal()));
            Ray ray = new Ray(p + normal * reach, -normal);
            pstd.optional<ShapeIntersection> hit = shape.Intersect(ray, Infinity);
            if (!hit)
            {
                return fallback;
            }
            SurfaceInteraction intr = hit.value().intr;
            intr.SetIntersectionProperties(material, null, null);
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f);
            BSDF bsdf = intr.GetBSDF(ray.d, ref lambda, new ScratchBuffer());
            if (!(bool)bsdf)
            {
                return fallback;
            }
            RNG rng = new RNG(17);
            const int count = 256;
            double diffuse = 0, reflectance = 0, weights = 0, hx = 0, hy = 0, hz = 0;
            Vector3f wo = intr.wo;
            Vector3f ns = (Vector3f)intr.shading.n;
            for (int i = 0; i < count; ++i)
            {
                pstd.optional<BSDFSample> bs = bsdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                if (!bs || !(bs.value().pdf > 0) || !bs.value().IsReflection())
                {
                    continue;
                }
                double weight = bs.value().f.Average() * AbsDot(bs.value().wi, ns) / bs.value().pdf;
                if (!(weight >= 0) || double.IsInfinity(weight))
                {
                    continue;
                }
                if (bs.value().IsDiffuse())
                {
                    diffuse += weight / count;
                    continue;
                }
                reflectance += weight / count;
                Vector3f h = wo + bs.value().wi;
                if (LengthSquared(h) > 0)
                {
                    h = Normalize(h);
                    weights += weight;
                    hx += weight * h.x;
                    hy += weight * h.y;
                    hz += weight * h.z;
                }
            }
            double alphaSquared = 1;
            if (weights > 0)
            {
                double mean = Math.Min(Math.Sqrt(hx * hx + hy * hy + hz * hz) / weights, 1 - 1e-9);
                double kappa = Concentration(mean);
                alphaSquared = Math.Min(1.0, Math.Max(1e-8, 2 / Math.Max(kappa, 1e-9)));
            }
            return new double[] { Math.Min(diffuse, 1.0), Math.Min(reflectance, 1.0), alphaSquared };
        }

        // The concentration of the von Mises-Fisher distribution whose mean has the length r (Banerjee et al.)
        static double Concentration(double r)
        {
            r = Math.Max(0.0, Math.Min(1 - 1e-6, r));
            return r * (3 - r * r) / (1 - r * r);
        }

        // The hierarchy over order[start .. end): by the surface area heuristic over 32 bins of the centres, down to maxDepth
        int Build(int[] order, int start, int end, int depth, Bounds3f[] boxes, Point3f[] centres, Statistics[] statistics, List<Node> built,
                  List<Statistics> builtStatistics)
        {
            int index = built.Count;
            built.Add(default);
            builtStatistics.Add(default);
            int count = end - start;
            Bounds3f bounds = boxes[order[start]];
            Point3f low = centres[order[start]], high = low;
            for (int i = start + 1; i < end; ++i)
            {
                bounds = Union(bounds, boxes[order[i]]);
                Point3f c = centres[order[i]];
                low = new Point3f(Math.Min(low.x, c.x), Math.Min(low.y, c.y), Math.Min(low.z, c.z));
                high = new Point3f(Math.Max(high.x, c.x), Math.Max(high.y, c.y), Math.Max(high.z, c.z));
            }
            int bestAxis = -1, bestBin = -1;
            double least = double.PositiveInfinity;
            const int bins = 32;
            const double traversalCost = 0.125;
            if (count > 1 && depth < maxDepth)
            {
                Bounds3f[] binBounds = new Bounds3f[bins], right = new Bounds3f[bins];
                int[] binCount = new int[bins], rightCount = new int[bins];
                for (int axis = 0; axis < 3; ++axis)
                {
                    double extent = high[axis] - low[axis];
                    if (!(extent > 1e-6))
                    {
                        continue;
                    }
                    Array.Clear(binCount, 0, bins);
                    for (int i = start; i < end; ++i)
                    {
                        int b = Math.Min(bins - 1, (int)(bins * ((centres[order[i]][axis] - low[axis]) / extent)));
                        binBounds[b] = binCount[b] == 0 ? boxes[order[i]] : Union(binBounds[b], boxes[order[i]]);
                        ++binCount[b];
                    }
                    int running = 0;
                    Bounds3f box = default;
                    for (int b = bins - 1; b >= 0; --b)
                    {
                        if (binCount[b] > 0)
                        {
                            box = running == 0 ? binBounds[b] : Union(box, binBounds[b]);
                            running += binCount[b];
                        }
                        right[b] = box;
                        rightCount[b] = running;
                    }
                    running = 0;
                    for (int b = 0; b + 1 < bins; ++b)
                    {
                        if (binCount[b] > 0)
                        {
                            box = running == 0 ? binBounds[b] : Union(box, binBounds[b]);
                            running += binCount[b];
                        }
                        if (running == 0 || rightCount[b + 1] == 0)
                        {
                            continue;
                        }
                        double cost = traversalCost + (box.SurfaceArea() * running + right[b + 1].SurfaceArea() * (double)rightCount[b + 1]) /
                                                      Math.Max(bounds.SurfaceArea(), 1e-30f);
                        if (cost < least)
                        {
                            least = cost;
                            bestAxis = axis;
                            bestBin = b;
                        }
                    }
                }
            }
            int middle = start;
            if (bestAxis >= 0 && least < count)
            {
                double extent = high[bestAxis] - low[bestAxis];
                int i = start, j = end - 1;
                while (i <= j)
                {
                    int b = Math.Min(bins - 1, (int)(bins * ((centres[order[i]][bestAxis] - low[bestAxis]) / extent)));
                    if (b <= bestBin)
                    {
                        ++i;
                    }
                    else
                    {
                        int t = order[i];
                        order[i] = order[j];
                        order[j] = t;
                        --j;
                    }
                }
                middle = i;
            }
            Node node = default;
            Statistics sum = default;
            if (middle == start || middle == end)
            {
                node.first = start;
                node.count = count;
                for (int i = start; i < end; ++i)
                {
                    sum.Add(statistics[order[i]]);
                }
            }
            else
            {
                node.first = start;
                node.count = 0;
                int left = Build(order, start, middle, depth + 1, boxes, centres, statistics, built, builtStatistics);
                node.second = Build(order, middle, end, depth + 1, boxes, centres, statistics, built, builtStatistics);
                sum.Add(builtStatistics[left]);
                sum.Add(builtStatistics[node.second]);
            }
            built[index] = node;
            builtStatistics[index] = sum;
            return index;
        }

        // What the weight needs of a node, from the sums of what is below it (table 1)
        void Finish(ref Node node, in Statistics s)
        {
            node.area = s.area;
            if (!(s.area > 0))
            {
                return;
            }
            double mx = s.sx / s.area, my = s.sy / s.area, mz = s.sz / s.area;
            node.meanX = mx;
            node.meanY = my;
            node.meanZ = mz;
            const double epsilon = 1e-6;
            double c00 = Math.Max(s.m00 / s.area - mx * mx, 0.0) + epsilon, c11 = Math.Max(s.m11 / s.area - my * my, 0.0) + epsilon,
                   c22 = Math.Max(s.m22 / s.area - mz * mz, 0.0) + epsilon;
            double c10 = s.m01 / s.area - mx * my, c20 = s.m02 / s.area - mx * mz, c21 = s.m12 / s.area - my * mz;
            node.trace = c00 + c11 + c22;
            // The lower Cholesky factor of the covariance
            double l00 = Math.Max(Math.Sqrt(Math.Max(c00 + epsilon, 0.0)), epsilon);
            double l10 = c10 / l00;
            double l11 = Math.Max(Math.Sqrt(Math.Max(c11 + epsilon - l10 * l10, 0.0)), epsilon);
            double l20 = c20 / l00;
            double l21 = (c21 - l20 * l10) / l11;
            double l22 = Math.Max(Math.Sqrt(Math.Max(c22 + epsilon - l20 * l20 - l21 * l21, 0.0)), epsilon);
            // The points of the unscented transform: the mean, and two along each column of the factor
            double lambda = Math.Sqrt(3.0);
            double scale = Math.Sqrt(3 + lambda), w0 = lambda / (3 + lambda), wi = 1 / (2 * (3 + lambda));
            double* columnX = stackalloc double[3], columnY = stackalloc double[3], columnZ = stackalloc double[3];
            columnX[0] = l00;
            columnY[0] = l10;
            columnZ[0] = l20;
            columnX[1] = 0;
            columnY[1] = l11;
            columnZ[1] = l21;
            columnX[2] = 0;
            columnY[2] = 0;
            columnZ[2] = l22;
            node.px[0] = mx;
            node.py[0] = my;
            node.pz[0] = mz;
            node.weight[0] = w0;
            for (int i = 0; i < 3; ++i)
            {
                node.px[1 + 2 * i] = mx + scale * columnX[i];
                node.py[1 + 2 * i] = my + scale * columnY[i];
                node.pz[1 + 2 * i] = mz + scale * columnZ[i];
                node.weight[1 + 2 * i] = wi;
                node.px[2 + 2 * i] = mx - scale * columnX[i];
                node.py[2 + 2 * i] = my - scale * columnY[i];
                node.pz[2 + 2 * i] = mz - scale * columnZ[i];
                node.weight[2 + 2 * i] = wi;
            }
            // The distribution of the normals
            double length = Math.Sqrt(s.nx * s.nx + s.ny * s.ny + s.nz * s.nz);
            if (length > 1e-20)
            {
                node.normalX = s.nx / length;
                node.normalY = s.ny / length;
                node.normalZ = s.nz / length;
            }
            else
            {
                node.normalZ = 1;
            }
            node.kappaNormal = Concentration(length / s.area);
            double alphaSquared = s.alphaSquared / s.area;
            double kappaMicrofacets = alphaSquared > 1e-8 ? Math.Min(2 / alphaSquared, 1e6) : 1e6;
            double both = node.kappaNormal + kappaMicrofacets;
            node.kappaConvolved = both > 0 ? node.kappaNormal * kappaMicrofacets / both : 0;
            node.expKappa = Math.Exp(-node.kappaNormal / 10);
            node.diffuse = s.diffuse / s.area;
            node.reflectance = s.reflectance / s.area;
            node.alpha = Math.Max(Math.Sqrt(Math.Max(alphaSquared, 1e-8)), 1e-4);
        }

        // The weight of a node for the path vertex xs and the light (eq. 21)
        double Weight(int index, Point3f xs, Scatter scatter, Arriving arriving)
        {
            ref Node node = ref nodes[index];
            if (!(node.area > 0))
            {
                return 0;
            }
            double dsx = node.meanX - xs.x, dsy = node.meanY - xs.y, dsz = node.meanZ - xs.z;
            double nearest = dsx * dsx + dsy * dsy + dsz * dsz;
            Vector3f meanOnward;
            double meanDistance;
            Point3f lightPoint;
            // (the light is asked once for a node, at its mean; at the other points it is that light from the same point of the light, by
            // the square of the distance)
            double meanArrives = arriving(new Point3f((Float)node.meanX, (Float)node.meanY, (Float)node.meanZ), out meanOnward, out lightPoint, out meanDistance);
            nearest = Math.Min(nearest, meanDistance);
            int points = node.trace < threshold * nearest ? 1 : 7;
            // (no light at the mean of a node that is not one point: the light is asked at each of its points, since a part of the node
            // may be in the cone of a spot light, say, that its mean is out of)
            bool each = !(meanArrives > 0);
            if (each && points == 1)
            {
                return 0;
            }
            // The frame of the mean normal
            Vector3f mu = new Vector3f((Float)node.normalX, (Float)node.normalY, (Float)node.normalZ);
            Vector3f tangent, bitangent;
            CoordinateSystem(mu, &tangent, &bitangent);
            double sum = 0;
            for (int k = 0; k < points; ++k)
            {
                double weight = points == 1 ? 1 : node.weight[k];
                Point3f at = new Point3f((Float)node.px[k], (Float)node.py[k], (Float)node.pz[k]);
                Vector3f toPoint = at - xs;
                double distanceS = Length(toPoint);
                if (!(distanceS > 1e-9))
                {
                    continue;
                }
                toPoint /= (Float)distanceS;
                Vector3f onward = meanOnward;
                double arrives = meanArrives;
                if (each)
                {
                    Point3f unusedPoint;
                    double unusedDistance;
                    if (k > 0)
                    {
                        arrives = arriving(at, out onward, out unusedPoint, out unusedDistance);
                    }
                }
                else if (k > 0 && !double.IsPositiveInfinity(meanDistance))
                {
                    onward = lightPoint - at;
                    double distanceE = LengthSquared(onward);
                    if (!(distanceE > 1e-18))
                    {
                        continue;
                    }
                    onward /= (Float)Math.Sqrt(distanceE);
                    arrives = meanArrives * meanDistance / distanceE;
                }
                if (!(arrives > 0))
                {
                    continue;
                }
                double here = scatter(toPoint);
                if (!(here > 0))
                {
                    continue;
                }
                // The two directions at the point, about the mean normal
                Vector3f back = -toPoint;
                double z1 = Dot(back, mu), z2 = Dot(onward, mu);
                double x1 = Dot(back, tangent), y1 = Dot(back, bitangent), x2 = Dot(onward, tangent), y2 = Dot(onward, bitangent);
                double l1 = x1 * x1 + y1 * y1, l2 = x2 * x2 + y2 * y2;
                double cosPhi = 1;
                if (l1 > 1e-8 && l2 > 1e-8)
                {
                    cosPhi = Math.Max(-1.0, Math.Min(1.0, (x1 * x2 + y1 * y2) / Math.Sqrt(l1 * l2)));
                }
                z1 = Math.Max(-1.0, Math.Min(1.0, z1));
                z2 = Math.Max(-1.0, Math.Min(1.0, z2));
                // (a surface scatters on both of its sides: the distribution of the normals and its mirror image)
                // (and never less than DirectionalFloor: the fitted polynomial is zero for some pairs of directions that surfaces of the node
                // do scatter between, and a node of no weight is never entered, whatever is below it)
                double diffuse = node.diffuse / Math.PI *
                                 Math.Max(DirectionalFloor, Polynomial(node.expKappa, z1, z2, cosPhi) + Polynomial(node.expKappa, -z1, -z2, cosPhi));
                double specular = 0;
                if (node.reflectance > 0)
                {
                    Vector3f half = back + onward;
                    double halfLength = Length(half);
                    if (halfLength > 1e-9)
                    {
                        double cosHalf = Math.Abs(Dot(half, mu)) / halfLength;
                        double kappa = node.kappaConvolved;
                        double lobe = kappa > 1e-6 ? kappa / (2 * Math.PI * (1 - Math.Exp(-2 * kappa))) * Math.Exp(kappa * (cosHalf - 1)) : 1 / (4 * Math.PI);
                        double c = Math.Max(0.0, Math.Min(1.0, Math.Abs(Dot(half, onward) / halfLength)));
                        double fc = (1 - c) * (1 - c) * (1 - c) * (1 - c) * (1 - c);
                        double fresnel = node.reflectance + fc * (1 - node.reflectance);
                        specular = z1 * z2 > 0 ? fresnel * Masking(Math.Abs(z1), node.alpha) * Masking(Math.Abs(z2), node.alpha) * lobe : 0;
                    }
                }
                double value = here * (diffuse + specular) * arrives / (distanceS * distanceS);
                if (value > 0 && !double.IsInfinity(value))
                {
                    sum += weight * value;
                }
            }
            return node.area * sum;
        }

        static double Masking(double cosine, double alpha)
        {
            if (!(cosine > 0))
            {
                return 0;
            }
            double tangentSquared = (1 - cosine * cosine) / (cosine * cosine);
            return 2 / (1 + Math.Sqrt(1 + alpha * alpha * tangentSquared));
        }

        // The cosine-weighted integral of the von Mises-Fisher distribution of the normals for two directions: the polynomial of degree four
        // that the authors fitted (their vmf_poly_unrolled_deg4.h), of x = exp(-kappa / 10), the cosines y and z of the two directions with the
        // mean normal, and the cosine w of the angle between them about it
        static double Polynomial(double x, double y, double z, double w)
        {
            double o = -0.014300;
            o += 0.003217 * x + 0.053200 * y + 0.053202 * z + 0.002172 * w;
            o += 0.241757 * x * x - 0.011765 * x * y - 0.011943 * x * z + 0.056414 * x * w + 0.119464 * y * y + 0.239936 * y * z + 0.019046 * y * w +
                 0.119478 * z * z + 0.019030 * z * w + 0.004845 * w * w;
            o += -0.316051 * x * x * x + 0.267091 * x * x * y + 0.267726 * x * x * z + 0.016746 * x * x * w - 0.047756 * x * y * y - 0.056540 * x * y * z +
                 0.037200 * x * y * w - 0.047808 * x * z * z + 0.037174 * x * z * w - 0.003498 * x * w * w - 0.000033 * y * y * y + 0.205003 * y * y * z -
                 0.000271 * y * y * w + 0.205025 * y * z * z + 0.002314 * y * z * w - 0.000007 * z * z * z - 0.000290 * z * z * w - 0.000004 * z * w * w;
            o += 0.158942 * x * x * x * x - 0.318785 * x * x * x * y - 0.319280 * x * x * x * z + 0.002992 * x * x * x * w - 0.080330 * x * x * y * y -
                 0.109880 * x * x * y * z - 0.034124 * x * x * y * w - 0.080301 * x * x * z * z - 0.034077 * x * x * z * w + 0.010993 * x * x * w * w +
                 0.000105 * x * y * y * y - 0.184668 * x * y * y * z - 0.042913 * x * y * y * w - 0.184742 * x * y * z * z + 0.009066 * x * y * z * w +
                 0.000004 * x * y * w * w + 0.000024 * x * z * z * z - 0.042866 * x * z * z * w + 0.000013 * x * z * w * w - 0.000026 * x * w * w * w -
                 0.042621 * y * y * y * y + 0.000005 * y * y * y * z - 0.018561 * y * y * y * w + 0.105875 * y * y * z * z - 0.008226 * y * y * z * w -
                 0.004745 * y * y * w * w + 0.000004 * y * z * z * z - 0.008217 * y * z * z * w + 0.000002 * y * z * w * w - 0.000005 * y * w * w * w -
                 0.042617 * z * z * z * z - 0.018543 * z * z * z * w - 0.004753 * z * z * w * w + 0.000001 * z * w * w * w + 0.000165 * w * w * w * w;
            return Math.Max(0.0, o);
        }

        // A point of the surfaces for the path vertex xs and the light: the walk down the hierarchy by the weights of the
        // children (`next`: uniform numbers), a surface of the leaf by its area, a point of it. The density is by area.
        public bool Sample(Point3f xs, Scatter scatter, Arriving arriving, Func<Float> next,
                           out Interaction point, out int primitive, out double density)
        {
            point = null;
            primitive = -1;
            density = 0;
            int index = 0;
            double probability = 1;
            while (nodes[index].count == 0)
            {
                int left = index + 1, right = nodes[index].second;
                double wl = Weight(left, xs, scatter, arriving) + Defensive;
                double wr = Weight(right, xs, scatter, arriving) + Defensive;
                double pl = wl / (wl + wr);
                if (!(pl >= 0 && pl <= 1))
                {
                    return false;
                }
                if (next() < pl)
                {
                    index = left;
                    probability *= pl;
                }
                else
                {
                    index = right;
                    probability *= 1 - pl;
                }
                if (!(probability > 0))
                {
                    return false;
                }
            }
            int first = nodes[index].first, count = nodes[index].count;
            double total = running[first + count - 1];
            if (!(total > 0))
            {
                return false;
            }
            double target = Math.Min((double)next(), 0.999999999) * total;
            int lo = first, hi = first + count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (running[mid] > target)
                {
                    hi = mid;
                }
                else
                {
                    lo = mid + 1;
                }
            }
            double area = running[lo] - (lo > first ? running[lo - 1] : 0);
            if (!(area > 0))
            {
                return false;
            }
            pstd.optional<ShapeSample> sample = shapes[lo].Sample(new Point2f(next(), next()));
            if (!sample || !(sample.value().pdf > 0))
            {
                return false;
            }
            point = sample.value().intr;
            primitive = lo;
            density = probability * (area / total) * sample.value().pdf;
            return density > 0 && !double.IsInfinity(density);
        }

        // The density with which Sample takes the point `at` of the primitive
        public double Density(Point3f xs, Scatter scatter, Arriving arriving, int primitive,
                              Interaction at)
        {
            if (primitive < 0 || primitive >= shapes.Length)
            {
                return 0;
            }
            int index = 0;
            double probability = 1;
            while (nodes[index].count == 0)
            {
                int left = index + 1, right = nodes[index].second;
                double wl = Weight(left, xs, scatter, arriving) + Defensive;
                double wr = Weight(right, xs, scatter, arriving) + Defensive;
                double pl = wl / (wl + wr);
                if (!(pl >= 0 && pl <= 1))
                {
                    return 0;
                }
                // (the primitives of the first child are those before the first of the second)
                if (primitive < nodes[right].first)
                {
                    index = left;
                    probability *= pl;
                }
                else
                {
                    index = right;
                    probability *= 1 - pl;
                }
                if (!(probability > 0))
                {
                    return 0;
                }
            }
            int first = nodes[index].first, count = nodes[index].count;
            double total = running[first + count - 1];
            double area = running[primitive] - (primitive > first ? running[primitive - 1] : 0);
            if (!(total > 0) || !(area > 0))
            {
                return 0;
            }
            double density = probability * (area / total) * shapes[primitive].PDF(at);
            return density > 0 && !double.IsInfinity(density) ? density : 0;
        }

        // The least that the directional part of the weight of a node is (the mean over all pairs of directions is near 0.07)
        const double DirectionalFloor = 0.01;

        // (added to the weight of every node, as in the authors' code)
        const double Defensive = 1e-16;

        readonly int maxDepth;
        readonly double threshold;
        readonly Node[] nodes;
        readonly Shape[] shapes;
        readonly double[] running;
    }
}

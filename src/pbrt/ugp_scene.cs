// (not in pbrt-v4) ugp_scene.cs
//
// Unified Gaussian Primitives (Zhou, Wu and Yan, ACM TOG 2026), the port of gaussian.h and gaussian.cpp of the released CPU renderer: the Gaussian
// primitive with its linear transmittance (the integral of the density along a ray is the probability that the ray is stopped in it, section 4),
// the scene (the Gaussians, their materials and their lights), the kd-tree over the bounding ellipsoids, the sampling of the free flight with the
// line sweep over the leaf's overlapping Gaussians (section 5), the transmittance estimate with Russian roulette, and the variant that decomposes
// the scene into independent exponential primitives.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static UgpMath;

    // UgpAlpha Definition: how the intensity of a Gaussian is read (AlphaInterpType)
    public enum UgpAlpha
    {
        // the integral of the density along the ray is twice the probability of a stop
        Raw,
        // the remap of 3DGS, appendix A of the paper: the integral times the view dependent scale, up to 0.99
        Scale
    }

    // UgpRay Definition: a ray with a range, in double precision
    public struct UgpRay
    {
        public UgpVector origin, direction;
        public double tmin, tmax;
        // The Gaussian that the ray left (-1: none) with its normal and centre, for the filter of self occlusion, and the threshold of the filter
        public int previousPrimitive;
        public UgpVector previousNormal, previousCentre;
        public double normalFilterThreshold;

        public UgpRay(UgpVector origin, UgpVector direction, double tmin, double tmax)
        {
            this.origin = origin;
            this.direction = direction;
            this.tmin = tmin;
            this.tmax = tmax;
            previousPrimitive = -1;
            previousNormal = UgpVector.Zero;
            previousCentre = UgpVector.Zero;
            normalFilterThreshold = 0.0;
        }

        public UgpVector At(double t)
        {
            return origin + direction * t;
        }
    }

    // UgpBounds Definition: an axis aligned box
    public struct UgpBounds
    {
        public UgpVector min, max;

        public static UgpBounds Empty()
        {
            UgpBounds b = new UgpBounds();
            b.min = new UgpVector(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            b.max = new UgpVector(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            return b;
        }

        public static UgpBounds Join(UgpBounds a, UgpBounds b)
        {
            UgpBounds r = new UgpBounds();
            r.min = new UgpVector(Math.Min(a.min.x, b.min.x), Math.Min(a.min.y, b.min.y), Math.Min(a.min.z, b.min.z));
            r.max = new UgpVector(Math.Max(a.max.x, b.max.x), Math.Max(a.max.y, b.max.y), Math.Max(a.max.z, b.max.z));
            return r;
        }

        public double SurfaceArea()
        {
            UgpVector d = max - min;
            return 2.0 * (d.x * d.y + d.x * d.z + d.y * d.z);
        }

        public int LargestAxis()
        {
            UgpVector d = max - min;
            return d.x > d.y && d.x > d.z ? 0 : (d.y > d.z ? 1 : 2);
        }

        // isect_ray_aabb of the released code: the range of the ray inside the box, clipped to the range of the ray
        public bool Intersect(UgpRay ray, out double t0, out double t1)
        {
            t0 = 0;
            t1 = 0;
            double tmin = 0, tmax = 0;
            for (int axis = 0; axis < 3; ++axis)
            {
                double inverse = 1.0 / ray.direction[axis];
                bool negative = ray.direction[axis] < 0.0 || (ray.direction[axis] == 0.0 && double.IsNegative(ray.direction[axis]));
                double near = (negative ? max[axis] : min[axis]) - ray.origin[axis];
                if (near != 0.0)
                {
                    near *= inverse;
                }
                double far = (negative ? min[axis] : max[axis]) - ray.origin[axis];
                if (far != 0.0)
                {
                    far *= inverse;
                }
                if (axis == 0)
                {
                    tmin = near;
                    tmax = far;
                }
                else
                {
                    if (tmin > far || near > tmax)
                    {
                        return false;
                    }
                    if (near > tmin)
                    {
                        tmin = near;
                    }
                    if (far < tmax)
                    {
                        tmax = far;
                    }
                }
            }
            if (tmin < ray.tmax && tmax > ray.tmin)
            {
                t0 = Math.Max(tmin, ray.tmin);
                t1 = Math.Min(tmax, ray.tmax);
                return true;
            }
            return false;
        }
    }

    // UgpGaussian Definition: a Gaussian primitive
    public sealed class UgpGaussian
    {
        // The Gaussian is cut off where its density is 0.01 of its peak: the bounding ellipsoid
        public const double Cutoff = 0.01;
        public static readonly double BoundingEllipsoidScale = Math.Sqrt(1.0 / (-2.0 * Math.Log(Cutoff)));
        private const double InverseTwoPiToThreeHalves = 0.06349363593424097;

        public UgpGaussian(UgpVector mu, UgpQuaternion quaternion, UgpVector scale, double intensityScale, UgpAlpha alpha)
        {
            this.mu = mu;
            this.quaternion = quaternion;
            this.scale = scale;
            UgpMatrix rotation = quaternion.ToMatrix();
            this.intensityScale = intensityScale;
            alphaType = alpha;
            // the normal is the direction of the shortest axis of the ellipsoid
            double shortest = Math.Abs(scale.x);
            UgpVector axis = new UgpVector(1, 0, 0);
            if (shortest > Math.Abs(scale.y))
            {
                shortest = Math.Abs(scale.y);
                axis = new UgpVector(0, 1, 0);
            }
            if (shortest > Math.Abs(scale.z))
            {
                axis = new UgpVector(0, 0, 1);
            }
            normal = rotation * axis;
            UgpMatrix s = UgpMatrix.Diagonal(scale.x, scale.y, scale.z);
            rs = rotation * s;
            rsInverse = UgpMatrix.Diagonal(1.0 / scale.x, 1.0 / scale.y, 1.0 / scale.z) * rotation.Transposed();
            normalization = InverseTwoPiToThreeHalves * Math.Abs(rsInverse.Determinant());
            UgpVector extent = new UgpVector(rs.Row(0).Norm(), rs.Row(1).Norm(), rs.Row(2).Norm()) / BoundingEllipsoidScale;
            bounds.min = mu - extent;
            bounds.max = mu + extent;
        }

        public UgpVector mu, normal;
        // The parameters the Gaussian was made from, for writing the scene back
        public UgpQuaternion quaternion;
        public UgpVector scale;
        public UgpMatrix rsInverse, rs;
        public UgpBounds bounds;
        public double normalization, intensityScale;
        public UgpAlpha alphaType;

        // The density
        public double Eval(UgpVector x, bool applyIntensityScale)
        {
            UgpVector local = rsInverse * (x - mu);
            double g = Math.Exp(-0.5 * local.Dot(local)) * normalization;
            return applyIntensityScale ? g * intensityScale : g;
        }

        // The range of the ray inside the bounding ellipsoid (the whole ray inside counts)
        public bool IntersectEllipsoid(UgpRay ray, out double t0, out double t1)
        {
            t0 = 0;
            t1 = 0;
            UgpVector f = ray.origin - mu;
            UgpVector qd = rsInverse * (ray.direction * BoundingEllipsoidScale);
            UgpVector qf = rsInverse * (f * BoundingEllipsoidScale);
            double a = qd.Dot(qd);
            double b = -qd.Dot(qf);
            double c = qf.Dot(qf) - 1.0;
            if (a == 0.0 && b == 0.0)
            {
                return false;
            }
            if (a == 0.0)
            {
                t0 = t1 = 0.5 * c / b;
                return true;
            }
            double discriminant = 1.0 - (qf + qd * (b / a)).SquaredNorm();
            if (discriminant < 0.0)
            {
                return false;
            }
            double sqrtAd = Math.Sqrt(a * discriminant);
            double q = b < 0.0 ? b - sqrtAd : b + sqrtAd;
            double s0 = q / a, s1 = c / q;
            if (s0 > s1)
            {
                double swap = s0;
                s0 = s1;
                s1 = swap;
            }
            if (ray.tmax < s0 || ray.tmin > s1)
            {
                return false;
            }
            t0 = Math.Max(s0, ray.tmin);
            t1 = Math.Min(s1, ray.tmax);
            return true;
        }

        // The integral of the density along the ray over [tmin, tmax]
        public double RayIntegral(UgpRay ray, bool applyIntensityScale)
        {
            UgpVector p = rsInverse * (ray.origin - mu);
            UgpVector w = rsInverse * ray.direction;
            double a = w.Dot(w);
            double b = 2.0 * w.Dot(p);
            double sqrtA = Math.Sqrt(a);
            double l0 = Math.Sqrt(0.5) * sqrtA;
            double l1 = b / (2.0 * Math.Sqrt(2.0) * sqrtA);
            // The released code evaluates l1^2 - c / 2, which is zero for a ray through the centre up to rounding, and returns zero if rounding makes it
            // positive. It is minus half the squared distance of the ray from the centre, and is computed so, which cannot round to a positive value.
            UgpVector perpendicular = p - w * (w.Dot(p) / a);
            double exponent = -0.5 * perpendicular.Dot(perpendicular);
            double tau0 = l0 * ray.tmin + l1;
            double tau1 = l0 * ray.tmax + l1;
            double integral = Math.Exp(exponent) * (Math.Sqrt(0.5 * Math.PI) / sqrtA) * (Erf(tau1) - Erf(tau0));
            integral *= normalization;
            return applyIntensityScale ? integral * intensityScale : integral;
        }

        // The ray parameter t in [tmin, tmax] at which the integral from tmin reaches I
        public double InvertRayIntegral(UgpRay ray, double target, bool applyIntensityScale)
        {
            UgpVector p = rsInverse * (ray.origin - mu);
            UgpVector w = rsInverse * ray.direction;
            double a = w.Dot(w);
            double b = 2.0 * w.Dot(p);
            double sqrtA = Math.Sqrt(a);
            double l0 = Math.Sqrt(0.5) * sqrtA;
            double l1 = b / (2.0 * Math.Sqrt(2.0) * sqrtA);
            UgpVector perpendicular = p - w * (w.Dot(p) / a);
            double exponent = -0.5 * perpendicular.Dot(perpendicular);
            double tau0 = l0 * ray.tmin + l1;
            target /= Math.Exp(exponent) * (Math.Sqrt(0.5 * Math.PI) / sqrtA) * normalization;
            if (applyIntensityScale)
            {
                target /= intensityScale;
            }
            target += Erf(tau0);
            double tau1 = ErfInverse(Math.Min(Math.Max(target, -1.0 + 1e-15), 1.0 - 1e-15));
            double t = (tau1 - l1) / l0;
            return Math.Min(Math.Max(t, ray.tmin), ray.tmax);
        }

        // The area of the projection of the Gaussian along dir, for the view dependent scale of 3DGS (2 pi sqrt(det of the 2x2 covariance))
        public double ViewScaleFactor(UgpVector direction)
        {
            direction = direction.Normalized();
            UgpVector x, y;
            OrthonormalBasis(direction, out x, out y);
            UgpMatrix rt = UgpMatrix.FromRows(x, y, direction);
            UgpMatrix current = rt * rs;
            UgpVector row1 = current.Row(0), row2 = current.Row(1);
            double c00 = row1.Dot(row1), c01 = row1.Dot(row2), c11 = row2.Dot(row2);
            return TwoPi * Math.Sqrt(Math.Abs(c00 * c11 - c01 * c01));
        }

        public double RayIntegralScaled(UgpRay ray)
        {
            double raw = RayIntegral(ray, true);
            // 3DGS clamps this to 0.99
            return Math.Min(0.99, raw * ViewScaleFactor(ray.direction));
        }

        public double EvalScaled(UgpVector x, UgpVector direction)
        {
            return Eval(x, true) * ViewScaleFactor(direction);
        }

        public double InvertRayIntegralScaled(UgpRay ray, double target)
        {
            target /= ViewScaleFactor(ray.direction);
            return InvertRayIntegral(ray, target, true);
        }

        // The probability of the stop in the part of the ray that the caller has set the range to
        public double StopProbability(UgpRay ray)
        {
            if (alphaType == UgpAlpha.Raw)
            {
                return 0.5 * RayIntegral(ray, true);
            }
            return RayIntegralScaled(ray);
        }
    }

    // UgpAsset Definition: GaussianSceneAsset. The Gaussians of a scene with their materials and lights.
    public sealed class UgpAsset
    {
        public List<UgpGaussian> gaussians = new List<UgpGaussian>();
        public List<UgpMaterial> materials = new List<UgpMaterial>();
        public List<UgpLight> lights = new List<UgpLight>();

        public int Count
        {
            get { return gaussians.Count; }
        }
    }

    // UgpFreeFlight Definition: FreeFlightSample. Where a free flight ends.
    public struct UgpFreeFlight
    {
        public bool hit;
        public double t0, t1;
        public int primitive;
        public double probability;
        public UgpGaussian gaussian;
    }

    // UgpScene Definition: GaussianScene with GaussianKdTreeAccel
    public sealed class UgpScene
    {
        public UgpScene(UgpAsset asset)
        {
            this.asset = asset;
            Build(5, 1, 0.5, 1, -1);
        }

        public UgpAsset asset;

        // ---------------------------------------------------------------------------------------------------------------------------------
        // The kd-tree, of pbrt-v4
        // ---------------------------------------------------------------------------------------------------------------------------------

        private struct BoundEdge
        {
            public double t;
            public int primitive;
            public bool starting;
        }

        private int isectCost, traversalCost, maxPrimitives;
        private double emptyBonus;
        // flags: the axis in the low two bits (3: a leaf) and the number of primitives (a leaf) or the above child (an interior node) above them
        private int[] flags = new int[0];
        // for a leaf the index of its only primitive or the offset of its primitives in primitiveIndices
        private int[] payload = new int[0];
        private double[] splitValues = new double[0];
        private List<int> primitiveIndices = new List<int>();
        private UgpBounds[] primitiveBounds;
        private UgpBounds totalBound;
        private int nextFreeNode;

        private void Build(int isectCostIn, int traversalCostIn, double emptyBonusIn, int maxPrimitivesIn, int maxDepth)
        {
            isectCost = isectCostIn;
            traversalCost = traversalCostIn;
            emptyBonus = emptyBonusIn;
            maxPrimitives = maxPrimitivesIn;
            int count = asset.Count;
            totalBound = UgpBounds.Empty();
            primitiveBounds = new UgpBounds[count];
            for (int i = 0; i < count; ++i)
            {
                primitiveBounds[i] = asset.gaussians[i].bounds;
                totalBound = UgpBounds.Join(totalBound, primitiveBounds[i]);
            }
            if (count == 0)
            {
                return;
            }
            if (maxDepth <= 0)
            {
                maxDepth = (int)Math.Round(8 + 1.3 * Math.Floor(Math.Log(count, 2)));
            }
            BoundEdge[][] edges = new BoundEdge[3][];
            for (int i = 0; i < 3; ++i)
            {
                edges[i] = new BoundEdge[2 * count];
            }
            int[] primitives0 = new int[count];
            int[] primitives1 = new int[(long)(maxDepth + 1) * count];
            int[] numbers = new int[count];
            for (int i = 0; i < count; ++i)
            {
                numbers[i] = i;
            }
            BuildRecursive(0, totalBound, numbers, 0, count, maxDepth, edges, primitives0, primitives1, 0, 0);
        }

        private void AllocateNode(int node)
        {
            if (node >= flags.Length)
            {
                int size = Math.Max(2 * flags.Length, 512);
                Array.Resize(ref flags, size);
                Array.Resize(ref payload, size);
                Array.Resize(ref splitValues, size);
            }
        }

        private void InitLeaf(int node, int[] numbers, int offset, int count)
        {
            flags[node] = 3 | (count << 2);
            if (count == 0)
            {
                payload[node] = 0;
            }
            else if (count == 1)
            {
                payload[node] = numbers[offset];
            }
            else
            {
                payload[node] = primitiveIndices.Count;
                for (int i = 0; i < count; ++i)
                {
                    primitiveIndices.Add(numbers[offset + i]);
                }
            }
        }

        private void BuildRecursive(int node, UgpBounds nodeBound, int[] numbers, int numbersOffset, int count, int depth, BoundEdge[][] edges,
                                    int[] primitives0, int[] primitives1, int primitives1Offset, int badRefines)
        {
            AllocateNode(node);
            ++nextFreeNode;
            if (count <= maxPrimitives || depth == 0)
            {
                InitLeaf(node, numbers, numbersOffset, count);
                return;
            }
            int bestAxis = -1, bestOffset = -1;
            double bestCost = double.PositiveInfinity, leafCost = isectCost * count;
            double inverseTotalArea = 1.0 / nodeBound.SurfaceArea();
            int axis = nodeBound.LargestAxis();
            int retries = 0;
            while (true)
            {
                for (int i = 0; i < count; ++i)
                {
                    int pn = numbers[numbersOffset + i];
                    UgpBounds b = primitiveBounds[pn];
                    edges[axis][2 * i] = new BoundEdge { t = b.min[axis], primitive = pn, starting = true };
                    edges[axis][2 * i + 1] = new BoundEdge { t = b.max[axis], primitive = pn, starting = false };
                }
                Array.Sort(edges[axis], 0, 2 * count, Comparer<BoundEdge>.Create((e0, e1) =>
                {
                    int c = e0.t.CompareTo(e1.t);
                    return c != 0 ? c : (e0.starting ? 0 : 1).CompareTo(e1.starting ? 0 : 1);
                }));
                int below = 0, above = count;
                for (int i = 0; i < 2 * count; ++i)
                {
                    if (!edges[axis][i].starting)
                    {
                        --above;
                    }
                    double edgeT = edges[axis][i].t;
                    if (edgeT > nodeBound.min[axis] && edgeT < nodeBound.max[axis])
                    {
                        UgpVector d = nodeBound.max - nodeBound.min;
                        int otherAxis0 = (axis + 1) % 3, otherAxis1 = (axis + 2) % 3;
                        double belowArea = 2 * (d[otherAxis0] * d[otherAxis1] + (edgeT - nodeBound.min[axis]) * (d[otherAxis0] + d[otherAxis1]));
                        double aboveArea = 2 * (d[otherAxis0] * d[otherAxis1] + (nodeBound.max[axis] - edgeT) * (d[otherAxis0] + d[otherAxis1]));
                        double pBelow = belowArea * inverseTotalArea, pAbove = aboveArea * inverseTotalArea;
                        double bonus = (above == 0 || below == 0) ? emptyBonus : 0;
                        double cost = traversalCost + isectCost * (1 - bonus) * (pBelow * below + pAbove * above);
                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            bestAxis = axis;
                            bestOffset = i;
                        }
                    }
                    if (edges[axis][i].starting)
                    {
                        ++below;
                    }
                }
                if (bestAxis == -1 && retries < 2)
                {
                    ++retries;
                    axis = (axis + 1) % 3;
                    continue;
                }
                break;
            }
            if (bestCost > leafCost)
            {
                ++badRefines;
            }
            if ((bestCost > 4 * leafCost && count < 16) || bestAxis == -1 || badRefines == 3)
            {
                InitLeaf(node, numbers, numbersOffset, count);
                return;
            }
            int n0 = 0, n1 = 0;
            for (int i = 0; i < bestOffset; ++i)
            {
                if (edges[bestAxis][i].starting)
                {
                    primitives0[n0++] = edges[bestAxis][i].primitive;
                }
            }
            for (int i = bestOffset + 1; i < 2 * count; ++i)
            {
                if (!edges[bestAxis][i].starting)
                {
                    primitives1[primitives1Offset + n1++] = edges[bestAxis][i].primitive;
                }
            }
            double split = edges[bestAxis][bestOffset].t;
            UgpBounds bounds0 = nodeBound, bounds1 = nodeBound;
            bounds0.max[bestAxis] = bounds1.min[bestAxis] = split;
            BuildRecursive(node + 1, bounds0, primitives0, 0, n0, depth - 1, edges, primitives0, primitives1, primitives1Offset + n1, badRefines);
            int aboveChild = nextFreeNode;
            flags[node] = bestAxis | (aboveChild << 2);
            splitValues[node] = split;
            BuildRecursive(aboveChild, bounds1, primitives1, primitives1Offset, n1, depth - 1, edges, primitives0, primitives1, primitives1Offset + n1, badRefines);
        }

        private bool IsLeaf(int node) { return (flags[node] & 3) == 3; }

        // Whether the filter of the self occlusion of the released code removes the Gaussian from the ray
        private static bool IsSelfOccluded(UgpRay ray, int primitive, UgpGaussian p)
        {
            if (ray.previousPrimitive < 0)
            {
                return false;
            }
            if (ray.previousPrimitive == primitive)
            {
                return true;
            }
            double threshold = ray.normalFilterThreshold;
            if (threshold >= 0)
            {
                return false;
            }
            UgpVector centreConnection = (ray.previousCentre - p.mu).Normalized();
            return Math.Abs(centreConnection.Dot(ray.previousNormal)) < Math.Abs(threshold) && Math.Abs(centreConnection.Dot(p.normal)) < Math.Abs(threshold);
        }

        private struct NodeToVisit
        {
            public int node;
            public double tmin, tmax;
        }

        // Visits the Gaussians whose bounding ellipsoid the ray crosses, node by node from the front. `visit` gets the hit (the range of the ray
        // inside the ellipsoid, within the node) and returns false to stop; `afterLeaf` is called after each leaf and returns false to stop.
        public void IntersectAll(UgpRay ray, Func<int, double, double, UgpGaussian, bool> visit, Func<bool> afterLeaf)
        {
            if (asset.Count == 0)
            {
                return;
            }
            double b0, b1;
            if (!totalBound.Intersect(ray, out b0, out b1))
            {
                return;
            }
            ray.tmin = b0;
            ray.tmax = b1;
            UgpVector inverseDirection = new UgpVector(1.0 / ray.direction.x, 1.0 / ray.direction.y, 1.0 / ray.direction.z);
            NodeToVisit[] toVisit = new NodeToVisit[64];
            int toVisitIndex = 0;
            int node = 0;
            while (true)
            {
                if (!IsLeaf(node))
                {
                    int axis = flags[node] & 3;
                    int aboveChild = flags[node] >> 2;
                    bool belowFirst = ray.direction[axis] >= 0.0;
                    int firstChild = belowFirst ? node + 1 : aboveChild;
                    int secondChild = belowFirst ? aboveChild : node + 1;
                    double tSplit = (splitValues[node] - ray.origin[axis]) * inverseDirection[axis];
                    if (double.IsNaN(tSplit) || ray.tmax <= tSplit)
                    {
                        node = firstChild;
                    }
                    else if (ray.tmin >= tSplit)
                    {
                        node = secondChild;
                    }
                    else
                    {
                        toVisit[toVisitIndex].node = secondChild;
                        toVisit[toVisitIndex].tmin = tSplit;
                        toVisit[toVisitIndex].tmax = ray.tmax;
                        ++toVisitIndex;
                        node = firstChild;
                        ray.tmax = tSplit;
                    }
                }
                else
                {
                    int count = flags[node] >> 2;
                    for (int i = 0; i < count; ++i)
                    {
                        int index = count == 1 ? payload[node] : primitiveIndices[payload[node] + i];
                        double a0, a1;
                        if (!primitiveBounds[index].Intersect(ray, out a0, out a1))
                        {
                            continue;
                        }
                        UgpGaussian p = asset.gaussians[index];
                        if (IsSelfOccluded(ray, index, p))
                        {
                            continue;
                        }
                        double t0, t1;
                        if (p.IntersectEllipsoid(ray, out t0, out t1) && !(t0 > ray.tmax || t1 < ray.tmin))
                        {
                            if (!visit(index, Math.Max(t0, ray.tmin), Math.Min(t1, ray.tmax), p))
                            {
                                return;
                            }
                        }
                    }
                    if (afterLeaf != null && !afterLeaf())
                    {
                        return;
                    }
                    if (toVisitIndex > 0)
                    {
                        --toVisitIndex;
                        node = toVisit[toVisitIndex].node;
                        ray.tmin = toVisit[toVisitIndex].tmin;
                        ray.tmax = toVisit[toVisitIndex].tmax;
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // The free flight (section 5): the ray is stopped inside a Gaussian with the probability of the integral of its density along it
        // ---------------------------------------------------------------------------------------------------------------------------------

        private sealed class Candidate
        {
            public double t0, t1;
            public int primitive;
            public double probability;
            public UgpGaussian gaussian;
        }

        private struct SweepEvent
        {
            public double t;
            public bool begin;
            public int candidate;
        }

        // The Gaussian that stops the ray and the probability that it was this one, u_cdf choosing among the Gaussians in the order of the
        // traversal and u_seg inside an ambiguous segment (where the Gaussians overlap so much that the probabilities sum to more than one)
        public UgpFreeFlight SampleFreeFlight(UgpRay ray, double uCdf, double uSegment)
        {
            UgpFreeFlight sample = new UgpFreeFlight();
            sample.primitive = -1;
            if (asset.Count == 0)
            {
                return sample;
            }
            double b0, b1;
            if (!totalBound.Intersect(ray, out b0, out b1))
            {
                return sample;
            }
            ray.tmin = b0;
            ray.tmax = b1;
            UgpVector inverseDirection = new UgpVector(1.0 / ray.direction.x, 1.0 / ray.direction.y, 1.0 / ray.direction.z);
            NodeToVisit[] toVisit = new NodeToVisit[64];
            int toVisitIndex = 0;
            double cdf = 0.0;
            int node = 0;
            while (true)
            {
                if (!IsLeaf(node))
                {
                    int axis = flags[node] & 3;
                    int aboveChild = flags[node] >> 2;
                    bool belowFirst = ray.direction[axis] >= 0.0;
                    int firstChild = belowFirst ? node + 1 : aboveChild;
                    int secondChild = belowFirst ? aboveChild : node + 1;
                    double tSplit = (splitValues[node] - ray.origin[axis]) * inverseDirection[axis];
                    if (double.IsNaN(tSplit) || ray.tmax <= tSplit)
                    {
                        node = firstChild;
                    }
                    else if (ray.tmin >= tSplit)
                    {
                        node = secondChild;
                    }
                    else
                    {
                        toVisit[toVisitIndex].node = secondChild;
                        toVisit[toVisitIndex].tmin = tSplit;
                        toVisit[toVisitIndex].tmax = ray.tmax;
                        ++toVisitIndex;
                        node = firstChild;
                        ray.tmax = tSplit;
                    }
                }
                else
                {
                    int count = flags[node] >> 2;
                    if (count == 1)
                    {
                        int index = payload[node];
                        double a0, a1;
                        if (primitiveBounds[index].Intersect(ray, out a0, out a1))
                        {
                            UgpGaussian p = asset.gaussians[index];
                            if (!IsSelfOccluded(ray, index, p))
                            {
                                double t0, t1;
                                if (p.IntersectEllipsoid(ray, out t0, out t1) && !(t0 > ray.tmax || t1 < ray.tmin))
                                {
                                    UgpRay segment = new UgpRay(ray.origin, ray.direction, Math.Max(t0, ray.tmin), Math.Min(t1, ray.tmax));
                                    double unsaturated = p.StopProbability(segment);
                                    double probability = Math.Min(cdf + unsaturated, 1.0) - cdf;
                                    if (uCdf < cdf + probability)
                                    {
                                        sample.hit = true;
                                        sample.t0 = segment.tmin;
                                        sample.t1 = segment.tmax;
                                        sample.primitive = index;
                                        sample.probability = probability;
                                        sample.gaussian = p;
                                        return sample;
                                    }
                                    cdf += probability;
                                }
                            }
                        }
                    }
                    else if (count > 1)
                    {
                        List<Candidate> candidates = new List<Candidate>(count);
                        double probabilitySum = 0.0;
                        for (int i = 0; i < count; ++i)
                        {
                            int index = primitiveIndices[payload[node] + i];
                            double a0, a1;
                            if (!primitiveBounds[index].Intersect(ray, out a0, out a1))
                            {
                                continue;
                            }
                            UgpGaussian p = asset.gaussians[index];
                            if (IsSelfOccluded(ray, index, p))
                            {
                                continue;
                            }
                            double t0, t1;
                            if (p.IntersectEllipsoid(ray, out t0, out t1) && !(t0 > ray.tmax || t1 < ray.tmin))
                            {
                                UgpRay segment = new UgpRay(ray.origin, ray.direction, Math.Max(t0, ray.tmin), Math.Min(t1, ray.tmax));
                                double unsaturated = p.StopProbability(segment);
                                probabilitySum += unsaturated;
                                candidates.Add(new Candidate { t0 = segment.tmin, t1 = segment.tmax, primitive = index, probability = unsaturated, gaussian = p });
                            }
                        }
                        bool ambiguous = cdf + probabilitySum > 1.0;
                        if (Sweep(ray, uCdf, uSegment, candidates, ref cdf, ref sample, ambiguous))
                        {
                            return sample;
                        }
                    }
                    if (toVisitIndex > 0)
                    {
                        --toVisitIndex;
                        node = toVisit[toVisitIndex].node;
                        ray.tmin = toVisit[toVisitIndex].tmin;
                        ray.tmax = toVisit[toVisitIndex].tmax;
                    }
                    else
                    {
                        break;
                    }
                }
            }
            return sample;
        }

        // sweep_payload: chooses the Gaussian among the candidates of a leaf; true if one was chosen
        private bool Sweep(UgpRay ray, double uCdf, double uSegment, List<Candidate> candidates, ref double cdf, ref UgpFreeFlight sample, bool ambiguous)
        {
            if (candidates.Count == 0)
            {
                return false;
            }
            if (!ambiguous)
            {
                foreach (Candidate candidate in candidates)
                {
                    if (uCdf < cdf + candidate.probability)
                    {
                        sample.hit = true;
                        sample.t0 = candidate.t0;
                        sample.t1 = candidate.t1;
                        sample.primitive = candidate.primitive;
                        sample.probability = candidate.probability;
                        sample.gaussian = candidate.gaussian;
                        return true;
                    }
                    cdf += candidate.probability;
                }
                return false;
            }
            // line sweep over the segments in which the same set of Gaussians overlaps
            SweepEvent[] events = new SweepEvent[2 * candidates.Count];
            for (int i = 0; i < candidates.Count; ++i)
            {
                events[2 * i] = new SweepEvent { t = candidates[i].t0, begin = true, candidate = i };
                events[2 * i + 1] = new SweepEvent { t = candidates[i].t1, begin = false, candidate = i };
            }
            Array.Sort(events, (a, b) => a.t.CompareTo(b.t));
            List<int> inflight = new List<int>();
            double tPrevious = events[0].t;
            Candidate selected = null;
            double probabilityIfSelected = 0.0;
            foreach (SweepEvent e in events)
            {
                double tCurrent = e.t;
                if (tPrevious != tCurrent && inflight.Count > 0)
                {
                    double cdfBeforeSegment = cdf;
                    probabilityIfSelected = 0.0;
                    foreach (int index in inflight)
                    {
                        Candidate candidate = candidates[index];
                        UgpRay segment = new UgpRay(ray.origin, ray.direction, tPrevious, tCurrent);
                        double probability = candidate.gaussian.StopProbability(segment);
                        if (selected == null && uCdf < cdf + probability)
                        {
                            selected = candidate;
                            probabilityIfSelected = probability;
                        }
                        cdf += probability;
                    }
                    if (inflight.Count == 1)
                    {
                        if (selected != null)
                        {
                            sample.hit = true;
                            sample.t0 = selected.t0;
                            sample.t1 = selected.t1;
                            sample.primitive = selected.primitive;
                            sample.gaussian = selected.gaussian;
                            sample.probability = 1.0 - cdfBeforeSegment;
                            return true;
                        }
                    }
                    else if (cdf <= 1.0)
                    {
                        if (selected != null)
                        {
                            sample.hit = true;
                            sample.t0 = selected.t0;
                            sample.t1 = selected.t1;
                            sample.primitive = selected.primitive;
                            sample.gaussian = selected.gaussian;
                            sample.probability = probabilityIfSelected;
                            return true;
                        }
                    }
                    else
                    {
                        // the Gaussians overlap so much that the segment is ambiguous: the end of the free flight is solved for inside it
                        selected = null;
                        cdf = cdfBeforeSegment;
                        double tSaturating = SolveAmbiguousSegments(candidates, inflight, ray, tPrevious, tCurrent, uCdf - cdf);
                        double cdfSegment = cdf + (uCdf - cdf) * uSegment;
                        int counter = 0;
                        foreach (int index in inflight)
                        {
                            Candidate candidate = candidates[index];
                            UgpRay part = new UgpRay(ray.origin, ray.direction, tPrevious, tSaturating);
                            double probability = candidate.gaussian.StopProbability(part);
                            if (counter == inflight.Count - 1 || cdfSegment < cdf + probability)
                            {
                                sample.hit = true;
                                sample.t0 = candidate.t0;
                                sample.t1 = candidate.t1;
                                sample.primitive = candidate.primitive;
                                sample.gaussian = candidate.gaussian;
                                sample.probability = probability;
                                return true;
                            }
                            cdf += probability;
                            ++counter;
                        }
                    }
                }
                if (e.begin)
                {
                    if (!inflight.Contains(e.candidate))
                    {
                        inflight.Add(e.candidate);
                    }
                }
                else
                {
                    inflight.Remove(e.candidate);
                }
                tPrevious = tCurrent;
            }
            return false;
        }

        // newton_bisection of the released code
        private static double NewtonBisection(double x0, double x1, Func<double, double[]> f, int maxIterations, double xEps, double fEps)
        {
            double fx0 = f(x0)[0], fx1 = f(x1)[0];
            if (Math.Abs(fx0) < fEps)
            {
                return x0;
            }
            if (Math.Abs(fx1) < fEps)
            {
                return x1;
            }
            bool startIsNegative = fx0 < 0;
            double xMid = x0 + (x1 - x0) * -fx0 / (fx1 - fx0);
            double bestAbsolute = double.PositiveInfinity;
            double xBest = xMid;
            for (; maxIterations >= 0; --maxIterations)
            {
                if (!(x0 < xMid && xMid < x1))
                {
                    xMid = (x0 + x1) / 2;
                }
                double[] value = f(xMid);
                if (startIsNegative == (value[0] < 0))
                {
                    x0 = xMid;
                }
                else
                {
                    x1 = xMid;
                }
                double absolute = Math.Abs(value[0]);
                if ((x1 - x0) < xEps || absolute < fEps)
                {
                    return xMid;
                }
                if (absolute < bestAbsolute)
                {
                    bestAbsolute = absolute;
                    xBest = xMid;
                }
                xMid -= value[0] / value[1];
            }
            return xBest;
        }

        // The point of the segment [tmin, tmax] where the summed probabilities of the Gaussians that are in flight reach y
        private double SolveAmbiguousSegments(List<Candidate> candidates, List<int> inflight, UgpRay ray, double tmin, double tmax, double y)
        {
            if (tmin == tmax)
            {
                return tmin;
            }
            Func<double, double[]> f = delegate (double t)
            {
                double value = 0.0, derivative = 0.0;
                UgpVector x = ray.At(t);
                foreach (int index in inflight)
                {
                    UgpGaussian p = candidates[index].gaussian;
                    UgpRay part = new UgpRay(ray.origin, ray.direction, tmin, t);
                    if (p.alphaType == UgpAlpha.Raw)
                    {
                        value += 0.5 * p.RayIntegral(part, true);
                        derivative += 0.5 * p.Eval(x, true);
                    }
                    else
                    {
                        value += p.RayIntegralScaled(part);
                        derivative += p.EvalScaled(x, ray.direction);
                    }
                }
                return new double[] { value - y, derivative };
            };
            return NewtonBisection(tmin, tmax, f, 10, 1e-6, 1e-4);
        }

        // GaussianScene::sample_free_flight: the Gaussian of the free flight with its material (null if the ray is not stopped), the hit range made
        // that of the whole ellipsoid
        public UgpFreeFlight SampleFreeFlightWithMaterial(UgpRay ray, double uCdf, double uSegment, out UgpMaterial material)
        {
            UgpFreeFlight sample = SampleFreeFlight(ray, uCdf, uSegment);
            material = null;
            if (sample.hit)
            {
                double t0, t1;
                if (sample.gaussian.IntersectEllipsoid(ray, out t0, out t1))
                {
                    sample.t0 = t0;
                    sample.t1 = t1;
                }
                material = asset.materials[sample.primitive];
            }
            return sample;
        }

        // GaussianScene::eval_tr: the transmittance along the ray (linear in the stop probabilities), with Russian roulette if rng is given
        public double EvalTransmittance(UgpRay ray, UgpRandom rng)
        {
            double tr = 1.0;
            IntersectAll(ray, delegate (int index, double t0, double t1, UgpGaussian p)
            {
                UgpRay segment = new UgpRay(ray.origin, ray.direction, t0, t1);
                tr -= p.StopProbability(segment);
                if (tr <= 0.0)
                {
                    return false;
                }
                if (rng != null)
                {
                    const double threshold = 0.1;
                    if (tr < threshold)
                    {
                        const double q = 0.75;
                        if (rng.Next() < q)
                        {
                            tr = 0.0;
                        }
                        else
                        {
                            tr /= (1.0 - q);
                        }
                    }
                }
                return tr > 0.0;
            }, null);
            return Math.Max(tr, 0.0);
        }

        // GaussianScene::sample_free_flight_exp_decomp: every Gaussian is an independent exponential primitive, the first of them that stops the ray wins
        public double SampleFreeFlightExponential(UgpRay ray, UgpRandom rng, out UgpMaterial material, out int primitive)
        {
            double tHit = double.PositiveInfinity;
            int hitPrimitive = -1;
            IntersectAll(ray, delegate (int index, double t0, double t1, UgpGaussian p)
            {
                if (tHit <= t0)
                {
                    return true;
                }
                UgpRay segment = new UgpRay(ray.origin, ray.direction, t0, t1);
                double uCdf = rng.Next();
                double cdfSegment = p.alphaType == UgpAlpha.Raw ? 1.0 - Math.Exp(-p.RayIntegral(segment, true)) : p.RayIntegralScaled(segment);
                if (uCdf < cdfSegment)
                {
                    double tCurrent = p.alphaType == UgpAlpha.Raw ? p.InvertRayIntegral(segment, -Math.Log(uCdf), true) : p.InvertRayIntegralScaled(segment, uCdf);
                    if (tCurrent < tHit)
                    {
                        tHit = tCurrent;
                        hitPrimitive = index;
                    }
                }
                return true;
            }, delegate () { return double.IsPositiveInfinity(tHit); });
            primitive = hitPrimitive;
            material = hitPrimitive >= 0 ? asset.materials[hitPrimitive] : null;
            return tHit;
        }

        // GaussianScene::eval_tr_exp
        public double EvalTransmittanceExponential(UgpRay ray, UgpRandom rng)
        {
            double tr = 1.0;
            IntersectAll(ray, delegate (int index, double t0, double t1, UgpGaussian p)
            {
                UgpRay segment = new UgpRay(ray.origin, ray.direction, t0, t1);
                double current = p.alphaType == UgpAlpha.Raw ? Math.Exp(-p.RayIntegral(segment, true)) : 1.0 - p.RayIntegralScaled(segment);
                tr *= current;
                if (tr <= 0.0)
                {
                    return false;
                }
                if (rng != null)
                {
                    const double threshold = 0.1;
                    if (tr < threshold)
                    {
                        const double q = 0.75;
                        if (rng.Next() < q)
                        {
                            tr = 0.0;
                        }
                        else
                        {
                            tr /= (1.0 - q);
                        }
                    }
                }
                return tr > 0.0;
            }, null);
            return Math.Max(tr, 0.0);
        }
    }
}

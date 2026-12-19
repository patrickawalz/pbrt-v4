// Unified Gaussian Primitives (Zhou, Wu, Yan, TOG 2026), Section 7.1: conversion of a mesh and of a 3DGS reconstruction to Gaussian primitives.
// These parts are not in the release (its README says so): this is written from the text of the paper. Where the text leaves a value or a reading open the
// choice is documented at that place.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    // UgpMeshHit Definition: the closest point of the mesh to a query point
    public struct UgpMeshHit
    {
        public int triangle;
        // point = (1 - u - v) p0 + u p1 + v p2
        public double u, v;
        public UgpVector point, normal;
        public double distance;
    }

    // UgpMesh Definition: a triangle mesh that is the source of a conversion: positions, triangles, optional vertex normals, and the material at
    // a point of a triangle (the delegate gets the triangle and the barycentric coordinates u, v of the point: a texture is read through it)
    public sealed class UgpMesh
    {
        public UgpVector[] positions;
        public int[] indices;
        public UgpVector[] normals;
        public Func<int, double, double, UgpClosure> material;

        private struct Node
        {
            public UgpVector min, max;
            // a leaf has count > 0 and its first triangle at first, an inner node has its children at first and first + 1
            public int first, count;
        }

        private Node[] nodes;
        private int[] order;
        private double surfaceArea;
        private double[] areaCdf;

        public UgpMesh(UgpVector[] positions, int[] indices, UgpVector[] normals, Func<int, double, double, UgpClosure> material)
        {
            this.positions = positions;
            this.indices = indices;
            this.normals = normals;
            this.material = material;
            BuildAreas();
            BuildBvh();
        }

        public int TriangleCount
        {
            get { return indices.Length / 3; }
        }

        public double SurfaceArea
        {
            get { return surfaceArea; }
        }

        private void BuildAreas()
        {
            areaCdf = new double[TriangleCount];
            double sum = 0.0;
            for (int i = 0; i < TriangleCount; ++i)
            {
                UgpVector p0 = positions[indices[3 * i]], p1 = positions[indices[3 * i + 1]], p2 = positions[indices[3 * i + 2]];
                sum += 0.5 * (p1 - p0).Cross(p2 - p0).Norm();
                areaCdf[i] = sum;
            }
            surfaceArea = sum;
        }

        // The triangle of the uniform sampling by area and the barycentric coordinates in it
        public void SampleSurface(double u0, double u1, double u2, out int triangle, out double u, out double v)
        {
            double target = u0 * surfaceArea;
            int lo = 0, hi = areaCdf.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (areaCdf[mid] < target)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            triangle = lo;
            double root = Math.Sqrt(u1);
            u = 1.0 - root;
            v = u2 * root;
        }

        public UgpVector Position(int triangle, double u, double v)
        {
            return positions[indices[3 * triangle]] * (1.0 - u - v) + positions[indices[3 * triangle + 1]] * u + positions[indices[3 * triangle + 2]] * v;
        }

        public UgpVector Normal(int triangle, double u, double v)
        {
            int i0 = indices[3 * triangle], i1 = indices[3 * triangle + 1], i2 = indices[3 * triangle + 2];
            if (normals != null)
            {
                UgpVector n = normals[i0] * (1.0 - u - v) + normals[i1] * u + normals[i2] * v;
                if (n.SquaredNorm() > 0.0)
                {
                    return n.Normalized();
                }
            }
            return (positions[i1] - positions[i0]).Cross(positions[i2] - positions[i0]).Normalized();
        }

        public UgpClosure Material(int triangle, double u, double v)
        {
            return material(triangle, u, v);
        }

        private void BuildBvh()
        {
            int count = TriangleCount;
            order = new int[count];
            UgpVector[] centroids = new UgpVector[count];
            for (int i = 0; i < count; ++i)
            {
                order[i] = i;
                centroids[i] = (positions[indices[3 * i]] + positions[indices[3 * i + 1]] + positions[indices[3 * i + 2]]) / 3.0;
            }
            List<Node> list = new List<Node>();
            list.Add(new Node());
            BuildNode(list, 0, 0, count, centroids);
            nodes = list.ToArray();
        }

        private void BuildNode(List<Node> list, int index, int begin, int end, UgpVector[] centroids)
        {
            UgpVector min = new UgpVector(double.MaxValue, double.MaxValue, double.MaxValue), max = new UgpVector(-double.MaxValue, -double.MaxValue, -double.MaxValue);
            UgpVector centroidMin = min, centroidMax = max;
            for (int i = begin; i < end; ++i)
            {
                int triangle = order[i];
                for (int k = 0; k < 3; ++k)
                {
                    UgpVector p = positions[indices[3 * triangle + k]];
                    min = new UgpVector(Math.Min(min.x, p.x), Math.Min(min.y, p.y), Math.Min(min.z, p.z));
                    max = new UgpVector(Math.Max(max.x, p.x), Math.Max(max.y, p.y), Math.Max(max.z, p.z));
                }
                UgpVector c = centroids[triangle];
                centroidMin = new UgpVector(Math.Min(centroidMin.x, c.x), Math.Min(centroidMin.y, c.y), Math.Min(centroidMin.z, c.z));
                centroidMax = new UgpVector(Math.Max(centroidMax.x, c.x), Math.Max(centroidMax.y, c.y), Math.Max(centroidMax.z, c.z));
            }
            Node node = new Node();
            node.min = min;
            node.max = max;
            if (end - begin <= 4)
            {
                node.first = begin;
                node.count = end - begin;
                list[index] = node;
                return;
            }
            UgpVector extent = centroidMax - centroidMin;
            int axis = extent.x >= extent.y && extent.x >= extent.z ? 0 : (extent.y >= extent.z ? 1 : 2);
            if (extent[axis] <= 0.0)
            {
                node.first = begin;
                node.count = end - begin;
                list[index] = node;
                return;
            }
            int middle = (begin + end) / 2;
            Array.Sort(order, begin, end - begin, Comparer<int>.Create((a, b) => centroids[a][axis].CompareTo(centroids[b][axis])));
            node.first = list.Count;
            node.count = 0;
            list[index] = node;
            list.Add(new Node());
            list.Add(new Node());
            BuildNode(list, node.first, begin, middle, centroids);
            BuildNode(list, node.first + 1, middle, end, centroids);
        }

        private static double BoxDistanceSquared(UgpVector p, UgpVector min, UgpVector max)
        {
            double dx = Math.Max(Math.Max(min.x - p.x, 0.0), p.x - max.x);
            double dy = Math.Max(Math.Max(min.y - p.y, 0.0), p.y - max.y);
            double dz = Math.Max(Math.Max(min.z - p.z, 0.0), p.z - max.z);
            return dx * dx + dy * dy + dz * dz;
        }

        // The closest point on a triangle (Ericson, Real-Time Collision Detection), with the barycentric coordinates of the point
        private static UgpVector ClosestOnTriangle(UgpVector p, UgpVector a, UgpVector b, UgpVector c, out double u, out double v)
        {
            UgpVector ab = b - a, ac = c - a, ap = p - a;
            double d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0.0 && d2 <= 0.0)
            {
                u = 0.0;
                v = 0.0;
                return a;
            }
            UgpVector bp = p - b;
            double d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0.0 && d4 <= d3)
            {
                u = 1.0;
                v = 0.0;
                return b;
            }
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0.0 && d1 >= 0.0 && d3 <= 0.0)
            {
                double w = d1 / (d1 - d3);
                u = w;
                v = 0.0;
                return a + ab * w;
            }
            UgpVector cp = p - c;
            double d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0.0 && d5 <= d6)
            {
                u = 0.0;
                v = 1.0;
                return c;
            }
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0.0 && d2 >= 0.0 && d6 <= 0.0)
            {
                double w = d2 / (d2 - d6);
                u = 0.0;
                v = w;
                return a + ac * w;
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0.0 && (d4 - d3) >= 0.0 && (d5 - d6) >= 0.0)
            {
                double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                u = 1.0 - w;
                v = w;
                return b + (c - b) * w;
            }
            double denominator = 1.0 / (va + vb + vc);
            u = vb * denominator;
            v = vc * denominator;
            return a + ab * u + ac * v;
        }

        private static bool IntersectBox(UgpVector origin, UgpVector inverseDirection, UgpVector min, UgpVector max, double tMax)
        {
            double t0 = 0.0, t1 = tMax;
            for (int axis = 0; axis < 3; ++axis)
            {
                double near = (min[axis] - origin[axis]) * inverseDirection[axis];
                double far = (max[axis] - origin[axis]) * inverseDirection[axis];
                if (near > far)
                {
                    double swap = near;
                    near = far;
                    far = swap;
                }
                t0 = Math.Max(t0, near);
                t1 = Math.Min(t1, far);
                if (t0 > t1)
                {
                    return false;
                }
            }
            return true;
        }

        // The first hit of the ray with the mesh (Moeller and Trumbore); the distance along the direction
        public bool Intersect(UgpVector origin, UgpVector direction, out double distance)
        {
            distance = double.MaxValue;
            UgpVector inverseDirection = new UgpVector(1.0 / direction.x, 1.0 / direction.y, 1.0 / direction.z);
            int[] stack = new int[64];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                Node node = nodes[stack[--top]];
                if (!IntersectBox(origin, inverseDirection, node.min, node.max, distance))
                {
                    continue;
                }
                if (node.count > 0)
                {
                    for (int i = node.first; i < node.first + node.count; ++i)
                    {
                        int triangle = order[i];
                        UgpVector p0 = positions[indices[3 * triangle]];
                        UgpVector e1 = positions[indices[3 * triangle + 1]] - p0, e2 = positions[indices[3 * triangle + 2]] - p0;
                        UgpVector pv = direction.Cross(e2);
                        double det = e1.Dot(pv);
                        if (det == 0.0)
                        {
                            continue;
                        }
                        double inverse = 1.0 / det;
                        UgpVector tv = origin - p0;
                        double u = tv.Dot(pv) * inverse;
                        if (u < 0.0 || u > 1.0)
                        {
                            continue;
                        }
                        UgpVector qv = tv.Cross(e1);
                        double v = direction.Dot(qv) * inverse;
                        if (v < 0.0 || u + v > 1.0)
                        {
                            continue;
                        }
                        double t = e2.Dot(qv) * inverse;
                        if (t > 1e-9 && t < distance)
                        {
                            distance = t;
                        }
                    }
                }
                else
                {
                    stack[top++] = node.first;
                    stack[top++] = node.first + 1;
                }
            }
            return distance < double.MaxValue;
        }

        // The closest point of the mesh to p
        public UgpMeshHit Closest(UgpVector p)
        {
            UgpMeshHit best = new UgpMeshHit();
            double bestSquared = double.MaxValue;
            best.triangle = -1;
            int[] stack = new int[64];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int index = stack[--top];
                Node node = nodes[index];
                if (BoxDistanceSquared(p, node.min, node.max) >= bestSquared)
                {
                    continue;
                }
                if (node.count > 0)
                {
                    for (int i = node.first; i < node.first + node.count; ++i)
                    {
                        int triangle = order[i];
                        double u, v;
                        UgpVector q = ClosestOnTriangle(p, positions[indices[3 * triangle]], positions[indices[3 * triangle + 1]], positions[indices[3 * triangle + 2]], out u, out v);
                        double squared = (q - p).SquaredNorm();
                        if (squared < bestSquared)
                        {
                            bestSquared = squared;
                            best.triangle = triangle;
                            best.u = u;
                            best.v = v;
                            best.point = q;
                        }
                    }
                }
                else
                {
                    double d0 = BoxDistanceSquared(p, nodes[node.first].min, nodes[node.first].max);
                    double d1 = BoxDistanceSquared(p, nodes[node.first + 1].min, nodes[node.first + 1].max);
                    // the closer child is visited first
                    if (d0 < d1)
                    {
                        stack[top++] = node.first + 1;
                        stack[top++] = node.first;
                    }
                    else
                    {
                        stack[top++] = node.first;
                        stack[top++] = node.first + 1;
                    }
                }
            }
            best.distance = Math.Sqrt(bestSquared);
            best.normal = Normal(best.triangle, best.u, best.v);
            return best;
        }
    }

    // UgpConversionSettings Definition: the parameters of the conversion of a mesh (the thresholds of Equation 17 are not given in the paper: the values here are choices)
    public sealed class UgpConversionSettings
    {
        // epsilon of the paper: the cutoff of the Gaussian, the scale of the bounding ellipsoid
        public double cutoff = UgpGaussian.BoundingEllipsoidScale;
        // k of the paper
        public double extentInSpacings = 16.0;
        // s_z = 0.1 s_x
        public double flatness = 0.1;
        // the number of samples of the neighbourhood of a Gaussian
        public int samples = 2048;
        // epsilon_k: the largest difference of a BSDF parameter to that at the centre (all parameters of UgpConversion.Parameters)
        public double parameterThreshold = 0.1;
        // epsilon_n: the normal of a sample is an outlier if n_i . n_mu < 1 - epsilon_n
        public double normalThreshold = 0.1;
        // epsilon_d, in spacings of the Gaussians: a sample is an outlier if the closest point of the mesh is farther than this
        public double distanceThreshold = 0.25;
        // the magnitude of an opaque Gaussian (the release sets an emissive one to this)
        public double opaqueMagnitude = 10000.0;
        public ulong seed = 1;
    }

    // UgpConversion Definition: Section 7.1
    public static class UgpConversion
    {
        public const int ParameterCount = 13;

        // The BSDF parameter vector phi of a closure: base colour, the two roughnesses, metallic, ior, specular R0 multiplier, specular and diffuse transmission, emission
        public static void Parameters(UgpClosure closure, double[] phi)
        {
            phi[0] = closure.basecolor.x;
            phi[1] = closure.basecolor.y;
            phi[2] = closure.basecolor.z;
            phi[3] = closure.ax;
            phi[4] = closure.ay;
            phi[5] = closure.metallic;
            phi[6] = closure.ior;
            phi[7] = closure.specularR0Multiplier;
            phi[8] = closure.specularTransmission;
            phi[9] = closure.diffuseTransmission;
            phi[10] = closure.emissive.x;
            phi[11] = closure.emissive.y;
            phi[12] = closure.emissive.z;
        }

        public static UgpClosure ToClosure(double[] phi, UgpClosure template)
        {
            UgpClosure closure = template.Clone();
            closure.basecolor = new UgpVector(phi[0], phi[1], phi[2]);
            closure.ax = phi[3];
            closure.ay = phi[4];
            closure.roughness = Math.Sqrt(0.5 * (closure.ax + closure.ay));
            closure.metallic = phi[5];
            closure.ior = phi[6];
            closure.specularR0Multiplier = phi[7];
            closure.specularTransmission = phi[8];
            closure.diffuseTransmission = phi[9];
            closure.emissive = new UgpVector(phi[10], phi[11], phi[12]);
            return closure;
        }

        private static double NextGaussian(UgpRandom random)
        {
            double u0 = Math.Max(random.Next(), 1e-300), u1 = random.Next();
            return Math.Sqrt(-2.0 * Math.Log(u0)) * Math.Cos(2.0 * Math.PI * u1);
        }

        // The SGGX matrix of a distribution of normals (Heitz et al. 2015: S_ij is the second moment of the normals, the mean of n n^T). A single normal is the delta.
        public static UgpSggx FitSggx(IList<UgpVector> normals)
        {
            double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (UgpVector n in normals)
            {
                xx += n.x * n.x;
                xy += n.x * n.y;
                xz += n.x * n.z;
                yy += n.y * n.y;
                yz += n.y * n.z;
                zz += n.z * n.z;
            }
            double inverse = 1.0 / normals.Count;
            UgpMatrix s = UgpMatrix.FromRows(new UgpVector(xx, xy, xz) * inverse, new UgpVector(xy, yy, yz) * inverse, new UgpVector(xz, yz, zz) * inverse);
            UgpVector values;
            UgpMatrix vectors;
            SymmetricEigen(s, out values, out vectors);
            double largest = Math.Max(values.x, Math.Max(values.y, values.z));
            int largestIndex = values.x == largest ? 0 : (values.y == largest ? 1 : 2);
            double rest = values.x + values.y + values.z - largest;
            if (rest < 1e-6)
            {
                // the normals agree: the delta distribution of their direction
                return UgpSggx.FromDeltaNormal(vectors.Column(largestIndex).Normalized());
            }
            return UgpSggx.FromMatrix(s);
        }

        private static void SymmetricEigen(UgpMatrix a, out UgpVector values, out UgpMatrix vectors)
        {
            UgpMath.SymmetricEigen(a, out values, out vectors);
        }

        // The Gaussians of a mesh, Section 7.1 "Conversion from Meshes"
        public static UgpAsset FromMesh(UgpMesh mesh, int count, UgpConversionSettings settings)
        {
            // the extent of the Gaussian (the radius of its bounding ellipsoid) is k spacings, the spacing being sqrt(A / N) (the paper writes s = epsilon k A / n,
            // which is a length only with the square root)
            double spacing = Math.Sqrt(mesh.SurfaceArea / count);
            double initialExtent = settings.extentInSpacings * spacing;
            double initialScale = settings.cutoff * initialExtent;
            double distanceThreshold = settings.distanceThreshold * spacing;
            UgpGaussian[] gaussians = new UgpGaussian[count];
            UgpMaterial[] materials = new UgpMaterial[count];
            Parallel.For(0, count, index =>
            {
                UgpRandom random = new UgpRandom(settings.seed, (ulong)(2 * index + 1));
                int triangle;
                double u, v;
                mesh.SampleSurface(random.Next(), random.Next(), random.Next(), out triangle, out u, out v);
                UgpVector mu = mesh.Position(triangle, u, v);
                UgpVector normal = mesh.Normal(triangle, u, v);
                UgpClosure centreClosure = mesh.Material(triangle, u, v);
                double[] centrePhi = new double[ParameterCount], samplePhi = new double[ParameterCount], mean = new double[ParameterCount];
                Parameters(centreClosure, centrePhi);
                UgpVector tangentA, tangentB;
                UgpMath.OrthonormalBasis(normal, out tangentA, out tangentB);
                // the samples of the Gaussian, projected to the plane of the centre and the normal; those that are not like the centre are outliers
                List<UgpVector> accepted = new List<UgpVector>();
                List<UgpVector> outliers = new List<UgpVector>();
                int acceptedCount = 0;
                for (int i = 0; i < settings.samples; ++i)
                {
                    UgpVector offset = tangentA * (initialScale * NextGaussian(random)) + tangentB * (initialScale * NextGaussian(random));
                    UgpVector p = mu + offset;
                    UgpMeshHit hit = mesh.Closest(p);
                    UgpClosure closure = mesh.Material(hit.triangle, hit.u, hit.v);
                    Parameters(closure, samplePhi);
                    bool outlier = hit.distance > distanceThreshold || hit.normal.Dot(normal) < 1.0 - settings.normalThreshold;
                    for (int k = 0; k < ParameterCount && !outlier; ++k)
                    {
                        outlier = Math.Abs(samplePhi[k] - centrePhi[k]) > settings.parameterThreshold;
                    }
                    if (outlier)
                    {
                        outliers.Add(offset);
                    }
                    else
                    {
                        for (int k = 0; k < ParameterCount; ++k)
                        {
                            mean[k] += samplePhi[k];
                        }
                        ++acceptedCount;
                    }
                }
                // s_x is set by the closest outlier, along the direction to it; its extent is the distance (the bounding ellipsoid reaches the outlier, so that the
                // silhouette and the texture details stay), and s_y is the largest that keeps every outlier outside the bounding ellipsoid
                double extentX = initialExtent, extentY = initialExtent;
                UgpVector rx = tangentA;
                if (outliers.Count > 0)
                {
                    double closest = double.MaxValue;
                    UgpVector closestOffset = tangentA;
                    foreach (UgpVector offset in outliers)
                    {
                        double distance = offset.Norm();
                        if (distance < closest)
                        {
                            closest = distance;
                            closestOffset = offset;
                        }
                    }
                    extentX = Math.Min(closest, initialExtent);
                    rx = closestOffset.Normalized();
                    UgpVector ry = normal.Cross(rx);
                    foreach (UgpVector offset in outliers)
                    {
                        double x = offset.Dot(rx), y = offset.Dot(ry);
                        double inside = 1.0 - (x * x) / (extentX * extentX);
                        if (inside > 0.0)
                        {
                            extentY = Math.Min(extentY, Math.Abs(y) / Math.Sqrt(inside));
                        }
                    }
                    extentY = Math.Min(Math.Max(extentY, extentX), initialExtent);
                }
                UgpVector rotationY = normal.Cross(rx);
                UgpMatrix rotation = UgpMatrix.FromColumns(rx, rotationY, normal);
                double scaleX = settings.cutoff * extentX;
                UgpVector scale = new UgpVector(scaleX, settings.cutoff * extentY, settings.flatness * scaleX);
                gaussians[index] = new UgpGaussian(mu, UgpQuaternion.FromMatrix(rotation).Normalized(), scale, settings.opaqueMagnitude, UgpAlpha.Raw);
                // the BSDF parameters are the mean of the accepted samples (the centre is itself a sample of the surface, so there is always one)
                if (acceptedCount == 0)
                {
                    Array.Copy(centrePhi, mean, ParameterCount);
                    acceptedCount = 1;
                }
                for (int k = 0; k < ParameterCount; ++k)
                {
                    mean[k] /= acceptedCount;
                }
                materials[index] = new UgpMaterial(UgpSggx.FromDeltaNormal(normal), ToClosure(mean, centreClosure));
            });
            UgpAsset asset = new UgpAsset();
            asset.gaussians.AddRange(gaussians);
            asset.materials.AddRange(materials);
            UgpScenes.AddLights(asset);
            return asset;
        }

        // The magnitude c of the Gaussian whose 3DGS opacity is alpha (Appendix C, Equation 26): the opacity is the weight of the blending of 3DGS, the value of the
        // projected Gaussian, which is the integral of the density along an infinite ray divided by the view dependent scale 2 pi sqrt(|Sigma|) of that ray. It is a
        // function of the direction of the ray; the direction of the shortest axis (the normal of a flat Gaussian) is used. The probability of a stop that the
        // Gaussian has in this port (the half of its ray integral, as in the release) is made equal to the opacity for that ray through the centre.
        public static double MagnitudeFromOpacity(UgpGaussian gaussian, double opacity)
        {
            UgpVector direction = gaussian.normal;
            double extent = Math.Max(gaussian.bounds.max.x - gaussian.bounds.min.x, Math.Max(gaussian.bounds.max.y - gaussian.bounds.min.y, gaussian.bounds.max.z - gaussian.bounds.min.z));
            UgpRay ray = new UgpRay(gaussian.mu - direction * extent, direction, 0.0, 2.0 * extent);
            double t0, t1;
            if (!gaussian.IntersectEllipsoid(ray, out t0, out t1))
            {
                return 0.0;
            }
            ray.tmin = t0;
            ray.tmax = t1;
            double unit = 0.5 * gaussian.RayIntegral(ray, false);
            return opacity / unit;
        }

        // The Gaussians of a 3DGS reconstruction (the asset of UgpScenes.LoadPly with UgpAlpha.Raw and unit scalar, the intensity scale of each being its opacity)
        // with the appearance of the source model: the shape is kept, the magnitude is remapped from the opacity, and the phase function is the average of the BSDF
        // parameters and the SGGX fit of the normals at the closest points of the model to samples of the Gaussian.
        public static UgpAsset From3dgs(UgpAsset reconstruction, UgpMesh source, UgpConversionSettings settings)
        {
            int count = reconstruction.Count;
            UgpGaussian[] gaussians = new UgpGaussian[count];
            UgpMaterial[] materials = new UgpMaterial[count];
            Parallel.For(0, count, index =>
            {
                UgpGaussian original = reconstruction.gaussians[index];
                double magnitude = MagnitudeFromOpacity(original, original.intensityScale);
                gaussians[index] = new UgpGaussian(original.mu, original.quaternion, original.scale, magnitude, UgpAlpha.Raw);
                UgpRandom random = new UgpRandom(settings.seed, (ulong)(2 * index + 1));
                double[] phi = new double[ParameterCount], mean = new double[ParameterCount];
                List<UgpVector> normals = new List<UgpVector>(settings.samples);
                UgpClosure template = null;
                for (int i = 0; i < settings.samples; ++i)
                {
                    UgpVector local = new UgpVector(NextGaussian(random), NextGaussian(random), NextGaussian(random));
                    UgpVector p = original.mu + original.rs * local;
                    UgpMeshHit hit = source.Closest(p);
                    UgpClosure closure = source.Material(hit.triangle, hit.u, hit.v);
                    if (template == null)
                    {
                        template = closure;
                    }
                    Parameters(closure, phi);
                    for (int k = 0; k < ParameterCount; ++k)
                    {
                        mean[k] += phi[k];
                    }
                    normals.Add(hit.normal);
                }
                for (int k = 0; k < ParameterCount; ++k)
                {
                    mean[k] /= settings.samples;
                }
                materials[index] = new UgpMaterial(FitSggx(normals), ToClosure(mean, template));
            });
            UgpAsset asset = new UgpAsset();
            asset.gaussians.AddRange(gaussians);
            asset.materials.AddRange(materials);
            UgpScenes.AddLights(asset);
            return asset;
        }
    }
}

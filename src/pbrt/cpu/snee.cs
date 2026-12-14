// (not in pbrt-v4) snee.cs
//
// Specular next event estimation (Loubet, Zeltner, Holzschuch and Jakob 2020): the connection of a point pv to a point pl of a light through one
// reflection on an object of triangles with a rough (GGX) conductor, sampled where the paths are. The triangle is taken with a probability
// in proportion to the amount of light that the slope-space integral predicts for it (slopespace.cs), and the point of the triangle in the
// triangle of slopes. Every triangle that faces both points can be taken and every point of it can be sampled, with a density that is known
// (SneeDensity gives it for any point of the object), so the estimate is combined with the path that samples the same vertex with the
// scattering function at pv, by multiple importance sampling: the approximations of the paper (the far field, the slopes that vary linearly)
// only decide where the samples go.
//
// The triangle is found by going down a tree of the triangles, at each node by the importance of its two children for the two points (the paper
// prunes the triangles with a hierarchy of boxes that it finds by tracing rays, which does not hold every path, and by chance; here every
// triangle keeps a probability, which is the product of the shares on the way down and can be had for any triangle).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace pbrt
{
    public sealed partial class SpecularManifoldSampler
    {
        // A rough conductor of triangles
        sealed class SneeObject
        {
            public BoundVector[] positions;
            public BoundVector[] normals;
            public double alpha;
            public bool valid;
            // The tree of the triangles (BuildSneeTree): the triangles of a leaf are order[first .. first + count)
            public SneeNode[] nodes;
            public int[] order;
        }

        // A node of the tree of the triangles of a rough object: the box of its triangles, the cone of their normals (an axis and the cosine of
        // the widest angle from it), their area, and its two children (-1 at a leaf)
        struct SneeNode
        {
            public BoundVector centre;
            public double radius;
            public BoundVector axis;
            public double coneCosine;
            public double area;
            public int left, right, parent;
            public int first, count;
            public double[] box;
        }

        const int SneeLeafSize = 4;

        static void BuildSneeTree(SneeObject o)
        {
            int triangles = o.positions.Length / 3;
            o.order = new int[triangles];
            BoundVector[] centres = new BoundVector[triangles];
            for (int k = 0; k < triangles; ++k)
            {
                o.order[k] = k;
                centres[k] = (o.positions[3 * k] + o.positions[3 * k + 1] + o.positions[3 * k + 2]) * (1.0 / 3);
            }
            List<SneeNode> nodes = new List<SneeNode>();
            BuildSneeNode(o, centres, nodes, 0, triangles, -1);
            o.nodes = nodes.ToArray();
        }

        static int BuildSneeNode(SneeObject o, BoundVector[] centres, List<SneeNode> nodes, int first, int count, int parent)
        {
            SneeNode node = new SneeNode();
            node.first = first;
            node.count = count;
            node.parent = parent;
            node.left = -1;
            node.right = -1;
            node.box = new double[] { double.MaxValue, double.MinValue, double.MaxValue, double.MinValue, double.MaxValue, double.MinValue };
            double[] centreBox = new double[] { double.MaxValue, double.MinValue, double.MaxValue, double.MinValue, double.MaxValue, double.MinValue };
            BoundVector normalSum = new BoundVector(0, 0, 0);
            for (int i = first; i < first + count; ++i)
            {
                int k = o.order[i];
                for (int c = 0; c < 3; ++c)
                {
                    BoundVector p = o.positions[3 * k + c];
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        node.box[2 * axis] = Math.Min(node.box[2 * axis], p[axis]);
                        node.box[2 * axis + 1] = Math.Max(node.box[2 * axis + 1], p[axis]);
                    }
                    normalSum = normalSum + o.normals[3 * k + c];
                }
                for (int axis = 0; axis < 3; ++axis)
                {
                    centreBox[2 * axis] = Math.Min(centreBox[2 * axis], centres[k][axis]);
                    centreBox[2 * axis + 1] = Math.Max(centreBox[2 * axis + 1], centres[k][axis]);
                }
                node.area += 0.5 * (o.positions[3 * k + 1] - o.positions[3 * k]).Cross(o.positions[3 * k + 2] - o.positions[3 * k]).Norm();
            }
            node.centre = new BoundVector(0.5 * (node.box[0] + node.box[1]), 0.5 * (node.box[2] + node.box[3]), 0.5 * (node.box[4] + node.box[5]));
            node.radius = 0.5 * new BoundVector(node.box[1] - node.box[0], node.box[3] - node.box[2], node.box[5] - node.box[4]).Norm();
            node.coneCosine = -1;
            if (normalSum.Norm() > 0)
            {
                node.axis = normalSum.Normalized();
                node.coneCosine = 1;
                for (int i = first; i < first + count; ++i)
                {
                    for (int c = 0; c < 3; ++c)
                    {
                        node.coneCosine = Math.Min(node.coneCosine, node.axis.Dot(o.normals[3 * o.order[i] + c]));
                    }
                }
            }
            int index = nodes.Count;
            nodes.Add(node);
            if (count <= SneeLeafSize)
            {
                return index;
            }
            // (the triangles in two halves along the longest side of the box of their centres)
            int splitAxis = 0;
            double longest = -1;
            for (int axis = 0; axis < 3; ++axis)
            {
                double extent = centreBox[2 * axis + 1] - centreBox[2 * axis];
                if (extent > longest)
                {
                    longest = extent;
                    splitAxis = axis;
                }
            }
            Array.Sort(o.order, first, count, Comparer<int>.Create((int a, int b) => centres[a][splitAxis].CompareTo(centres[b][splitAxis])));
            int half = count / 2;
            int left = BuildSneeNode(o, centres, nodes, first, half, index);
            int right = BuildSneeNode(o, centres, nodes, first + half, count - half, index);
            node.left = left;
            node.right = right;
            nodes[index] = node;
            return index;
        }

        // What the triangles of the node may send from pl to pv, for the choice between two nodes: their area, the GGX distribution at the least
        // angle that the half vector of the two points can have to a normal of the node, over the squares of the distances. It is not a bound
        // (the angles are those of the centre of the box, widened by the size of the box as seen from the two points); it only has to be
        // above 0 and the same wherever it is asked, which is what makes the probability of a triangle known.
        static double SneeImportance(SneeObject o, int index, BoundVector pv, BoundVector pl)
        {
            SneeNode node = o.nodes[index];
            BoundVector toV = pv - node.centre, toL = pl - node.centre;
            double dv = toV.Norm(), dl = toL.Norm();
            double least = 0;
            if (dv > node.radius && dl > node.radius && node.coneCosine > -1)
            {
                BoundVector h = toV * (1 / dv) + toL * (1 / dl);
                double length = h.Norm();
                if (length > 1e-9)
                {
                    BoundVector axis = node.axis.Dot(toV) >= 0 ? node.axis : node.axis * -1.0;
                    double angle = Math.Acos(Math.Max(-1, Math.Min(1, h.Dot(axis) / length)));
                    double spread = Math.Acos(Math.Max(-1, Math.Min(1, node.coneCosine))) + Math.Asin(node.radius / dv) + Math.Asin(node.radius / dl);
                    least = Math.Max(0, angle - spread);
                }
            }
            double value = 1e-6;
            if (least < 1.5)
            {
                double t = Math.Tan(least) / o.alpha;
                double d = 1 + t * t;
                value += 1 / (d * d);
            }
            double rv = Math.Max(dv, node.radius), rl = Math.Max(dl, node.radius);
            return node.area * value / (rv * rv * rl * rl + 1e-300);
        }

        readonly ConcurrentDictionary<CasterKey, Lazy<SneeObject>> sneeObjects = new ConcurrentDictionary<CasterKey, Lazy<SneeObject>>();

        SneeObject MakeSneeObject(ManifoldTracer tracer, CasterKey key)
        {
            SneeObject made = new SneeObject();
            if (!trianglePositions.TryGetValue(key, out BoundVector[] positions))
            {
                return made;
            }
            BoundVector[] normals = triangleNormals[key];
            // The scattering function of the object, at the first triangle that a ray finds: a conductor that is not smooth
            for (int k = 0; k + 2 < positions.Length && !made.valid; k += 3)
            {
                BoundVector centre = (positions[k] + positions[k + 1] + positions[k + 2]) * (1.0 / 3);
                BoundVector normal = (normals[k] + normals[k + 1] + normals[k + 2]).Normalized();
                Point3f at = new Point3f((float)centre.x, (float)centre.y, (float)centre.z);
                Vector3f along = new Vector3f((float)normal.x, (float)normal.y, (float)normal.z);
                Float gap = (Float)(1e-3 * (1 + centre.Norm()));
                for (int side = 0; side < 2; ++side)
                {
                    Vector3f from = side == 0 ? along : -along;
                    Ray ray = new Ray(at + from * gap, -from, 0);
                    if (tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf) && key.Matches(intr) && Distance(intr.p(), at) <= 2 * gap && (bool)bsdf)
                    {
                        if (!(bsdf.GetBxDF() is ConductorBxDF conductor) || conductor.IsSpecular() ||
                            !(conductor.Distribution() is TrowbridgeReitzDistribution distribution))
                        {
                            return made;
                        }
                        made.alpha = Math.Sqrt((double)distribution.AlphaX() * distribution.AlphaY());
                        made.valid = made.alpha > 0;
                        break;
                    }
                }
            }
            made.positions = positions;
            made.normals = normals;
            if (made.valid)
            {
                BuildSneeTree(made);
            }
            return made;
        }

        SneeObject SneeEntry(ManifoldTracer tracer, CasterKey key)
        {
            return sneeObjects.GetOrAdd(key, (CasterKey k) => new Lazy<SneeObject>(() => MakeSneeObject(tracer, k))).Value;
        }

        // Whether the object takes the connections of specular next event estimation
        public bool SneeTakes(ManifoldTracer tracer, CasterKey key)
        {
            return SneeEntry(tracer, key).valid;
        }

        // The triangle of slopes of the triangle k for the two points (the slope of the half vector less the slope of the normal, at each corner)
        // and what the triangle is predicted to send from pl to pv, up to a factor that the triangles share. False where the triangle sends
        // nothing (a point behind it).
        static bool SneeTriangle(SneeObject o, int k, BoundVector pv, BoundVector pl, double[] slopes, out double weight, out double area)
        {
            weight = 0;
            BoundVector p0 = o.positions[3 * k], p1 = o.positions[3 * k + 1], p2 = o.positions[3 * k + 2];
            BoundVector face = (p1 - p0).Cross(p2 - p0);
            area = 0.5 * face.Norm();
            if (!(area > 0))
            {
                return false;
            }
            BoundVector centre = (p0 + p1 + p2) * (1.0 / 3);
            BoundVector toV = pv - centre, toL = pl - centre;
            double sideV = face.Dot(toV), sideL = face.Dot(toL);
            if (sideV * sideL <= 0)
            {
                return false;
            }
            BoundVector z = (o.normals[3 * k] + o.normals[3 * k + 1] + o.normals[3 * k + 2]).Normalized();
            double flip = z.Dot(toV) >= 0 ? 1 : -1;
            z = z * flip;
            BoundVector other = Math.Abs(z.x) < 0.6 ? new BoundVector(1, 0, 0) : new BoundVector(0, 1, 0);
            BoundVector x = z.Cross(other).Normalized();
            BoundVector y = z.Cross(x);
            for (int c = 0; c < 3; ++c)
            {
                BoundVector p = o.positions[3 * k + c];
                BoundVector n = o.normals[3 * k + c] * flip;
                BoundVector h = (pv - p).Normalized() + (pl - p).Normalized();
                double nz = n.Dot(z), hz = h.Dot(z);
                if (nz < 1e-3 || hz < 1e-6 * h.Norm())
                {
                    return false;
                }
                slopes[2 * c] = -h.Dot(x) / hz + n.Dot(x) / nz;
                slopes[2 * c + 1] = -h.Dot(y) / hz + n.Dot(y) / nz;
            }
            double slopeArea = Math.Abs(SlopeSpace.SignedArea(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5]));
            double mean;
            if (slopeArea > 1e-14 * o.alpha * o.alpha)
            {
                mean = SlopeSpace.Integral(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5], o.alpha) / slopeArea;
            }
            else
            {
                mean = SlopeSpace.Distribution((slopes[0] + slopes[2] + slopes[4]) / 3, (slopes[1] + slopes[3] + slopes[5]) / 3, o.alpha);
            }
            // (a little of every triangle, so that each can be taken)
            mean += 1e-6 / (Math.PI * o.alpha * o.alpha);
            weight = mean * area / (toV.Dot(toV) * toL.Dot(toL));
            return weight > 0 && !double.IsNaN(weight) && !double.IsInfinity(weight);
        }

        // The density over the area of the triangle of the point of the barycentric coordinates (b0, b1, b2)
        static double SneeAreaDensity(SneeObject o, double[] slopes, double area, double b0, double b1, double b2)
        {
            double slopeArea = Math.Abs(SlopeSpace.SignedArea(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5]));
            if (!(slopeArea > 1e-14 * o.alpha * o.alpha))
            {
                return 1 / area;
            }
            double density = SlopeSpace.Density(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5], o.alpha, b0, b1, b2);
            return density > 0 ? density * slopeArea / area : 0;
        }

        // A point of the object for the connection of pv to pl: the point, and its density over the area of the object. The tree is gone down by
        // the importance of the two children of each node, a triangle of the leaf is taken by what it is predicted to send, and the point in its
        // triangle of slopes. False where the leaf has no triangle that takes the connection.
        public bool SneeSample(ManifoldTracer tracer, CasterKey key, Point3f pvPoint, Point3f plPoint, double uTriangle, double u0, double u1, out Point3f point,
                               out double density)
        {
            point = pvPoint;
            density = 0;
            SneeObject o = SneeEntry(tracer, key);
            if (!o.valid)
            {
                return false;
            }
            BoundVector pv = new BoundVector(pvPoint), pl = new BoundVector(plPoint);
            double probability = 1;
            int index = 0;
            double u = uTriangle;
            while (o.nodes[index].left >= 0)
            {
                double left = SneeImportance(o, o.nodes[index].left, pv, pl), right = SneeImportance(o, o.nodes[index].right, pv, pl);
                double total = left + right;
                if (!(total > 0))
                {
                    return false;
                }
                double share = left / total;
                if (u < share)
                {
                    probability *= share;
                    u = u / share;
                    index = o.nodes[index].left;
                }
                else
                {
                    probability *= 1 - share;
                    u = (u - share) / (1 - share);
                    index = o.nodes[index].right;
                }
            }
            SneeNode leaf = o.nodes[index];
            double[] slopes = new double[6];
            double leafTotal = 0;
            for (int i = leaf.first; i < leaf.first + leaf.count; ++i)
            {
                if (SneeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
                {
                    leafTotal += weight;
                }
            }
            if (!(leafTotal > 0))
            {
                return false;
            }
            double target = Math.Min(u, 0.999999999) * leafTotal;
            int chosen = -1;
            double chosenWeight = 0, chosenArea = 0;
            double running = 0;
            for (int i = leaf.first; i < leaf.first + leaf.count; ++i)
            {
                if (SneeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
                {
                    running += weight;
                    chosen = o.order[i];
                    chosenWeight = weight;
                    chosenArea = area;
                    if (running > target)
                    {
                        break;
                    }
                }
            }
            if (chosen < 0 || !SneeTriangle(o, chosen, pv, pl, slopes, out chosenWeight, out chosenArea))
            {
                return false;
            }
            double b0, b1, b2;
            double slopeArea = Math.Abs(SlopeSpace.SignedArea(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5]));
            if (slopeArea > 1e-14 * o.alpha * o.alpha)
            {
                if (!SlopeSpace.Sample(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5], o.alpha, u0, u1, out b0, out b1, out b2, out double slopeDensity))
                {
                    return false;
                }
            }
            else
            {
                double root = Math.Sqrt(u0);
                b0 = 1 - root;
                b1 = u1 * root;
                b2 = 1 - b0 - b1;
            }
            double areaDensity = SneeAreaDensity(o, slopes, chosenArea, b0, b1, b2);
            BoundVector p = o.positions[3 * chosen] * b0 + o.positions[3 * chosen + 1] * b1 + o.positions[3 * chosen + 2] * b2;
            point = new Point3f((float)p.x, (float)p.y, (float)p.z);
            density = probability * chosenWeight / leafTotal * areaDensity;
            return density > 0 && !double.IsNaN(density) && !double.IsInfinity(density);
        }

        // The leaf and the place in it of the triangle that has the point (in its plane and inside it, within the rounding of a traced point), with
        // the barycentric coordinates of the point. False where no triangle has it.
        static bool SneeLocate(SneeObject o, BoundVector q, out int leafIndex, out int triangle, out double b0, out double b1, out double b2)
        {
            leafIndex = -1;
            triangle = -1;
            b0 = b1 = b2 = 0;
            int[] stack = new int[64];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int index = stack[--top];
                SneeNode node = o.nodes[index];
                double margin = 1e-4 * (node.radius + 1e-9);
                if (q.x < node.box[0] - margin || q.x > node.box[1] + margin || q.y < node.box[2] - margin || q.y > node.box[3] + margin ||
                    q.z < node.box[4] - margin || q.z > node.box[5] + margin)
                {
                    continue;
                }
                if (node.left >= 0)
                {
                    if (top + 2 <= stack.Length)
                    {
                        stack[top++] = node.right;
                        stack[top++] = node.left;
                    }
                    continue;
                }
                for (int i = node.first; i < node.first + node.count; ++i)
                {
                    int k = o.order[i];
                    BoundVector p0 = o.positions[3 * k], e1 = o.positions[3 * k + 1] - p0, e2 = o.positions[3 * k + 2] - p0;
                    BoundVector face = e1.Cross(e2);
                    double faceSquared = face.Dot(face);
                    if (!(faceSquared > 0))
                    {
                        continue;
                    }
                    BoundVector local = q - p0;
                    double size = Math.Sqrt(Math.Max(e1.Dot(e1), e2.Dot(e2)));
                    if (Math.Abs(face.Dot(local)) > 1e-4 * size * Math.Sqrt(faceSquared))
                    {
                        continue;
                    }
                    double c1 = local.Cross(e2).Dot(face) / faceSquared;
                    double c2 = e1.Cross(local).Dot(face) / faceSquared;
                    double c0 = 1 - c1 - c2;
                    if (c0 < -1e-5 || c1 < -1e-5 || c2 < -1e-5)
                    {
                        continue;
                    }
                    c0 = Math.Max(0, c0);
                    c1 = Math.Max(0, c1);
                    c2 = Math.Max(0, c2);
                    double sum = c0 + c1 + c2;
                    b0 = c0 / sum;
                    b1 = c1 / sum;
                    b2 = c2 / sum;
                    leafIndex = index;
                    triangle = k;
                    return true;
                }
            }
            return false;
        }

        // The density over the area of the object that SneeSample has for the point `at` of the object, for the connection of pv to pl (0 where it
        // cannot sample it)
        public double SneeDensity(ManifoldTracer tracer, CasterKey key, Point3f pvPoint, Point3f plPoint, Point3f at)
        {
            SneeObject o = SneeEntry(tracer, key);
            if (!o.valid)
            {
                return 0;
            }
            BoundVector pv = new BoundVector(pvPoint), pl = new BoundVector(plPoint), q = new BoundVector(at);
            if (!SneeLocate(o, q, out int leafIndex, out int triangle, out double b0, out double b1, out double b2))
            {
                return 0;
            }
            SneeNode leaf = o.nodes[leafIndex];
            double[] slopes = new double[6];
            double leafTotal = 0;
            for (int i = leaf.first; i < leaf.first + leaf.count; ++i)
            {
                if (SneeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
                {
                    leafTotal += weight;
                }
            }
            if (!SneeTriangle(o, triangle, pv, pl, slopes, out double ownWeight, out double ownArea) || !(leafTotal > 0))
            {
                return 0;
            }
            double density = ownWeight / leafTotal * SneeAreaDensity(o, slopes, ownArea, b0, b1, b2);
            // (the probability of the leaf: of each node on the way up, against its sibling)
            int index = leafIndex;
            while (o.nodes[index].parent >= 0)
            {
                int parent = o.nodes[index].parent;
                double left = SneeImportance(o, o.nodes[parent].left, pv, pl), right = SneeImportance(o, o.nodes[parent].right, pv, pl);
                double total = left + right;
                if (!(total > 0))
                {
                    return 0;
                }
                density *= (index == o.nodes[parent].left ? left : right) / total;
                index = parent;
            }
            return density;
        }

        // The objects of the manifold (the conductors and the dielectrics of the scene), for the loop over those that are rough
        public int SneeCount
        {
            get
            {
                return keys.Count;
            }
        }
    }
}

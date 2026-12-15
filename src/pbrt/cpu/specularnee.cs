// (not in pbrt-v4) specularnee.cs
//
// Specular next event estimation (Loubet, Zeltner, Holzschuch and Jakob 2020): the connection of a point pv to a point pl of a light through one
// reflection on an object of triangles with a rough (GGX) conductor or dielectric, or one refraction through a rough dielectric (the half vector
// is then the one of the refraction, the sum of the two directions each times the index of its side), sampled where the paths are. The triangle is taken with a probability
// in proportion to the amount of light that the slope-space integral predicts for it (slopespace.cs), and the point of the triangle in the
// triangle of slopes. Every triangle that faces both points can be taken and every point of it can be sampled, with a density that is known
// (SpecularNeeDensity gives it for any point of the object), so the estimate is combined with the path that samples the same vertex with the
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
        sealed class SpecularNeeObject
        {
            public BoundVector[] positions;
            public BoundVector[] normals;
            public double alpha;
            public bool valid;
            // (a rough dielectric: the index of its inside over its outside, 0 for a conductor; the stored normals times `outward` point out
            // of it; `refracts`: its refractions are sampled, which a closed object with both points outside it has none of)
            public double eta;
            public double outward = 1;
            public bool closed;
            public double[] box;
            // The tree of the triangles (BuildSpecularNeeTree): the triangles of a leaf are order[first .. first + count)
            public SpecularNeeNode[] nodes;
            public int[] order;
        }

        // A node of the tree of the triangles of a rough object: the box of its triangles, the cone of their normals (an axis and the cosine of
        // the widest angle from it), their area, and its two children (-1 at a leaf)
        struct SpecularNeeNode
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

        const int SpecularNeeLeafSize = 4;

        static void BuildSpecularNeeTree(SpecularNeeObject o)
        {
            int triangles = o.positions.Length / 3;
            o.order = new int[triangles];
            BoundVector[] centres = new BoundVector[triangles];
            for (int k = 0; k < triangles; ++k)
            {
                o.order[k] = k;
                centres[k] = (o.positions[3 * k] + o.positions[3 * k + 1] + o.positions[3 * k + 2]) * (1.0 / 3);
            }
            List<SpecularNeeNode> nodes = new List<SpecularNeeNode>();
            BuildSpecularNeeNode(o, centres, nodes, 0, triangles, -1);
            o.nodes = nodes.ToArray();
        }

        static int BuildSpecularNeeNode(SpecularNeeObject o, BoundVector[] centres, List<SpecularNeeNode> nodes, int first, int count, int parent)
        {
            SpecularNeeNode node = new SpecularNeeNode();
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
            if (count <= SpecularNeeLeafSize)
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
            int left = BuildSpecularNeeNode(o, centres, nodes, first, half, index);
            int right = BuildSpecularNeeNode(o, centres, nodes, first + half, count - half, index);
            node.left = left;
            node.right = right;
            nodes[index] = node;
            return index;
        }

        // What the triangles of the node may send from pl to pv, for the choice between two nodes: their area, the GGX distribution at the least
        // angle that the half vector of the two points can have to a normal of the node, over the squares of the distances. It is an estimate,
        // not a bound; it only has to be above 0 and the same wherever it is asked, which is what makes the probability of a triangle known.
        static double SpecularNeeImportance(SpecularNeeObject o, int index, BoundVector pv, BoundVector pl)
        {
            SpecularNeeNode node = o.nodes[index];
            BoundVector toV = pv - node.centre, toL = pl - node.centre;
            double dv = toV.Norm(), dl = toL.Norm();
            // The least angle that the half vector of the two points can have to a normal of the node: the angle of the half vector of the centre
            // of the box to the axis of the normals, less the width of the cone of the normals and what the half vector turns by over the box
            // (it is the sum of the two directions, each times its index, made of unit length: it turns by what they turn, over the length of
            // the sum, which is short for a refraction between indices that are close). The estimate of the turn is that of the centre: the
            // value with twice the turn is mixed in, so that a node that the estimate wrongs keeps a fair share.
            double least = 0, leastWide = 0;
            if (dv > node.radius && dl > node.radius && node.coneCosine > -1)
            {
                // (the half vector of the reflection, or of the refraction where the two points are on the two sides of the node)
                double sideV = node.axis.Dot(toV), sideL = node.axis.Dot(toL);
                double indexV = 1, indexL = 1;
                if (sideV * sideL < 0 && o.eta > 0)
                {
                    bool outside = sideV * o.outward > 0;
                    indexV = outside ? 1 : o.eta;
                    indexL = outside ? o.eta : 1;
                }
                BoundVector h = toV * (indexV / dv) + toL * (indexL / dl);
                double length = h.Norm();
                if (length > 1e-9)
                {
                    double angle = Math.Acos(Math.Max(-1, Math.Min(1, Math.Abs(h.Dot(node.axis)) / length)));
                    double cone = Math.Acos(Math.Max(-1, Math.Min(1, node.coneCosine)));
                    double turn = (indexV * Math.Asin(node.radius / dv) + indexL * Math.Asin(node.radius / dl)) / length;
                    least = Math.Max(0, angle - cone - turn);
                    leastWide = Math.Max(0, angle - cone - 2 * turn);
                }
            }
            double value = 1e-6;
            if (least < 1.5)
            {
                double t = Math.Tan(least) / o.alpha;
                double d = 1 + t * t;
                value += 0.75 / (d * d);
            }
            if (leastWide < 1.5)
            {
                double t = Math.Tan(leastWide) / o.alpha;
                double d = 1 + t * t;
                value += 0.25 / (d * d);
            }
            double rv = Math.Max(dv, node.radius), rl = Math.Max(dl, node.radius);
            return node.area * value / (rv * rv * rl * rl + 1e-300);
        }

        readonly ConcurrentDictionary<CasterKey, Lazy<SpecularNeeObject>> specularNeeObjects = new ConcurrentDictionary<CasterKey, Lazy<SpecularNeeObject>>();

        SpecularNeeObject MakeSpecularNeeObject(ManifoldTracer tracer, CasterKey key)
        {
            SpecularNeeObject made = new SpecularNeeObject();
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
                        TrowbridgeReitzDistribution distribution = null;
                        if (bsdf.GetBxDF() is ConductorBxDF conductor && !conductor.IsSpecular())
                        {
                            distribution = conductor.Distribution() as TrowbridgeReitzDistribution;
                        }
                        else if (bsdf.GetBxDF() is DielectricBxDF dielectric && !dielectric.IsSpecular() && dielectric.Eta() > 0 && dielectric.Eta() != 1)
                        {
                            distribution = dielectric.Distribution() as TrowbridgeReitzDistribution;
                            made.eta = dielectric.Eta();
                            // (the normal of the surface, as the tracer has it, points out of the dielectric)
                            made.outward = Dot(intr.n, along) >= 0 ? 1 : -1;
                        }
                        if (distribution == null)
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
                BuildSpecularNeeTree(made);
                if (made.eta > 0)
                {
                    ClosedMesh mesh = closedMeshes.GetOrAdd(key, (CasterKey k) => MakeClosedMesh(k));
                    made.closed = mesh.closed;
                    made.box = mesh.box;
                }
            }
            return made;
        }

        SpecularNeeObject SpecularNeeEntry(ManifoldTracer tracer, CasterKey key)
        {
            return specularNeeObjects.GetOrAdd(key, (CasterKey k) => new Lazy<SpecularNeeObject>(() => MakeSpecularNeeObject(tracer, k))).Value;
        }

        // Whether the object takes the connections of specular next event estimation
        public bool SpecularNeeTakes(ManifoldTracer tracer, CasterKey key)
        {
            return SpecularNeeEntry(tracer, key).valid;
        }

        // The triangle of slopes of a triangle (three points, three normals) for the two points pv and pl: the slope of the half vector less the
        // slope of the normal at each corner, and what the triangle is predicted to send from pl to pv, up to a factor that the triangles share.
        // False where the triangle sends nothing (a point in its plane, a refraction that the object has none of or beyond the critical angle).
        // `nonlinear`: how far the slope at the middle of an edge is from the mean of the slopes of its two ends, at the most, in units of the
        // roughness (the triangle of slopes takes the slope to vary linearly: where it does not, the triangle is cut, SpecularNeeSampleInside).
        static bool SpecularNeeFacet(SpecularNeeObject o, BoundVector[] p, BoundVector[] n, BoundVector pv, BoundVector pl, double[] slopes, bool measure, out double weight,
                              out double area, out double nonlinear)
        {
            weight = 0;
            nonlinear = 0;
            BoundVector face = (p[1] - p[0]).Cross(p[2] - p[0]);
            area = 0.5 * face.Norm();
            if (!(area > 0))
            {
                return false;
            }
            BoundVector centre = (p[0] + p[1] + p[2]) * (1.0 / 3);
            BoundVector toV = pv - centre, toL = pl - centre;
            double sideV = face.Dot(toV), sideL = face.Dot(toL);
            if (sideV * sideL == 0)
            {
                return false;
            }
            // The two points on one side of the triangle: a reflection. On its two sides: a refraction, which a conductor has none of, and a
            // closed dielectric with both points outside its box has none of either (the segment after it is inside the object)
            bool refraction = sideV * sideL < 0;
            if (refraction && (!(o.eta > 0) || (o.closed && OutsideBox(o.box, pv) && OutsideBox(o.box, pl))))
            {
                return false;
            }
            BoundVector z = (n[0] + n[1] + n[2]).Normalized();
            double flip = z.Dot(toV) >= 0 ? 1 : -1;
            // (the indices of the sides of pv and of pl: pv is outside where the normal that points out of the object is on its side)
            double indexV = 1, indexL = 1;
            if (refraction)
            {
                bool outside = flip * o.outward > 0;
                indexV = outside ? 1 : o.eta;
                indexL = outside ? o.eta : 1;
            }
            z = z * flip;
            BoundVector other = Math.Abs(z.x) < 0.6 ? new BoundVector(1, 0, 0) : new BoundVector(0, 1, 0);
            BoundVector x = z.Cross(other).Normalized();
            BoundVector y = z.Cross(x);
            int refracting = 0;
            for (int c = 0; c < 3; ++c)
            {
                if (!SpecularNeeSlope(p[c], n[c] * flip, pv, pl, x, y, z, refraction, indexV, indexL, out slopes[2 * c], out slopes[2 * c + 1], out bool refracts))
                {
                    return false;
                }
                if (refracts)
                {
                    ++refracting;
                }
            }
            // (no corner of the triangle, nor its centre, has a microfacet that refracts between the two points: beyond the critical angle)
            if (refraction && refracting == 0)
            {
                if (!SpecularNeeSlope(centre, (n[0] + n[1] + n[2]) * (flip / 3), pv, pl, x, y, z, refraction, indexV, indexL, out double cx, out double cy,
                               out bool centreRefracts) || !centreRefracts)
                {
                    return false;
                }
            }
            if (measure)
            {
                for (int c = 0; c < 3; ++c)
                {
                    int d = (c + 1) % 3;
                    if (SpecularNeeSlope((p[c] + p[d]) * 0.5, (n[c] + n[d]) * (0.5 * flip), pv, pl, x, y, z, refraction, indexV, indexL, out double mx, out double my,
                                  out bool middleRefracts))
                    {
                        double ex = mx - 0.5 * (slopes[2 * c] + slopes[2 * d]), ey = my - 0.5 * (slopes[2 * c + 1] + slopes[2 * d + 1]);
                        nonlinear = Math.Max(nonlinear, Math.Sqrt(ex * ex + ey * ey) / o.alpha);
                    }
                    else
                    {
                        nonlinear = double.MaxValue;
                    }
                }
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

        // The slope of the half vector of the two points at the point p, less the slope of the normal n there, in the frame (x, y, z). False where
        // one of the two has no slope in the frame. `refracts`: a microfacet at the half vector refracts between the two directions.
        static bool SpecularNeeSlope(BoundVector p, BoundVector n, BoundVector pv, BoundVector pl, BoundVector x, BoundVector y, BoundVector z, bool refraction,
                              double indexV, double indexL, out double sx, out double sy, out bool refracts)
        {
            sx = 0;
            sy = 0;
            refracts = false;
            BoundVector toViewer = (pv - p).Normalized(), toLight = (pl - p).Normalized();
            BoundVector h = toViewer * indexV + toLight * indexL;
            if (refraction)
            {
                // (the half vector of a refraction: against the sum, on the side of the normal)
                if (h.Dot(z) < 0)
                {
                    h = h * -1.0;
                }
                // (a microfacet refracts between the two directions where each is on its own side of it)
                refracts = toViewer.Dot(h) > 0 && toLight.Dot(h) < 0;
            }
            double nz = n.Dot(z), hz = h.Dot(z);
            if (nz < 1e-3 * n.Norm() || hz < 1e-6 * h.Norm())
            {
                return false;
            }
            sx = -h.Dot(x) / hz + n.Dot(x) / nz;
            sy = -h.Dot(y) / hz + n.Dot(y) / nz;
            return true;
        }

        static bool SpecularNeeTriangle(SpecularNeeObject o, int k, BoundVector pv, BoundVector pl, double[] slopes, out double weight, out double area)
        {
            BoundVector[] p = new BoundVector[] { o.positions[3 * k], o.positions[3 * k + 1], o.positions[3 * k + 2] };
            BoundVector[] n = new BoundVector[] { o.normals[3 * k], o.normals[3 * k + 1], o.normals[3 * k + 2] };
            return SpecularNeeFacet(o, p, n, pv, pl, slopes, false, out weight, out area, out double nonlinear);
        }

        // The slope may be off the linear one by this much of the roughness before a triangle is cut in four, and the most cuts
        const double SpecularNeeNonlinearLimit = 0.25;
        const int SpecularNeeMaxCuts = 10;

        // ("string specularneesubdivision") A triangle is cut in four until the two points are N times farther from it than it is wide, N from 5
        // for a rough surface to 20 for one that is nearly smooth, down to 20 cuts, after which the piece is left out (the paper, section 4.6:
        // "distance"); or while its slope is measured not to vary linearly ("slope")
        public static bool specularNeeDistanceRule = true;
        const int SpecularNeeDistanceCuts = 20;

        // What is done with a piece of a triangle after `cut` cuts: 0 the point is sampled in it, 1 it is cut in four, 2 it is left out
        static int SpecularNeeCutDecision(SpecularNeeObject o, BoundVector[] p, BoundVector pv, BoundVector pl, int cut, double nonlinear)
        {
            if (!specularNeeDistanceRule)
            {
                return nonlinear <= SpecularNeeNonlinearLimit || cut >= SpecularNeeMaxCuts ? 0 : 1;
            }
            double size = Math.Max((p[1] - p[0]).Norm(), Math.Max((p[2] - p[1]).Norm(), (p[0] - p[2]).Norm()));
            BoundVector centre = (p[0] + p[1] + p[2]) * (1.0 / 3);
            double near = Math.Min((pv - centre).Norm(), (pl - centre).Norm());
            double t = Math.Min(1, Math.Max(0, (Math.Log(Math.Max(o.alpha, 1e-6)) - Math.Log(0.001)) / (Math.Log(0.1) - Math.Log(0.001))));
            double ratio = 20 - 15 * t;
            if (near >= ratio * size)
            {
                return 0;
            }
            return cut >= SpecularNeeDistanceCuts ? 2 : 1;
        }

        // The four triangles of a cut: the three at the corners and the one of the middles of the edges
        static void SpecularNeeCut(BoundVector[] p, BoundVector[] n, int child, BoundVector[] cp, BoundVector[] cn)
        {
            BoundVector p01 = (p[0] + p[1]) * 0.5, p12 = (p[1] + p[2]) * 0.5, p20 = (p[2] + p[0]) * 0.5;
            BoundVector n01 = (n[0] + n[1]) * 0.5, n12 = (n[1] + n[2]) * 0.5, n20 = (n[2] + n[0]) * 0.5;
            switch (child)
            {
                case 0:
                    cp[0] = p[0]; cp[1] = p01; cp[2] = p20;
                    cn[0] = n[0]; cn[1] = n01; cn[2] = n20;
                    break;
                case 1:
                    cp[0] = p01; cp[1] = p[1]; cp[2] = p12;
                    cn[0] = n01; cn[1] = n[1]; cn[2] = n12;
                    break;
                case 2:
                    cp[0] = p20; cp[1] = p12; cp[2] = p[2];
                    cn[0] = n20; cn[1] = n12; cn[2] = n[2];
                    break;
                default:
                    cp[0] = p12; cp[1] = p20; cp[2] = p01;
                    cn[0] = n12; cn[1] = n20; cn[2] = n01;
                    break;
            }
        }

        // A point of the triangle k and its density over the area of the triangle. The triangle is cut in four, and one of the four taken by what
        // it is predicted to send, for as long as the slope is not linear enough over it (section 4.6 of the paper cuts by the distance of the
        // two points instead); the point is then sampled in the triangle of slopes.
        static bool SpecularNeeSampleInside(SpecularNeeObject o, int k, BoundVector pv, BoundVector pl, double u0, double u1, out BoundVector point, out double density)
        {
            BoundVector[] p = new BoundVector[] { o.positions[3 * k], o.positions[3 * k + 1], o.positions[3 * k + 2] };
            BoundVector[] n = new BoundVector[] { o.normals[3 * k], o.normals[3 * k + 1], o.normals[3 * k + 2] };
            point = p[0];
            density = 1;
            double[] slopes = new double[6];
            double[] childSlopes = new double[6];
            BoundVector[][] cp = new BoundVector[4][];
            BoundVector[][] cn = new BoundVector[4][];
            for (int c = 0; c < 4; ++c)
            {
                cp[c] = new BoundVector[3];
                cn[c] = new BoundVector[3];
            }
            double[] weights = new double[4];
            for (int cut = 0; ; ++cut)
            {
                if (!SpecularNeeFacet(o, p, n, pv, pl, slopes, true, out double weight, out double area, out double nonlinear))
                {
                    return false;
                }
                int decision = SpecularNeeCutDecision(o, p, pv, pl, cut, nonlinear);
                if (decision == 2)
                {
                    return false;
                }
                if (decision == 0)
                {
                    double b0, b1, b2;
                    double slopeArea = Math.Abs(SlopeSpace.SignedArea(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5]));
                    if (slopeArea > 1e-14 * o.alpha * o.alpha)
                    {
                        if (!SlopeSpace.Sample(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5], o.alpha, u0, u1, out b0, out b1, out b2,
                                               out double slopeDensity))
                        {
                            return false;
                        }
                        density *= slopeDensity * slopeArea / area;
                    }
                    else
                    {
                        double root = Math.Sqrt(u0);
                        b0 = 1 - root;
                        b1 = u1 * root;
                        b2 = 1 - b0 - b1;
                        density *= 1 / area;
                    }
                    point = p[0] * b0 + p[1] * b1 + p[2] * b2;
                    return density > 0 && !double.IsNaN(density) && !double.IsInfinity(density);
                }
                double total = 0;
                for (int c = 0; c < 4; ++c)
                {
                    SpecularNeeCut(p, n, c, cp[c], cn[c]);
                    weights[c] = SpecularNeeFacet(o, cp[c], cn[c], pv, pl, childSlopes, false, out double childWeight, out double childArea, out double unused)
                                     ? childWeight : 0;
                    total += weights[c];
                }
                if (!(total > 0))
                {
                    return false;
                }
                double target = u0 * total;
                int chosen = 3;
                double before = 0;
                for (int c = 0; c < 4; ++c)
                {
                    if (weights[c] > 0 && target < before + weights[c])
                    {
                        chosen = c;
                        break;
                    }
                    before += weights[c];
                }
                if (!(weights[chosen] > 0))
                {
                    return false;
                }
                u0 = Math.Max(0, Math.Min(0.999999999, (target - before) / weights[chosen]));
                // (the density of the point over the area: the probability of the one of the four, times the density of the point within it)
                density *= weights[chosen] / total;
                p = new BoundVector[] { cp[chosen][0], cp[chosen][1], cp[chosen][2] };
                n = new BoundVector[] { cn[chosen][0], cn[chosen][1], cn[chosen][2] };
            }
        }

        // The density over the area of the triangle k that SpecularNeeSampleInside has for its point of the barycentric coordinates (b0, b1, b2)
        static double SpecularNeeDensityInside(SpecularNeeObject o, int k, BoundVector pv, BoundVector pl, double b0, double b1, double b2)
        {
            BoundVector[] p = new BoundVector[] { o.positions[3 * k], o.positions[3 * k + 1], o.positions[3 * k + 2] };
            BoundVector[] n = new BoundVector[] { o.normals[3 * k], o.normals[3 * k + 1], o.normals[3 * k + 2] };
            double density = 1;
            double[] slopes = new double[6];
            double[] childSlopes = new double[6];
            BoundVector[] cp = new BoundVector[3];
            BoundVector[] cn = new BoundVector[3];
            for (int cut = 0; ; ++cut)
            {
                if (!SpecularNeeFacet(o, p, n, pv, pl, slopes, true, out double weight, out double area, out double nonlinear))
                {
                    return 0;
                }
                int decision = SpecularNeeCutDecision(o, p, pv, pl, cut, nonlinear);
                if (decision == 2)
                {
                    return 0;
                }
                if (decision == 0)
                {
                    double slopeArea = Math.Abs(SlopeSpace.SignedArea(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5]));
                    if (!(slopeArea > 1e-14 * o.alpha * o.alpha))
                    {
                        return density / area;
                    }
                    double inside = SlopeSpace.Density(slopes[0], slopes[1], slopes[2], slopes[3], slopes[4], slopes[5], o.alpha, b0, b1, b2);
                    return inside > 0 ? density * inside * slopeArea / area : 0;
                }
                // (the one of the four that has the point, and the point's coordinates in it)
                int own = b0 > 0.5 ? 0 : b1 > 0.5 ? 1 : b2 > 0.5 ? 2 : 3;
                double total = 0, ownWeight = 0;
                BoundVector[] ownP = null, ownN = null;
                for (int c = 0; c < 4; ++c)
                {
                    SpecularNeeCut(p, n, c, cp, cn);
                    double w = SpecularNeeFacet(o, cp, cn, pv, pl, childSlopes, false, out double childWeight, out double childArea, out double unused) ? childWeight : 0;
                    total += w;
                    if (c == own)
                    {
                        ownWeight = w;
                        ownP = new BoundVector[] { cp[0], cp[1], cp[2] };
                        ownN = new BoundVector[] { cn[0], cn[1], cn[2] };
                    }
                }
                if (!(total > 0) || !(ownWeight > 0))
                {
                    return 0;
                }
                density *= ownWeight / total;
                double c0, c1, c2;
                switch (own)
                {
                    case 0:
                        c0 = 2 * b0 - 1; c1 = 2 * b1; c2 = 2 * b2;
                        break;
                    case 1:
                        c0 = 2 * b0; c1 = 2 * b1 - 1; c2 = 2 * b2;
                        break;
                    case 2:
                        c0 = 2 * b0; c1 = 2 * b1; c2 = 2 * b2 - 1;
                        break;
                    default:
                        // (the corners of the middle one are the middles of the edges 12, 20 and 01)
                        c0 = 1 - 2 * b0; c1 = 1 - 2 * b1; c2 = 1 - 2 * b2;
                        break;
                }
                b0 = Math.Max(0, c0);
                b1 = Math.Max(0, c1);
                b2 = Math.Max(0, c2);
                double sum = b0 + b1 + b2;
                if (!(sum > 0))
                {
                    return 0;
                }
                b0 /= sum;
                b1 /= sum;
                b2 /= sum;
                p = ownP;
                n = ownN;
            }
        }

        // A point of the object for the connection of pv to pl: the point, and its density over the area of the object. The tree is gone down by
        // the importance of the two children of each node, a triangle of the leaf is taken by what it is predicted to send, and the point in its
        // triangle of slopes. False where the leaf has no triangle that takes the connection.
        public bool SpecularNeeSample(ManifoldTracer tracer, CasterKey key, Point3f pvPoint, Point3f plPoint, double uTriangle, double u0, double u1, out Point3f point,
                               out double density)
        {
            point = pvPoint;
            density = 0;
            SpecularNeeObject o = SpecularNeeEntry(tracer, key);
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
                double left = SpecularNeeImportance(o, o.nodes[index].left, pv, pl), right = SpecularNeeImportance(o, o.nodes[index].right, pv, pl);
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
            SpecularNeeNode leaf = o.nodes[index];
            double[] slopes = new double[6];
            double leafTotal = 0;
            for (int i = leaf.first; i < leaf.first + leaf.count; ++i)
            {
                if (SpecularNeeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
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
                if (SpecularNeeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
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
            if (chosen < 0 || !SpecularNeeTriangle(o, chosen, pv, pl, slopes, out chosenWeight, out chosenArea))
            {
                return false;
            }
            if (!SpecularNeeSampleInside(o, chosen, pv, pl, u0, u1, out BoundVector p, out double areaDensity))
            {
                return false;
            }
            point = new Point3f((float)p.x, (float)p.y, (float)p.z);
            density = probability * chosenWeight / leafTotal * areaDensity;
            return density > 0 && !double.IsNaN(density) && !double.IsInfinity(density);
        }

        // The leaf and the place in it of the triangle that has the point (in its plane and inside it, within the rounding of a traced point), with
        // the barycentric coordinates of the point. False where no triangle has it.
        static bool SpecularNeeLocate(SpecularNeeObject o, BoundVector q, out int leafIndex, out int triangle, out double b0, out double b1, out double b2)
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
                SpecularNeeNode node = o.nodes[index];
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

        // The density over the area of the object that SpecularNeeSample has for the point `at` of the object, for the connection of pv to pl (0 where it
        // cannot sample it)
        public double SpecularNeeDensity(ManifoldTracer tracer, CasterKey key, Point3f pvPoint, Point3f plPoint, Point3f at)
        {
            SpecularNeeObject o = SpecularNeeEntry(tracer, key);
            if (!o.valid)
            {
                return 0;
            }
            BoundVector pv = new BoundVector(pvPoint), pl = new BoundVector(plPoint), q = new BoundVector(at);
            if (!SpecularNeeLocate(o, q, out int leafIndex, out int triangle, out double b0, out double b1, out double b2))
            {
                return 0;
            }
            SpecularNeeNode leaf = o.nodes[leafIndex];
            double[] slopes = new double[6];
            double leafTotal = 0;
            for (int i = leaf.first; i < leaf.first + leaf.count; ++i)
            {
                if (SpecularNeeTriangle(o, o.order[i], pv, pl, slopes, out double weight, out double area))
                {
                    leafTotal += weight;
                }
            }
            if (!SpecularNeeTriangle(o, triangle, pv, pl, slopes, out double ownWeight, out double ownArea) || !(leafTotal > 0))
            {
                return 0;
            }
            double density = ownWeight / leafTotal * SpecularNeeDensityInside(o, triangle, pv, pl, b0, b1, b2);
            // (the probability of the leaf: of each node on the way up, against its sibling)
            int index = leafIndex;
            while (o.nodes[index].parent >= 0)
            {
                int parent = o.nodes[index].parent;
                double left = SpecularNeeImportance(o, o.nodes[parent].left, pv, pl), right = SpecularNeeImportance(o, o.nodes[parent].right, pv, pl);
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
        public int SpecularNeeCount
        {
            get
            {
                return keys.Count;
            }
        }
    }
}

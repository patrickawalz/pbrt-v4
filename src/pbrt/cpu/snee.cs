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
// The triangles are all looked at for a connection (the paper prunes them with a hierarchy of boxes that it finds by tracing rays, which does not
// hold every path): the cost of a connection is in proportion to the number of triangles of the rough objects.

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

        // A point of the object for the connection of pv to pl: the point, and its density over the area of the object. False where no triangle
        // takes the connection.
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
            int triangles = o.positions.Length / 3;
            double[] slopes = new double[6];
            double[] cumulative = new double[triangles];
            double total = 0;
            for (int k = 0; k < triangles; ++k)
            {
                if (SneeTriangle(o, k, pv, pl, slopes, out double weight, out double area))
                {
                    total += weight;
                }
                cumulative[k] = total;
            }
            if (!(total > 0))
            {
                return false;
            }
            double target = uTriangle * total;
            int low = 0, high = triangles - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (cumulative[middle] > target)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }
            int chosen = low;
            if (!SneeTriangle(o, chosen, pv, pl, slopes, out double chosenWeight, out double chosenArea))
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
            density = chosenWeight / total * areaDensity;
            return density > 0 && !double.IsNaN(density) && !double.IsInfinity(density);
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
            int triangles = o.positions.Length / 3;
            double[] slopes = new double[6];
            double total = 0;
            double found = 0;
            bool located = false;
            for (int k = 0; k < triangles; ++k)
            {
                if (!SneeTriangle(o, k, pv, pl, slopes, out double weight, out double area))
                {
                    continue;
                }
                total += weight;
                if (located)
                {
                    continue;
                }
                // (the triangle that has the point: in its plane and inside it, within the rounding of a traced point)
                BoundVector p0 = o.positions[3 * k], e1 = o.positions[3 * k + 1] - p0, e2 = o.positions[3 * k + 2] - p0;
                BoundVector face = e1.Cross(e2);
                double faceSquared = face.Dot(face);
                BoundVector local = q - p0;
                double size = Math.Sqrt(Math.Max(e1.Dot(e1), e2.Dot(e2)));
                if (Math.Abs(face.Dot(local)) > 1e-4 * size * Math.Sqrt(faceSquared))
                {
                    continue;
                }
                double b1 = local.Cross(e2).Dot(face) / faceSquared;
                double b2 = e1.Cross(local).Dot(face) / faceSquared;
                double b0 = 1 - b1 - b2;
                if (b0 < -1e-5 || b1 < -1e-5 || b2 < -1e-5)
                {
                    continue;
                }
                b0 = Math.Max(0, b0);
                b1 = Math.Max(0, b1);
                b2 = Math.Max(0, b2);
                double sum = b0 + b1 + b2;
                found = weight * SneeAreaDensity(o, slopes, area, b0 / sum, b1 / sum, b2 / sum);
                located = true;
            }
            return total > 0 && located ? found / total : 0;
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

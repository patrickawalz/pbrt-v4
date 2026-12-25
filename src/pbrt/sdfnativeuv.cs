// The native texture coordinates of the shapes that have a parametrization of their own ("uvmapping" "native" of the sdf shape): the
// helpers that those shapes share

using System;

namespace pbrt
{
    // SdfNativeUv Definition
    public static class SdfNativeUv
    {
        // The turn of (x, z) about the y axis as a fraction of a whole turn, from 0 to 1
        public static double Turn(double x, double z)
        {
            return Wrap(Math.Atan2(z, x) / (2 * Math.PI));
        }

        // The fraction into [0, 1)
        public static double Wrap(double value)
        {
            return value - Math.Floor(value);
        }

        // The angle about the core of a tube, at the offset from the core along the ring and the height above it, as a fraction of a turn
        public static double Tube(double ringOffset, double height)
        {
            return Wrap(Math.Atan2(height, ringOffset) / (2 * Math.PI));
        }

        // The longitude about the y axis (u) and the angle from the +y pole over pi (v) of the direction of p
        public static void Sphere(SdfVector p, out double u, out double v)
        {
            u = Turn(p.x, p.z);
            double length = p.Length();
            v = length > 0 ? Math.Acos(Math.Min(Math.Max(p.y / length, -1), 1)) / Math.PI : 0;
        }

        // The fraction of the length of the profile (q0, y0) to (q1, y1) to (q2, y2) to (q3, y3) at its point nearest to (q, y): the
        // profile of a solid of revolution from the center of one cap, over the side, to the center of the other
        public static double Profile(double q, double y, double q0, double y0, double q1, double y1, double q2, double y2, double q3, double y3)
        {
            double l0 = Math.Sqrt((q1 - q0) * (q1 - q0) + (y1 - y0) * (y1 - y0)), l1 = Math.Sqrt((q2 - q1) * (q2 - q1) + (y2 - y1) * (y2 - y1));
            double l2 = Math.Sqrt((q3 - q2) * (q3 - q2) + (y3 - y2) * (y3 - y2));
            double total = l0 + l1 + l2;
            if (!(total > 0))
            {
                return 0;
            }
            double best = double.PositiveInfinity, along = 0;
            Segment(q, y, q0, y0, q1, y1, 0, ref best, ref along);
            Segment(q, y, q1, y1, q2, y2, l0, ref best, ref along);
            Segment(q, y, q2, y2, q3, y3, l0 + l1, ref best, ref along);
            return along / total;
        }

        private static void Segment(double q, double y, double qa, double ya, double qb, double yb, double start, ref double best, ref double along)
        {
            double ex = qb - qa, ey = yb - ya, length2 = ex * ex + ey * ey;
            if (!(length2 > 0))
            {
                return;
            }
            double t = Math.Min(Math.Max(((q - qa) * ex + (y - ya) * ey) / length2, 0), 1);
            double dx = q - (qa + ex * t), dy = y - (ya + ey * t), distance = dx * dx + dy * dy;
            if (distance < best)
            {
                best = distance;
                along = start + t * Math.Sqrt(length2);
            }
        }

        // The u about the axis from a to b (from the direction across that is fixed by the axis the direction is least along) and
        // the fraction along the axis of p, from the back of the cap at a to the front of the cap at b
        public static void Capsule(SdfVector p, SdfVector a, SdfVector b, double radius, out double u, out double v)
        {
            SdfVector axis = b - a;
            double length = axis.Length();
            SdfVector direction = length > 0 ? axis / length : new SdfVector(0, 1, 0);
            SdfVector helper = Math.Abs(direction.x) <= Math.Abs(direction.y) && Math.Abs(direction.x) <= Math.Abs(direction.z) ? new SdfVector(1, 0, 0)
                             : (Math.Abs(direction.y) <= Math.Abs(direction.z) ? new SdfVector(0, 1, 0) : new SdfVector(0, 0, 1));
            SdfVector across = SdfVector.Cross(direction, helper).Normalized(), around = SdfVector.Cross(direction, across);
            SdfVector r = p - a;
            u = Wrap(Math.Atan2(SdfVector.Dot(r, around), SdfVector.Dot(r, across)) / (2 * Math.PI));
            v = Math.Min(Math.Max((SdfVector.Dot(r, direction) + radius) / (length + 2 * radius), 0), 1);
        }
    }
}

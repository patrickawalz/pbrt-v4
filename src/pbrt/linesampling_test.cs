// (not in pbrt-v4) linesampling_test.cs
//
// Tests of the line sampling (linesampling.cs): the density of the points that the sampling finds is the density that it reports, the density integrates
// to one over the light that is seen, the estimate of the visible solid angle by the samples agrees with an estimate by the area of the light, with and
// without an occluder, for rectangles and triangles, by area and by solid angle.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class LineSamplingTests
    {
        private static bool RayHitsTriangle(Point3f origin, Point3f target, Point3f a, Point3f b, Point3f c)
        {
            double dx = (double)target.x - origin.x, dy = (double)target.y - origin.y, dz = (double)target.z - origin.z;
            double e1x = (double)b.x - a.x, e1y = (double)b.y - a.y, e1z = (double)b.z - a.z;
            double e2x = (double)c.x - a.x, e2y = (double)c.y - a.y, e2z = (double)c.z - a.z;
            double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
            double det = e1x * px + e1y * py + e1z * pz;
            if (Math.Abs(det) < 1e-14)
            {
                return false;
            }
            double tx = origin.x - (double)a.x, ty = origin.y - (double)a.y, tz = origin.z - (double)a.z;
            double u = (tx * px + ty * py + tz * pz) / det;
            if (u < 0 || u > 1)
            {
                return false;
            }
            double qx = ty * e1z - tz * e1y, qy = tz * e1x - tx * e1z, qz = tx * e1y - ty * e1x;
            double v = (dx * qx + dy * qy + dz * qz) / det;
            if (v < 0 || u + v > 1)
            {
                return false;
            }
            double t = (e2x * qx + e2y * qy + e2z * qz) / det;
            return t > 1e-9 && t < 1 - 1e-9;
        }

        private static bool Visible(Point3f x, Point3f q, List<Point3f[]> blockers)
        {
            foreach (Point3f[] t in blockers)
            {
                if (RayHitsTriangle(x, q, t[0], t[1], t[2]))
                {
                    return false;
                }
            }
            return true;
        }

        private static Point3f[] MakeLight(bool rectangle)
        {
            if (rectangle)
            {
                return new Point3f[] { new Point3f(-1.0f, -0.6f, 3), new Point3f(1.3f, -0.6f, 3), new Point3f(1.3f, 0.9f, 3), new Point3f(-1.0f, 0.9f, 3) };
            }
            return new Point3f[] { new Point3f(-1.0f, -0.6f, 3), new Point3f(1.5f, -0.3f, 3), new Point3f(0.2f, 1.1f, 3) };
        }

        private static LineOccluders MakeOccluders(bool occluded, List<Point3f[]> blockers)
        {
            LineOccluderBuilder builder = new LineOccluderBuilder();
            if (occluded)
            {
                // a quad that hides a part of the light from the origin, and a second, smaller one
                Point3f[][] triangles = new Point3f[][]
                {
                    new Point3f[] { new Point3f(-0.2f, -2, 1.5f), new Point3f(0.6f, -2, 1.5f), new Point3f(0.6f, 0.2f, 1.5f) },
                    new Point3f[] { new Point3f(-0.2f, -2, 1.5f), new Point3f(0.6f, 0.2f, 1.5f), new Point3f(-0.2f, 0.2f, 1.5f) },
                    new Point3f[] { new Point3f(-0.9f, 0.3f, 2.0f), new Point3f(-0.4f, 0.3f, 2.0f), new Point3f(-0.65f, 0.7f, 2.2f) }
                };
                foreach (Point3f[] t in triangles)
                {
                    builder.AddTriangle(t[0], t[1], t[2]);
                    blockers.Add(t);
                }
            }
            return builder.Build();
        }

        private static double SolidAngleByArea(Point3f x, Point3f[] corners, int count, List<Point3f[]> blockers, Random random, int n)
        {
            double sum = 0;
            double area = 0;
            Vector3f cross = pbrt.Cross(corners[1] - corners[0], corners[count == 4 ? 3 : 2] - corners[0]);
            area = (count == 4 ? 1.0 : 0.5) * pbrt.Length(cross);
            Vector3f normal = pbrt.Normalize(cross);
            for (int i = 0; i < n; ++i)
            {
                double a = random.NextDouble(), b = random.NextDouble();
                Point3f q;
                if (count == 4)
                {
                    q = corners[0] + (Float)a * (corners[1] - corners[0]) + (Float)b * (corners[3] - corners[0]);
                }
                else
                {
                    if (a + b > 1)
                    {
                        a = 1 - a;
                        b = 1 - b;
                    }
                    q = corners[0] + (Float)a * (corners[1] - corners[0]) + (Float)b * (corners[2] - corners[0]);
                }
                if (!Visible(x, q, blockers))
                {
                    continue;
                }
                Vector3f d = q - x;
                double dist2 = pbrt.LengthSquared(d);
                double cosine = Math.Abs(pbrt.Dot(normal, d)) / Math.Sqrt(dist2);
                sum += cosine / dist2;
            }
            return area * sum / n;
        }

        private static void Check(bool rectangle, LineSamplingMode mode, bool occluded, bool smoothing, bool rotation)
        {
            Random random = new Random(1234 + (rectangle ? 1 : 0) + 7 * (int)mode + (occluded ? 3 : 0));
            Point3f[] corners = MakeLight(rectangle);
            int count = rectangle ? 4 : 3;
            List<Point3f[]> blockers = new List<Point3f[]>();
            LineOccluders occluders = MakeOccluders(occluded, blockers);
            LineLight light = LineLight.FromCorners(corners, count, mode, occluders, smoothing, 0, rotation);
            EXPECT_TRUE(light != null);
            Point3f[] references = new Point3f[] { new Point3f(0, 0, 0), new Point3f(0.7f, -0.3f, 0.4f), new Point3f(-1.5f, 0.5f, 1.0f) };
            foreach (Point3f x in references)
            {
                // (the chords of a turned pair come in every length down to none at a corner, so their densities spread further: more points for the
                // integral of the density to be found to the same tolerance)
                int n = rotation ? 2000000 : 200000;
                // the solid angle that is seen, by the points of the light that are picked by area
                double reference = SolidAngleByArea(x, corners, count, blockers, random, 400000);
                // by the lines: E[V / p] (the density that is reported is p / m, so that the smoothing is taken out by the factor)
                double estimate = 0;
                // the integral of the density over the light by area: E[p(q) A cos / d^2], with the density at points that are not drawn by the lines
                double integral = 0;
                int found = 0;
                int inconsistent = 0;
                Vector3f cross = pbrt.Cross(corners[1] - corners[0], corners[count == 4 ? 3 : 2] - corners[0]);
                double area = (count == 4 ? 1.0 : 0.5) * pbrt.Length(cross);
                Vector3f normal = pbrt.Normalize(cross);
                for (int i = 0; i < n; ++i)
                {
                    Point2f u = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                    if (light.Sample(x, u, out Point3f q, out double density, out double smoothingFactor))
                    {
                        ++found;
                        // (the point is seen if no blocker is between: a point that the line thinks seen and is not, is a shadow ray's)
                        if (Visible(x, q, blockers))
                        {
                            estimate += 1 / density;
                        }
                        // the density that Density gives for the same point is the density of the sample
                        double again = light.Density(x, q, out double smoothingAgain);
                        if (!(Math.Abs(again - density) <= 1e-4 * Math.Max(1, density)))
                        {
                            ++inconsistent;
                        }
                    }
                    double a = random.NextDouble(), b = random.NextDouble();
                    Point3f p;
                    if (count == 4)
                    {
                        p = corners[0] + (Float)a * (corners[1] - corners[0]) + (Float)b * (corners[3] - corners[0]);
                    }
                    else
                    {
                        if (a + b > 1)
                        {
                            a = 1 - a;
                            b = 1 - b;
                        }
                        p = corners[0] + (Float)a * (corners[1] - corners[0]) + (Float)b * (corners[2] - corners[0]);
                    }
                    double pdensity = light.Density(x, p, out double ignored);
                    Vector3f d = p - x;
                    double dist2 = pbrt.LengthSquared(d);
                    double cosine = Math.Abs(pbrt.Dot(normal, d)) / Math.Sqrt(dist2);
                    integral += pdensity * area * cosine / dist2;
                }
                estimate /= n;
                integral /= n;
                EXPECT_TRUE(found > n / 2);
                // (a point on the edge of a visible interval is on either side of it after the rounding to a float: a few in a hundred thousand)
                EXPECT_TRUE(inconsistent <= n / 1000);
                // the visible solid angle by the lines, and the density that integrates to one (the density is what the lines draw from: a point that is
                // hidden for sure has none, a point that is only hidden from a shadow ray has)
                EXPECT_TRUE(Math.Abs(estimate - reference) <= 0.02 * reference + 1e-3);
                EXPECT_TRUE(Math.Abs(integral - 1) <= 0.03);
            }
        }

        [TEST("LineSampling", "RectangleArea")]
        public static void RectangleArea()
        {
            Check(true, LineSamplingMode.SurfaceArea, false, true, false);
            Check(true, LineSamplingMode.SurfaceArea, true, true, false);
        }

        [TEST("LineSampling", "RectangleSolidAngle")]
        public static void RectangleSolidAngle()
        {
            Check(true, LineSamplingMode.SolidAngle, false, true, false);
            Check(true, LineSamplingMode.SolidAngle, true, true, false);
        }

        [TEST("LineSampling", "TriangleArea")]
        public static void TriangleArea()
        {
            Check(false, LineSamplingMode.SurfaceArea, false, true, false);
            Check(false, LineSamplingMode.SurfaceArea, true, true, false);
        }

        [TEST("LineSampling", "TriangleSolidAngle")]
        public static void TriangleSolidAngle()
        {
            Check(false, LineSamplingMode.SolidAngle, false, true, false);
            Check(false, LineSamplingMode.SolidAngle, true, true, false);
        }

        // The turned pair of orientations ("linerotation"): the same checks, for the chords of a rectangle and of a triangle
        [TEST("LineSampling", "RotatedRectangle")]
        public static void RotatedRectangle()
        {
            Check(true, LineSamplingMode.SurfaceArea, false, true, true);
            Check(true, LineSamplingMode.SurfaceArea, true, true, true);
            Check(true, LineSamplingMode.SurfaceArea, true, false, true);
        }

        [TEST("LineSampling", "RotatedTriangle")]
        public static void RotatedTriangle()
        {
            Check(false, LineSamplingMode.SurfaceArea, false, true, true);
            Check(false, LineSamplingMode.SurfaceArea, true, true, true);
            Check(false, LineSamplingMode.SurfaceArea, true, false, true);
        }

        [TEST("LineSampling", "NoSmoothing")]
        public static void NoSmoothing()
        {
            Check(true, LineSamplingMode.SolidAngle, true, false, false);
            Check(false, LineSamplingMode.SolidAngle, true, false, false);
        }

        [TEST("LineSampling", "LineEquiangular")]
        public static void LineEquiangular()
        {
            List<Point3f[]> blockers = new List<Point3f[]>();
            LineOccluderBuilder builder = new LineOccluderBuilder();
            Point3f[][] triangles = new Point3f[][]
            {
                new Point3f[] { new Point3f(1.0f, 0.2f, -1), new Point3f(1.3f, 0.2f, -1), new Point3f(1.15f, 0.8f, 1) },
                new Point3f[] { new Point3f(1.6f, -1, -1), new Point3f(1.9f, 0.9f, -1), new Point3f(1.7f, 0.3f, 1) },
                new Point3f[] { new Point3f(0.2f, 0.1f, 0.0f), new Point3f(0.6f, 0.4f, 0.0f), new Point3f(0.3f, 0.5f, 0.5f) }
            };
            foreach (Point3f[] t in triangles)
            {
                builder.AddTriangle(t[0], t[1], t[2]);
                blockers.Add(t);
            }
            LineOccluders previousOccluders = LineSamplingOptions.occluders;
            bool previousEquiangular = LineSamplingOptions.equiangular;
            LineSamplingOptions.occluders = builder.Build();
            LineSamplingOptions.equiangular = true;
            try
            {
                RNG rng = new RNG(11);
                int blockedWithoutDensity = 0;
                Ray ray = new Ray(new Point3f(0.2f, -0.1f, 0.3f), pbrt.Normalize(new Vector3f(1, 0.4f, -0.2f)), 0);
                Point3f[] pivots = { new Point3f(2, 1, 0), new Point3f(1.2f, 1.5f, 0.5f), new Point3f(0.5f, 2.0f, 0.1f) };
                foreach (Point3f pivot in pivots)
                {
                    EquiangularDensity density = EquiangularDensity.Create(ray, 0, 6, pivot);
                    // the integral that the lines are for: of f(t) V(t), with V found by the segment from the point of the ray to the pivot
                    int steps = 600000;
                    double truth = 0;
                    double mass = 0;
                    for (int i = 0; i < steps; ++i)
                    {
                        double t = (i + 0.5) * 6.0 / steps;
                        Point3f onRay = ray.Apply((Float)t);
                        if (Visible(onRay, pivot, blockers))
                        {
                            truth += Math.Exp(-t) * 6.0 / steps;
                        }
                        else if (density.PDF((Float)t) == 0)
                        {
                            ++blockedWithoutDensity;
                        }
                        mass += density.PDF((Float)t) * 6.0 / steps;
                    }
                    double estimate = 0;
                    double squares = 0;
                    int count = 400000;
                    for (int i = 0; i < count; ++i)
                    {
                        Float t = density.Sample(rng.Uniform<Float>());
                        Float pdf = density.PDF(t);
                        double value = pdf > 0 && Visible(ray.Apply(t), pivot, blockers) ? Math.Exp(-t) / pdf : 0;
                        estimate += value;
                        squares += value * value;
                    }
                    estimate /= count;
                    double error = Math.Sqrt(Math.Max(0, squares / count - estimate * estimate) / count);
                    EXPECT_TRUE(density.valid);
                    EXPECT_TRUE(Math.Abs(mass - 1) <= 2e-3);
                    EXPECT_TRUE(Math.Abs(estimate - truth) <= 4 * error + 2e-4);
                }
                // the blocked parts of the ray are not drawn from (the line is used)
                EXPECT_TRUE(blockedWithoutDensity > 1000);
            }
            finally
            {
                LineSamplingOptions.occluders = previousOccluders;
                LineSamplingOptions.equiangular = previousEquiangular;
            }
        }
    }
}

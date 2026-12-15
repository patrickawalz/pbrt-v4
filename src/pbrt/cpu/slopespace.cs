// (not in pbrt-v4) slopespace.cs
//
// The slope-space integrals of specular next event estimation (Loubet, Zeltner, Holzschuch and Jakob 2020, "Slope-Space Integrals for Specular Next
// Event Estimation"), for a triangle with normals at its corners and a rough (GGX) surface.
//
// A normal is the slope of its microfacet: (-m.x / m.z, -m.y / m.z) in a frame whose z is near the normals of the triangle. Over the triangle the
// slope of the shading normal and, to the first order, the slope of the half vector of a point pv and a point pl both vary linearly (sections
// 3.3 and 3.4 of the paper), so their difference is a triangle of the plane of slopes, and the integral over the triangle of the distribution of
// normals at the half vector is the integral of the GGX distribution of slopes over that triangle of slopes (eq. 11), times the ratio of the
// two areas. Divided by the roughness the distribution is the one of roughness 1, whose normals are uniform over the projected hemisphere:
// its integral over the triangle of slopes is the projected solid angle of the spherical triangle of the three directions, over pi (eqs. 13
// and 14, Lambert's formula).
//
// The point of a path is sampled in the spherical triangle, uniformly in solid angle (the alternative of section 3.6 to the numerical inversion
// for the projected solid angle: the cosine varies little within a triangle); its density is known exactly, so the estimate that evaluates
// the path with the scattering function of the surface itself has no bias from the approximations above: they only decide where the samples
// go.

using System;

namespace pbrt
{
    public static class SlopeSpace
    {
        // The direction of the slope (x, y) of the distribution of roughness 1
        static BoundVector Direction(double x, double y)
        {
            double scale = 1 / Math.Sqrt(1 + x * x + y * y);
            return new BoundVector(-x * scale, -y * scale, scale);
        }

        // The GGX distribution of slopes of the roughness alpha at the slope (x, y)
        public static double Distribution(double x, double y, double alpha)
        {
            double t = 1 + (x * x + y * y) / (alpha * alpha);
            return 1 / (Math.PI * alpha * alpha * t * t);
        }

        // The area of the triangle of slopes (x0, y0), (x1, y1), (x2, y2), with the sign of its orientation
        public static double SignedArea(double x0, double y0, double x1, double y1, double x2, double y2)
        {
            return 0.5 * ((x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0));
        }

        // The integral of the GGX distribution of slopes over the triangle (eq. 14): the projected solid angle of the spherical triangle, over pi
        public static double Integral(double x0, double y0, double x1, double y1, double x2, double y2, double alpha)
        {
            BoundVector a = Direction(x0 / alpha, y0 / alpha);
            BoundVector b = Direction(x1 / alpha, y1 / alpha);
            BoundVector c = Direction(x2 / alpha, y2 / alpha);
            double sum = Edge(a, b) + Edge(b, c) + Edge(c, a);
            return Math.Abs(sum) / (2 * Math.PI);
        }

        // acos(a . b) (a x b) / |a x b| . z
        static double Edge(BoundVector a, BoundVector b)
        {
            BoundVector cross = a.Cross(b);
            double sine = cross.Norm();
            if (sine < 1e-300)
            {
                return 0;
            }
            // (the angle from the sine where the two are close: the arc cosine loses it)
            double cosine = a.Dot(b);
            double angle = Math.Atan2(sine, cosine);
            return angle * cross.z / sine;
        }

        // The solid angle of the spherical triangle of three unit directions (Van Oosterom and Strackee)
        static double SolidAngle(BoundVector a, BoundVector b, BoundVector c)
        {
            double numerator = Math.Abs(a.Dot(b.Cross(c)));
            double denominator = 1 + a.Dot(b) + b.Dot(c) + c.Dot(a);
            return 2 * Math.Atan2(numerator, denominator);
        }

        // The solid angle of the triangle of slopes in the distribution of roughness 1 below which a point is taken uniformly in the triangle of
        // slopes instead (the spherical triangle is too small for its sampling in double precision)
        const double SmallSolidAngle = 1e-9;

        // A point of the triangle of slopes: its barycentric coordinates (b0, b1, b2) and its density over the area of the triangle of slopes.
        // False where the triangle is degenerate (no area).
        static bool SampleUniform(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double u0, double u1, out double b0,
                                  out double b1, out double b2, out double density)
        {
            b0 = b1 = b2 = 1.0 / 3;
            density = 0;
            double area = Math.Abs(SignedArea(x0, y0, x1, y1, x2, y2));
            if (!(area > 1e-300))
            {
                return false;
            }
            BoundVector a = Direction(x0 / alpha, y0 / alpha);
            BoundVector b = Direction(x1 / alpha, y1 / alpha);
            BoundVector c = Direction(x2 / alpha, y2 / alpha);
            double solidAngle = SolidAngle(a, b, c);
            if (solidAngle < SmallSolidAngle)
            {
                double root = Math.Sqrt(u0);
                b0 = 1 - root;
                b1 = u1 * root;
                b2 = 1 - b0 - b1;
                density = 1 / area;
                return true;
            }
            // Arvo's sampling of the spherical triangle (Stratified Sampling of Spherical Triangles, 1995)
            BoundVector normalAB = a.Cross(b).Normalized(), normalBC = b.Cross(c).Normalized(), normalCA = c.Cross(a).Normalized();
            double alphaAngle = Math.Acos(Math.Max(-1, Math.Min(1, -normalAB.Dot(normalCA))));
            double betaAngle = Math.Acos(Math.Max(-1, Math.Min(1, -normalBC.Dot(normalAB))));
            double gammaAngle = Math.Acos(Math.Max(-1, Math.Min(1, -normalCA.Dot(normalBC))));
            double excess = alphaAngle + betaAngle + gammaAngle - Math.PI;
            if (!(excess > 0))
            {
                return false;
            }
            double areaPart = u0 * excess;
            double s = Math.Sin(areaPart - alphaAngle), t = Math.Cos(areaPart - alphaAngle);
            double uu = t - Math.Cos(alphaAngle);
            double vv = s + Math.Sin(alphaAngle) * a.Dot(b);
            double q = ((vv * t - uu * s) * Math.Cos(alphaAngle) - vv) / ((vv * s + uu * t) * Math.Sin(alphaAngle));
            q = Math.Max(-1, Math.Min(1, q));
            // (the point of the arc from a to c)
            BoundVector cOrthogonal = (c - a * c.Dot(a)).Normalized();
            BoundVector cHat = a * q + cOrthogonal * Math.Sqrt(Math.Max(0, 1 - q * q));
            double z = 1 - u1 * (1 - cHat.Dot(b));
            BoundVector cHatOrthogonal = (cHat - b * cHat.Dot(b)).Normalized();
            BoundVector direction = b * z + cHatOrthogonal * Math.Sqrt(Math.Max(0, 1 - z * z));
            if (!(direction.z > 1e-12))
            {
                return false;
            }
            double sx = -direction.x / direction.z * alpha, sy = -direction.y / direction.z * alpha;
            if (!Barycentric(x0, y0, x1, y1, x2, y2, sx, sy, out b0, out b1, out b2))
            {
                return false;
            }
            // (the rounding puts a point of an edge a little outside)
            b0 = Math.Max(0, b0);
            b1 = Math.Max(0, b1);
            b2 = Math.Max(0, b2);
            double total = b0 + b1 + b2;
            b0 /= total;
            b1 /= total;
            b2 /= total;
            density = Density(x0, y0, x1, y1, x2, y2, alpha, b0, b1, b2);
            return density > 0;
        }

        static bool Barycentric(double x0, double y0, double x1, double y1, double x2, double y2, double x, double y, out double b0, out double b1,
                                out double b2)
        {
            b0 = b1 = b2 = 0;
            double determinant = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (determinant == 0)
            {
                return false;
            }
            b1 = ((x - x0) * (y2 - y0) - (x2 - x0) * (y - y0)) / determinant;
            b2 = ((x1 - x0) * (y - y0) - (x - x0) * (y1 - y0)) / determinant;
            b0 = 1 - b1 - b2;
            return true;
        }

        // The density of Sample at the point of the barycentric coordinates (b0, b1, b2), over the area of the triangle of slopes
        static double DensityUniform(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double b0, double b1, double b2)
        {
            double area = Math.Abs(SignedArea(x0, y0, x1, y1, x2, y2));
            if (!(area > 1e-300))
            {
                return 0;
            }
            BoundVector a = Direction(x0 / alpha, y0 / alpha);
            BoundVector b = Direction(x1 / alpha, y1 / alpha);
            BoundVector c = Direction(x2 / alpha, y2 / alpha);
            double solidAngle = SolidAngle(a, b, c);
            if (solidAngle < SmallSolidAngle)
            {
                return 1 / area;
            }
            double x = (b0 * x0 + b1 * x1 + b2 * x2) / alpha, y = (b0 * y0 + b1 * y1 + b2 * y2) / alpha;
            // (the solid angle of an area of slopes of the roughness 1: cos^3; the slopes of the roughness alpha are alpha times those)
            double cosine = 1 / Math.Sqrt(1 + x * x + y * y);
            return cosine * cosine * cosine / (solidAngle * alpha * alpha);
        }

        // ("string specularneesampling") The point of the triangle of slopes is taken in proportion to the distribution of slopes there, as the
        // paper has it (its supplemental, section 4.1: "projected"), or uniformly in the spherical triangle (Arvo 1995: "uniform")
        public static bool projected = true;

        // The integral of the distribution below which the point is taken uniformly in the triangle of slopes (the tail of the distribution,
        // where the closed form has no digits left)
        const double SmallIntegral = 1e-13;

        // A point of the triangle of slopes: its barycentric coordinates (b0, b1, b2) and its density over the area of the triangle of slopes.
        // False where the triangle is degenerate (no area).
        public static bool Sample(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double u0, double u1, out double b0,
                                  out double b1, out double b2, out double density)
        {
            if (!projected)
            {
                return SampleUniform(x0, y0, x1, y1, x2, y2, alpha, u0, u1, out b0, out b1, out b2, out density);
            }
            b0 = b1 = b2 = 1.0 / 3;
            density = 0;
            double area = Math.Abs(SignedArea(x0, y0, x1, y1, x2, y2));
            if (!(area > 1e-300))
            {
                return false;
            }
            double whole = Integral(x0, y0, x1, y1, x2, y2, alpha);
            if (!(whole > SmallIntegral))
            {
                double root = Math.Sqrt(u0);
                b0 = 1 - root;
                b1 = root * (1 - u1);
                b2 = root * u1;
                density = 1 / area;
                return true;
            }
            // The slopes of the roughness 1; a triangle that has the origin inside is taken as the three triangles of the origin and one of
            // its edges, each of less than half a turn about the origin
            double[] px = new double[] { x0 / alpha, x1 / alpha, x2 / alpha };
            double[] py = new double[] { y0 / alpha, y1 / alpha, y2 / alpha };
            double[] tx = new double[3], ty = new double[3];
            double s01 = px[0] * py[1] - px[1] * py[0], s12 = px[1] * py[2] - px[2] * py[1], s20 = px[2] * py[0] - px[0] * py[2];
            bool inside = (s01 > 0 && s12 > 0 && s20 > 0) || (s01 < 0 && s12 < 0 && s20 < 0);
            double u = u0;
            if (inside)
            {
                double i0 = PolygonIntegral(new double[] { 0, px[0], px[1] }, new double[] { 0, py[0], py[1] }, 3);
                double i1 = PolygonIntegral(new double[] { 0, px[1], px[2] }, new double[] { 0, py[1], py[2] }, 3);
                double i2 = PolygonIntegral(new double[] { 0, px[2], px[0] }, new double[] { 0, py[2], py[0] }, 3);
                double sum = i0 + i1 + i2;
                if (!(sum > 0))
                {
                    return false;
                }
                double target = u * sum;
                int edge = target < i0 ? 0 : target < i0 + i1 ? 1 : 2;
                double before = edge == 0 ? 0 : edge == 1 ? i0 : i0 + i1;
                double own = edge == 0 ? i0 : edge == 1 ? i1 : i2;
                u = own > 0 ? Math.Min(1.0, Math.Max(0.0, (target - before) / own)) : 0.5;
                tx[0] = 0;
                ty[0] = 0;
                tx[1] = px[edge];
                ty[1] = py[edge];
                tx[2] = px[(edge + 1) % 3];
                ty[2] = py[(edge + 1) % 3];
            }
            else
            {
                for (int i = 0; i < 3; ++i)
                {
                    tx[i] = px[i];
                    ty[i] = py[i];
                }
            }
            // The azimuth, by its distribution in the triangle (equations 13 to 15): the integral of the triangle up to the azimuth is found by
            // cutting the triangle with the line of the azimuth, and inverted by bisection with Newton steps
            double middle = Math.Atan2(ty[0] + ty[1] + ty[2], tx[0] + tx[1] + tx[2]);
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            for (int i = 0; i < 3; ++i)
            {
                if (tx[i] == 0 && ty[i] == 0)
                {
                    continue;
                }
                double turn = Math.Atan2(ty[i], tx[i]) - middle;
                turn -= 2 * Math.PI * Math.Round(turn / (2 * Math.PI));
                low = Math.Min(low, turn);
                high = Math.Max(high, turn);
            }
            if (!(high > low))
            {
                return false;
            }
            double part = PolygonIntegral(tx, ty, 3);
            if (!(part > 0))
            {
                return false;
            }
            double wanted = u * part;
            double from = low, to = high, azimuth = 0.5 * (low + high);
            double[] cx = new double[8], cy = new double[8];
            for (int iteration = 0; iteration < 60 && to - from > 1e-14; ++iteration)
            {
                int count = ClipBelow(tx, ty, middle + azimuth, cx, cy);
                double below = count >= 3 ? PolygonIntegral(cx, cy, count) : 0;
                if (below < wanted)
                {
                    from = azimuth;
                }
                else
                {
                    to = azimuth;
                }
                // (a Newton step with the density of the azimuth, kept if it stays between the bounds)
                double step = azimuth;
                if (Radii(tx, ty, middle + azimuth, out double nearStep, out double farStep))
                {
                    double slope = (1 / (1 + nearStep * nearStep) - 1 / (1 + farStep * farStep)) / (2 * Math.PI);
                    if (slope > 0)
                    {
                        step = azimuth + (wanted - below) / slope;
                    }
                }
                azimuth = step > from && step < to ? step : 0.5 * (from + to);
            }
            double angle = middle + azimuth;
            if (!Radii(tx, ty, angle, out double near, out double far) || !(far > near))
            {
                return false;
            }
            // The radius on the line of the azimuth (equations 16 to 19)
            double inverseNear = 1 / (1 + near * near), inverseFar = 1 / (1 + far * far);
            double inverse = inverseNear - u1 * (inverseNear - inverseFar);
            double radius = Math.Sqrt(Math.Max(0.0, 1 / inverse - 1));
            double x = alpha * radius * Math.Cos(angle), y = alpha * radius * Math.Sin(angle);
            if (!Barycentric(x0, y0, x1, y1, x2, y2, x, y, out b0, out b1, out b2))
            {
                return false;
            }
            // (the rounding of the cut may leave the point a hair outside)
            b0 = Math.Max(0.0, b0);
            b1 = Math.Max(0.0, b1);
            b2 = Math.Max(0.0, b2);
            double total = b0 + b1 + b2;
            b0 /= total;
            b1 /= total;
            b2 /= total;
            density = Distribution(b0 * x0 + b1 * x1 + b2 * x2, b0 * y0 + b1 * y1 + b2 * y2, alpha) / whole;
            return density > 0 && !double.IsNaN(density) && !double.IsInfinity(density);
        }

        // The density of Sample at the point of the barycentric coordinates (b0, b1, b2), over the area of the triangle of slopes
        public static double Density(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double b0, double b1, double b2)
        {
            if (!projected)
            {
                return DensityUniform(x0, y0, x1, y1, x2, y2, alpha, b0, b1, b2);
            }
            double area = Math.Abs(SignedArea(x0, y0, x1, y1, x2, y2));
            if (!(area > 1e-300))
            {
                return 0;
            }
            double whole = Integral(x0, y0, x1, y1, x2, y2, alpha);
            if (!(whole > SmallIntegral))
            {
                return 1 / area;
            }
            return Distribution(b0 * x0 + b1 * x1 + b2 * x2, b0 * y0 + b1 * y1 + b2 * y2, alpha) / whole;
        }

        // The integral of the distribution of roughness 1 over a convex polygon of slopes
        static double PolygonIntegral(double[] x, double[] y, int count)
        {
            double sum = 0;
            BoundVector first = Direction(x[0], y[0]);
            BoundVector last = first;
            for (int i = 1; i < count; ++i)
            {
                BoundVector next = Direction(x[i], y[i]);
                sum += Edge(last, next);
                last = next;
            }
            sum += Edge(last, first);
            return Math.Abs(sum) / (2 * Math.PI);
        }

        // The part of a triangle of slopes below the azimuth `angle` (the side to the right of the direction of the azimuth), as a polygon
        static int ClipBelow(double[] x, double[] y, double angle, double[] cx, double[] cy)
        {
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            int count = 0;
            for (int i = 0; i < 3; ++i)
            {
                int j = (i + 1) % 3;
                double si = dx * y[i] - dy * x[i], sj = dx * y[j] - dy * x[j];
                if (si <= 0)
                {
                    cx[count] = x[i];
                    cy[count] = y[i];
                    ++count;
                }
                if ((si < 0 && sj > 0) || (si > 0 && sj < 0))
                {
                    double t = si / (si - sj);
                    cx[count] = x[i] + t * (x[j] - x[i]);
                    cy[count] = y[i] + t * (y[j] - y[i]);
                    ++count;
                }
            }
            return count;
        }

        // The nearest and the farthest point of a triangle of slopes on the line from the origin at the azimuth `angle`
        static bool Radii(double[] x, double[] y, double angle, out double near, out double far)
        {
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            near = double.PositiveInfinity;
            far = double.NegativeInfinity;
            for (int i = 0; i < 3; ++i)
            {
                int j = (i + 1) % 3;
                double ex = x[j] - x[i], ey = y[j] - y[i];
                double determinant = dx * ey - dy * ex;
                if (Math.Abs(determinant) < 1e-300)
                {
                    continue;
                }
                // (origin + r d = p_i + t e)
                double r = (x[i] * ey - y[i] * ex) / determinant;
                double t = (x[i] * dy - y[i] * dx) / determinant;
                if (t >= -1e-12 && t <= 1 + 1e-12 && r >= -1e-12)
                {
                    r = Math.Max(0.0, r);
                    near = Math.Min(near, r);
                    far = Math.Max(far, r);
                }
            }
            return far > near || (far == near && far >= 0);
        }
    }
}

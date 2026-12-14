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
        public static bool Sample(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double u0, double u1, out double b0,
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
        public static double Density(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, double b0, double b1, double b2)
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
    }
}

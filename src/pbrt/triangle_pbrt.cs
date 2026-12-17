// (not in pbrt-v4) triangle_pbrt.cs
//
// pbrt-v4's IntersectTriangle (shapes.cpp), exactly: the edge functions are evaluated in the precision of Float, and in double precision only
// when one of them is exactly zero (a ray through an edge or a vertex), as pbrt-v4 does.
//
// IntersectTriangle in shapes.cs evaluates the edge functions in double precision always, so that a triangle and a Quad that share an edge are
// watertight against each other (shapes_quad.cs). The unified BVH (ubvh.cs) holds triangle meshes only, and uses this function for them.

using System;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        public static pstd.optional<TriangleIntersection> IntersectTrianglePbrt(Ray ray, Float tMax, Point3f p0, Point3f p1, Point3f p2)
        {
            // Return no intersection if triangle is degenerate
            if (LengthSquared(Cross(p2 - p0, p1 - p0)) == 0)
            {
                return default;
            }

            // Transform triangle vertices to ray coordinate space
            // Translate vertices based on ray origin
            Point3f p0t = p0 - (Vector3f)ray.o;
            Point3f p1t = p1 - (Vector3f)ray.o;
            Point3f p2t = p2 - (Vector3f)ray.o;

            // Permute components of triangle vertices and ray direction
            int kz = MaxComponentIndex(Abs(ray.d));
            int kx = kz + 1;
            if (kx == 3)
            {
                kx = 0;
            }
            int ky = kx + 1;
            if (ky == 3)
            {
                ky = 0;
            }
            Vector3f d = Permute(ray.d, kx, ky, kz);
            p0t = Permute(p0t, kx, ky, kz);
            p1t = Permute(p1t, kx, ky, kz);
            p2t = Permute(p2t, kx, ky, kz);

            // Apply shear transformation to translated vertex positions
            Float Sx = -d.x / d.z;
            Float Sy = -d.y / d.z;
            Float Sz = 1 / d.z;
            p0t.x += Sx * p0t.z;
            p0t.y += Sy * p0t.z;
            p1t.x += Sx * p1t.z;
            p1t.y += Sy * p1t.z;
            p2t.x += Sx * p2t.z;
            p2t.y += Sy * p2t.z;

            // Compute edge function coefficients _e0_, _e1_, and _e2_
            Float e0 = DifferenceOfProducts(p1t.x, p2t.y, p1t.y, p2t.x);
            Float e1 = DifferenceOfProducts(p2t.x, p0t.y, p2t.y, p0t.x);
            Float e2 = DifferenceOfProducts(p0t.x, p1t.y, p0t.y, p1t.x);

            // Fall back to double-precision test at triangle edges
            if (sizeof(Float) == sizeof(float) && (e0 == 0.0f || e1 == 0.0f || e2 == 0.0f))
            {
                double p2txp1ty = (double)p2t.x * (double)p1t.y;
                double p2typ1tx = (double)p2t.y * (double)p1t.x;
                e0 = (Float)(p2typ1tx - p2txp1ty);
                double p0txp2ty = (double)p0t.x * (double)p2t.y;
                double p0typ2tx = (double)p0t.y * (double)p2t.x;
                e1 = (Float)(p0typ2tx - p0txp2ty);
                double p1txp0ty = (double)p1t.x * (double)p0t.y;
                double p1typ0tx = (double)p1t.y * (double)p0t.x;
                e2 = (Float)(p1typ0tx - p1txp0ty);
            }

            // Perform triangle edge and determinant tests
            if ((e0 < 0 || e1 < 0 || e2 < 0) && (e0 > 0 || e1 > 0 || e2 > 0))
            {
                return default;
            }
            Float det = e0 + e1 + e2;
            if (det == 0)
            {
                return default;
            }

            // Compute scaled hit distance to triangle and test against ray $t$ range
            p0t.z *= Sz;
            p1t.z *= Sz;
            p2t.z *= Sz;
            Float tScaled = e0 * p0t.z + e1 * p1t.z + e2 * p2t.z;
            if (det < 0 && (tScaled >= 0 || tScaled < tMax * det))
            {
                return default;
            }
            else if (det > 0 && (tScaled <= 0 || tScaled > tMax * det))
            {
                return default;
            }

            // Compute barycentric coordinates and $t$ value for triangle intersection
            Float invDet = 1 / det;
            Float b0 = e0 * invDet, b1 = e1 * invDet, b2 = e2 * invDet;
            Float t = tScaled * invDet;
            DCHECK(!IsNaN(t));

            // Ensure that computed triangle $t$ is conservatively greater than zero
            // Compute $\delta_z$ term for triangle $t$ error bounds
            Float maxZt = MaxComponentValue(Abs(new Vector3f(p0t.z, p1t.z, p2t.z)));
            Float deltaZ = gamma(3) * maxZt;

            // Compute $\delta_x$ and $\delta_y$ terms for triangle $t$ error bounds
            Float maxXt = MaxComponentValue(Abs(new Vector3f(p0t.x, p1t.x, p2t.x)));
            Float maxYt = MaxComponentValue(Abs(new Vector3f(p0t.y, p1t.y, p2t.y)));
            Float deltaX = gamma(5) * (maxXt + maxZt);
            Float deltaY = gamma(5) * (maxYt + maxZt);

            // Compute $\delta_e$ term for triangle $t$ error bounds
            Float deltaE = 2 * (gamma(2) * maxXt * maxYt + deltaY * maxXt + deltaX * maxYt);

            // Compute $\delta_t$ term for triangle $t$ error bounds and check _t_
            Float maxE = MaxComponentValue(Abs(new Vector3f(e0, e1, e2)));
            Float deltaT = 3 * (gamma(3) * maxE * maxZt + deltaE * maxZt + deltaZ * maxE) * std.abs(invDet);
            if (t <= deltaT)
            {
                return default;
            }

            return new TriangleIntersection(b0, b1, b2, t);
        }
    }
}

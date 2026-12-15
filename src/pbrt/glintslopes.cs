// (not in pbrt-v4) glintslopes.cs
//
// The glints of a normal map in slope space: section 5 of Loubet, Zeltner, Holzschuch and Jakob 2020, "Slope-Space Integrals for Specular Next
// Event Estimation", for the "glint" material (glint.cs, "string distribution" "ggx").
//
// The map is a mesh of triangles in texture space, as in glint.cs, but what is interpolated linearly over a triangle is the slope of the normal,
// (n.x / n.z, n.y / n.z) (the paper has the slope with the other sign: the distribution is symmetric, so nothing depends on it). The distribution of
// the slopes of a footprint W is then (eqs. 20 to 22)
//
//     P_W(h) = sum over the triangles i of  the integral over the triangle of  W(t) P(s(t) - h) dt,
//
// with P the GGX distribution of slopes of the roughness of a facet. The paper leaves the weight W of the footprint constant over a triangle.
// Here the footprint is a parallelogram of constant weight, so the integral is over the part of the triangle that is in the footprint, a
// polygon, which is a polygon of slopes too: its integral is the closed form of section 3 (SlopeSpace.Integral, Lambert's formula) over the
// triangles of the polygon, and the weight of the footprint is exact inside a triangle.
//
// The curvature of the surface (section 5.2). The slope of the surface's own shading normal changes over the footprint, to the first order by the
// derivatives of the normal at the shaded point (eq. 23): the corner j of a triangle has the slope n_j + C (t_j - c), with t_j its texel, c the
// shaded point and C the change of the slope by texel. A flat piece of the map on a curved surface is then no longer one slope.
// The change of the half vector over the footprint (eq. 24) is not here: it depends on how far the camera and the light are, and a scattering
// function that depends on them is not one function of the two directions, which the weights of the bidirectional integrators need. The half vector
// is that of the shaded point over the whole footprint.
//
// A smooth facet (roughness 0, section 5.4): P is a point, the mean over a triangle is 1 over its area where the triangle holds h, and what a
// triangle adds is the footprint at the one point that has the slope, over the Jacobian (one term for a texel). The weight of the footprint is
// then exact inside a triangle too. A triangle of no area (a flat piece of the map on a flat surface) is given the smallest triangle of
// glint.cs.
//
// The clamped distribution and what is left of it (section 5.3). A query visits the hierarchy of the ranges of the slopes of the map. A rough facet
// reaches every slope, so the query has two parts: the triangles whose slopes are within the clamp radius of h (the radius that holds the share
// "float clamp" of P, 0.95) are found by the hierarchy and summed exactly; those further away are the tail, and the tail is estimated by one
// triangle of the footprint, taken by its weight, which adds its mean if it is one of those further away. The estimate has the mean of the
// tail exactly. A clamp of 1 visits every triangle of the footprint and has no estimate (the slow, conservative way of figure 11).
//
// What the estimate means for the scattering function. Its value f is then an estimate with the right mean, which is all a light transport
// estimate needs of it: it enters every estimate once, as a factor. The one triangle is taken by a hash of the directions, the footprint and the
// seed of the render, so that f is one function of its arguments for a render (the Metropolis integrators evaluate a path more than once).
// A density, however, divides, and a density that is an estimate would bias: so the sampling is the exact one (a point of the footprint, a slope
// of its triangle, an offset of the GGX distribution), the weight of a sample is the exact one of the walk between the facets (glint.cs), which
// needs no density, and the density that is reported, which the integrators use in their weights between strategies only, is a deterministic
// one: the clamped part exactly, plus a smooth lobe in place of the tail (a GGX distribution about the mean slope of the map under the
// footprint, wide as the slopes there). The weights of the strategies add up to 1 with any such density, so nothing is biased by it.

using System;

namespace pbrt
{
    // GlintCurvature Definition
    // The change of the slope of the surface's own normal by texel, about the shaded point (ox, oy) of the map: the slope at the texel (x, y) has
    // (c00 (x - ox) + c01 (y - oy), c10 (x - ox) + c11 (y - oy)) more than at the shaded point.
    public struct GlintCurvature
    {
        public GlintCurvature(double ox, double oy, double c00, double c01, double c10, double c11)
        {
            this.ox = ox;
            this.oy = oy;
            this.c00 = c00;
            this.c01 = c01;
            this.c10 = c10;
            this.c11 = c11;
        }

        public double ox, oy, c00, c01, c10, c11;
    }

    // GlintSlopeQuery Definition
    // What the queries of one footprint share
    public struct GlintSlopeQuery
    {
        public GlintFootprint footprint;
        public GlintCurvature curvature;
        // The roughness of a facet (the alpha of its GGX distribution of slopes), and the clamp radius (infinite without a clamp)
        public double alpha, radius;
        // The most that the curvature adds to a slope of a triangle that the footprint reaches
        public double reachX, reachY;
        // The lobe in place of the tail in the reported density: its share, its centre and its roughness
        public double lobeShare, lobeX, lobeY, lobeAlpha;
    }

    // PositionNormalManifold Slope-Space Methods
    public sealed partial class PositionNormalManifold
    {
        // The smallest Jacobian of a triangle of slopes of smooth facets (twice its area), as MinimumJacobian for the normals
        public const double MinimumSlopeJacobian = 1e-6;

        // The slopes of the texels and the hierarchy of their ranges, built at the first use
        private void EnsureSlopes()
        {
            if (slopesReady)
            {
                return;
            }
            lock (slopeLock)
            {
                if (slopesReady)
                {
                    return;
                }
                float[] sx = new float[width * height], sy = new float[width * height];
                for (int index = 0; index < width * height; ++index)
                {
                    double x = nx[index], y = ny[index];
                    double z = Math.Sqrt(Math.Max(1e-12, 1 - x * x - y * y));
                    sx[index] = (float)(x / z);
                    sy[index] = (float)(y / z);
                }
                // The ranges of the slopes of the cells (the four texels of the two triangles of a cell), then of the blocks
                float[][] all = new float[levels][];
                float[] cells = new float[4 * width * height];
                for (int j = 0; j < height; ++j)
                {
                    int j1 = j + 1 == height ? 0 : j + 1;
                    for (int i = 0; i < width; ++i)
                    {
                        int i1 = i + 1 == width ? 0 : i + 1;
                        int v00 = j * width + i, v10 = j * width + i1, v01 = j1 * width + i, v11 = j1 * width + i1;
                        int index = 4 * (j * width + i);
                        cells[index] = MathF.BitDecrement(Math.Min(Math.Min(sx[v00], sx[v10]), Math.Min(sx[v01], sx[v11])));
                        cells[index + 1] = MathF.BitDecrement(Math.Min(Math.Min(sy[v00], sy[v10]), Math.Min(sy[v01], sy[v11])));
                        cells[index + 2] = MathF.BitIncrement(Math.Max(Math.Max(sx[v00], sx[v10]), Math.Max(sx[v01], sx[v11])));
                        cells[index + 3] = MathF.BitIncrement(Math.Max(Math.Max(sy[v00], sy[v10]), Math.Max(sy[v01], sy[v11])));
                    }
                }
                all[0] = cells;
                for (int level = 1; level < levels; ++level)
                {
                    int belowWidth = levelWidth[level - 1], belowHeight = levelHeight[level - 1];
                    int levelW = levelWidth[level], levelH = levelHeight[level];
                    float[] below = all[level - 1];
                    float[] here = new float[4 * levelW * levelH];
                    for (int y = 0; y < levelH; ++y)
                    {
                        for (int x = 0; x < levelW; ++x)
                        {
                            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                            for (int dy = 0; dy < 2; ++dy)
                            {
                                for (int dx = 0; dx < 2; ++dx)
                                {
                                    int childX = 2 * x + dx, childY = 2 * y + dy;
                                    if (childX < belowWidth && childY < belowHeight)
                                    {
                                        int child = 4 * (childY * belowWidth + childX);
                                        minX = Math.Min(minX, below[child]);
                                        minY = Math.Min(minY, below[child + 1]);
                                        maxX = Math.Max(maxX, below[child + 2]);
                                        maxY = Math.Max(maxY, below[child + 3]);
                                    }
                                }
                            }
                            int index = 4 * (y * levelW + x);
                            here[index] = minX;
                            here[index + 1] = minY;
                            here[index + 2] = maxX;
                            here[index + 3] = maxY;
                        }
                    }
                    all[level] = here;
                }
                // The moments of the slopes of the blocks from the level MomentLevel up (count, sum of x, of y, of x^2 + y^2), for the lobe
                int first = Math.Min(MomentLevel, levels - 1);
                double[][] sums = new double[levels - first][];
                double[] lowest = new double[4 * levelWidth[first] * levelHeight[first]];
                for (int y = 0; y < height; ++y)
                {
                    for (int x = 0; x < width; ++x)
                    {
                        int index = 4 * ((y >> first) * levelWidth[first] + (x >> first));
                        double vx = sx[y * width + x], vy = sy[y * width + x];
                        lowest[index] += 1;
                        lowest[index + 1] += vx;
                        lowest[index + 2] += vy;
                        lowest[index + 3] += vx * vx + vy * vy;
                    }
                }
                sums[0] = lowest;
                for (int level = first + 1; level < levels; ++level)
                {
                    int belowWidth = levelWidth[level - 1], belowHeight = levelHeight[level - 1];
                    double[] below = sums[level - 1 - first];
                    double[] here = new double[4 * levelWidth[level] * levelHeight[level]];
                    for (int y = 0; y < belowHeight; ++y)
                    {
                        for (int x = 0; x < belowWidth; ++x)
                        {
                            int from = 4 * (y * belowWidth + x), to = 4 * ((y >> 1) * levelWidth[level] + (x >> 1));
                            here[to] += below[from];
                            here[to + 1] += below[from + 1];
                            here[to + 2] += below[from + 2];
                            here[to + 3] += below[from + 3];
                        }
                    }
                    sums[level - first] = here;
                }
                slopeX = sx;
                slopeY = sy;
                slopeRanges = all;
                momentFirst = first;
                moments = sums;
                slopesReady = true;
            }
        }

        // The query of a footprint: facets of the roughness alpha, with the share `clamp` of their distribution inside the clamp radius (1 or
        // more: no clamp, every triangle of the footprint is visited)
        public GlintSlopeQuery Prepare(GlintFootprint footprint, GlintCurvature curvature, double alpha, double clamp)
        {
            EnsureSlopes();
            GlintSlopeQuery query = default;
            query.footprint = footprint;
            query.curvature = curvature;
            query.alpha = alpha;
            query.radius = (alpha > 0 && clamp < 1) ? alpha * Math.Sqrt(clamp / (1 - clamp)) : double.PositiveInfinity;
            // (a corner of a triangle that the footprint reaches is at most its extent and a texel from the centre)
            double ex = Math.Abs(footprint.ax) + Math.Abs(footprint.bx), ey = Math.Abs(footprint.ay) + Math.Abs(footprint.by);
            double farX = Math.Abs(footprint.cx - curvature.ox) + ex + 2, farY = Math.Abs(footprint.cy - curvature.oy) + ey + 2;
            query.reachX = Math.Abs(curvature.c00) * farX + Math.Abs(curvature.c01) * farY;
            query.reachY = Math.Abs(curvature.c10) * farX + Math.Abs(curvature.c11) * farY;
            if (alpha > 0 && clamp < 1)
            {
                // The block of the map that holds the footprint: its mean slope and the spread of its slopes
                int level = momentFirst;
                while (level < levels - 1 && (1 << level) < 2 * Math.Max(ex, ey))
                {
                    ++level;
                }
                double fx = Math.Floor(footprint.cx), fy = Math.Floor(footprint.cy);
                int i = (int)(fx - Math.Floor(fx / width) * width), j = (int)(fy - Math.Floor(fy / height) * height);
                int index = 4 * ((j >> level) * levelWidth[level] + (i >> level));
                double[] sums = moments[level - momentFirst];
                double count = Math.Max(1, sums[index]);
                double meanX = sums[index + 1] / count, meanY = sums[index + 2] / count;
                double spread = Math.Max(0, sums[index + 3] / count - meanX * meanX - meanY * meanY);
                double dx = footprint.cx - curvature.ox, dy = footprint.cy - curvature.oy;
                query.lobeX = meanX + curvature.c00 * dx + curvature.c01 * dy;
                query.lobeY = meanY + curvature.c10 * dx + curvature.c11 * dy;
                query.lobeAlpha = Math.Sqrt(alpha * alpha + spread + (query.reachX * query.reachX + query.reachY * query.reachY) / 3);
                query.lobeShare = 1 - clamp;
            }
            return query;
        }

        // The density of the slopes of the footprint at the slope (hx, hy), by area of the plane of slopes. With a clamp the tail is the estimate
        // of one triangle (`estimate`, for the value of the scattering function) or the lobe (for the density that is reported).
        public double EvaluateSlopes(in GlintSlopeQuery query, double hx, double hy, bool estimate)
        {
            GlintFootprint footprint = query.footprint;
            double ex = Math.Abs(footprint.ax) + Math.Abs(footprint.bx), ey = Math.Abs(footprint.ay) + Math.Abs(footprint.by);
            long x0 = (long)Math.Floor(footprint.cx - ex), x1 = (long)Math.Floor(footprint.cx + ex);
            long y0 = (long)Math.Floor(footprint.cy - ey), y1 = (long)Math.Floor(footprint.cy + ey);
            double sum = 0;
            for (long tileY = FloorDivide(y0, height); tileY <= FloorDivide(y1, height); ++tileY)
            {
                for (long tileX = FloorDivide(x0, width); tileX <= FloorDivide(x1, width); ++tileX)
                {
                    int left = (int)(Math.Max(x0, tileX * width) - tileX * width), right = (int)(Math.Min(x1, tileX * width + width - 1) - tileX * width);
                    int top = (int)(Math.Max(y0, tileY * height) - tileY * height), bottom = (int)(Math.Min(y1, tileY * height + height - 1) - tileY * height);
                    sum += DescendSlopes(levels - 1, 0, 0, left, right, top, bottom, hx, hy, query, tileX * (double)width, tileY * (double)height);
                }
            }
            if (!double.IsPositiveInfinity(query.radius))
            {
                if (estimate)
                {
                    sum += Tail(query, hx, hy);
                }
                else
                {
                    sum += query.lobeShare * SlopeSpace.Distribution(hx - query.lobeX, hy - query.lobeY, query.lobeAlpha);
                }
            }
            return sum;
        }

        // A slope drawn from the distribution of the footprint: the slope of a point of the footprint (u), and for rough facets an offset of
        // the GGX distribution (offset)
        public void SampleSlopes(in GlintSlopeQuery query, Point2f u, Point2f offset, out double hx, out double hy)
        {
            GlintFootprint footprint = query.footprint;
            double s = 2 * (double)u[0] - 1, t = 2 * (double)u[1] - 1;
            double x = footprint.cx + s * footprint.ax + t * footprint.bx, y = footprint.cy + s * footprint.ay + t * footprint.by;
            double floorX = Math.Floor(x), floorY = Math.Floor(y);
            double fx = x - floorX, fy = y - floorY;
            int i = (int)(floorX - Math.Floor(floorX / width) * width), j = (int)(floorY - Math.Floor(floorY / height) * height);
            bool upper = fx + fy >= 1;
            SlopeCorners(i, j, upper, floorX, floorY, query.curvature, out double ax, out double ay, out double bx, out double by, out double cx,
                         out double cy);
            if (!(query.alpha > 0))
            {
                Smallest(ref ax, ref ay, ref bx, ref by, ref cx, ref cy, out double jacobian);
            }
            double l0 = upper ? fx + fy - 1 : 1 - fx - fy, l1 = upper ? 1 - fx : fx, l2 = upper ? 1 - fy : fy;
            hx = l0 * ax + l1 * bx + l2 * cx;
            hy = l0 * ay + l1 * by + l2 * cy;
            if (query.alpha > 0)
            {
                double v = Math.Min((double)offset[0], 1 - 1e-12);
                double radius = query.alpha * Math.Sqrt(v / (1 - v)), angle = 2 * Math.PI * (double)offset[1];
                hx += radius * Math.Cos(angle);
                hy += radius * Math.Sin(angle);
            }
        }

        // The slopes of the corners of a triangle of the cell (i, j), in the order of glint.cs, with what the curvature adds at their texels:
        // the cell is at (cellX, cellY) on the plane of the map (the map repeats)
        private void SlopeCorners(int i, int j, bool upper, double cellX, double cellY, in GlintCurvature curvature, out double ax, out double ay,
                                  out double bx, out double by, out double cx, out double cy)
        {
            int i1 = i + 1 == width ? 0 : i + 1, j1 = j + 1 == height ? 0 : j + 1;
            int v00 = j * width + i, v10 = j * width + i1, v01 = j1 * width + i, v11 = j1 * width + i1;
            int a = upper ? v11 : v00, b = upper ? v01 : v10, c = upper ? v10 : v01;
            // (the texels of the corners, from the shaded point)
            double dx = cellX - curvature.ox, dy = cellY - curvature.oy;
            double tax = dx + (upper ? 1 : 0), tay = dy + (upper ? 1 : 0);
            double tbx = dx + (upper ? 0 : 1), tby = dy + (upper ? 1 : 0);
            double tcx = dx + (upper ? 1 : 0), tcy = dy + (upper ? 0 : 1);
            ax = slopeX[a] + curvature.c00 * tax + curvature.c01 * tay;
            ay = slopeY[a] + curvature.c10 * tax + curvature.c11 * tay;
            bx = slopeX[b] + curvature.c00 * tbx + curvature.c01 * tby;
            by = slopeY[b] + curvature.c10 * tbx + curvature.c11 * tby;
            cx = slopeX[c] + curvature.c00 * tcx + curvature.c01 * tcy;
            cy = slopeY[c] + curvature.c10 * tcx + curvature.c11 * tcy;
        }

        // A triangle of slopes of smooth facets that is too small is the equilateral triangle of the smallest Jacobian about its centre
        private static void Smallest(ref double ax, ref double ay, ref double bx, ref double by, ref double cx, ref double cy, out double jacobian)
        {
            jacobian = Math.Abs((bx - ax) * (cy - ay) - (by - ay) * (cx - ax));
            if (jacobian < MinimumSlopeJacobian)
            {
                double radius = Math.Sqrt(2 * MinimumSlopeJacobian / (3 * Math.Sqrt(3.0)));
                double centreX = (ax + bx + cx) / 3, centreY = (ay + by + cy) / 3;
                ax = centreX;
                ay = centreY + radius;
                bx = centreX - radius * 0.8660254037844386;
                by = centreY - radius * 0.5;
                cx = centreX + radius * 0.8660254037844386;
                cy = centreY - radius * 0.5;
                jacobian = MinimumSlopeJacobian;
            }
        }

        // The mean of the GGX distribution of slopes over the triangle of the corners a, b, c (given from the slope asked for)
        public static double MeanOverTriangle(double ax, double ay, double bx, double by, double cx, double cy, double alpha)
        {
            double abx = bx - ax, aby = by - ay, bcx = cx - bx, bcy = cy - by, cax = ax - cx, cay = ay - cy;
            double ab = abx * abx + aby * aby, bc = bcx * bcx + bcy * bcy, ca = cax * cax + cay * cay;
            double longest = Math.Sqrt(Math.Max(ab, Math.Max(bc, ca)));
            // A triangle that is a point for the distribution: the distribution there
            if (longest < 1e-7 * alpha)
            {
                return SlopeSpace.Distribution((ax + bx + cx) / 3, (ay + by + cy) / 3, alpha);
            }
            // A triangle without width (the slopes of a piece of the map that changes along one direction only) has no area to divide by: the
            // corner across its longest side is moved off that side by 1e-7 of the roughness, less than the single precision of the slopes
            double doubled = abx * (cy - ay) - aby * (cx - ax);
            double least = 1e-7 * alpha;
            if (Math.Abs(doubled) < least * longest)
            {
                double sign = doubled < 0 ? -1 : 1;
                if (ab >= bc && ab >= ca)
                {
                    cx += -sign * aby / longest * least;
                    cy += sign * abx / longest * least;
                }
                else if (bc >= ca)
                {
                    ax += -sign * bcy / longest * least;
                    ay += sign * bcx / longest * least;
                }
                else
                {
                    bx += -sign * cay / longest * least;
                    by += sign * cax / longest * least;
                }
                doubled = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            }
            return SlopeSpace.Integral(ax, ay, bx, by, cx, cy, alpha) / (0.5 * Math.Abs(doubled));
        }

        // The square of the distance from the slope asked for (the origin) to the box of three corners
        private static double BoxDistanceSquared(double ax, double ay, double bx, double by, double cx, double cy)
        {
            double minX = Math.Min(ax, Math.Min(bx, cx)), maxX = Math.Max(ax, Math.Max(bx, cx));
            double minY = Math.Min(ay, Math.Min(by, cy)), maxY = Math.Max(ay, Math.Max(by, cy));
            double dx = Math.Max(0, Math.Max(minX, -maxX)), dy = Math.Max(0, Math.Max(minY, -maxY));
            return dx * dx + dy * dy;
        }

        // The integral over the part of a triangle that is in the footprint of the footprint's weight times the GGX distribution of slopes: the
        // triangle of the cell at (cellX, cellY) of the plane of the map, with the slopes a, b, c of its corners given from the slope asked for.
        // `share` is the share of the footprint in the triangle.
        private static double RoughTriangleIntegral(bool upper, double cellX, double cellY, in GlintFootprint footprint, double ax, double ay,
                                                    double bx, double by, double cx, double cy, double alpha, out double share)
        {
            double ox = cellX - footprint.cx, oy = cellY - footprint.cy;
            double s0 = footprint.i00 * ox + footprint.i01 * oy, t0 = footprint.i10 * ox + footprint.i11 * oy;
            Span<double> x = stackalloc double[8], y = stackalloc double[8], x2 = stackalloc double[8], y2 = stackalloc double[8];
            x[0] = upper ? 1 : 0;
            y[0] = upper ? 1 : 0;
            x[1] = upper ? 0 : 1;
            y[1] = upper ? 1 : 0;
            x[2] = upper ? 1 : 0;
            y[2] = upper ? 0 : 1;
            // (all of it inside: half a texel)
            bool whole = true;
            for (int k = 0; k < 3; ++k)
            {
                double s = s0 + footprint.i00 * x[k] + footprint.i01 * y[k], t = t0 + footprint.i10 * x[k] + footprint.i11 * y[k];
                if (!(Math.Abs(s) <= 1 && Math.Abs(t) <= 1))
                {
                    whole = false;
                }
            }
            if (whole)
            {
                share = 0.5 * footprint.density;
                return share * MeanOverTriangle(ax, ay, bx, by, cx, cy, alpha);
            }
            share = 0;
            int count = 3;
            count = Cut(x, y, count, -footprint.i00, -footprint.i01, 1 - s0, x2, y2);
            if (count < 3) return 0;
            count = Cut(x2, y2, count, footprint.i00, footprint.i01, 1 + s0, x, y);
            if (count < 3) return 0;
            count = Cut(x, y, count, -footprint.i10, -footprint.i11, 1 - t0, x2, y2);
            if (count < 3) return 0;
            count = Cut(x2, y2, count, footprint.i10, footprint.i11, 1 + t0, x, y);
            if (count < 3) return 0;
            // The slopes of the corners of the polygon (the slope is linear over the triangle), and its triangles from the first corner
            Span<double> px = stackalloc double[8], py = stackalloc double[8];
            for (int k = 0; k < count; ++k)
            {
                double l0 = upper ? x[k] + y[k] - 1 : 1 - x[k] - y[k], l1 = upper ? 1 - x[k] : x[k], l2 = upper ? 1 - y[k] : y[k];
                px[k] = l0 * ax + l1 * bx + l2 * cx;
                py[k] = l0 * ay + l1 * by + l2 * cy;
            }
            double sum = 0;
            for (int k = 1; k + 1 < count; ++k)
            {
                double area = 0.5 * Math.Abs((x[k] - x[0]) * (y[k + 1] - y[0]) - (x[k + 1] - x[0]) * (y[k] - y[0])) * footprint.density;
                if (area > 0)
                {
                    share += area;
                    sum += area * MeanOverTriangle(px[0], py[0], px[k], py[k], px[k + 1], py[k + 1], alpha);
                }
            }
            return sum;
        }

        // What one triangle adds to the clamped part of EvaluateSlopes
        private double SlopeTriangle(int i, int j, bool upper, double hx, double hy, in GlintSlopeQuery query, double shiftX, double shiftY)
        {
            SlopeCorners(i, j, upper, i + shiftX, j + shiftY, query.curvature, out double ax, out double ay, out double bx, out double by,
                         out double cx, out double cy);
            if (!(query.alpha > 0))
            {
                // A smooth facet: the footprint where the triangle has the slope, over the Jacobian
                Smallest(ref ax, ref ay, ref bx, ref by, ref cx, ref cy, out double jacobian);
                double determinant = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                double l1 = ((hx - ax) * (cy - ay) - (hy - ay) * (cx - ax)) / determinant;
                double l2 = ((bx - ax) * (hy - ay) - (by - ay) * (hx - ax)) / determinant;
                double l0 = 1 - l1 - l2;
                if (!(l0 >= 0 && l1 >= 0 && l2 >= 0))
                {
                    return 0;
                }
                double fx = upper ? l0 + l2 : l1, fy = upper ? l0 + l1 : l2;
                return query.footprint.Kernel(i + fx + shiftX, j + fy + shiftY) / jacobian;
            }
            ax -= hx;
            ay -= hy;
            bx -= hx;
            by -= hy;
            cx -= hx;
            cy -= hy;
            if (BoxDistanceSquared(ax, ay, bx, by, cx, cy) > query.radius * query.radius)
            {
                // (one of the tail)
                return 0;
            }
            return RoughTriangleIntegral(upper, i + shiftX, j + shiftY, query.footprint, ax, ay, bx, by, cx, cy, query.alpha, out double share);
        }

        // The tail of EvaluateSlopes by one triangle of the footprint: taken by its share of the footprint, it adds its integral over that
        // share if its slopes are all further than the clamp radius from the slope asked for (the same test that leaves it out of the
        // clamped part)
        private double Tail(in GlintSlopeQuery query, double hx, double hy)
        {
            GlintFootprint footprint = query.footprint;
            RNG rng = new RNG(pbrt.Hash(pbrt.GetOptions().seed, hx, hy), pbrt.Hash(footprint.cx, footprint.cy, footprint.ax, footprint.by));
            double s = 2 * rng.Uniform<double>() - 1, t = 2 * rng.Uniform<double>() - 1;
            double x = footprint.cx + s * footprint.ax + t * footprint.bx, y = footprint.cy + s * footprint.ay + t * footprint.by;
            double floorX = Math.Floor(x), floorY = Math.Floor(y);
            double fx = x - floorX, fy = y - floorY;
            int i = (int)(floorX - Math.Floor(floorX / width) * width), j = (int)(floorY - Math.Floor(floorY / height) * height);
            bool upper = fx + fy >= 1;
            SlopeCorners(i, j, upper, floorX, floorY, query.curvature, out double ax, out double ay, out double bx, out double by, out double cx,
                         out double cy);
            ax -= hx;
            ay -= hy;
            bx -= hx;
            by -= hy;
            cx -= hx;
            cy -= hy;
            if (BoxDistanceSquared(ax, ay, bx, by, cx, cy) > query.radius * query.radius)
            {
                double integral = RoughTriangleIntegral(upper, floorX, floorY, footprint, ax, ay, bx, by, cx, cy, query.alpha, out double share);
                return share > 0 ? integral / share : 0;
            }
            return 0;
        }

        private double DescendSlopes(int level, int x, int y, int left, int right, int top, int bottom, double hx, double hy, in GlintSlopeQuery query,
                                     double shiftX, double shiftY)
        {
            int firstX = x << level, firstY = y << level;
            int lastX = firstX + (1 << level) - 1, lastY = firstY + (1 << level) - 1;
            if (firstX > right || lastX < left || firstY > bottom || lastY < top)
            {
                return 0;
            }
            int index = 4 * (y * levelWidth[level] + x);
            float[] range = slopeRanges[level];
            // The slopes of the block, with what the curvature can add, from the slope asked for
            double minX = range[index] - query.reachX - hx, maxX = range[index + 2] + query.reachX - hx;
            double minY = range[index + 1] - query.reachY - hy, maxY = range[index + 3] + query.reachY - hy;
            double dx = Math.Max(0, Math.Max(minX, -maxX)), dy = Math.Max(0, Math.Max(minY, -maxY));
            if (!(query.alpha > 0))
            {
                // (with the smallest triangle of a flat piece)
                if (dx > 2e-3 || dy > 2e-3)
                {
                    return 0;
                }
            }
            else if (dx * dx + dy * dy > query.radius * query.radius)
            {
                return 0;
            }
            if (level == 0)
            {
                return SlopeTriangle(x, y, false, hx, hy, query, shiftX, shiftY) + SlopeTriangle(x, y, true, hx, hy, query, shiftX, shiftY);
            }
            double sum = 0;
            int childWidth = levelWidth[level - 1], childHeight = levelHeight[level - 1];
            for (int cy = 0; cy < 2; ++cy)
            {
                for (int cx = 0; cx < 2; ++cx)
                {
                    int childX = 2 * x + cx, childY = 2 * y + cy;
                    if (childX < childWidth && childY < childHeight)
                    {
                        sum += DescendSlopes(level - 1, childX, childY, left, right, top, bottom, hx, hy, query, shiftX, shiftY);
                    }
                }
            }
            return sum;
        }

        // (the lowest level of the hierarchy that has the moments of its blocks: blocks of 8 by 8 texels)
        private const int MomentLevel = 3;

        private readonly object slopeLock = new object();
        private volatile bool slopesReady;
        private float[] slopeX, slopeY;
        private float[][] slopeRanges;
        private int momentFirst;
        private double[][] moments;
    }
}

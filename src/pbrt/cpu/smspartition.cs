// (not in pbrt-v4) cpu/smspartition.cs
//
// Sample space partitioning and per-frame prior distributions for specular manifold sampling: Hong, Duan, Wang, Yuksel, Zeltner and Lin, "Sample Space
// Partitioning and Spatiotemporal Resampling for Specular Manifold Sampling" (SIGGRAPH Asia 2025), sections 3 and 4.
//
// The seed of a walk of specular manifold sampling is a point u of the unit square U = [0, 1)^2: the direction from the shading point x0 into the cone of the
// bounding sphere of the object (specularmanifoldsampling.cs, SampleSeed), as cos(theta) and phi. The paper partitions U into N x N tiles. The trust region of
// a seed u is the 3 x 3 tiles around its tile (periodic), and the Newton solver stops when its vertex leaves it: a walk finds only the solutions near its
// seed. The conditional sample space of a solution u* is the 3 x 3 tiles around its tile, C(u*): the only seeds that can find it. The probability of the path
// is (equations 4 and 5)
//     P'(x*) = P(C(u*)) * (the probability that a seed drawn from p(u) / P(C(u*)) on C(u*) finds u* inside its trust region),
// where P(C(u*)) is the mass of the seed density p on C(u*) (closed form, equation 8), and the second factor is what the Bernoulli trials estimate: the
// trials draw their seeds on C(u*) only (and so are as many fewer as the mass of C(u*) is smaller than 1). Equation 7 is the seed density,
//     p(u) = alpha p_I(u) + (1 - alpha) p_U(u),
// a mix of the uniform density on the tiles I of the prior (the tiles where the solutions of the pixels of the block of the shading point were found, built
// before the frame) and the uniform density on U (the coverage of all solutions: the estimate is unbiased for any prior). The trials draw from the
// conditional density: on the tiles of I inside C(u*) with the probability alpha' of equation 9, on all the tiles of C(u*) otherwise.
//
// What is exact and what is not. The paper clamps the number of Bernoulli trials (128) and says that the clamp is biased; the sampler has the clamp
// "smsmaxtrials" (4096) and counts the truncations ("sms-truncated"); a walk that ends where its trust region ends is a walk that failed, in the main
// sampling and in the trials alike, which is what the equations assume. The partition applies to the walks of one vertex with a seed density (the
// walks of the connections that the sampler makes where no exact solution is known); the chains of two or more vertices have the seeds of the original
// method (their first vertex is a seed in the same space, and they are partitioned too where "smstiles" says, see WalkChain).
//
//   "integer smstiles"   N, the tiles of U on each side (default 1: the original method; the paper uses 16)
//   "float smsprior"     alpha of equation 7 (default 0.8); 0 leaves the seed density uniform

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // The frame of the seeds of an object seen from a point: the map between the unit square and the directions of the cone of its bounding sphere
    public struct SmsSeedFrame
    {
        public bool inside;
        public Vector3f axis, s, t;
        public Float cosMax;
        public Point3f origin;

        public static SmsSeedFrame Create(Point3f origin, Point3f center, Float radius)
        {
            SmsSeedFrame frame = new SmsSeedFrame();
            frame.origin = origin;
            Vector3f toCenter = center - origin;
            Float distance = Length(toCenter);
            frame.inside = distance <= 1.0001f * radius;
            if (!frame.inside)
            {
                Float sin2Max = radius * radius / (distance * distance);
                frame.cosMax = std.sqrt(Math.Max((Float)0, 1 - sin2Max));
                frame.axis = toCenter / distance;
                ManifoldSolver.CoordinateSystem(frame.axis, out frame.s, out frame.t);
            }
            return frame;
        }

        // The direction of the seed u (the same as the sampler draws it)
        public Vector3f Direction(Float u0, Float u1)
        {
            if (inside)
            {
                Float z = 1 - 2 * u0;
                Float r = std.sqrt(Math.Max((Float)0, 1 - z * z));
                Float phi = 2 * Pi * u1;
                return new Vector3f(r * std.cos(phi), r * std.sin(phi), z);
            }
            Float cosTheta = 1 - u0 * (1 - cosMax);
            Float sinTheta = std.sqrt(Math.Max((Float)0, 1 - cosTheta * cosTheta));
            Float angle = 2 * Pi * u1;
            return s * (sinTheta * std.cos(angle)) + t * (sinTheta * std.sin(angle)) + axis * cosTheta;
        }

        // The seed of a direction; false where it is outside the cone (outside the sample space)
        public bool Coordinates(Vector3f d, out Float u0, out Float u1)
        {
            u0 = 0;
            u1 = 0;
            Float phi;
            if (inside)
            {
                u0 = (1 - d.z) / 2;
                phi = std.atan2(d.y, d.x);
            }
            else
            {
                Float cosTheta = Dot(d, axis);
                Float range = 1 - cosMax;
                if (!(range > 0))
                {
                    return false;
                }
                u0 = (1 - cosTheta) / range;
                phi = std.atan2(Dot(d, t), Dot(d, s));
            }
            if (!(u0 >= 0 && u0 <= 1))
            {
                return false;
            }
            if (phi < 0)
            {
                phi += 2 * Pi;
            }
            u1 = phi / (2 * Pi);
            if (u1 >= 1)
            {
                u1 -= 1;
            }
            return true;
        }
    }

    // The trust region of a walk: the tiles around the tile of its seed. The solver ends the walk where a vertex is outside it.
    public sealed class SmsTrustRegion
    {
        public SmsSeedFrame frame;
        public int tiles;
        public int cx, cy;

        public SmsTrustRegion(SmsSeedFrame frame, int tiles, int cx, int cy)
        {
            this.frame = frame;
            this.tiles = tiles;
            this.cx = cx;
            this.cy = cy;
        }

        public static int TileCoordinate(Float u, int tiles)
        {
            return Math.Min(Math.Max((int)(u * tiles), 0), tiles - 1);
        }

        // Whether the tile (x, y) is one of the 3 x 3 around the centre (periodic; with fewer than three tiles all of them)
        public static bool Near(int x, int y, int cx, int cy, int tiles)
        {
            int dx = ((x - cx) % tiles + tiles) % tiles;
            int dy = ((y - cy) % tiles + tiles) % tiles;
            return (dx <= 1 || dx == tiles - 1) && (dy <= 1 || dy == tiles - 1);
        }

        public bool Contains(Point3f p)
        {
            Vector3f d = p - frame.origin;
            Float length = Length(d);
            if (!(length > 0))
            {
                return false;
            }
            if (!frame.Coordinates(d / length, out Float u0, out Float u1))
            {
                return false;
            }
            return Near(TileCoordinate(u0, tiles), TileCoordinate(u1, tiles), cx, cy, tiles);
        }
    }

    // The tiles of a prior: a bit for each of the N x N tiles of a block of pixels, an object and a light
    public sealed class SmsTileSet
    {
        public readonly int tiles;
        readonly ulong[] bits;
        int count;

        public SmsTileSet(int tiles)
        {
            this.tiles = tiles;
            bits = new ulong[(tiles * tiles + 63) / 64];
        }

        public int Count
        {
            get
            {
                return count;
            }
        }

        public bool Has(int x, int y)
        {
            int index = x * tiles + y;
            return (bits[index >> 6] & (1UL << (index & 63))) != 0;
        }

        public void Add(int x, int y)
        {
            int index = x * tiles + y;
            ulong mask = 1UL << (index & 63);
            if ((bits[index >> 6] & mask) == 0)
            {
                bits[index >> 6] |= mask;
                ++count;
            }
        }

        // The tile of the i-th of the set (in the order of the tiles)
        public void Nth(int i, out int x, out int y)
        {
            for (int index = 0; index < tiles * tiles; ++index)
            {
                if ((bits[index >> 6] & (1UL << (index & 63))) != 0)
                {
                    if (i == 0)
                    {
                        x = index / tiles;
                        y = index % tiles;
                        return;
                    }
                    --i;
                }
            }
            x = 0;
            y = 0;
        }
    }

    // The distinct tiles of the 3 x 3 around a tile (the conditional sample space of a solution), as the list of their coordinates
    public static class SmsConditionalSpace
    {
        public static int Tiles(int tiles, int cx, int cy, int[] xs, int[] ys)
        {
            int n = 0;
            int span = Math.Min(3, tiles);
            for (int i = 0; i < span; ++i)
            {
                for (int j = 0; j < span; ++j)
                {
                    // (with two tiles the neighbours on both sides are the same tile: the offsets 0 and 1)
                    int ox = span == 3 ? i - 1 : i;
                    int oy = span == 3 ? j - 1 : j;
                    xs[n] = ((cx + ox) % tiles + tiles) % tiles;
                    ys[n] = ((cy + oy) % tiles + tiles) % tiles;
                    ++n;
                }
            }
            return n;
        }
    }
}

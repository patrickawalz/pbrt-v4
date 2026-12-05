// (not in pbrt-v4) berconnoise.cs
//
// The noise of BerconMaps (Jerry Ylilammi, Apache 2.0, https://github.com/Bercon/BerconMaps), a texture plugin of 3ds Max, as a library
// of functions of a point. The Perlin and simplex noises are Stefan Gustavson's (after Ken Perlin), the cellular noise is Steven
// Worley's, the fractals are Blender's, and what BerconMaps adds is how they are put together:
//
//     Perlin      Perlin noise in 2, 3 and 4 dimensions (the fourth is "phase", a slice through 4D noise, so that a pattern can move)
//     Simplex     simplex noise in 1 to 4 dimensions, which has no axis-aligned artefacts
//     Filtered    each of those with a footprint: the noise fades to its average (0) as the footprint of the pixel grows to the
//                 size of its detail, so a distant noise is a flat colour and not a shimmer of aliased detail
//     Worley      cellular noise: the distances to the nearest 1 to 4 points, by six metrics, with a weight for each of the four
//     Fractals    the sum of octaves of one of those: fractal, turbulence, fBm, fBm of turbulence, hetero terrain, hybrid multifractal
//                 and ridged multifractal, with the number of octaves (a fraction of an octave counts for its part)
//     Wood        the rings of a log, bent by a trunk and a radial wobble, that vary in width, brightness and angle, with
//                 a grain on top of them; the filtered wood takes samples of the footprint of the pixel
//
// What is changed from BerconMaps, which does it in C++ with Max's vectors:
//
//     - the numbers are 32 bit floats as there, but the points are a struct of three (NoisePoint), not Max's Point3
//     - the 32 bit unsigned integers of the Worley hash are 32 bit here too (BerconMaps's "unsigned long" is 64 bit on a Unix and
//       32 bit on Windows, where its hash is as here)
//     - BerconMaps's filtered hetero terrain filters all but the first of its octaves, and its filtered dispatch of that fractal
//       calls the unfiltered one; here every octave of it is filtered
//     - the threshold of the noise (low and high) is a linear ramp between them; Max's own function for it is not in BerconMaps
//
// FastFloor of BerconMaps is exact for all but the integers below 0 (it gives one less than they are); that is kept, for the noise to be
// the same as BerconMaps has it.
//
//     NoisePoint            a point of three floats
//     NoiseParameters       the choices and the numbers of the noise
//     WoodParameters        the numbers of the wood
//     BerconNoiseLibrary    the functions

using System;

namespace pbrt
{
    using static pbrt;

    // NoisePoint Definition
    public struct NoisePoint
    {
        // NoisePoint Public Methods
        public NoisePoint(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static NoisePoint operator +(NoisePoint a, NoisePoint b)
        {
            return new NoisePoint(a.x + b.x, a.y + b.y, a.z + b.z);
        }

        public static NoisePoint operator *(NoisePoint a, float scale)
        {
            return new NoisePoint(a.x * scale, a.y * scale, a.z * scale);
        }

        public float Length()
        {
            return MathF.Sqrt(x * x + y * y + z * z);
        }

        // NoisePoint Public Members
        public float x, y, z;
    }

    // NoiseParameters Definition
    public sealed class NoiseParameters
    {
        // The noise that is summed: Perlin 2D, 3D, 4D, simplex 2D, 3D, 4D or Worley
        public enum NoiseFunction
        {
            Perlin2D,
            Perlin3D,
            Perlin4D,
            Simplex2D,
            Simplex3D,
            Simplex4D,
            Worley
        }

        // The fractal that sums it
        public enum FractalFunction
        {
            None,
            Fractal,
            Turbulence,
            FractionalBrownianMotion,
            FractionalBrownianMotionTurbulence,
            HeteroTerrain,
            HybridMultiFractal,
            RidgedMultiFractal
        }

        // The distance of the cellular noise
        public enum WorleyDistance
        {
            Linear,
            Square,
            Manhattan,
            Chebychev,
            MinkowskiHalf,
            MinkowskiFour
        }

        // NoiseParameters Public Members
        public NoiseFunction noiseFunction = NoiseFunction.Perlin3D;
        public FractalFunction fractalFunction = FractalFunction.None;
        public WorleyDistance worleyDistance = WorleyDistance.Linear;
        public float phase = 0f;
        public float spread = 3f;
        public float worleyWeight1 = 1f, worleyWeight2 = 0f, worleyWeight3 = 0f, worleyWeight4 = 0f;
        public float levels = 3f;
        public float hurst = 0.5f;
        public float lacunarity = 2f;
        public float offset = 0f;
        public float gain = 5f;
        public float low = 0f, high = 1f;
    }

    // WoodParameters Definition
    public sealed class WoodParameters
    {
        // The rings: round (distance from the axis of the log), by noise (Perlin or simplex), or straight (distance from a plane)
        public enum WoodType
        {
            Radial,
            Perlin,
            Simplex,
            Linear
        }

        // WoodParameters Public Members
        public WoodType woodType = WoodType.Radial;
        public float randomSeed = 12.345f;
        public int samples = 4;
        public float lowThreshold = 0.3f;
        public float highThreshold = 1f;
        public float skew = 0.75f;
        public float widthVariation = 0.5f;
        public float gainVariation = 0.75f;
        public float trunkStrength = 1f;
        public float trunkFrequency = 0.04f;
        public float radialStrength = 0.25f;
        public float radialFrequency = 0.1f;
        public float radialZ = 0.01f;
        public float angleStrength = 0.1f;
        public float angleFrequency = 1f;
        public float angleRadius = 15f;
    }

    // BerconNoiseLibrary Definition
    public static partial class BerconNoiseLibrary
    {
        // Perlin Public Methods
        public static float Perlin(float x, float y)
        {
            int xi = FastFloor(x);
            int yi = FastFloor(y);
            float xf0 = x - xi;
            float yf0 = y - yi;
            float xf1 = xf0 - 1f;
            float yf1 = yf0 - 1f;
            xi = xi & 255;
            yi = yi & 255;
            float i = Fade(xf0);
            float j = Fade(yf0);
            int a = permutation[xi] + yi;
            int b = permutation[xi + 1] + yi;
            return Lerp(j, Lerp(i, Gradient(permutation[a], xf0, yf0), Gradient(permutation[b], xf1, yf0)),
                           Lerp(i, Gradient(permutation[a + 1], xf0, yf1), Gradient(permutation[b + 1], xf1, yf1))) * 0.507f;
        }

        public static float Perlin(float x, float y, float z)
        {
            int xi = FastFloor(x);
            int yi = FastFloor(y);
            int zi = FastFloor(z);
            float xf = x - xi;
            float yf = y - yi;
            float zf = z - zi;
            xi = xi & 255;
            yi = yi & 255;
            zi = zi & 255;
            float i = Fade(xf);
            float j = Fade(yf);
            float k = Fade(zf);
            int a = permutation[xi] + yi, aa = permutation[a] + zi, ab = permutation[a + 1] + zi;
            int b = permutation[xi + 1] + yi, ba = permutation[b] + zi, bb = permutation[b + 1] + zi;
            return Lerp(k, Lerp(j, Lerp(i, Gradient(permutation[aa], xf, yf, zf), Gradient(permutation[ba], xf - 1, yf, zf)),
                                   Lerp(i, Gradient(permutation[ab], xf, yf - 1, zf), Gradient(permutation[bb], xf - 1, yf - 1, zf))),
                           Lerp(j, Lerp(i, Gradient(permutation[aa + 1], xf, yf, zf - 1), Gradient(permutation[ba + 1], xf - 1, yf, zf - 1)),
                                   Lerp(i, Gradient(permutation[ab + 1], xf, yf - 1, zf - 1), Gradient(permutation[bb + 1], xf - 1, yf - 1, zf - 1)))) * 0.936f;
        }

        public static float Perlin(float x, float y, float z, float w)
        {
            int xi = FastFloor(x);
            int yi = FastFloor(y);
            int zi = FastFloor(z);
            int wi = FastFloor(w);
            float xf0 = x - xi;
            float yf0 = y - yi;
            float zf0 = z - zi;
            float wf0 = w - wi;
            float xf1 = xf0 - 1f;
            float yf1 = yf0 - 1f;
            float zf1 = zf0 - 1f;
            float wf1 = wf0 - 1f;
            xi = xi & 255;
            yi = yi & 255;
            zi = zi & 255;
            wi = wi & 255;
            float i = Fade(xf0);
            float j = Fade(yf0);
            float k = Fade(zf0);
            float l = Fade(wf0);

            int a = permutation[xi] + yi, aa = permutation[a] + zi, aaa = permutation[aa] + wi, aab = permutation[aa + 1] + wi,
                ab = permutation[a + 1] + zi, aba = permutation[ab] + wi, abb = permutation[ab + 1] + wi;
            int b = permutation[xi + 1] + yi, ba = permutation[b] + zi, baa = permutation[ba] + wi, bab = permutation[ba + 1] + wi,
                bb = permutation[b + 1] + zi, bba = permutation[bb] + wi, bbb = permutation[bb + 1] + wi;

            float l1 = Lerp(i, Gradient(permutation[aaa], xf0, yf0, zf0, wf0), Gradient(permutation[baa], xf1, yf0, zf0, wf0));
            float l2 = Lerp(i, Gradient(permutation[aba], xf0, yf1, zf0, wf0), Gradient(permutation[bba], xf1, yf1, zf0, wf0));
            float l3 = Lerp(i, Gradient(permutation[aab], xf0, yf0, zf1, wf0), Gradient(permutation[bab], xf1, yf0, zf1, wf0));
            float l4 = Lerp(i, Gradient(permutation[abb], xf0, yf1, zf1, wf0), Gradient(permutation[bbb], xf1, yf1, zf1, wf0));
            float l5 = Lerp(i, Gradient(permutation[aaa + 1], xf0, yf0, zf0, wf1), Gradient(permutation[baa + 1], xf1, yf0, zf0, wf1));
            float l6 = Lerp(i, Gradient(permutation[aba + 1], xf0, yf1, zf0, wf1), Gradient(permutation[bba + 1], xf1, yf1, zf0, wf1));
            float l7 = Lerp(i, Gradient(permutation[aab + 1], xf0, yf0, zf1, wf1), Gradient(permutation[bab + 1], xf1, yf0, zf1, wf1));
            float l8 = Lerp(i, Gradient(permutation[abb + 1], xf0, yf1, zf1, wf1), Gradient(permutation[bbb + 1], xf1, yf1, zf1, wf1));

            l1 = Lerp(j, l1, l2);
            l2 = Lerp(j, l3, l4);
            l3 = Lerp(j, l5, l6);
            l4 = Lerp(j, l7, l8);

            l1 = Lerp(k, l1, l2);
            l2 = Lerp(k, l3, l4);

            return Lerp(l, l1, l2) * 0.87f;
        }

        // Simplex Public Methods
        public static float Simplex(float x)
        {
            int i0 = FastFloor(x);
            int i1 = i0 + 1;
            float x0 = x - i0;
            float x1 = x0 - 1f;
            return (1f / 2.53125f) * (SimplexPoint(x0, i0) + SimplexPoint(x1, i1));
        }

        public static float Simplex(float x, float y)
        {
            const float skew = 0.366025403f;
            const float unskew = 0.211324865f;

            float s = (x + y) * skew;
            int i = FastFloor(x + s);
            int j = FastFloor(y + s);

            float t = (float)(i + j) * unskew;
            float x0 = x - (i - t);
            float y0 = y - (j - t);

            int i1, j1;
            if (x0 > y0)
            {
                i1 = 1;
                j1 = 0;
            }
            else
            {
                i1 = 0;
                j1 = 1;
            }

            float x1 = x0 - i1 + unskew, x2 = x0 - 1f + 2f * unskew;
            float y1 = y0 - j1 + unskew, y2 = y0 - 1f + 2f * unskew;

            int ii = i & 0xff;
            int jj = j & 0xff;

            return 40f * (SimplexPoint(x0, y0, ii, jj) + SimplexPoint(x1, y1, ii + i1, jj + j1) + SimplexPoint(x2, y2, ii + 1, jj + 1));
        }

        public static float Simplex(float x, float y, float z)
        {
            const float skew = 0.333333333f;
            const float unskew = 0.166666667f;
            const float unskew2 = 2f * unskew;
            const float unskew3 = 3f * unskew - 1f;

            float s = (x + y + z) * skew;
            int i = FastFloor(x + s);
            int j = FastFloor(y + s);
            int k = FastFloor(z + s);

            float t = (float)(i + j + k) * unskew;
            float x0 = x - (i - t);
            float y0 = y - (j - t);
            float z0 = z - (k - t);

            int i1, j1, k1;
            int i2, j2, k2;
            if (x0 >= y0)
            {
                if (y0 >= z0)
                {
                    i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0;
                }
                else if (x0 >= z0)
                {
                    i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1;
                }
                else
                {
                    i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1;
                }
            }
            else
            {
                if (y0 < z0)
                {
                    i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1;
                }
                else if (x0 < z0)
                {
                    i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1;
                }
                else
                {
                    i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0;
                }
            }

            float x1 = x0 - i1 + unskew, x2 = x0 - i2 + unskew2, x3 = x0 + unskew3;
            float y1 = y0 - j1 + unskew, y2 = y0 - j2 + unskew2, y3 = y0 + unskew3;
            float z1 = z0 - k1 + unskew, z2 = z0 - k2 + unskew2, z3 = z0 + unskew3;

            int ii = i & 0xff;
            int jj = j & 0xff;
            int kk = k & 0xff;

            return 32f * (SimplexPoint(x0, y0, z0, ii, jj, kk) + SimplexPoint(x1, y1, z1, ii + i1, jj + j1, kk + k1) +
                          SimplexPoint(x2, y2, z2, ii + i2, jj + j2, kk + k2) + SimplexPoint(x3, y3, z3, ii + 1, jj + 1, kk + 1));
        }

        public static float Simplex(float x, float y, float z, float w)
        {
            const float skew = 0.309016994f;
            const float unskew = 0.138196601f;
            const float unskew2 = unskew * 2f;
            const float unskew3 = unskew * 3f;
            const float unskew4 = unskew * 4f - 1f;

            float s = (x + y + z + w) * skew;
            int i = FastFloor(x + s);
            int j = FastFloor(y + s);
            int k = FastFloor(z + s);
            int l = FastFloor(w + s);

            float t = (i + j + k + l) * unskew;
            float x0 = x - (i - t);
            float y0 = y - (j - t);
            float z0 = z - (k - t);
            float w0 = w - (l - t);

            int c1 = (x0 > y0) ? 32 : 0;
            int c2 = (x0 > z0) ? 16 : 0;
            int c3 = (y0 > z0) ? 8 : 0;
            int c4 = (x0 > w0) ? 4 : 0;
            int c5 = (y0 > w0) ? 2 : 0;
            int c6 = (z0 > w0) ? 1 : 0;
            int c = (c1 + c2 + c3 + c4 + c5 + c6) * 4;

            int i1 = simplexOrder[c] >= 3 ? 1 : 0, i2 = simplexOrder[c] >= 2 ? 1 : 0, i3 = simplexOrder[c] >= 1 ? 1 : 0;
            int j1 = simplexOrder[c + 1] >= 3 ? 1 : 0, j2 = simplexOrder[c + 1] >= 2 ? 1 : 0, j3 = simplexOrder[c + 1] >= 1 ? 1 : 0;
            int k1 = simplexOrder[c + 2] >= 3 ? 1 : 0, k2 = simplexOrder[c + 2] >= 2 ? 1 : 0, k3 = simplexOrder[c + 2] >= 1 ? 1 : 0;
            int l1 = simplexOrder[c + 3] >= 3 ? 1 : 0, l2 = simplexOrder[c + 3] >= 2 ? 1 : 0, l3 = simplexOrder[c + 3] >= 1 ? 1 : 0;

            float x1 = x0 - i1 + unskew, x2 = x0 - i2 + unskew2, x3 = x0 - i3 + unskew3, x4 = x0 + unskew4;
            float y1 = y0 - j1 + unskew, y2 = y0 - j2 + unskew2, y3 = y0 - j3 + unskew3, y4 = y0 + unskew4;
            float z1 = z0 - k1 + unskew, z2 = z0 - k2 + unskew2, z3 = z0 - k3 + unskew3, z4 = z0 + unskew4;
            float w1 = w0 - l1 + unskew, w2 = w0 - l2 + unskew2, w3 = w0 - l3 + unskew3, w4 = w0 + unskew4;

            int ii = i & 0xff;
            int jj = j & 0xff;
            int kk = k & 0xff;
            int ll = l & 0xff;

            return 27f * (SimplexPoint(x0, y0, z0, w0, ii, jj, kk, ll) + SimplexPoint(x1, y1, z1, w1, ii + i1, jj + j1, kk + k1, ll + l1) +
                          SimplexPoint(x2, y2, z2, w2, ii + i2, jj + j2, kk + k2, ll + l2) +
                          SimplexPoint(x3, y3, z3, w3, ii + i3, jj + j3, kk + k3, ll + l3) +
                          SimplexPoint(x4, y4, z4, w4, ii + 1, jj + 1, kk + 1, ll + 1));
        }

        // Filtered Public Methods: the noise, faded to 0 as the footprint "footprint" grows to the size of its detail
        public static float FilteredPerlin(float x, float y, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Perlin(x, y), 0f);
        }

        public static float FilteredPerlin(float x, float y, float z, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Perlin(x, y, z), 0f);
        }

        public static float FilteredPerlin(float x, float y, float z, float w, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Perlin(x, y, z, w), 0f);
        }

        public static float FilteredSimplex(float x, float y, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Simplex(x, y), 0f);
        }

        public static float FilteredSimplex(float x, float y, float z, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Simplex(x, y, z), 0f);
        }

        public static float FilteredSimplex(float x, float y, float z, float w, float footprint)
        {
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : Lerp(fade, Simplex(x, y, z, w), 0f);
        }

        // Worley Public Methods: the distances to the nearest points (1 to 4 of them) in "distances", nearest first
        public static void Worley(double x, double y, double z, int order, Span<double> distances, NoiseParameters.WorleyDistance function)
        {
            const double densityAdjustment = 0.398150;

            for (int i = 0; i < order; ++i)
            {
                distances[i] = 999999.9;
            }

            double newX = densityAdjustment * x;
            double newY = densityAdjustment * y;
            double newZ = densityAdjustment * z;
            long cellX = FastFloorLong(newX);
            long cellY = FastFloorLong(newY);
            long cellZ = FastFloorLong(newZ);

            WorleyCell(cellX, cellY, cellZ, newX, newY, newZ, order, distances, function);

            double x2 = newX - cellX;
            double y2 = newY - cellY;
            double z2 = newZ - cellZ;
            double mx2 = (1.0 - x2) * (1.0 - x2);
            double my2 = (1.0 - y2) * (1.0 - y2);
            double mz2 = (1.0 - z2) * (1.0 - z2);
            x2 *= x2;
            y2 *= y2;
            z2 *= z2;

            // The cells that touch the one that has the point: faces, then edges, then corners, each if it can have a nearer point
            if (x2 < distances[order - 1]) WorleyCell(cellX - 1, cellY, cellZ, newX, newY, newZ, order, distances, function);
            if (y2 < distances[order - 1]) WorleyCell(cellX, cellY - 1, cellZ, newX, newY, newZ, order, distances, function);
            if (z2 < distances[order - 1]) WorleyCell(cellX, cellY, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (mx2 < distances[order - 1]) WorleyCell(cellX + 1, cellY, cellZ, newX, newY, newZ, order, distances, function);
            if (my2 < distances[order - 1]) WorleyCell(cellX, cellY + 1, cellZ, newX, newY, newZ, order, distances, function);
            if (mz2 < distances[order - 1]) WorleyCell(cellX, cellY, cellZ + 1, newX, newY, newZ, order, distances, function);

            if (x2 + y2 < distances[order - 1]) WorleyCell(cellX - 1, cellY - 1, cellZ, newX, newY, newZ, order, distances, function);
            if (x2 + z2 < distances[order - 1]) WorleyCell(cellX - 1, cellY, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (y2 + z2 < distances[order - 1]) WorleyCell(cellX, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (mx2 + my2 < distances[order - 1]) WorleyCell(cellX + 1, cellY + 1, cellZ, newX, newY, newZ, order, distances, function);
            if (mx2 + mz2 < distances[order - 1]) WorleyCell(cellX + 1, cellY, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (my2 + mz2 < distances[order - 1]) WorleyCell(cellX, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (x2 + my2 < distances[order - 1]) WorleyCell(cellX - 1, cellY + 1, cellZ, newX, newY, newZ, order, distances, function);
            if (x2 + mz2 < distances[order - 1]) WorleyCell(cellX - 1, cellY, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (y2 + mz2 < distances[order - 1]) WorleyCell(cellX, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (mx2 + y2 < distances[order - 1]) WorleyCell(cellX + 1, cellY - 1, cellZ, newX, newY, newZ, order, distances, function);
            if (mx2 + z2 < distances[order - 1]) WorleyCell(cellX + 1, cellY, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (my2 + z2 < distances[order - 1]) WorleyCell(cellX, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, function);

            if (x2 + y2 + z2 < distances[order - 1]) WorleyCell(cellX - 1, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (x2 + y2 + mz2 < distances[order - 1]) WorleyCell(cellX - 1, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (x2 + my2 + z2 < distances[order - 1]) WorleyCell(cellX - 1, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (x2 + my2 + mz2 < distances[order - 1]) WorleyCell(cellX - 1, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (mx2 + y2 + z2 < distances[order - 1]) WorleyCell(cellX + 1, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (mx2 + y2 + mz2 < distances[order - 1]) WorleyCell(cellX + 1, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, function);
            if (mx2 + my2 + z2 < distances[order - 1]) WorleyCell(cellX + 1, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, function);
            if (mx2 + my2 + mz2 < distances[order - 1]) WorleyCell(cellX + 1, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, function);

            for (int i = 0; i < order; ++i)
            {
                distances[i] = Math.Sqrt(distances[i]) * (1.0 / densityAdjustment);
            }
        }

        // Noise Public Methods: one noise of the point, -1 to 1 for Perlin and simplex, and for Worley its weighted distances, spread out to -1 to 1
        public static float Noise(NoisePoint p, NoiseParameters parameters)
        {
            switch (parameters.noiseFunction)
            {
                case NoiseParameters.NoiseFunction.Perlin2D:
                    return Perlin(p.x, p.y);
                case NoiseParameters.NoiseFunction.Perlin3D:
                    return Perlin(p.x, p.y, p.z);
                case NoiseParameters.NoiseFunction.Perlin4D:
                    return Perlin(p.x, p.y, p.z, parameters.phase);
                case NoiseParameters.NoiseFunction.Simplex2D:
                    return Simplex(p.x, p.y);
                case NoiseParameters.NoiseFunction.Simplex3D:
                    return Simplex(p.x, p.y, p.z);
                case NoiseParameters.NoiseFunction.Simplex4D:
                    return Simplex(p.x, p.y, p.z, parameters.phase);
                default:
                    return WorleyNoise(p, parameters);
            }
        }

        // The same, filtered by the footprint (Worley is not)
        public static float Noise(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            switch (parameters.noiseFunction)
            {
                case NoiseParameters.NoiseFunction.Perlin2D:
                    return FilteredPerlin(p.x, p.y, footprint);
                case NoiseParameters.NoiseFunction.Perlin3D:
                    return FilteredPerlin(p.x, p.y, p.z, footprint);
                case NoiseParameters.NoiseFunction.Perlin4D:
                    return FilteredPerlin(p.x, p.y, p.z, parameters.phase, footprint);
                case NoiseParameters.NoiseFunction.Simplex2D:
                    return FilteredSimplex(p.x, p.y, footprint);
                case NoiseParameters.NoiseFunction.Simplex3D:
                    return FilteredSimplex(p.x, p.y, p.z, footprint);
                case NoiseParameters.NoiseFunction.Simplex4D:
                    return FilteredSimplex(p.x, p.y, p.z, parameters.phase, footprint);
                default:
                    return WorleyNoise(p, parameters);
            }
        }

        // Fractal Public Methods: the noise as the fractal of the parameters sums it, to 0 to 1 (clamped), by the threshold
        public static float Limited(NoisePoint p, NoiseParameters parameters)
        {
            return Limit(Fractal(p, parameters), parameters);
        }

        public static float Limited(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            return Limit(Fractal(p, footprint, parameters), parameters);
        }

        public static float Fractal(NoisePoint p, NoiseParameters parameters)
        {
            switch (parameters.fractalFunction)
            {
                case NoiseParameters.FractalFunction.None:
                    return (1f + Noise(p, parameters)) * 0.5f;
                case NoiseParameters.FractalFunction.Fractal:
                    return SumOfOctaves(p, parameters, false);
                case NoiseParameters.FractalFunction.Turbulence:
                    return SumOfOctaves(p, parameters, true);
                case NoiseParameters.FractalFunction.FractionalBrownianMotion:
                    return FractionalBrownianMotion(p, parameters, false);
                case NoiseParameters.FractalFunction.FractionalBrownianMotionTurbulence:
                    return FractionalBrownianMotion(p, parameters, true);
                case NoiseParameters.FractalFunction.HeteroTerrain:
                    return HeteroTerrain(p, parameters);
                case NoiseParameters.FractalFunction.HybridMultiFractal:
                    return HybridMultiFractal(p, parameters);
                default:
                    return RidgedMultiFractal(p, parameters);
            }
        }

        public static float Fractal(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            switch (parameters.fractalFunction)
            {
                case NoiseParameters.FractalFunction.None:
                    return (1f + Noise(p, footprint, parameters)) * 0.5f;
                case NoiseParameters.FractalFunction.Fractal:
                    return SumOfOctaves(p, footprint, parameters, false);
                case NoiseParameters.FractalFunction.Turbulence:
                    return SumOfOctaves(p, footprint, parameters, true);
                case NoiseParameters.FractalFunction.FractionalBrownianMotion:
                    return FractionalBrownianMotion(p, footprint, parameters, false);
                case NoiseParameters.FractalFunction.FractionalBrownianMotionTurbulence:
                    return FractionalBrownianMotion(p, footprint, parameters, true);
                case NoiseParameters.FractalFunction.HeteroTerrain:
                    return HeteroTerrain(p, footprint, parameters);
                case NoiseParameters.FractalFunction.HybridMultiFractal:
                    return HybridMultiFractal(p, footprint, parameters);
                default:
                    return RidgedMultiFractal(p, footprint, parameters);
            }
        }

        // The grain of a wood: the fBm of the point, from 0 to 1, smoothed to an amount of it
        public static float Grain(NoisePoint p, float amount, float frequency)
        {
            p = p * frequency;
            p.z *= 0.05f;
            float grain = (GenericFractionalBrownianMotion(p, 4f, 2f, 0.5f) + 1f) * 0.5f;
            return SmoothRange(grain, 1f - amount, 1f);
        }

        // Wood Public Methods: the rings at a point, 0 to 1. "gradientPoint" is where the grain is taken
        public static float Wood(NoisePoint p, WoodParameters wood, out NoisePoint gradientPoint)
        {
            // The radial wobble of the rings
            p.x += Simplex(p.x * wood.radialFrequency, p.y * wood.radialFrequency, p.z * wood.radialZ, wood.randomSeed - 1.125f) * wood.radialStrength;
            p.y += Simplex(p.x * wood.radialFrequency, p.y * wood.radialFrequency, p.z * wood.radialZ, wood.randomSeed + 1.125f) * wood.radialStrength;
            gradientPoint = p;

            // The trunk, which leans one way and the next along its length
            float angle = Simplex(p.z * wood.trunkFrequency, wood.randomSeed + 3f) * MathF.PI;
            p = p + new NoisePoint(MathF.Cos(angle), MathF.Sin(angle), 0f) * (Simplex(p.z * wood.trunkFrequency, wood.randomSeed - 5.5f) * wood.trunkStrength);
            gradientPoint = gradientPoint * 0.5f + p * 0.5f;

            float distance = RingDistance(ref p, wood);
            distance += Simplex(distance + wood.randomSeed * 2f) * wood.widthVariation;

            // The rings that vary by the angle
            float clamped = distance;
            if (clamped > wood.angleRadius)
            {
                clamped = wood.angleRadius;
            }
            distance += SmoothStep(clamped / wood.angleRadius) *
                        Perlin(p.x * wood.angleFrequency, p.y * wood.angleFrequency, p.z * wood.angleFrequency * 0.5f, wood.randomSeed + 10.6f) *
                        wood.angleStrength;

            return RingProfile(distance, wood);
        }

        // The same, with the footprint of a pixel (two vectors of the point) and "samples" squared samples of it in the rings
        public static float Wood(NoisePoint p, NoisePoint dpdx, NoisePoint dpdy, WoodParameters wood, out NoisePoint gradientPoint)
        {
            float filter = Math.Max(dpdx.Length(), dpdy.Length());

            p.x += FilteredSimplex(p.x * wood.radialFrequency, p.y * wood.radialFrequency, p.z * wood.radialZ, wood.randomSeed - 1.125f,
                                   filter * wood.radialFrequency) * wood.radialStrength;
            p.y += FilteredSimplex(p.x * wood.radialFrequency, p.y * wood.radialFrequency, p.z * wood.radialZ, wood.randomSeed + 1.125f,
                                   filter * wood.radialFrequency) * wood.radialStrength;
            gradientPoint = p;

            float angle = FilteredSimplex(p.z * wood.trunkFrequency, wood.randomSeed + 3f, filter * wood.trunkFrequency) * MathF.PI;
            p = p + new NoisePoint(MathF.Cos(angle), MathF.Sin(angle), 0f) *
                    (FilteredSimplex(p.z * wood.trunkFrequency, wood.randomSeed - 5.5f, filter * wood.trunkFrequency) * wood.trunkStrength);
            gradientPoint = gradientPoint * 0.5f + p * 0.5f;

            // The angular noise does not change in the footprint, so it is taken once
            float angularNoise = FilteredPerlin(p.x * wood.angleFrequency, p.y * wood.angleFrequency, p.z * wood.angleFrequency * 0.5f,
                                                wood.randomSeed + 10.6f, filter * wood.angleFrequency);

            float samplesPerSide = wood.samples;
            float total = 0f;
            NoisePoint corner = p + dpdx * -0.5f + dpdy * -0.5f;
            for (int i = 0; i < wood.samples; ++i)
            {
                for (int j = 0; j < wood.samples; ++j)
                {
                    NoisePoint sample = corner + dpdx * ((i + 0.5f) / samplesPerSide) + dpdy * ((j + 0.5f) / samplesPerSide);
                    float distance = RingDistance(ref sample, wood);
                    distance += Simplex(distance + wood.randomSeed * 2f) * wood.widthVariation;

                    float clamped = distance;
                    if (clamped > wood.angleRadius)
                    {
                        clamped = wood.angleRadius;
                    }
                    distance += SmoothStep(clamped / wood.angleRadius) * angularNoise * wood.angleStrength;

                    total += RingProfile(distance, wood);
                }
            }
            return total / (wood.samples * wood.samples);
        }

        // The smoothstep of a number clamped from "low" to "high"
        public static float SmoothRange(float value, float low, float high)
        {
            value = (value - low) / (high - low);
            if (value < 0f)
            {
                return 0f;
            }
            if (value > 1f)
            {
                return 1f;
            }
            return value * value * (3f - 2f * value);
        }

        public static float SmoothStep(float value)
        {
            return value * value * (3f - 2f * value);
        }

        // FastFloor of BerconMaps: the integer below, except that a whole number below 0 gives one less
        public static int FastFloor(float value)
        {
            return value < 0f ? (int)value - 1 : (int)value;
        }

        // BerconNoiseLibrary Private Methods
        private static long FastFloorLong(double value)
        {
            return value < 0.0 ? (long)value - 1 : (long)value;
        }

        private static float Lerp(float t, float a, float b)
        {
            return a + t * (b - a);
        }

        private static float Fade(float t)
        {
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static float FilterFade(float footprint)
        {
            return SmoothRange(footprint / 1.2f, 1.2f, 2.2f);
        }

        private static float Gradient(int hash, float x, float y)
        {
            int h = hash & 7;
            float i = h < 4 ? x : y;
            float j = h < 4 ? y : x;
            return ((h & 1) != 0 ? -i : i) + ((h & 2) != 0 ? -2f * j : 2f * j);
        }

        private static float Gradient(int hash, float x, float y, float z)
        {
            int h = hash & 15;
            float i = h < 8 ? x : y;
            float j = h < 4 ? y : (h == 12 || h == 14) ? x : z;
            return ((h & 1) != 0 ? -i : i) + ((h & 2) != 0 ? -j : j);
        }

        private static float Gradient(int hash, float x, float y, float z, float w)
        {
            int h = hash & 31;
            float i = h < 24 ? x : y;
            float j = h < 16 ? y : z;
            float k = h < 8 ? z : w;
            return ((h & 1) != 0 ? -i : i) + ((h & 2) != 0 ? -j : j) + ((h & 4) != 0 ? -k : k);
        }

        private static float Gradient(int hash, float x)
        {
            int h = hash & 15;
            float gradient = 1f + (h & 7);
            if ((h & 8) != 0)
            {
                gradient = -gradient;
            }
            return gradient * x;
        }

        private static float SimplexPoint(float x, int i)
        {
            float t = 1f - x * x;
            t *= t;
            return t * t * Gradient(permutation[i & 255], x);
        }

        private static float SimplexPoint(float x, float y, int i, int j)
        {
            float t = 0.5f - x * x - y * y;
            if (t < 0f)
            {
                return 0f;
            }
            t *= t;
            return t * t * Gradient(permutation[i + permutation[j]], x, y);
        }

        private static float SimplexPoint(float x, float y, float z, int i, int j, int k)
        {
            float t = 0.6f - x * x - y * y - z * z;
            if (t < 0f)
            {
                return 0f;
            }
            t *= t;
            return t * t * Gradient(permutation[i + permutation[j + permutation[k]]], x, y, z);
        }

        private static float SimplexPoint(float x, float y, float z, float w, int i, int j, int k, int l)
        {
            float t = 0.6f - x * x - y * y - z * z - w * w;
            if (t < 0f)
            {
                return 0f;
            }
            t *= t;
            return t * t * Gradient(permutation[i + permutation[j + permutation[k + permutation[l]]]], x, y, z, w);
        }

        // One cell of the Worley noise: its points (the count is from a table by the hash of the cell) and the distances to them
        private static void WorleyCell(long cellX, long cellY, long cellZ, double x, double y, double z, int order, Span<double> distances,
                                       NoiseParameters.WorleyDistance function)
        {
            unchecked
            {
                uint seed = 702395077u * (uint)cellX + 915488749u * (uint)cellY + 2120969693u * (uint)cellZ;
                int count = poissonCount[seed >> 24];
                seed = 1402024253u * seed + 586950981u;

                for (int pointIndex = 0; pointIndex < count; ++pointIndex)
                {
                    seed = 1402024253u * seed + 586950981u;

                    double fractionX = (seed + 0.5) * (1.0 / 4294967296.0);
                    seed = 1402024253u * seed + 586950981u;
                    double fractionY = (seed + 0.5) * (1.0 / 4294967296.0);
                    seed = 1402024253u * seed + 586950981u;
                    double fractionZ = (seed + 0.5) * (1.0 / 4294967296.0);
                    seed = 1402024253u * seed + 586950981u;

                    double dx = cellX + fractionX - x;
                    double dy = cellY + fractionY - y;
                    double dz = cellZ + fractionZ - z;

                    double distance;
                    switch (function)
                    {
                        case NoiseParameters.WorleyDistance.Linear:
                            distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            break;
                        case NoiseParameters.WorleyDistance.Square:
                            distance = dx * dx + dy * dy + dz * dz;
                            break;
                        case NoiseParameters.WorleyDistance.Manhattan:
                            distance = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
                            break;
                        case NoiseParameters.WorleyDistance.Chebychev:
                            distance = Math.Max(Math.Abs(dz), Math.Max(Math.Abs(dx), Math.Abs(dy)));
                            break;
                        case NoiseParameters.WorleyDistance.MinkowskiHalf:
                            distance = Math.Sqrt(Math.Abs(dx)) + Math.Sqrt(Math.Abs(dy)) + Math.Sqrt(Math.Abs(dz));
                            distance *= distance;
                            break;
                        default:
                            {
                                double x4 = dx * dx;
                                double y4 = dy * dy;
                                double z4 = dz * dz;
                                distance = Math.Sqrt(Math.Sqrt(x4 * x4 + y4 * y4 + z4 * z4));
                                break;
                            }
                    }

                    if (distance < distances[order - 1])
                    {
                        int index = order;
                        while (index > 0 && distance < distances[index - 1])
                        {
                            --index;
                        }
                        for (int i = order - 2; i >= index; --i)
                        {
                            distances[i + 1] = distances[i];
                        }
                        distances[index] = distance;
                    }
                }
            }
        }

        private static float WorleyNoise(NoisePoint p, NoiseParameters parameters)
        {
            int order = 1;
            if (parameters.worleyWeight4 > 0.0001f || parameters.worleyWeight4 < -0.0001f)
            {
                order = 4;
            }
            else if (parameters.worleyWeight3 > 0.0001f || parameters.worleyWeight3 < -0.0001f)
            {
                order = 3;
            }
            else if (parameters.worleyWeight2 > 0.0001f || parameters.worleyWeight2 < -0.0001f)
            {
                order = 2;
            }

            Span<double> distances = stackalloc double[4];
            Worley(p.x, p.y, p.z, order, distances, parameters.worleyDistance);

            float value;
            switch (order)
            {
                case 1:
                    value = (float)distances[0] * parameters.worleyWeight1;
                    break;
                case 2:
                    value = (float)distances[0] * parameters.worleyWeight1 + (float)distances[1] * parameters.worleyWeight2;
                    break;
                case 3:
                    value = (float)distances[0] * parameters.worleyWeight1 + (float)distances[1] * parameters.worleyWeight2 +
                            (float)distances[2] * parameters.worleyWeight3;
                    break;
                default:
                    value = (float)distances[0] * parameters.worleyWeight1 + (float)distances[1] * parameters.worleyWeight2 +
                            (float)distances[2] * parameters.worleyWeight3 + (float)distances[3] * parameters.worleyWeight4;
                    break;
            }
            return value / parameters.spread * 2f - 1f;
        }

        private static float Limit(float value, NoiseParameters parameters)
        {
            if (parameters.low < parameters.high)
            {
                value = Math.Clamp((value - parameters.low) / (parameters.high - parameters.low), 0f, 1f);
            }
            return Math.Clamp(value, 0f, 1f);
        }

        // The fractal that doubles the frequency and halves the amplitude: with "absolute" it is the turbulence, the sum of |noise|
        private static float SumOfOctaves(NoisePoint p, NoiseParameters parameters, bool absolute)
        {
            float sum = 0f;
            float frequency = 1f;
            float remaining;
            for (remaining = parameters.levels; remaining >= 1f; remaining -= 1f)
            {
                float n = Noise(p * frequency, parameters);
                sum += (absolute ? MathF.Abs(n) : n) / frequency;
                frequency *= 2f;
            }
            if (remaining > 0f)
            {
                float n = Noise(p * frequency, parameters);
                sum += remaining * (absolute ? MathF.Abs(n) : n) / frequency;
            }
            return absolute ? sum : 0.5f * (sum + 1f);
        }

        private static float SumOfOctaves(NoisePoint p, float footprint, NoiseParameters parameters, bool absolute)
        {
            float sum = 0f;
            float frequency = 1f;
            float remaining;
            for (remaining = parameters.levels; remaining >= 1f; remaining -= 1f)
            {
                float n = Noise(p * frequency, footprint * frequency, parameters);
                sum += (absolute ? MathF.Abs(n) : n) / frequency;
                frequency *= 2f;
            }
            if (remaining > 0f)
            {
                float n = Noise(p * frequency, footprint * frequency, parameters);
                sum += remaining * (absolute ? MathF.Abs(n) : n) / frequency;
            }
            return absolute ? sum : 0.5f * (sum + 1f);
        }

        private static float FractionalBrownianMotion(NoisePoint p, NoiseParameters parameters, bool absolute)
        {
            float sum = 0f;
            float power = 1f;
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                float n = Noise(p, parameters);
                sum += (absolute ? MathF.Abs(n) : n) * power;
                power *= powerStep;
                p = p * parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                float n = Noise(p, parameters);
                sum += remainder * (absolute ? MathF.Abs(n) : n) * power;
            }
            return absolute ? sum : (sum + 1f) * 0.5f;
        }

        private static float FractionalBrownianMotion(NoisePoint p, float footprint, NoiseParameters parameters, bool absolute)
        {
            float sum = 0f;
            float power = 1f;
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                float n = Noise(p, footprint, parameters);
                sum += (absolute ? MathF.Abs(n) : n) * power;
                power *= powerStep;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                float n = Noise(p, footprint, parameters);
                sum += remainder * (absolute ? MathF.Abs(n) : n) * power;
            }
            return absolute ? sum : (sum + 1f) * 0.5f;
        }

        private static float HeteroTerrain(NoisePoint p, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = Noise(p, parameters) + parameters.offset;
            p = p * parameters.lacunarity;
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                sum += (Noise(p, parameters) + parameters.offset) * power * sum;
                power *= powerStep;
                p = p * parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sum += remainder * (Noise(p, parameters) + parameters.offset) * power * sum;
            }
            return (sum + 1f) * 0.5f;
        }

        private static float HeteroTerrain(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = Noise(p, footprint, parameters) + parameters.offset;
            p = p * parameters.lacunarity;
            footprint *= parameters.lacunarity;
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                sum += (Noise(p, footprint, parameters) + parameters.offset) * power * sum;
                power *= powerStep;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sum += remainder * (Noise(p, footprint, parameters) + parameters.offset) * power * sum;
            }
            return (sum + 1f) * 0.5f;
        }

        private static float HybridMultiFractal(NoisePoint p, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = Noise(p, parameters) + parameters.offset;
            float weight = parameters.gain * sum;
            p = p * parameters.lacunarity;
            for (int i = 1; weight > 0.001f && i < (int)parameters.levels; ++i)
            {
                if (weight > 1f)
                {
                    weight = 1f;
                }
                float signal = (Noise(p, parameters) + parameters.offset) * power;
                power *= powerStep;
                sum += weight * signal;
                weight *= parameters.gain * signal;
                p = p * parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sum += remainder * (Noise(p, parameters) + parameters.offset) * power;
            }
            return (sum + 1f) * 0.5f;
        }

        private static float HybridMultiFractal(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = Noise(p, footprint, parameters) + parameters.offset;
            float weight = parameters.gain * sum;
            p = p * parameters.lacunarity;
            footprint *= parameters.lacunarity;
            for (int i = 1; weight > 0.001f && i < (int)parameters.levels; ++i)
            {
                if (weight > 1f)
                {
                    weight = 1f;
                }
                float signal = (Noise(p, footprint, parameters) + parameters.offset) * power;
                power *= powerStep;
                sum += weight * signal;
                weight *= parameters.gain * signal;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sum += remainder * (Noise(p, footprint, parameters) + parameters.offset) * power;
            }
            return (sum + 1f) * 0.5f;
        }

        private static float RidgedMultiFractal(NoisePoint p, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float signal = parameters.offset - MathF.Abs(Noise(p, parameters));
            signal *= signal;
            float sum = signal;
            for (int i = 1; i < (int)parameters.levels; ++i)
            {
                p = p * parameters.lacunarity;
                float weight = Math.Clamp(signal * parameters.gain, 0f, 1f);
                signal = parameters.offset - MathF.Abs(Noise(p, parameters));
                signal *= signal;
                signal *= weight;
                sum += signal * power;
                power *= powerStep;
            }
            return sum;
        }

        private static float RidgedMultiFractal(NoisePoint p, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float signal = parameters.offset - MathF.Abs(Noise(p, footprint, parameters));
            signal *= signal;
            float sum = signal;
            for (int i = 1; i < (int)parameters.levels; ++i)
            {
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
                float weight = Math.Clamp(signal * parameters.gain, 0f, 1f);
                signal = parameters.offset - MathF.Abs(Noise(p, footprint, parameters));
                signal *= signal;
                signal *= weight;
                sum += signal * power;
                power *= powerStep;
            }
            return sum;
        }

        // The fBm of Perlin noise, for the grain
        private static float GenericFractionalBrownianMotion(NoisePoint p, float levels, float lacunarity, float hurst)
        {
            float sum = 0f;
            float power = 1f;
            float powerStep = MathF.Pow(lacunarity, -hurst);
            for (int i = 0; i < (int)levels; ++i)
            {
                sum += Perlin(p.x, p.y, p.z) * power;
                power *= powerStep;
                p = p * lacunarity;
            }
            float remainder = levels - FastFloor(levels);
            if (remainder != 0f)
            {
                sum += remainder * Perlin(p.x, p.y, p.z) * power;
            }
            return (sum + 1f) * 0.5f;
        }

        // The distance that the rings are rings of; the rings of a noise scale the point down, and what comes after is of the scaled point
        private static float RingDistance(ref NoisePoint p, WoodParameters wood)
        {
            switch (wood.woodType)
            {
                case WoodParameters.WoodType.Radial:
                    return MathF.Sqrt(p.x * p.x + p.y * p.y);
                case WoodParameters.WoodType.Perlin:
                    p = p * 0.05f;
                    return (Perlin(p.x, p.y, p.z, wood.randomSeed - 7.1f) + 1f) / 0.5f * 15f;
                case WoodParameters.WoodType.Simplex:
                    p = p * 0.05f;
                    return (Simplex(p.x, p.y, p.z, wood.randomSeed + 3.15f) + 1f) / 0.5f * 15f;
                default:
                    return p.x < 0f ? -p.x : p.x;
            }
        }

        // One ring from its distance: the fraction of the ring, skewed, mirrored, smoothed to the thresholds, and a gain for each ring
        private static float RingProfile(float distance, WoodParameters wood)
        {
            float whole = (float)(int)distance;
            distance -= whole;

            if (distance < wood.skew)
            {
                distance *= 0.5f / wood.skew;
            }
            else
            {
                distance = distance * 0.5f / (1f - wood.skew) - wood.skew * (0.5f / (1f - wood.skew)) + 0.5f;
            }

            distance *= 2f;
            if (distance > 1f)
            {
                distance = 2f - distance;
            }
            distance = SmoothRange(distance, wood.lowThreshold, wood.highThreshold);

            float gain = (Simplex((whole + wood.randomSeed) * 314.134f) + 1f) * 0.5f;
            return distance * ((1f - wood.gainVariation) + gain * wood.gainVariation);
        }

        // BerconNoiseLibrary Private Data: the table of Ken Perlin, twice over so that sums of it never wrap
        private static readonly byte[] permutation = BuildPermutation();

        private static byte[] BuildPermutation()
        {
            byte[] single = new byte[256]
            {
            151, 160, 137, 91, 90, 15, 131, 13, 201, 95, 96, 53, 194, 233, 7, 225,
            140, 36, 103, 30, 69, 142, 8, 99, 37, 240, 21, 10, 23, 190, 6, 148,
            247, 120, 234, 75, 0, 26, 197, 62, 94, 252, 219, 203, 117, 35, 11, 32,
            57, 177, 33, 88, 237, 149, 56, 87, 174, 20, 125, 136, 171, 168, 68, 175,
            74, 165, 71, 134, 139, 48, 27, 166, 77, 146, 158, 231, 83, 111, 229, 122,
            60, 211, 133, 230, 220, 105, 92, 41, 55, 46, 245, 40, 244, 102, 143, 54,
            65, 25, 63, 161, 1, 216, 80, 73, 209, 76, 132, 187, 208, 89, 18, 169,
            200, 196, 135, 130, 116, 188, 159, 86, 164, 100, 109, 198, 173, 186, 3, 64,
            52, 217, 226, 250, 124, 123, 5, 202, 38, 147, 118, 126, 255, 82, 85, 212,
            207, 206, 59, 227, 47, 16, 58, 17, 182, 189, 28, 42, 223, 183, 170, 213,
            119, 248, 152, 2, 44, 154, 163, 70, 221, 153, 101, 155, 167, 43, 172, 9,
            129, 22, 39, 253, 19, 98, 108, 110, 79, 113, 224, 232, 178, 185, 112, 104,
            218, 246, 97, 228, 251, 34, 242, 193, 238, 210, 144, 12, 191, 179, 162, 241,
            81, 51, 145, 235, 249, 14, 239, 107, 49, 192, 214, 31, 181, 199, 106, 157,
            184, 84, 204, 176, 115, 121, 50, 45, 127, 4, 150, 254, 138, 236, 205, 93,
            222, 114, 67, 29, 24, 72, 243, 141, 128, 195, 78, 66, 215, 61, 156, 180
            };
            byte[] doubled = new byte[512];
            for (int i = 0; i < 512; ++i)
            {
                doubled[i] = single[i & 255];
            }
            return doubled;
        }

        // Which of the four corners of the 4D simplex come in which order, by the order of the four coordinates, 4 numbers for each of 64
        private static readonly byte[] simplexOrder = new byte[256]
        {
            0, 1, 2, 3, 0, 1, 3, 2, 0, 0, 0, 0, 0, 2, 3, 1,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 0,
            0, 2, 1, 3, 0, 0, 0, 0, 0, 3, 1, 2, 0, 3, 2, 1,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 3, 2, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            1, 2, 0, 3, 0, 0, 0, 0, 1, 3, 0, 2, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 2, 3, 0, 1, 2, 3, 1, 0,
            1, 0, 2, 3, 1, 0, 3, 2, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 2, 0, 3, 1, 0, 0, 0, 0, 2, 1, 3, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            2, 0, 1, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            3, 0, 1, 2, 3, 0, 2, 1, 0, 0, 0, 0, 3, 1, 2, 0,
            2, 1, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            3, 1, 0, 2, 0, 0, 0, 0, 3, 2, 0, 1, 3, 2, 1, 0
        };

        // How many points a cell of the cellular noise has, by the top 8 bits of its hash
        private static readonly byte[] poissonCount = new byte[256]
        {
            4, 3, 1, 1, 1, 2, 4, 2, 2, 2, 5, 1, 0, 2, 1, 2, 2, 0, 4, 3, 2, 1, 2, 1, 3, 2, 2, 4, 2, 2, 5, 1,
            2, 3, 2, 2, 2, 2, 2, 3, 2, 4, 2, 5, 3, 2, 2, 2, 5, 3, 3, 5, 2, 1, 3, 3, 4, 4, 2, 3, 0, 4, 2, 2,
            2, 1, 3, 2, 2, 2, 3, 3, 3, 1, 2, 0, 2, 1, 1, 2, 2, 2, 2, 5, 3, 2, 3, 2, 3, 2, 2, 1, 0, 2, 1, 1,
            2, 1, 2, 2, 1, 3, 4, 2, 2, 2, 5, 4, 2, 4, 2, 2, 5, 4, 3, 2, 2, 5, 4, 3, 3, 3, 5, 2, 2, 2, 2, 2,
            3, 1, 1, 4, 2, 1, 3, 3, 4, 3, 2, 4, 3, 3, 3, 4, 5, 1, 4, 2, 4, 3, 1, 2, 3, 5, 3, 2, 1, 3, 1, 3,
            3, 3, 2, 3, 1, 5, 5, 4, 2, 2, 4, 1, 3, 4, 1, 5, 3, 3, 5, 3, 4, 3, 2, 2, 1, 1, 1, 1, 1, 2, 4, 5,
            4, 5, 4, 2, 1, 5, 1, 1, 2, 3, 3, 3, 2, 5, 2, 3, 3, 2, 0, 2, 1, 1, 4, 2, 1, 3, 2, 1, 2, 2, 3, 2,
            5, 5, 3, 4, 5, 5, 2, 4, 4, 5, 3, 2, 2, 2, 1, 4, 2, 3, 3, 4, 2, 5, 4, 2, 4, 2, 2, 2, 4, 5, 3, 2
        };
    }
}

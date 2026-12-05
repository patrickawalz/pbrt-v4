// (not in pbrt-v4) berconnoise_derivative.cs
//
// The derivative of the noise of berconnoise.cs by the point, each one a function of its own that returns the gradient (the
// derivative by x, y and z) and not the value, as the sdnoise of Stefan Gustavson is written for simplex noise:
//
//     Perlin noise     the corner terms blend by the fade curve, and the blend of the corners has the derivative of the fade times
//                      the difference of what it blends, besides the blend of their derivatives (the gradient vector of a corner)
//     simplex noise    each corner is t^4 (g . d) with t = r^2 - |d|^2, which has t^4 g - 8 t^3 (g . d) d for its derivative
//     cellular noise   the slope of the distance to the nearest points, by the metric
//     the fractals     the chain rule of each sum, which for the ones that weigh by a value (hetero terrain, hybrid and ridged
//                      multifractals, the turbulences by the sign of the noise) takes the value of the noise where it is a weight
//
// The footprint of a filtered noise is the size of a pixel and does not move with the point: the fade of the filter scales the
// derivative. The 4D noises take their fourth coordinate, "phase", as a constant. Where a value has a kink (|n| at 0, a clamp, the
// cell walls of the cellular noise) the derivative is the one of the side the point is on, and 0 at a kink of |n| itself.
//
//     LimitedDerivative    the derivative of Limited(), the fractal clamped to 0 to 1
//     FractalDerivative    the derivative of Fractal()
//     NoiseDerivative      the derivative of Noise()

using System;

namespace pbrt
{
    // BerconNoiseLibrary Definition
    public static partial class BerconNoiseLibrary
    {
        // Fractal Public Methods
        public static NoisePoint LimitedDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            // The clamp has no slope where it clamps, which takes the value of the fractal
            float value = filtered ? Fractal(p, footprint, parameters) : Fractal(p, parameters);
            float slope = 1f;
            if (parameters.low < parameters.high)
            {
                float scaled = (value - parameters.low) / (parameters.high - parameters.low);
                if (scaled <= 0f || scaled >= 1f)
                {
                    return default;
                }
                slope = 1f / (parameters.high - parameters.low);
            }
            else if (value <= 0f || value >= 1f)
            {
                return default;
            }
            return FractalDerivative(p, filtered, footprint, parameters) * slope;
        }

        public static NoisePoint FractalDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            switch (parameters.fractalFunction)
            {
                case NoiseParameters.FractalFunction.None:
                    return NoiseDerivative(p, filtered, footprint, parameters) * 0.5f;
                case NoiseParameters.FractalFunction.Fractal:
                    return SumOfOctavesDerivative(p, filtered, footprint, parameters, false);
                case NoiseParameters.FractalFunction.Turbulence:
                    return SumOfOctavesDerivative(p, filtered, footprint, parameters, true);
                case NoiseParameters.FractalFunction.FractionalBrownianMotion:
                    return FractionalBrownianMotionDerivative(p, filtered, footprint, parameters, false);
                case NoiseParameters.FractalFunction.FractionalBrownianMotionTurbulence:
                    return FractionalBrownianMotionDerivative(p, filtered, footprint, parameters, true);
                case NoiseParameters.FractalFunction.HeteroTerrain:
                    return HeteroTerrainDerivative(p, filtered, footprint, parameters);
                case NoiseParameters.FractalFunction.HybridMultiFractal:
                    return HybridMultiFractalDerivative(p, filtered, footprint, parameters);
                default:
                    return RidgedMultiFractalDerivative(p, filtered, footprint, parameters);
            }
        }

        // Noise Public Methods
        public static NoisePoint NoiseDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            float scale = 1f;
            if (filtered && parameters.noiseFunction != NoiseParameters.NoiseFunction.Worley)
            {
                float fade = FilterFade(footprint);
                if (fade >= 0.9999f)
                {
                    return default;
                }
                scale = 1f - fade;
            }
            switch (parameters.noiseFunction)
            {
                case NoiseParameters.NoiseFunction.Perlin2D:
                    return PerlinDerivative(p.x, p.y) * scale;
                case NoiseParameters.NoiseFunction.Perlin3D:
                    return PerlinDerivative(p.x, p.y, p.z) * scale;
                case NoiseParameters.NoiseFunction.Perlin4D:
                    return PerlinDerivative(p.x, p.y, p.z, parameters.phase) * scale;
                case NoiseParameters.NoiseFunction.Simplex2D:
                    return SimplexDerivative(p.x, p.y) * scale;
                case NoiseParameters.NoiseFunction.Simplex3D:
                    return SimplexDerivative(p.x, p.y, p.z) * scale;
                case NoiseParameters.NoiseFunction.Simplex4D:
                    return SimplexDerivative(p.x, p.y, p.z, parameters.phase) * scale;
                default:
                    return WorleyNoiseDerivative(p, parameters);
            }
        }

        // Perlin Public Methods
        public static NoisePoint PerlinDerivative(float x, float y)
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

            NoiseTerm bottom = Blend(i, FadeDerivative(xf0), NoiseAxis.X, GradientTerm(permutation[a], xf0, yf0), GradientTerm(permutation[b], xf1, yf0));
            NoiseTerm top = Blend(i, FadeDerivative(xf0), NoiseAxis.X, GradientTerm(permutation[a + 1], xf0, yf1), GradientTerm(permutation[b + 1], xf1, yf1));
            NoiseTerm result = Blend(j, FadeDerivative(yf0), NoiseAxis.Y, bottom, top);
            return new NoisePoint(result.dx * 0.507f, result.dy * 0.507f, 0f);
        }

        public static NoisePoint PerlinDerivative(float x, float y, float z)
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
            float fadeX = FadeDerivative(xf);

            NoiseTerm lowLow = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aa], xf, yf, zf), GradientTerm(permutation[ba], xf - 1f, yf, zf));
            NoiseTerm lowHigh = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[ab], xf, yf - 1f, zf), GradientTerm(permutation[bb], xf - 1f, yf - 1f, zf));
            NoiseTerm highLow = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aa + 1], xf, yf, zf - 1f), GradientTerm(permutation[ba + 1], xf - 1f, yf, zf - 1f));
            NoiseTerm highHigh = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[ab + 1], xf, yf - 1f, zf - 1f), GradientTerm(permutation[bb + 1], xf - 1f, yf - 1f, zf - 1f));
            NoiseTerm low = Blend(j, FadeDerivative(yf), NoiseAxis.Y, lowLow, lowHigh);
            NoiseTerm high = Blend(j, FadeDerivative(yf), NoiseAxis.Y, highLow, highHigh);
            NoiseTerm result = Blend(k, FadeDerivative(zf), NoiseAxis.Z, low, high);
            return new NoisePoint(result.dx * 0.936f, result.dy * 0.936f, result.dz * 0.936f);
        }

        public static NoisePoint PerlinDerivative(float x, float y, float z, float w)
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
            float fadeX = FadeDerivative(xf0);

            NoiseTerm l1 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aaa], xf0, yf0, zf0, wf0), GradientTerm(permutation[baa], xf1, yf0, zf0, wf0));
            NoiseTerm l2 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aba], xf0, yf1, zf0, wf0), GradientTerm(permutation[bba], xf1, yf1, zf0, wf0));
            NoiseTerm l3 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aab], xf0, yf0, zf1, wf0), GradientTerm(permutation[bab], xf1, yf0, zf1, wf0));
            NoiseTerm l4 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[abb], xf0, yf1, zf1, wf0), GradientTerm(permutation[bbb], xf1, yf1, zf1, wf0));
            NoiseTerm l5 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aaa + 1], xf0, yf0, zf0, wf1), GradientTerm(permutation[baa + 1], xf1, yf0, zf0, wf1));
            NoiseTerm l6 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aba + 1], xf0, yf1, zf0, wf1), GradientTerm(permutation[bba + 1], xf1, yf1, zf0, wf1));
            NoiseTerm l7 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[aab + 1], xf0, yf0, zf1, wf1), GradientTerm(permutation[bab + 1], xf1, yf0, zf1, wf1));
            NoiseTerm l8 = Blend(i, fadeX, NoiseAxis.X, GradientTerm(permutation[abb + 1], xf0, yf1, zf1, wf1), GradientTerm(permutation[bbb + 1], xf1, yf1, zf1, wf1));

            float fadeY = FadeDerivative(yf0);
            l1 = Blend(j, fadeY, NoiseAxis.Y, l1, l2);
            l2 = Blend(j, fadeY, NoiseAxis.Y, l3, l4);
            l3 = Blend(j, fadeY, NoiseAxis.Y, l5, l6);
            l4 = Blend(j, fadeY, NoiseAxis.Y, l7, l8);

            float fadeZ = FadeDerivative(zf0);
            l1 = Blend(k, fadeZ, NoiseAxis.Z, l1, l2);
            l2 = Blend(k, fadeZ, NoiseAxis.Z, l3, l4);

            // The fourth coordinate does not move with the point
            NoiseTerm result = Blend(l, 0f, NoiseAxis.None, l1, l2);
            return new NoisePoint(result.dx * 0.87f, result.dy * 0.87f, result.dz * 0.87f);
        }

        // Simplex Public Methods
        public static NoisePoint SimplexDerivative(float x, float y)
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

            NoiseTerm first = SimplexPointDerivative(x0, y0, ii, jj);
            NoiseTerm second = SimplexPointDerivative(x1, y1, ii + i1, jj + j1);
            NoiseTerm third = SimplexPointDerivative(x2, y2, ii + 1, jj + 1);
            return new NoisePoint(40f * (first.dx + second.dx + third.dx), 40f * (first.dy + second.dy + third.dy), 0f);
        }

        public static NoisePoint SimplexDerivative(float x, float y, float z)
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

            NoiseTerm first = SimplexPointDerivative(x0, y0, z0, ii, jj, kk);
            NoiseTerm second = SimplexPointDerivative(x1, y1, z1, ii + i1, jj + j1, kk + k1);
            NoiseTerm third = SimplexPointDerivative(x2, y2, z2, ii + i2, jj + j2, kk + k2);
            NoiseTerm fourth = SimplexPointDerivative(x3, y3, z3, ii + 1, jj + 1, kk + 1);
            return new NoisePoint(32f * (first.dx + second.dx + third.dx + fourth.dx), 32f * (first.dy + second.dy + third.dy + fourth.dy),
                                  32f * (first.dz + second.dz + third.dz + fourth.dz));
        }

        public static NoisePoint SimplexDerivative(float x, float y, float z, float w)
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

            NoiseTerm first = SimplexPointDerivative(x0, y0, z0, w0, ii, jj, kk, ll);
            NoiseTerm second = SimplexPointDerivative(x1, y1, z1, w1, ii + i1, jj + j1, kk + k1, ll + l1);
            NoiseTerm third = SimplexPointDerivative(x2, y2, z2, w2, ii + i2, jj + j2, kk + k2, ll + l2);
            NoiseTerm fourth = SimplexPointDerivative(x3, y3, z3, w3, ii + i3, jj + j3, kk + k3, ll + l3);
            NoiseTerm fifth = SimplexPointDerivative(x4, y4, z4, w4, ii + 1, jj + 1, kk + 1, ll + 1);
            return new NoisePoint(27f * (first.dx + second.dx + third.dx + fourth.dx + fifth.dx),
                                  27f * (first.dy + second.dy + third.dy + fourth.dy + fifth.dy),
                                  27f * (first.dz + second.dz + third.dz + fourth.dz + fifth.dz));
        }

        // NoiseTerm Definition: a corner of the noise or what has been blended of them, with the derivative by the point
        internal struct NoiseTerm
        {
            public float value, dx, dy, dz;
        }

        internal enum NoiseAxis
        {
            X,
            Y,
            Z,
            None
        }

        // The blend of two terms by t, the fade at the point, whose derivative "fadeSlope" along "axis" is of the difference of the values
        internal static NoiseTerm Blend(float t, float fadeSlope, NoiseAxis axis, NoiseTerm first, NoiseTerm second)
        {
            float difference = second.value - first.value;
            NoiseTerm result;
            result.value = first.value + t * difference;
            result.dx = first.dx + t * (second.dx - first.dx);
            result.dy = first.dy + t * (second.dy - first.dy);
            result.dz = first.dz + t * (second.dz - first.dz);
            switch (axis)
            {
                case NoiseAxis.X:
                    result.dx += fadeSlope * difference;
                    break;
                case NoiseAxis.Y:
                    result.dy += fadeSlope * difference;
                    break;
                case NoiseAxis.Z:
                    result.dz += fadeSlope * difference;
                    break;
            }
            return result;
        }

        // The slope of Fade(): 30 t^2 (t - 1)^2
        internal static float FadeDerivative(float t)
        {
            return 30f * t * t * (t - 1f) * (t - 1f);
        }

        // The term of a corner: the dot product of its gradient vector with the offset to it (as Gradient() has it), and the gradient vector
        private static NoiseTerm GradientTerm(int hash, float x, float y)
        {
            int h = hash & 7;
            float first = (h & 1) != 0 ? -1f : 1f;
            float second = (h & 2) != 0 ? -2f : 2f;
            NoiseTerm term = default;
            if (h < 4)
            {
                term.dx = first;
                term.dy = second;
            }
            else
            {
                term.dy = first;
                term.dx = second;
            }
            term.value = term.dx * x + term.dy * y;
            return term;
        }

        internal static NoiseTerm GradientTerm(int hash, float x, float y, float z)
        {
            int h = hash & 15;
            float first = (h & 1) != 0 ? -1f : 1f;
            float second = (h & 2) != 0 ? -1f : 1f;
            NoiseTerm term = default;
            if (h < 8)
            {
                term.dx = first;
            }
            else
            {
                term.dy = first;
            }
            if (h < 4)
            {
                term.dy += second;
            }
            else if (h == 12 || h == 14)
            {
                term.dx += second;
            }
            else
            {
                term.dz = second;
            }
            term.value = term.dx * x + term.dy * y + term.dz * z;
            return term;
        }

        private static NoiseTerm GradientTerm(int hash, float x, float y, float z, float w)
        {
            int h = hash & 31;
            float first = (h & 1) != 0 ? -1f : 1f;
            float second = (h & 2) != 0 ? -1f : 1f;
            float third = (h & 4) != 0 ? -1f : 1f;
            float coefficientW = 0f;
            NoiseTerm term = default;
            if (h < 24)
            {
                term.dx += first;
            }
            else
            {
                term.dy += first;
            }
            if (h < 16)
            {
                term.dy += second;
            }
            else
            {
                term.dz += second;
            }
            if (h < 8)
            {
                term.dz += third;
            }
            else
            {
                coefficientW = third;
            }
            term.value = term.dx * x + term.dy * y + term.dz * z + coefficientW * w;
            return term;
        }

        // The corner of a simplex noise: t^4 (g . d) has t^4 g - 8 t^3 (g . d) d for its derivative, t being r^2 less the squared length of d
        private static NoiseTerm SimplexPointDerivative(float x, float y, int i, int j)
        {
            float t = 0.5f - x * x - y * y;
            if (t < 0f)
            {
                return default;
            }
            NoiseTerm gradient = GradientTerm(permutation[i + permutation[j]], x, y);
            float cube = t * t * t;
            float fourth = cube * t;
            NoiseTerm result = default;
            result.dx = fourth * gradient.dx - 8f * cube * gradient.value * x;
            result.dy = fourth * gradient.dy - 8f * cube * gradient.value * y;
            return result;
        }

        private static NoiseTerm SimplexPointDerivative(float x, float y, float z, int i, int j, int k)
        {
            float t = 0.6f - x * x - y * y - z * z;
            if (t < 0f)
            {
                return default;
            }
            NoiseTerm gradient = GradientTerm(permutation[i + permutation[j + permutation[k]]], x, y, z);
            float cube = t * t * t;
            float fourth = cube * t;
            NoiseTerm result = default;
            result.dx = fourth * gradient.dx - 8f * cube * gradient.value * x;
            result.dy = fourth * gradient.dy - 8f * cube * gradient.value * y;
            result.dz = fourth * gradient.dz - 8f * cube * gradient.value * z;
            return result;
        }

        private static NoiseTerm SimplexPointDerivative(float x, float y, float z, float w, int i, int j, int k, int l)
        {
            float t = 0.6f - x * x - y * y - z * z - w * w;
            if (t < 0f)
            {
                return default;
            }
            NoiseTerm gradient = GradientTerm(permutation[i + permutation[j + permutation[k + permutation[l]]]], x, y, z, w);
            float cube = t * t * t;
            float fourth = cube * t;
            NoiseTerm result = default;
            result.dx = fourth * gradient.dx - 8f * cube * gradient.value * x;
            result.dy = fourth * gradient.dy - 8f * cube * gradient.value * y;
            result.dz = fourth * gradient.dz - 8f * cube * gradient.value * z;
            return result;
        }

        // Worley Private Methods: the weights of the nearest points as WorleyNoise() has them, over the slope of each distance
        private static NoisePoint WorleyNoiseDerivative(NoisePoint p, NoiseParameters parameters)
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
            Span<double> slopes = stackalloc double[12];
            WorleySlopes(p.x, p.y, p.z, order, distances, slopes, parameters.worleyDistance);

            float slopeX = (float)slopes[0] * parameters.worleyWeight1;
            float slopeY = (float)slopes[1] * parameters.worleyWeight1;
            float slopeZ = (float)slopes[2] * parameters.worleyWeight1;
            if (order > 1)
            {
                slopeX += (float)slopes[3] * parameters.worleyWeight2;
                slopeY += (float)slopes[4] * parameters.worleyWeight2;
                slopeZ += (float)slopes[5] * parameters.worleyWeight2;
            }
            if (order > 2)
            {
                slopeX += (float)slopes[6] * parameters.worleyWeight3;
                slopeY += (float)slopes[7] * parameters.worleyWeight3;
                slopeZ += (float)slopes[8] * parameters.worleyWeight3;
            }
            if (order > 3)
            {
                slopeX += (float)slopes[9] * parameters.worleyWeight4;
                slopeY += (float)slopes[10] * parameters.worleyWeight4;
                slopeZ += (float)slopes[11] * parameters.worleyWeight4;
            }
            float scale = 2f / parameters.spread;
            return new NoisePoint(slopeX * scale, slopeY * scale, slopeZ * scale);
        }

        // Worley() with the derivative of each distance by the point in "slopes" (x, y and z of the nearest, then of the second, ...)
        private static void WorleySlopes(double x, double y, double z, int order, Span<double> distances, Span<double> slopes,
                                         NoiseParameters.WorleyDistance function)
        {
            const double densityAdjustment = 0.398150;

            for (int i = 0; i < order; ++i)
            {
                distances[i] = 999999.9;
                slopes[3 * i] = 0.0;
                slopes[3 * i + 1] = 0.0;
                slopes[3 * i + 2] = 0.0;
            }

            double newX = densityAdjustment * x;
            double newY = densityAdjustment * y;
            double newZ = densityAdjustment * z;
            long cellX = FastFloorLong(newX);
            long cellY = FastFloorLong(newY);
            long cellZ = FastFloorLong(newZ);

            WorleyCellSlopes(cellX, cellY, cellZ, newX, newY, newZ, order, distances, slopes, function);

            double x2 = newX - cellX;
            double y2 = newY - cellY;
            double z2 = newZ - cellZ;
            double mx2 = (1.0 - x2) * (1.0 - x2);
            double my2 = (1.0 - y2) * (1.0 - y2);
            double mz2 = (1.0 - z2) * (1.0 - z2);
            x2 *= x2;
            y2 *= y2;
            z2 *= z2;

            if (x2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (y2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY - 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (z2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (my2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY + 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (mz2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);

            if (x2 + y2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY - 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (y2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + my2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY + 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (my2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + my2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY + 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (y2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + y2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY - 1, cellZ, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (my2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);

            if (x2 + y2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + y2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + my2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (x2 + my2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX - 1, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + y2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY - 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + y2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY - 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + my2 + z2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY + 1, cellZ - 1, newX, newY, newZ, order, distances, slopes, function);
            if (mx2 + my2 + mz2 < distances[order - 1]) WorleyCellSlopes(cellX + 1, cellY + 1, cellZ + 1, newX, newY, newZ, order, distances, slopes, function);

            // The distance is the square root of the one of the cell over the density, and the point moves it by the density, which the
            // density of the root cancels: the slope of the distance of the cell by an offset of the point is the one in the slopes, and
            // -1/2 of it over the root is the slope of the distance that is returned
            for (int i = 0; i < order; ++i)
            {
                double root = Math.Sqrt(distances[i]);
                double scale = root > 0.0 ? -0.5 / root : 0.0;
                slopes[3 * i] *= scale;
                slopes[3 * i + 1] *= scale;
                slopes[3 * i + 2] *= scale;
                distances[i] = root * (1.0 / densityAdjustment);
            }
        }

        // WorleyCell() that keeps the slope of each distance by the offset to its point
        private static void WorleyCellSlopes(long cellX, long cellY, long cellZ, double x, double y, double z, int order, Span<double> distances,
                                             Span<double> slopes, NoiseParameters.WorleyDistance function)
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
                    double slopeX;
                    double slopeY;
                    double slopeZ;
                    switch (function)
                    {
                        case NoiseParameters.WorleyDistance.Linear:
                            distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            slopeX = distance > 0.0 ? dx / distance : 0.0;
                            slopeY = distance > 0.0 ? dy / distance : 0.0;
                            slopeZ = distance > 0.0 ? dz / distance : 0.0;
                            break;
                        case NoiseParameters.WorleyDistance.Square:
                            distance = dx * dx + dy * dy + dz * dz;
                            slopeX = 2.0 * dx;
                            slopeY = 2.0 * dy;
                            slopeZ = 2.0 * dz;
                            break;
                        case NoiseParameters.WorleyDistance.Manhattan:
                            distance = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
                            slopeX = Math.Sign(dx);
                            slopeY = Math.Sign(dy);
                            slopeZ = Math.Sign(dz);
                            break;
                        case NoiseParameters.WorleyDistance.Chebychev:
                            {
                                double largestXY = Math.Max(Math.Abs(dx), Math.Abs(dy));
                                distance = Math.Max(Math.Abs(dz), largestXY);
                                slopeX = 0.0;
                                slopeY = 0.0;
                                slopeZ = 0.0;
                                if (Math.Abs(dz) > largestXY)
                                {
                                    slopeZ = Math.Sign(dz);
                                }
                                else if (Math.Abs(dy) > Math.Abs(dx))
                                {
                                    slopeY = Math.Sign(dy);
                                }
                                else
                                {
                                    slopeX = Math.Sign(dx);
                                }
                                break;
                            }
                        case NoiseParameters.WorleyDistance.MinkowskiHalf:
                            {
                                double sum = Math.Sqrt(Math.Abs(dx)) + Math.Sqrt(Math.Abs(dy)) + Math.Sqrt(Math.Abs(dz));
                                distance = sum * sum;
                                slopeX = dx != 0.0 ? sum * Math.Sign(dx) / Math.Sqrt(Math.Abs(dx)) : 0.0;
                                slopeY = dy != 0.0 ? sum * Math.Sign(dy) / Math.Sqrt(Math.Abs(dy)) : 0.0;
                                slopeZ = dz != 0.0 ? sum * Math.Sign(dz) / Math.Sqrt(Math.Abs(dz)) : 0.0;
                                break;
                            }
                        default:
                            {
                                double x4 = dx * dx;
                                double y4 = dy * dy;
                                double z4 = dz * dz;
                                distance = Math.Sqrt(Math.Sqrt(x4 * x4 + y4 * y4 + z4 * z4));
                                double cube = distance * distance * distance;
                                slopeX = cube > 0.0 ? dx * dx * dx / cube : 0.0;
                                slopeY = cube > 0.0 ? dy * dy * dy / cube : 0.0;
                                slopeZ = cube > 0.0 ? dz * dz * dz / cube : 0.0;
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
                            slopes[3 * (i + 1)] = slopes[3 * i];
                            slopes[3 * (i + 1) + 1] = slopes[3 * i + 1];
                            slopes[3 * (i + 1) + 2] = slopes[3 * i + 2];
                        }
                        distances[index] = distance;
                        slopes[3 * index] = slopeX;
                        slopes[3 * index + 1] = slopeY;
                        slopes[3 * index + 2] = slopeZ;
                    }
                }
            }
        }

        // Fractal Private Methods: the noise of the point where the fractal weighs by it, and its slope along the sign of it for the turbulences
        private static float NoiseOf(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            return filtered ? Noise(p, footprint, parameters) : Noise(p, parameters);
        }

        private static NoisePoint AbsoluteNoiseDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            return NoiseDerivative(p, filtered, footprint, parameters) * (float)MathF.Sign(NoiseOf(p, filtered, footprint, parameters));
        }

        // The sum of Noise(p f) / f over the frequencies f: the frequency cancels in the slope of each term
        private static NoisePoint SumOfOctavesDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters, bool absolute)
        {
            NoisePoint sum = default;
            float frequency = 1f;
            float remaining;
            for (remaining = parameters.levels; remaining >= 1f; remaining -= 1f)
            {
                NoisePoint scaled = p * frequency;
                sum = sum + (absolute ? AbsoluteNoiseDerivative(scaled, filtered, footprint * frequency, parameters) :
                                        NoiseDerivative(scaled, filtered, footprint * frequency, parameters));
                frequency *= 2f;
            }
            if (remaining > 0f)
            {
                NoisePoint scaled = p * frequency;
                sum = sum + (absolute ? AbsoluteNoiseDerivative(scaled, filtered, footprint * frequency, parameters) :
                                        NoiseDerivative(scaled, filtered, footprint * frequency, parameters)) * remaining;
            }
            return absolute ? sum : sum * 0.5f;
        }

        // The octave i has the point scaled by lacunarity^i and the weight power^i: its slope is the one of the noise times both
        private static NoisePoint FractionalBrownianMotionDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters, bool absolute)
        {
            NoisePoint sum = default;
            float power = 1f;
            float scale = 1f;
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                sum = sum + (absolute ? AbsoluteNoiseDerivative(p, filtered, footprint, parameters) : NoiseDerivative(p, filtered, footprint, parameters)) *
                            (power * scale);
                power *= powerStep;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
                scale *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sum = sum + (absolute ? AbsoluteNoiseDerivative(p, filtered, footprint, parameters) : NoiseDerivative(p, filtered, footprint, parameters)) *
                            (remainder * power * scale);
            }
            return absolute ? sum : sum * 0.5f;
        }

        // sum = sum + (n + offset) power sum, so its slope is that of sum times (1 + (n + offset) power), and the one of the noise times power sum
        private static NoisePoint HeteroTerrainDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = NoiseOf(p, filtered, footprint, parameters) + parameters.offset;
            NoisePoint sumDerivative = NoiseDerivative(p, filtered, footprint, parameters);
            float scale = parameters.lacunarity;
            p = p * parameters.lacunarity;
            footprint *= parameters.lacunarity;
            for (int i = 0; i < (int)parameters.levels; ++i)
            {
                float noise = NoiseOf(p, filtered, footprint, parameters) + parameters.offset;
                NoisePoint noiseDerivative = NoiseDerivative(p, filtered, footprint, parameters) * scale;
                sumDerivative = sumDerivative * (1f + noise * power) + noiseDerivative * (power * sum);
                sum += noise * power * sum;
                power *= powerStep;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
                scale *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                float noise = NoiseOf(p, filtered, footprint, parameters) + parameters.offset;
                NoisePoint noiseDerivative = NoiseDerivative(p, filtered, footprint, parameters) * scale;
                sumDerivative = sumDerivative * (1f + remainder * noise * power) + noiseDerivative * (remainder * power * sum);
            }
            return sumDerivative * 0.5f;
        }

        // The weight is the product of the signals before it, clamped to 1 (a slope of 0 where it is), and each signal adds weight * signal
        private static NoisePoint HybridMultiFractalDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float sum = NoiseOf(p, filtered, footprint, parameters) + parameters.offset;
            NoisePoint sumDerivative = NoiseDerivative(p, filtered, footprint, parameters);
            float weight = parameters.gain * sum;
            NoisePoint weightDerivative = sumDerivative * parameters.gain;
            float scale = parameters.lacunarity;
            p = p * parameters.lacunarity;
            footprint *= parameters.lacunarity;
            for (int i = 1; weight > 0.001f && i < (int)parameters.levels; ++i)
            {
                if (weight > 1f)
                {
                    weight = 1f;
                    weightDerivative = default;
                }
                float signal = (NoiseOf(p, filtered, footprint, parameters) + parameters.offset) * power;
                NoisePoint signalDerivative = NoiseDerivative(p, filtered, footprint, parameters) * (scale * power);
                power *= powerStep;
                NoisePoint weighted = weightDerivative * signal + signalDerivative * weight;
                sum += weight * signal;
                sumDerivative = sumDerivative + weighted;
                weight *= parameters.gain * signal;
                weightDerivative = weighted * parameters.gain;
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
                scale *= parameters.lacunarity;
            }
            float remainder = parameters.levels - FastFloor(parameters.levels);
            if (remainder != 0f)
            {
                sumDerivative = sumDerivative + NoiseDerivative(p, filtered, footprint, parameters) * (remainder * power * scale);
            }
            return sumDerivative * 0.5f;
        }

        // signal = weight (offset - |n|)^2, whose slope has the sign of the noise, and the weight the clamp of the signal before it
        private static NoisePoint RidgedMultiFractalDerivative(NoisePoint p, bool filtered, float footprint, NoiseParameters parameters)
        {
            float powerStep = MathF.Pow(parameters.lacunarity, -parameters.hurst);
            float power = powerStep;
            float noise = NoiseOf(p, filtered, footprint, parameters);
            float ridge = parameters.offset - MathF.Abs(noise);
            NoisePoint signalDerivative = NoiseDerivative(p, filtered, footprint, parameters) * (-2f * ridge * MathF.Sign(noise));
            float signal = ridge * ridge;
            NoisePoint sumDerivative = signalDerivative;
            float scale = 1f;
            for (int i = 1; i < (int)parameters.levels; ++i)
            {
                p = p * parameters.lacunarity;
                footprint *= parameters.lacunarity;
                scale *= parameters.lacunarity;
                float unclamped = signal * parameters.gain;
                float weight = Math.Clamp(unclamped, 0f, 1f);
                NoisePoint weightDerivative = (unclamped > 0f && unclamped < 1f) ? signalDerivative * parameters.gain : default;
                noise = NoiseOf(p, filtered, footprint, parameters);
                ridge = parameters.offset - MathF.Abs(noise);
                NoisePoint ridgeDerivative = NoiseDerivative(p, filtered, footprint, parameters) * (-2f * ridge * MathF.Sign(noise) * scale);
                float squared = ridge * ridge;
                signalDerivative = ridgeDerivative * weight + weightDerivative * squared;
                signal = squared * weight;
                sumDerivative = sumDerivative + signalDerivative * power;
                power *= powerStep;
            }
            return sumDerivative;
        }
    }
}

// (not in pbrt-v4) blendernoise_derivative.cs
//
// The derivative of the noise of blendernoise.cs by the point, each a function of its own that returns the gradient (the derivative by
// x, y and z) and not the value, written out as the sdnoise of Stefan Gustavson is for simplex noise:
//
//     the Perlin noises      the corners blended by the fade, whose slope times the difference of what is blended is added to the blend
//                            of their gradient vectors (the Perlin of berconnoise_derivative.cs is the same blend)
//     Blender's own noise    the sum of the corners weighted by cubics, each term with the derivative of its three weights
//     the Voronoi noises     the slope of the distance to the nearest points, by the metric
//     the fractals           the chain rule of each sum, which for the ones that weigh by a value takes the value where it is a weight
//
// Where a value has a kink (|n| at 0, a clamp, the cell walls of the Voronoi noises) the gradient is the one of the side the point is on.
// The cell noise is constant in each cell, and its gradient 0.
//
//     VoronoiSlopes      the slope of each of the four nearest distances

using System;

namespace pbrt
{
    // VoronoiSlopes Definition
    // The gradients of the distances of VoronoiDistances
    public struct VoronoiSlopes
    {
        public NoisePoint f1, f2, f3, f4;
    }

    // BlenderNoise Definition
    public static partial class BlenderNoise
    {
        // The noise of a basis, in a form
        public static NoisePoint BasisDerivative(BlenderNoiseBasis basis, BlenderNoiseForm form, float x, float y, float z)
        {
            switch (basis)
            {
                case BlenderNoiseBasis.OriginalPerlin:
                    {
                        NoisePoint signedGradient = OriginalPerlinDerivative(x, y, z);
                        return (form == BlenderNoiseForm.Unsigned) ? signedGradient * 0.5f : signedGradient;
                    }
                case BlenderNoiseBasis.ImprovedPerlin:
                    {
                        NoisePoint signedGradient = ImprovedPerlinDerivative(x, y, z);
                        return (form == BlenderNoiseForm.Unsigned) ? signedGradient * 0.5f : signedGradient;
                    }
            }
            NoisePoint unsignedGradient = UnsignedBasisDerivative(basis, x, y, z);
            return (form == BlenderNoiseForm.Signed) ? unsignedGradient * 2f : unsignedGradient;
        }

        // BLI_gNoise
        public static NoisePoint NoiseDerivative(float noiseSize, float x, float y, float z, bool hard, BlenderNoiseBasis basis)
        {
            if (basis == BlenderNoiseBasis.BlenderOriginal)
            {
                x += 1f;
                y += 1f;
                z += 1f;
            }
            float scale = 1f;
            if (noiseSize != 0f)
            {
                noiseSize = 1f / noiseSize;
                x *= noiseSize;
                y *= noiseSize;
                z *= noiseSize;
                scale = noiseSize;
            }
            NoisePoint gradient = BasisDerivative(basis, BlenderNoiseForm.Unsigned, x, y, z) * scale;
            if (hard)
            {
                // |2 n - 1| has the slope of 2 n with the sign of 2 n - 1
                float noise = Basis(basis, BlenderNoiseForm.Unsigned, x, y, z);
                gradient = gradient * (2f * MathF.Sign(2f * noise - 1f));
            }
            return gradient;
        }

        // BLI_gTurbulence: the octave takes the frequency of the point and has the amplitude over it, which cancel
        public static NoisePoint TurbulenceDerivative(float noiseSize, float x, float y, float z, int octaves, bool hard, BlenderNoiseBasis basis)
        {
            if (basis == BlenderNoiseBasis.BlenderOriginal)
            {
                x += 1f;
                y += 1f;
                z += 1f;
            }
            float scale = 1f;
            if (noiseSize != 0f)
            {
                noiseSize = 1f / noiseSize;
                x *= noiseSize;
                y *= noiseSize;
                z *= noiseSize;
                scale = noiseSize;
            }
            octaves = Math.Clamp(octaves, 0, 25);

            NoisePoint sum = default;
            float frequency = 1f;
            for (int octave = 0; octave <= octaves; ++octave, frequency *= 2f)
            {
                NoisePoint gradient = BasisDerivative(basis, BlenderNoiseForm.Turbulence, frequency * x, frequency * y, frequency * z);
                if (hard)
                {
                    float noise = Basis(basis, BlenderNoiseForm.Turbulence, frequency * x, frequency * y, frequency * z);
                    gradient = gradient * (2f * MathF.Sign(2f * noise - 1f));
                }
                sum = sum + gradient;
            }
            return sum * (scale * (float)(1u << octaves) / (float)((1u << (octaves + 1)) - 1u));
        }

        // Procedural fBm: the octave i has the point scaled by lacunarity^i and the weight power^i
        public static NoisePoint FBmDerivative(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, BlenderNoiseBasis basis)
        {
            NoisePoint sum = default;
            float power = 1f;
            float scale = 1f;
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            for (int octave = 0; octave < (int)octaves; ++octave)
            {
                sum = sum + BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (power * scale);
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                scale *= lacunarity;
            }
            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                sum = sum + BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (remainder * power * scale);
            }
            return sum;
        }

        // Multifractal: value = value (power n + 1), so its gradient is that of the value times (power n + 1) and the one of the noise times
        // power value
        public static NoisePoint MultiFractalDerivative(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, BlenderNoiseBasis basis)
        {
            float value = 1f;
            NoisePoint valueDerivative = default;
            float power = 1f;
            float scale = 1f;
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            for (int octave = 0; octave < (int)octaves; ++octave)
            {
                float noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z);
                NoisePoint noiseDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * scale;
                valueDerivative = valueDerivative * (power * noise + 1f) + noiseDerivative * (value * power);
                value *= power * noise + 1f;
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                scale *= lacunarity;
            }
            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                float noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z);
                NoisePoint noiseDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * scale;
                valueDerivative = valueDerivative * (remainder * noise * power + 1f) + noiseDerivative * (value * remainder * power);
            }
            return valueDerivative;
        }

        // Heterogeneous terrain: value += (n + offset) power value
        public static NoisePoint HeteroTerrainDerivative(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            float power = powerStep;

            float value = offset + Basis(basis, BlenderNoiseForm.Signed, x, y, z);
            NoisePoint valueDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z);
            float scale = lacunarity;
            x *= lacunarity;
            y *= lacunarity;
            z *= lacunarity;

            for (int octave = 1; octave < (int)octaves; ++octave)
            {
                float noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset;
                NoisePoint noiseDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * scale;
                valueDerivative = valueDerivative * (1f + noise * power) + noiseDerivative * (power * value);
                value += noise * power * value;
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                scale *= lacunarity;
            }

            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                float noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset;
                NoisePoint noiseDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * scale;
                valueDerivative = valueDerivative * (1f + remainder * noise * power) + noiseDerivative * (remainder * power * value);
            }
            return valueDerivative;
        }

        // Hybrid multifractal: the weight is the product of the signals before it, to 1 at most (a gradient of 0 where it is)
        public static NoisePoint HybridMultiFractalDerivative(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, float gain, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            float power = powerStep;

            float result = Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset;
            NoisePoint resultDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z);
            float weight = gain * result;
            NoisePoint weightDerivative = resultDerivative * gain;
            float scale = lacunarity;
            x *= lacunarity;
            y *= lacunarity;
            z *= lacunarity;

            for (int octave = 1; weight > 0.001f && octave < (int)octaves; ++octave)
            {
                if (weight > 1f)
                {
                    weight = 1f;
                    weightDerivative = default;
                }
                float signal = (Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset) * power;
                NoisePoint signalDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (scale * power);
                power *= powerStep;
                NoisePoint weighted = weightDerivative * signal + signalDerivative * weight;
                result += weight * signal;
                resultDerivative = resultDerivative + weighted;
                weight *= gain * signal;
                weightDerivative = weighted * gain;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                scale *= lacunarity;
            }

            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                resultDerivative = resultDerivative + BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (remainder * power * scale);
            }
            return resultDerivative;
        }

        // Ridged multifractal: signal = weight (offset - |n|)^2, the weight being the signal before it times the gain, clamped to 0 to 1
        public static NoisePoint RidgedMultiFractalDerivative(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, float gain, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            float power = powerStep;

            float noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z);
            float ridge = offset - MathF.Abs(noise);
            NoisePoint signalDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (-2f * ridge * MathF.Sign(noise));
            float signal = ridge * ridge;
            NoisePoint resultDerivative = signalDerivative;
            float scale = 1f;

            for (int octave = 1; octave < (int)octaves; ++octave)
            {
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                scale *= lacunarity;
                float unclamped = signal * gain;
                float weight = Math.Clamp(unclamped, 0f, 1f);
                NoisePoint weightDerivative = (unclamped > 0f && unclamped < 1f) ? signalDerivative * gain : default;
                noise = Basis(basis, BlenderNoiseForm.Signed, x, y, z);
                ridge = offset - MathF.Abs(noise);
                NoisePoint ridgeDerivative = BasisDerivative(basis, BlenderNoiseForm.Signed, x, y, z) * (-2f * ridge * MathF.Sign(noise) * scale);
                float squared = ridge * ridge;
                signalDerivative = ridgeDerivative * weight + weightDerivative * squared;
                signal = squared * weight;
                resultDerivative = resultDerivative + signalDerivative * power;
                power *= powerStep;
            }
            return resultDerivative;
        }

        // Variable lacunarity noise: the point of the second noise is moved by the first (three of its draws, each a distortion times its noise),
        // so the gradient is the one of the second, plus the gradient of each offset by the slope of the second along it
        public static NoisePoint DistortedNoiseDerivative(float x, float y, float z, float distortion, BlenderNoiseBasis distortionBasis, BlenderNoiseBasis basis)
        {
            NoisePoint offsetXDerivative = BasisDerivative(distortionBasis, BlenderNoiseForm.Signed, x + 13.5f, y + 13.5f, z + 13.5f) * distortion;
            NoisePoint offsetYDerivative = BasisDerivative(distortionBasis, BlenderNoiseForm.Signed, x, y, z) * distortion;
            NoisePoint offsetZDerivative = BasisDerivative(distortionBasis, BlenderNoiseForm.Signed, x - 13.5f, y - 13.5f, z - 13.5f) * distortion;
            float offsetX = Basis(distortionBasis, BlenderNoiseForm.Signed, x + 13.5f, y + 13.5f, z + 13.5f) * distortion;
            float offsetY = Basis(distortionBasis, BlenderNoiseForm.Signed, x, y, z) * distortion;
            float offsetZ = Basis(distortionBasis, BlenderNoiseForm.Signed, x - 13.5f, y - 13.5f, z - 13.5f) * distortion;
            NoisePoint gradient = BasisDerivative(basis, BlenderNoiseForm.Signed, x + offsetX, y + offsetY, z + offsetZ);
            return gradient + offsetXDerivative * gradient.x + offsetYDerivative * gradient.y + offsetZDerivative * gradient.z;
        }

        // Worley's noise: the distance to each of the four nearest points has the slope of the metric along the offset to the point, and the
        // offset moves with the point. The distances are of the point as well, for the callers that weigh by their sign.
        public static VoronoiSlopes VoronoiDerivative(float x, float y, float z, VoronoiDistanceMetric metric, float exponent, out VoronoiDistances distances)
        {
            int cellX = (int)MathF.Floor(x);
            int cellY = (int)MathF.Floor(y);
            int cellZ = (int)MathF.Floor(z);

            float f1 = 1e10f;
            float f2 = 1e10f;
            float f3 = 1e10f;
            float f4 = 1e10f;
            NoisePoint s1 = default;
            NoisePoint s2 = default;
            NoisePoint s3 = default;
            NoisePoint s4 = default;
            for (int neighbourX = cellX - 1; neighbourX <= cellX + 1; ++neighbourX)
            {
                for (int neighbourY = cellY - 1; neighbourY <= cellY + 1; ++neighbourY)
                {
                    for (int neighbourZ = cellZ - 1; neighbourZ <= cellZ + 1; ++neighbourZ)
                    {
                        int point = 3 * permutation[(permutation[(permutation[neighbourZ & 255] + neighbourY) & 255] + neighbourX) & 255];
                        float offsetX = x - (BlenderNoiseTables.CellPoints[point] + neighbourX);
                        float offsetY = y - (BlenderNoiseTables.CellPoints[point + 1] + neighbourY);
                        float offsetZ = z - (BlenderNoiseTables.CellPoints[point + 2] + neighbourZ);
                        NoisePoint slope = DistanceDerivative(metric, offsetX, offsetY, offsetZ, exponent, out float distance);
                        if (distance < f1)
                        {
                            f4 = f3;
                            s4 = s3;
                            f3 = f2;
                            s3 = s2;
                            f2 = f1;
                            s2 = s1;
                            f1 = distance;
                            s1 = slope;
                        }
                        else if (distance < f2)
                        {
                            f4 = f3;
                            s4 = s3;
                            f3 = f2;
                            s3 = s2;
                            f2 = distance;
                            s2 = slope;
                        }
                        else if (distance < f3)
                        {
                            f4 = f3;
                            s4 = s3;
                            f3 = distance;
                            s3 = slope;
                        }
                        else if (distance < f4)
                        {
                            f4 = distance;
                            s4 = slope;
                        }
                    }
                }
            }
            distances.f1 = f1;
            distances.f2 = f2;
            distances.f3 = f3;
            distances.f4 = f4;
            VoronoiSlopes slopes;
            slopes.f1 = s1;
            slopes.f2 = s2;
            slopes.f3 = s3;
            slopes.f4 = s4;
            return slopes;
        }

        // The slopes of the waveforms by the angle
        public static float SineWaveDerivative(float angle)
        {
            return 0.5f * MathF.Cos(angle);
        }

        public static float SawWaveDerivative(float angle)
        {
            return 1f / (2f * MathF.PI);
        }

        public static float TriangleWaveDerivative(float angle)
        {
            const float period = 2f * MathF.PI;
            float periods = angle * (1f / period);
            return 2f * MathF.Sign(MathF.Floor(periods + 0.5f) - periods) / period;
        }

        // BlenderNoise Private Methods

        private static NoisePoint UnsignedBasisDerivative(BlenderNoiseBasis basis, float x, float y, float z)
        {
            switch (basis)
            {
                case BlenderNoiseBasis.VoronoiF1:
                    return VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances ignoredF1).f1;
                case BlenderNoiseBasis.VoronoiF2:
                    return VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances ignoredF2).f2;
                case BlenderNoiseBasis.VoronoiF3:
                    return VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances ignoredF3).f3;
                case BlenderNoiseBasis.VoronoiF4:
                    return VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances ignoredF4).f4;
                case BlenderNoiseBasis.VoronoiF2MinusF1:
                    {
                        VoronoiSlopes slopes = VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances ignored);
                        return new NoisePoint(slopes.f2.x - slopes.f1.x, slopes.f2.y - slopes.f1.y, slopes.f2.z - slopes.f1.z);
                    }
                case BlenderNoiseBasis.VoronoiCrackle:
                    {
                        // A scale and clamp of f2 - f1: no slope where it clamps
                        VoronoiSlopes slopes = VoronoiDerivative(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f, out VoronoiDistances distances);
                        if (10f * (distances.f2 - distances.f1) > 1f)
                        {
                            return default;
                        }
                        return new NoisePoint(10f * (slopes.f2.x - slopes.f1.x), 10f * (slopes.f2.y - slopes.f1.y), 10f * (slopes.f2.z - slopes.f1.z));
                    }
                case BlenderNoiseBasis.CellNoise:
                    return default;
                default:
                    return BlenderOriginalDerivative(x, y, z);
            }
        }

        // The slope of the distance by the offset (and the offset is the point less a constant)
        private static NoisePoint DistanceDerivative(VoronoiDistanceMetric metric, float x, float y, float z, float exponent, out float distance)
        {
            switch (metric)
            {
                case VoronoiDistanceMetric.DistanceSquared:
                    distance = x * x + y * y + z * z;
                    return new NoisePoint(2f * x, 2f * y, 2f * z);
                case VoronoiDistanceMetric.Manhattan:
                    distance = MathF.Abs(x) + MathF.Abs(y) + MathF.Abs(z);
                    return new NoisePoint(MathF.Sign(x), MathF.Sign(y), MathF.Sign(z));
                case VoronoiDistanceMetric.Chebychev:
                    {
                        float largestXY = MathF.Max(MathF.Abs(x), MathF.Abs(y));
                        distance = MathF.Max(MathF.Abs(z), largestXY);
                        if (MathF.Abs(z) > largestXY)
                        {
                            return new NoisePoint(0f, 0f, MathF.Sign(z));
                        }
                        if (MathF.Abs(y) > MathF.Abs(x))
                        {
                            return new NoisePoint(0f, MathF.Sign(y), 0f);
                        }
                        return new NoisePoint(MathF.Sign(x), 0f, 0f);
                    }
                case VoronoiDistanceMetric.MinkowskiHalf:
                    {
                        float sum = MathF.Sqrt(MathF.Abs(x)) + MathF.Sqrt(MathF.Abs(y)) + MathF.Sqrt(MathF.Abs(z));
                        distance = sum * sum;
                        return new NoisePoint(x != 0f ? sum * MathF.Sign(x) / MathF.Sqrt(MathF.Abs(x)) : 0f,
                                              y != 0f ? sum * MathF.Sign(y) / MathF.Sqrt(MathF.Abs(y)) : 0f,
                                              z != 0f ? sum * MathF.Sign(z) / MathF.Sqrt(MathF.Abs(z)) : 0f);
                    }
                case VoronoiDistanceMetric.MinkowskiFour:
                    {
                        float x4 = x * x;
                        float y4 = y * y;
                        float z4 = z * z;
                        distance = MathF.Sqrt(MathF.Sqrt(x4 * x4 + y4 * y4 + z4 * z4));
                        float cube = distance * distance * distance;
                        return cube > 0f ? new NoisePoint(x * x * x / cube, y * y * y / cube, z * z * z / cube) : default;
                    }
                case VoronoiDistanceMetric.Minkowski:
                    {
                        distance = MathF.Pow(MathF.Pow(MathF.Abs(x), exponent) + MathF.Pow(MathF.Abs(y), exponent) + MathF.Pow(MathF.Abs(z), exponent), (float)(1.0 / exponent));
                        if (!(distance > 0f))
                        {
                            return default;
                        }
                        float outer = MathF.Pow(distance, 1f - exponent);
                        return new NoisePoint(x != 0f ? MathF.Pow(MathF.Abs(x), exponent - 1f) * MathF.Sign(x) * outer : 0f,
                                              y != 0f ? MathF.Pow(MathF.Abs(y), exponent - 1f) * MathF.Sign(y) * outer : 0f,
                                              z != 0f ? MathF.Pow(MathF.Abs(z), exponent - 1f) * MathF.Sign(z) * outer : 0f);
                    }
                default:
                    {
                        distance = MathF.Sqrt(x * x + y * y + z * z);
                        return distance > 0f ? new NoisePoint(x / distance, y / distance, z / distance) : default;
                    }
            }
        }

        // Blender's own noise: the sum of corner * weights, each weight a cubic of the offset along an axis. A near weight 1 - 3 t^2 + 2 t^3
        // has the slope 6 t (t - 1), a far weight (of t - 1) the slope -6 t (t - 1).
        private static NoisePoint BlenderOriginalDerivative(float x, float y, float z)
        {
            int cellX = (int)MathF.Floor(x);
            int cellY = (int)MathF.Floor(y);
            int cellZ = (int)MathF.Floor(z);
            float offsetX = x - cellX;
            float offsetY = y - cellY;
            float offsetZ = z - cellZ;
            float farX = offsetX - 1f;
            float farY = offsetY - 1f;
            float farZ = offsetZ - 1f;

            float weightNearX = offsetX * offsetX;
            float weightNearY = offsetY * offsetY;
            float weightNearZ = offsetZ * offsetZ;
            float weightFarX = farX * farX;
            float weightFarY = farY * farY;
            float weightFarZ = farZ * farZ;

            weightNearX = 1f - 3f * weightNearX + 2f * weightNearX * offsetX;
            weightNearY = 1f - 3f * weightNearY + 2f * weightNearY * offsetY;
            weightNearZ = 1f - 3f * weightNearZ + 2f * weightNearZ * offsetZ;
            weightFarX = 1f - 3f * weightFarX - 2f * weightFarX * farX;
            weightFarY = 1f - 3f * weightFarY - 2f * weightFarY * farY;
            weightFarZ = 1f - 3f * weightFarZ - 2f * weightFarZ * farZ;

            float slopeNearX = 6f * offsetX * farX;
            float slopeNearY = 6f * offsetY * farY;
            float slopeNearZ = 6f * offsetZ * farZ;
            float slopeFarX = -slopeNearX;
            float slopeFarY = -slopeNearY;
            float slopeFarZ = -slopeNearZ;

            int hashNearXNearY = permutation[permutation[cellX & 255] + (cellY & 255)];
            int hashFarXNearY = permutation[permutation[(cellX + 1) & 255] + (cellY & 255)];
            int hashNearXFarY = permutation[permutation[cellX & 255] + ((cellY + 1) & 255)];
            int hashFarXFarY = permutation[permutation[(cellX + 1) & 255] + ((cellY + 1) & 255)];

            int nearZ = cellZ & 255;
            int farCellZ = (cellZ + 1) & 255;

            float noise = 0.5f;
            NoisePoint gradient = default;
            AddCorner(ref noise, ref gradient, weightNearX, weightNearY, weightNearZ, slopeNearX, slopeNearY, slopeNearZ,
                      permutation[nearZ + hashNearXNearY], offsetX, offsetY, offsetZ);
            AddCorner(ref noise, ref gradient, weightNearX, weightNearY, weightFarZ, slopeNearX, slopeNearY, slopeFarZ,
                      permutation[farCellZ + hashNearXNearY], offsetX, offsetY, farZ);
            AddCorner(ref noise, ref gradient, weightNearX, weightFarY, weightNearZ, slopeNearX, slopeFarY, slopeNearZ,
                      permutation[nearZ + hashNearXFarY], offsetX, farY, offsetZ);
            AddCorner(ref noise, ref gradient, weightNearX, weightFarY, weightFarZ, slopeNearX, slopeFarY, slopeFarZ,
                      permutation[farCellZ + hashNearXFarY], offsetX, farY, farZ);
            AddCorner(ref noise, ref gradient, weightFarX, weightNearY, weightNearZ, slopeFarX, slopeNearY, slopeNearZ,
                      permutation[nearZ + hashFarXNearY], farX, offsetY, offsetZ);
            AddCorner(ref noise, ref gradient, weightFarX, weightNearY, weightFarZ, slopeFarX, slopeNearY, slopeFarZ,
                      permutation[farCellZ + hashFarXNearY], farX, offsetY, farZ);
            AddCorner(ref noise, ref gradient, weightFarX, weightFarY, weightNearZ, slopeFarX, slopeFarY, slopeNearZ,
                      permutation[nearZ + hashFarXFarY], farX, farY, offsetZ);
            AddCorner(ref noise, ref gradient, weightFarX, weightFarY, weightFarZ, slopeFarX, slopeFarY, slopeFarZ,
                      permutation[farCellZ + hashFarXFarY], farX, farY, farZ);

            // The noise is clamped to 0 to 1, and a clamped one has no slope
            if (noise < 0f || noise > 1f)
            {
                return default;
            }
            return gradient;
        }

        // The term of a corner of Blender's own noise: weights * (the gradient vector of the corner . the offset to it)
        private static void AddCorner(ref float noise, ref NoisePoint gradient, float weightX, float weightY, float weightZ,
                                      float slopeX, float slopeY, float slopeZ, int gradientIndex, float offsetX, float offsetY, float offsetZ)
        {
            int row = 3 * gradientIndex;
            float vectorX = BlenderNoiseTables.Gradients[row];
            float vectorY = BlenderNoiseTables.Gradients[row + 1];
            float vectorZ = BlenderNoiseTables.Gradients[row + 2];
            float dot = vectorX * offsetX + vectorY * offsetY + vectorZ * offsetZ;
            float weight = weightX * weightY * weightZ;
            noise += weight * dot;
            gradient.x += slopeX * weightY * weightZ * dot + weight * vectorX;
            gradient.y += weightX * slopeY * weightZ * dot + weight * vectorY;
            gradient.z += weightX * weightY * slopeZ * dot + weight * vectorZ;
        }

        // Perlin's improved noise of 2002: the blend of the corners that ImprovedPerlin() has, with the gradient of it
        private static NoisePoint ImprovedPerlinDerivative(float x, float y, float z)
        {
            float floorX = MathF.Floor(x);
            float floorY = MathF.Floor(y);
            float floorZ = MathF.Floor(z);
            int cubeX = (int)floorX & 255;
            int cubeY = (int)floorY & 255;
            int cubeZ = (int)floorZ & 255;
            x -= floorX;
            y -= floorY;
            z -= floorZ;
            float fadeX = Fade(x);
            float fadeY = Fade(y);
            float fadeZ = Fade(z);
            float slopeX = BerconNoiseLibrary.FadeDerivative(x);
            float slopeY = BerconNoiseLibrary.FadeDerivative(y);
            float slopeZ = BerconNoiseLibrary.FadeDerivative(z);

            int a = permutation[cubeX] + cubeY;
            int aa = permutation[a] + cubeZ;
            int ab = permutation[a + 1] + cubeZ;
            int b = permutation[cubeX + 1] + cubeY;
            int ba = permutation[b] + cubeZ;
            int bb = permutation[b + 1] + cubeZ;

            BerconNoiseLibrary.NoiseTerm lowLow = BerconNoiseLibrary.Blend(fadeX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                BerconNoiseLibrary.GradientTerm(permutation[aa], x, y, z), BerconNoiseLibrary.GradientTerm(permutation[ba], x - 1f, y, z));
            BerconNoiseLibrary.NoiseTerm lowHigh = BerconNoiseLibrary.Blend(fadeX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                BerconNoiseLibrary.GradientTerm(permutation[ab], x, y - 1f, z), BerconNoiseLibrary.GradientTerm(permutation[bb], x - 1f, y - 1f, z));
            BerconNoiseLibrary.NoiseTerm highLow = BerconNoiseLibrary.Blend(fadeX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                BerconNoiseLibrary.GradientTerm(permutation[aa + 1], x, y, z - 1f), BerconNoiseLibrary.GradientTerm(permutation[ba + 1], x - 1f, y, z - 1f));
            BerconNoiseLibrary.NoiseTerm highHigh = BerconNoiseLibrary.Blend(fadeX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                BerconNoiseLibrary.GradientTerm(permutation[ab + 1], x, y - 1f, z - 1f), BerconNoiseLibrary.GradientTerm(permutation[bb + 1], x - 1f, y - 1f, z - 1f));
            BerconNoiseLibrary.NoiseTerm low = BerconNoiseLibrary.Blend(fadeY, slopeY, BerconNoiseLibrary.NoiseAxis.Y, lowLow, lowHigh);
            BerconNoiseLibrary.NoiseTerm high = BerconNoiseLibrary.Blend(fadeY, slopeY, BerconNoiseLibrary.NoiseAxis.Y, highLow, highHigh);
            BerconNoiseLibrary.NoiseTerm result = BerconNoiseLibrary.Blend(fadeZ, slopeZ, BerconNoiseLibrary.NoiseAxis.Z, low, high);
            return new NoisePoint(result.dx, result.dy, result.dz);
        }

        // Perlin's noise of 1985: the same blend, by the cubic 3 t^2 - 2 t^3 (slope 6 t (1 - t)), of the dot products of the rows of the table of gradients
        private static NoisePoint OriginalPerlinDerivative(float x, float y, float z)
        {
            SetUpAxis(x, out int lowX, out int highX, out float nearX, out float farX);
            SetUpAxis(y, out int lowY, out int highY, out float nearY, out float farY);
            SetUpAxis(z, out int lowZ, out int highZ, out float nearZ, out float farZ);

            int i = permutation[lowX];
            int j = permutation[highX];
            int hashLowXLowY = permutation[i + lowY];
            int hashHighXLowY = permutation[j + lowY];
            int hashLowXHighY = permutation[i + highY];
            int hashHighXHighY = permutation[j + highY];

            float smoothX = SmoothStep(nearX);
            float smoothY = SmoothStep(nearY);
            float smoothZ = SmoothStep(nearZ);
            float slopeX = 6f * nearX * (1f - nearX);
            float slopeY = 6f * nearY * (1f - nearY);
            float slopeZ = 6f * nearZ * (1f - nearZ);

            BerconNoiseLibrary.NoiseTerm a = BerconNoiseLibrary.Blend(smoothX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                GradientRow(hashLowXLowY + lowZ & 255, nearX, nearY, nearZ), GradientRow(hashHighXLowY + lowZ & 255, farX, nearY, nearZ));
            BerconNoiseLibrary.NoiseTerm b = BerconNoiseLibrary.Blend(smoothX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                GradientRow(hashLowXHighY + lowZ & 255, nearX, farY, nearZ), GradientRow(hashHighXHighY + lowZ & 255, farX, farY, nearZ));
            BerconNoiseLibrary.NoiseTerm c = BerconNoiseLibrary.Blend(smoothY, slopeY, BerconNoiseLibrary.NoiseAxis.Y, a, b);

            a = BerconNoiseLibrary.Blend(smoothX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                GradientRow(hashLowXLowY + highZ & 255, nearX, nearY, farZ), GradientRow(hashHighXLowY + highZ & 255, farX, nearY, farZ));
            b = BerconNoiseLibrary.Blend(smoothX, slopeX, BerconNoiseLibrary.NoiseAxis.X,
                GradientRow(hashLowXHighY + highZ & 255, nearX, farY, farZ), GradientRow(hashHighXHighY + highZ & 255, farX, farY, farZ));
            BerconNoiseLibrary.NoiseTerm d = BerconNoiseLibrary.Blend(smoothY, slopeY, BerconNoiseLibrary.NoiseAxis.Y, a, b);

            BerconNoiseLibrary.NoiseTerm result = BerconNoiseLibrary.Blend(smoothZ, slopeZ, BerconNoiseLibrary.NoiseAxis.Z, c, d);
            return new NoisePoint(1.5f * result.dx, 1.5f * result.dy, 1.5f * result.dz);
        }

        // The term of a corner of Perlin's noise of 1985: the row of the table of gradients is the gradient vector
        private static BerconNoiseLibrary.NoiseTerm GradientRow(int gradientIndex, float x, float y, float z)
        {
            int row = 3 * gradientIndex;
            BerconNoiseLibrary.NoiseTerm term = default;
            term.dx = BlenderNoiseTables.Gradients[row];
            term.dy = BlenderNoiseTables.Gradients[row + 1];
            term.dz = BlenderNoiseTables.Gradients[row + 2];
            term.value = term.dx * x + term.dy * y + term.dz * z;
            return term;
        }
    }
}

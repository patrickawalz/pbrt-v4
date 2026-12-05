// (not in pbrt-v4) blendernoise.cs
//
// The noise of Blender, as LuxCore has it (LuxCore's slg/textures/blender_noiselib.cpp, which is Blender's source of noise,
// texture.c and the Musgrave functions after Ken Musgrave's "Texturing and Modeling: A Procedural Approach", with the
// improved Perlin noise of Ken Perlin). It is the noise behind the Blender textures (texture_blender.cs). The numbers are the
// numbers of LuxCore: the tables are Blender's (blendernoise_tables.cs), the arithmetic is single precision however Float is
// built, and the functions follow the order of the C++ so that a value is the value LuxCore gives to the last bit that the maths
// library of the machine leaves alone.
//
// Licence. Blender's source is GPL; LuxCore has this file under the Apache licence, as its own, and it is from LuxCore that
// this is a port. Whoever ships this with a licence of their own has the same thing to settle that LuxCore has.
//
// The basis. Ten noise functions of a point stand in the same place in all that is built on them, and are chosen by name
// ("noisebasis" in the scene file):
//
//     blender_original    Blender's own noise: a gradient noise on the lattice, cubic weights, 0 to 1
//     original_perlin     Perlin's noise of 1985 (cubic fade 3t^2 - 2t^3), with its gradients and permutation of 256
//     improved_perlin     Perlin's of 2002 (fade 6t^5 - 15t^4 + 10t^3), with the twelve gradients of its edges
//     voronoi_f1 .. f4    the distance to the nearest, second, third and fourth nearest feature point of the cells
//     voronoi_f2_f1       the distance to the second nearest less that to the nearest
//     voronoi_crackle     ten times f2 - f1, up to 1 (the cracks of dry earth)
//     cell_noise          a constant in each cell of the lattice, a hash of the cell
//
// and each has a form: unsigned (0 to 1, or what the function gives, for the Voronoi noise a distance), signed (2 x - 1 of that,
// but the Perlin noises give theirs as they are), and a mixed one, the form that the turbulence takes: the signed Perlin noises
// and the unsigned rest, which is what Blender does (the C++ chose one of the three in six places, one for each function that
// takes a basis; here one function does, Basis()).
//
//     BlenderNoise     the noise functions, the turbulence and the Musgrave fractals of Blender
//
// What is not here that the C++ has: Blender's older turbulence functions (BLI_turbulence and BLI_hnoise), which no texture of
// LuxCore calls, the vector cell noise, and the point arrays of the Voronoi function, which the C++ filled and nothing read.

using System;

namespace pbrt
{
    // BlenderNoiseBasis Definition
    public enum BlenderNoiseBasis
    {
        BlenderOriginal,
        OriginalPerlin,
        ImprovedPerlin,
        VoronoiF1,
        VoronoiF2,
        VoronoiF3,
        VoronoiF4,
        VoronoiF2MinusF1,
        VoronoiCrackle,
        CellNoise
    }

    // BlenderNoiseForm Definition
    public enum BlenderNoiseForm
    {
        // What the basis gives: 0 to 1 for the noises of Blender and for cell noise, signed for the Perlin noises (with the
        // unsigned form of them 0.5 + 0.5 x)
        Unsigned,

        // The form that the turbulence sums: the Perlin noises signed, everything else unsigned
        Turbulence,

        // The form that the Musgrave functions sum: 2 x - 1 for everything but the Perlin noises, which are signed already
        Signed
    }

    // VoronoiDistanceMetric Definition
    public enum VoronoiDistanceMetric
    {
        ActualDistance,
        DistanceSquared,
        Manhattan,
        Chebychev,
        MinkowskiHalf,
        MinkowskiFour,
        Minkowski
    }

    // VoronoiDistances Definition
    // The distances to the four nearest feature points, nearest first (Worley's F1 to F4)
    public struct VoronoiDistances
    {
        public float f1, f2, f3, f4;
    }

    // BlenderNoise Definition
    public static partial class BlenderNoise
    {
        // BlenderNoise Public Methods
        public static bool TryParseBasis(string name, out BlenderNoiseBasis basis)
        {
            switch (name)
            {
                case "blender_original":
                    basis = BlenderNoiseBasis.BlenderOriginal;
                    return true;
                case "original_perlin":
                    basis = BlenderNoiseBasis.OriginalPerlin;
                    return true;
                case "improved_perlin":
                    basis = BlenderNoiseBasis.ImprovedPerlin;
                    return true;
                case "voronoi_f1":
                    basis = BlenderNoiseBasis.VoronoiF1;
                    return true;
                case "voronoi_f2":
                    basis = BlenderNoiseBasis.VoronoiF2;
                    return true;
                case "voronoi_f3":
                    basis = BlenderNoiseBasis.VoronoiF3;
                    return true;
                case "voronoi_f4":
                    basis = BlenderNoiseBasis.VoronoiF4;
                    return true;
                case "voronoi_f2_f1":
                    basis = BlenderNoiseBasis.VoronoiF2MinusF1;
                    return true;
                case "voronoi_crackle":
                    basis = BlenderNoiseBasis.VoronoiCrackle;
                    return true;
                case "cell_noise":
                    basis = BlenderNoiseBasis.CellNoise;
                    return true;
            }
            basis = BlenderNoiseBasis.BlenderOriginal;
            return false;
        }

        public static bool TryParseDistanceMetric(string name, out VoronoiDistanceMetric metric)
        {
            switch (name)
            {
                case "actual_distance":
                    metric = VoronoiDistanceMetric.ActualDistance;
                    return true;
                case "distance_squared":
                    metric = VoronoiDistanceMetric.DistanceSquared;
                    return true;
                case "manhattan":
                    metric = VoronoiDistanceMetric.Manhattan;
                    return true;
                case "chebychev":
                    metric = VoronoiDistanceMetric.Chebychev;
                    return true;
                case "minkowski_half":
                    metric = VoronoiDistanceMetric.MinkowskiHalf;
                    return true;
                case "minkowski_four":
                    metric = VoronoiDistanceMetric.MinkowskiFour;
                    return true;
                case "minkowski":
                    metric = VoronoiDistanceMetric.Minkowski;
                    return true;
            }
            metric = VoronoiDistanceMetric.ActualDistance;
            return false;
        }

        // The noise of a basis, in a form (the C++ chose among its functions here six times over, once for each caller)
        public static float Basis(BlenderNoiseBasis basis, BlenderNoiseForm form, float x, float y, float z)
        {
            switch (basis)
            {
                case BlenderNoiseBasis.OriginalPerlin:
                {
                    float signedNoise = OriginalPerlin(x, y, z);
                    return (form == BlenderNoiseForm.Unsigned) ? 0.5f + 0.5f * signedNoise : signedNoise;
                }
                case BlenderNoiseBasis.ImprovedPerlin:
                {
                    float signedNoise = ImprovedPerlin(x, y, z);
                    return (form == BlenderNoiseForm.Unsigned) ? 0.5f + 0.5f * signedNoise : signedNoise;
                }
            }
            float unsignedNoise = UnsignedBasis(basis, x, y, z);
            return (form == BlenderNoiseForm.Signed) ? 2f * unsignedNoise - 1f : unsignedNoise;
        }

        // BLI_gNoise: the noise of a basis at a point scaled by 1 / noiseSize, as it is or, "hard", as |2 x - 1|
        public static float Noise(float noiseSize, float x, float y, float z, bool hard, BlenderNoiseBasis basis)
        {
            if (basis == BlenderNoiseBasis.BlenderOriginal)
            {
                // One is added to make the value the value of Blender's older noise function
                x += 1f;
                y += 1f;
                z += 1f;
            }
            if (noiseSize != 0f)
            {
                noiseSize = 1f / noiseSize;
                x *= noiseSize;
                y *= noiseSize;
                z *= noiseSize;
            }
            float noise = Basis(basis, BlenderNoiseForm.Unsigned, x, y, z);
            return hard ? MathF.Abs(2f * noise - 1f) : noise;
        }

        // BLI_gTurbulence: the sum of octaves + 1 octaves of the noise, each twice the frequency and half the amplitude of the
        // one before, and the sum scaled to 0 to 1 for a noise that is. "hard" takes the |2 x - 1| of each octave.
        public static float Turbulence(float noiseSize, float x, float y, float z, int octaves, bool hard, BlenderNoiseBasis basis)
        {
            if (basis == BlenderNoiseBasis.BlenderOriginal)
            {
                x += 1f;
                y += 1f;
                z += 1f;
            }
            if (noiseSize != 0f)
            {
                noiseSize = 1f / noiseSize;
                x *= noiseSize;
                y *= noiseSize;
                z *= noiseSize;
            }
            // The octaves of Blender's are 0 to 25: the frequency of the last of them is 2^25
            octaves = Math.Clamp(octaves, 0, 25);

            float sum = 0f;
            float amplitude = 1f;
            float frequency = 1f;
            for (int octave = 0; octave <= octaves; ++octave, amplitude *= 0.5f, frequency *= 2f)
            {
                float noise = Basis(basis, BlenderNoiseForm.Turbulence, frequency * x, frequency * y, frequency * z);
                if (hard)
                {
                    noise = MathF.Abs(2f * noise - 1f);
                }
                sum += noise * amplitude;
            }
            sum *= (float)(1u << octaves) / (float)((1u << (octaves + 1)) - 1u);
            return sum;
        }

        // The Musgrave functions. "fractalIncrement" is the H of Musgrave, the weight of each octave being lacunarity^-H times
        // that of the one before, "lacunarity" the factor of the frequency from one octave to the next, "octaves" the number of
        // them, with the fraction of an octave a weight of the last. All take the signed form of a basis.

        // Procedural fBm
        public static float FBm(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, BlenderNoiseBasis basis)
        {
            float value = 0f;
            float power = 1f;
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            for (int octave = 0; octave < (int)octaves; ++octave)
            {
                value += Basis(basis, BlenderNoiseForm.Signed, x, y, z) * power;
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
            }
            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                value += remainder * Basis(basis, BlenderNoiseForm.Signed, x, y, z) * power;
            }
            return value;
        }

        // Multifractal (the C++ says of it that it is rather confusing, with errors in the original source of all three versions
        // of Blender's texture code, and that it was modified into something that made sense to the one who did)
        public static float MultiFractal(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, BlenderNoiseBasis basis)
        {
            float value = 1f;
            float power = 1f;
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            for (int octave = 0; octave < (int)octaves; ++octave)
            {
                value *= power * Basis(basis, BlenderNoiseForm.Signed, x, y, z) + 1f;
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
            }
            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                value *= remainder * Basis(basis, BlenderNoiseForm.Signed, x, y, z) * power + 1f;
            }
            return value;
        }

        // Heterogeneous terrain: stats by altitude, each octave scaled by the value so far. "offset" raises the terrain from sea
        // level.
        public static float HeteroTerrain(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            // The loop starts with the second octave
            float power = powerStep;

            // The first octave is not scaled, the later ones are
            float value = offset + Basis(basis, BlenderNoiseForm.Signed, x, y, z);
            x *= lacunarity;
            y *= lacunarity;
            z *= lacunarity;

            for (int octave = 1; octave < (int)octaves; ++octave)
            {
                float increment = (Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset) * power * value;
                value += increment;
                power *= powerStep;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
            }

            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                float increment = (Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset) * power * value;
                value += remainder * increment;
            }
            return value;
        }

        // Hybrid additive and multiplicative multifractal terrain. Good values to start with: fractalIncrement 0.25, offset 0.7.
        public static float HybridMultiFractal(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, float gain, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            float power = powerStep;

            float result = Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset;
            float weight = gain * result;
            x *= lacunarity;
            y *= lacunarity;
            z *= lacunarity;

            // The octaves stop where the weight is spent
            for (int octave = 1; weight > 0.001f && octave < (int)octaves; ++octave)
            {
                if (weight > 1f)
                {
                    weight = 1f;
                }
                float signal = (Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset) * power;
                power *= powerStep;
                result += weight * signal;
                weight *= gain * signal;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
            }

            float remainder = octaves - MathF.Floor(octaves);
            if (remainder != 0f)
            {
                result += remainder * ((Basis(basis, BlenderNoiseForm.Signed, x, y, z) + offset) * power);
            }
            return result;
        }

        // Ridged multifractal terrain. Good values to start with: fractalIncrement 1, offset 1, gain 2.
        public static float RidgedMultiFractal(float x, float y, float z, float fractalIncrement, float lacunarity, float octaves, float offset, float gain, BlenderNoiseBasis basis)
        {
            float powerStep = MathF.Pow(lacunarity, -fractalIncrement);
            float power = powerStep;

            float signal = offset - MathF.Abs(Basis(basis, BlenderNoiseForm.Signed, x, y, z));
            signal *= signal;
            float result = signal;

            for (int octave = 1; octave < (int)octaves; ++octave)
            {
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                float weight = signal * gain;
                if (weight > 1f)
                {
                    weight = 1f;
                }
                else if (weight < 0f)
                {
                    weight = 0f;
                }
                signal = offset - MathF.Abs(Basis(basis, BlenderNoiseForm.Signed, x, y, z));
                signal *= signal;
                signal *= weight;
                result += signal * power;
                power *= powerStep;
            }
            return result;
        }

        // Variable lacunarity noise: the noise of the second basis at a point that the noise of the first has moved
        public static float DistortedNoise(float x, float y, float z, float distortion, BlenderNoiseBasis distortionBasis, BlenderNoiseBasis basis)
        {
            // A random vector, scaled by the distortion
            float offsetX = Basis(distortionBasis, BlenderNoiseForm.Signed, x + 13.5f, y + 13.5f, z + 13.5f) * distortion;
            float offsetY = Basis(distortionBasis, BlenderNoiseForm.Signed, x, y, z) * distortion;
            float offsetZ = Basis(distortionBasis, BlenderNoiseForm.Signed, x - 13.5f, y - 13.5f, z - 13.5f) * distortion;
            return Basis(basis, BlenderNoiseForm.Signed, x + offsetX, y + offsetY, z + offsetZ);
        }

        // Worley's noise, not exactly (Blender's note: "not 'pure' Worley, but the results are virtually the same"): the cells
        // around the point have one feature point each, from the table of points by a hash of the cell, and the distances to the
        // four nearest of the 27 are kept. "exponent" is the exponent of the Minkowski metric, which no other metric reads.
        public static VoronoiDistances Voronoi(float x, float y, float z, VoronoiDistanceMetric metric, float exponent)
        {
            int cellX = (int)MathF.Floor(x);
            int cellY = (int)MathF.Floor(y);
            int cellZ = (int)MathF.Floor(z);

            float f1 = 1e10f;
            float f2 = 1e10f;
            float f3 = 1e10f;
            float f4 = 1e10f;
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
                        float distance = Distance(metric, offsetX, offsetY, offsetZ, exponent);
                        if (distance < f1)
                        {
                            f4 = f3;
                            f3 = f2;
                            f2 = f1;
                            f1 = distance;
                        }
                        else if (distance < f2)
                        {
                            f4 = f3;
                            f3 = f2;
                            f2 = distance;
                        }
                        else if (distance < f3)
                        {
                            f4 = f3;
                            f3 = distance;
                        }
                        else if (distance < f4)
                        {
                            f4 = distance;
                        }
                    }
                }
            }
            VoronoiDistances distances;
            distances.f1 = f1;
            distances.f2 = f2;
            distances.f3 = f3;
            distances.f4 = f4;
            return distances;
        }

        // The waveforms of the wood and the marble: 0 to 1 over a period of 2 pi
        public static float SineWave(float angle)
        {
            return 0.5f + 0.5f * MathF.Sin(angle);
        }

        public static float SawWave(float angle)
        {
            const float period = 2f * MathF.PI;
            int periods = (int)(angle / period);
            angle -= periods * period;
            if (angle < 0f)
            {
                angle += period;
            }
            return angle / period;
        }

        public static float TriangleWave(float angle)
        {
            const float period = 2f * MathF.PI;
            float periods = angle * (1f / period);
            return 1f - 2f * MathF.Abs(MathF.Floor(periods + 0.5f) - periods);
        }

        // BlenderNoise Private Methods

        // The basis in the form that is 0 to 1 for the noises of Blender, cells and the Voronoi noises (distances), whatever the
        // basis is that it is not the Perlin noises
        private static float UnsignedBasis(BlenderNoiseBasis basis, float x, float y, float z)
        {
            switch (basis)
            {
                case BlenderNoiseBasis.VoronoiF1:
                    return Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f).f1;
                case BlenderNoiseBasis.VoronoiF2:
                    return Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f).f2;
                case BlenderNoiseBasis.VoronoiF3:
                    return Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f).f3;
                case BlenderNoiseBasis.VoronoiF4:
                    return Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f).f4;
                case BlenderNoiseBasis.VoronoiF2MinusF1:
                {
                    VoronoiDistances distances = Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f);
                    return distances.f2 - distances.f1;
                }
                case BlenderNoiseBasis.VoronoiCrackle:
                {
                    // A scale and clamp of f2 - f1
                    VoronoiDistances distances = Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f);
                    float crackle = 10f * (distances.f2 - distances.f1);
                    return (crackle > 1f) ? 1f : crackle;
                }
                case BlenderNoiseBasis.CellNoise:
                    return CellNoise(x, y, z);
                default:
                    return BlenderOriginal(x, y, z);
            }
        }

        private static float Distance(VoronoiDistanceMetric metric, float x, float y, float z, float exponent)
        {
            switch (metric)
            {
                case VoronoiDistanceMetric.DistanceSquared:
                    return x * x + y * y + z * z;
                case VoronoiDistanceMetric.Manhattan:
                    return MathF.Abs(x) + MathF.Abs(y) + MathF.Abs(z);
                case VoronoiDistanceMetric.Chebychev:
                    return MathF.Max(MathF.Abs(z), MathF.Max(MathF.Abs(x), MathF.Abs(y)));
                case VoronoiDistanceMetric.MinkowskiHalf:
                {
                    float sum = MathF.Sqrt(MathF.Abs(x)) + MathF.Sqrt(MathF.Abs(y)) + MathF.Sqrt(MathF.Abs(z));
                    return sum * sum;
                }
                case VoronoiDistanceMetric.MinkowskiFour:
                {
                    x *= x;
                    y *= y;
                    z *= z;
                    return MathF.Sqrt(MathF.Sqrt(x * x + y * y + z * z));
                }
                case VoronoiDistanceMetric.Minkowski:
                    // (The C++ has the reciprocal of the exponent in double precision.)
                    return MathF.Pow(MathF.Pow(MathF.Abs(x), exponent) + MathF.Pow(MathF.Abs(y), exponent) + MathF.Pow(MathF.Abs(z), exponent), (float)(1.0 / exponent));
                default:
                    return MathF.Sqrt(x * x + y * y + z * z);
            }
        }

        // A constant in each cell of the lattice, 0 to 1, from the integer arithmetic of the hash of the three coordinates (which
        // wraps)
        private static float CellNoise(float x, float y, float z)
        {
            int cellX = (int)MathF.Floor(x);
            int cellY = (int)MathF.Floor(y);
            int cellZ = (int)MathF.Floor(z);
            unchecked
            {
                uint n = (uint)(cellX + cellY * 1301 + cellZ * 314159);
                n ^= n << 13;
                return (float)(n * (n * n * 15731u + 789221u) + 1376312589u) / 4294967296f;
            }
        }

        // Blender's own noise, 0 to 1: the gradients of the eight corners of the cell, each weighted by the cubic 1 - 3 t^2 + 2 t^3
        // of the distance to its corner along each axis, and added to a half
        private static float BlenderOriginal(float x, float y, float z)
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

            int hashNearXNearY = permutation[permutation[cellX & 255] + (cellY & 255)];
            int hashFarXNearY = permutation[permutation[(cellX + 1) & 255] + (cellY & 255)];
            int hashNearXFarY = permutation[permutation[cellX & 255] + ((cellY + 1) & 255)];
            int hashFarXFarY = permutation[permutation[(cellX + 1) & 255] + ((cellY + 1) & 255)];

            int nearZ = cellZ & 255;
            int farCellZ = (cellZ + 1) & 255;

            float noise = 0.5f;
            noise += weightNearX * weightNearY * weightNearZ * Dot(permutation[nearZ + hashNearXNearY], offsetX, offsetY, offsetZ);
            noise += weightNearX * weightNearY * weightFarZ * Dot(permutation[farCellZ + hashNearXNearY], offsetX, offsetY, farZ);
            noise += weightNearX * weightFarY * weightNearZ * Dot(permutation[nearZ + hashNearXFarY], offsetX, farY, offsetZ);
            noise += weightNearX * weightFarY * weightFarZ * Dot(permutation[farCellZ + hashNearXFarY], offsetX, farY, farZ);
            noise += weightFarX * weightNearY * weightNearZ * Dot(permutation[nearZ + hashFarXNearY], farX, offsetY, offsetZ);
            noise += weightFarX * weightNearY * weightFarZ * Dot(permutation[farCellZ + hashFarXNearY], farX, offsetY, farZ);
            noise += weightFarX * weightFarY * weightNearZ * Dot(permutation[nearZ + hashFarXFarY], farX, farY, offsetZ);
            noise += weightFarX * weightFarY * weightFarZ * Dot(permutation[farCellZ + hashFarXFarY], farX, farY, farZ);

            if (noise < 0f)
            {
                noise = 0f;
            }
            else if (noise > 1f)
            {
                noise = 1f;
            }
            return noise;
        }

        // The dot product of a row of the table of gradients with an offset
        private static float Dot(int gradientIndex, float x, float y, float z)
        {
            int row = 3 * gradientIndex;
            return BlenderNoiseTables.Gradients[row] * x + BlenderNoiseTables.Gradients[row + 1] * y + BlenderNoiseTables.Gradients[row + 2] * z;
        }

        // Perlin's improved noise of 2002, signed: the fade of 6 t^5 - 15 t^4 + 10 t^3, and a dot product with one of twelve
        // gradients (the edges of the cube) that the low four bits of the hash of a corner choose
        private static float ImprovedPerlin(float x, float y, float z)
        {
            float floorX = MathF.Floor(x);
            float floorY = MathF.Floor(y);
            float floorZ = MathF.Floor(z);
            // The unit cube that contains the point
            int cubeX = (int)floorX & 255;
            int cubeY = (int)floorY & 255;
            int cubeZ = (int)floorZ & 255;
            // The point in the cube
            x -= floorX;
            y -= floorY;
            z -= floorZ;
            float fadeX = Fade(x);
            float fadeY = Fade(y);
            float fadeZ = Fade(z);

            // The hash of the eight corners of the cube
            int a = permutation[cubeX] + cubeY;
            int aa = permutation[a] + cubeZ;
            int ab = permutation[a + 1] + cubeZ;
            int b = permutation[cubeX + 1] + cubeY;
            int ba = permutation[b] + cubeZ;
            int bb = permutation[b + 1] + cubeZ;

            // The corners blended
            return Lerp(fadeZ,
                        Lerp(fadeY,
                             Lerp(fadeX, Gradient(permutation[aa], x, y, z), Gradient(permutation[ba], x - 1, y, z)),
                             Lerp(fadeX, Gradient(permutation[ab], x, y - 1, z), Gradient(permutation[bb], x - 1, y - 1, z))),
                        Lerp(fadeY,
                             Lerp(fadeX, Gradient(permutation[aa + 1], x, y, z - 1), Gradient(permutation[ba + 1], x - 1, y, z - 1)),
                             Lerp(fadeX, Gradient(permutation[ab + 1], x, y - 1, z - 1), Gradient(permutation[bb + 1], x - 1, y - 1, z - 1))));
        }

        private static float Fade(float t)
        {
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static float Lerp(float t, float a, float b)
        {
            return a + t * (b - a);
        }

        private static float Gradient(int hash, float x, float y, float z)
        {
            // The low four bits choose one of twelve directions (four of them twice)
            int direction = hash & 15;
            float u = (direction < 8) ? x : y;
            float v = (direction < 4) ? y : ((direction == 12 || direction == 14) ? x : z);
            return (((direction & 1) == 0) ? u : -u) + (((direction & 2) == 0) ? v : -v);
        }

        // Perlin's noise of 1985, signed (the C++ has a factor of 1.5 on it): a cubic 3 t^2 - 2 t^3 between the corners' dot
        // products, and the lattice a distance of 10000 off the origin so that the integer part of a point is not negative
        private static float OriginalPerlin(float x, float y, float z)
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

            // The gradient of a corner is the row of its hash; the second copy of the permutation in the C++'s table of gradients
            // has the rows of the first, so the index may be masked
            float u = Dot(hashLowXLowY + lowZ & 255, nearX, nearY, nearZ);
            float v = Dot(hashHighXLowY + lowZ & 255, farX, nearY, nearZ);
            float a = Lerp(smoothX, u, v);
            u = Dot(hashLowXHighY + lowZ & 255, nearX, farY, nearZ);
            v = Dot(hashHighXHighY + lowZ & 255, farX, farY, nearZ);
            float b = Lerp(smoothX, u, v);
            float c = Lerp(smoothY, a, b);

            u = Dot(hashLowXLowY + highZ & 255, nearX, nearY, farZ);
            v = Dot(hashHighXLowY + highZ & 255, farX, nearY, farZ);
            a = Lerp(smoothX, u, v);
            u = Dot(hashLowXHighY + highZ & 255, nearX, farY, farZ);
            v = Dot(hashHighXHighY + highZ & 255, farX, farY, farZ);
            b = Lerp(smoothX, u, v);
            float d = Lerp(smoothY, a, b);

            return 1.5f * Lerp(smoothZ, c, d);
        }

        // The cell of an axis and the two offsets in it. The sum with 10000 is in double precision, as the C++ has it.
        private static void SetUpAxis(float coordinate, out int low, out int high, out float near, out float far)
        {
            float shifted = (float)((double)coordinate + 10000.0);
            low = (int)shifted & 255;
            high = (low + 1) & 255;
            near = shifted - (int)shifted;
            far = (float)((double)near - 1.0);
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }

        // BlenderNoise Private Members

        // The permutation twice over, so that an index of the sum of two of its entries needs no mask
        private static readonly byte[] permutation = MakeDoublePermutation();

        private static byte[] MakeDoublePermutation()
        {
            byte[] doubled = new byte[512];
            for (int i = 0; i < 512; ++i)
            {
                doubled[i] = BlenderNoiseTables.Permutation[i & 255];
            }
            return doubled;
        }
    }
}

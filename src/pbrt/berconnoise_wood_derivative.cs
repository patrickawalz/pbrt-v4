// (not in pbrt-v4) berconnoise_wood_derivative.cs
//
// The derivative of the wood of berconnoise.cs by the point, in the same way as the noises of berconnoise_derivative.cs: a function
// of its own that returns the gradient of the rings and the gradient of the grain, written out step by step along the steps of
// Wood(). Each step that moves the point (the radial wobble, the trunk) keeps the gradient of its coordinates by the point of the
// wood (a row for each of x, y and z); each step that makes a distance out of it (the rings, their variation in width, the
// rings that vary with the angle) keeps the gradient of the distance; the profile of a ring has its own slope along the distance.
//
// The footprint of a filtered wood is the size of a pixel and does not move with the point: the fade of the filter scales the
// derivative of each noise, and the samples of the rings in the footprint are each differentiated and averaged.
//
// The whole number of a ring, which picks the gain of the ring, is a constant where the point stays in the ring. The rings are
// kinked where the ring turns (the skew, the mirror, the thresholds) and have jumps where the gain changes, where the derivative
// is the one of the side that the point is on.
//
//     WoodDerivative    the gradient of the rings and of the grain of Wood() and Grain()

using System;

namespace pbrt
{
    // BerconNoiseLibrary Definition
    public static partial class BerconNoiseLibrary
    {
        // Wood Public Methods
        public static void WoodDerivative(NoisePoint p, bool filtered, NoisePoint dpdx, NoisePoint dpdy, WoodParameters wood, float grainAmount,
                                          float grainFrequency, out NoisePoint ringGradient, out NoisePoint grainGradient)
        {
            float filter = filtered ? Math.Max(dpdx.Length(), dpdy.Length()) : 0f;
            NoisePoint unitX = new NoisePoint(1f, 0f, 0f);
            NoisePoint unitY = new NoisePoint(0f, 1f, 0f);
            NoisePoint unitZ = new NoisePoint(0f, 0f, 1f);

            // The radial wobble: x and then y of the point are moved by a simplex noise of the point (y by the noise of the moved x)
            float radialScale = NoiseScale(filtered, filter * wood.radialFrequency);
            float radialX = p.x * wood.radialFrequency;
            float radialZ = p.z * wood.radialZ;
            float seedFirst = wood.randomSeed - 1.125f;
            float seedSecond = wood.randomSeed + 1.125f;
            NoisePoint firstSlope = SimplexDerivative(radialX, p.y * wood.radialFrequency, radialZ, seedFirst);
            float movedX = p.x + radialScale * Simplex(radialX, p.y * wood.radialFrequency, radialZ, seedFirst) * wood.radialStrength;
            float scaleStrength = radialScale * wood.radialStrength;
            NoisePoint rowX1 = new NoisePoint(1f + scaleStrength * firstSlope.x * wood.radialFrequency, scaleStrength * firstSlope.y * wood.radialFrequency,
                                              scaleStrength * firstSlope.z * wood.radialZ);

            NoisePoint secondSlope = SimplexDerivative(movedX * wood.radialFrequency, p.y * wood.radialFrequency, radialZ, seedSecond);
            float movedY = p.y + radialScale * Simplex(movedX * wood.radialFrequency, p.y * wood.radialFrequency, radialZ, seedSecond) * wood.radialStrength;
            NoisePoint rowY1 = unitY + (rowX1 * (secondSlope.x * wood.radialFrequency) + unitY * (secondSlope.y * wood.radialFrequency) +
                                        unitZ * (secondSlope.z * wood.radialZ)) * scaleStrength;
            NoisePoint rowZ1 = unitZ;

            // The trunk, which leans one way and the next along its length
            float trunkScale = NoiseScale(filtered, filter * wood.trunkFrequency);
            float trunkZ = p.z * wood.trunkFrequency;
            float angle = trunkScale * Simplex(trunkZ, wood.randomSeed + 3f) * MathF.PI;
            float angleSlope = trunkScale * SimplexDerivative(trunkZ, wood.randomSeed + 3f).x * MathF.PI * wood.trunkFrequency;
            float length = trunkScale * Simplex(trunkZ, wood.randomSeed - 5.5f) * wood.trunkStrength;
            float lengthSlope = trunkScale * SimplexDerivative(trunkZ, wood.randomSeed - 5.5f).x * wood.trunkStrength * wood.trunkFrequency;
            float cosine = MathF.Cos(angle);
            float sine = MathF.Sin(angle);
            NoisePoint rowX2 = rowX1 + unitZ * (cosine * lengthSlope - sine * length * angleSlope);
            NoisePoint rowY2 = rowY1 + unitZ * (sine * lengthSlope + cosine * length * angleSlope);
            NoisePoint rowZ2 = unitZ;
            NoisePoint trunked = new NoisePoint(movedX + cosine * length, movedY + sine * length, p.z);

            // The grain is of the point halfway between the wobbled point and the trunked point
            grainGradient = default;
            if (grainAmount > 0.001f)
            {
                NoisePoint grainPoint = new NoisePoint(0.5f * (movedX + trunked.x), 0.5f * (movedY + trunked.y), p.z);
                NoisePoint slope = GrainDerivative(grainPoint, grainAmount, grainFrequency);
                grainGradient = (rowX1 + rowX2) * (0.5f * slope.x) + (rowY1 + rowY2) * (0.5f * slope.y) + (rowZ1 + rowZ2) * (0.5f * slope.z);
            }

            // The rings of the trunked point
            float angularScale = NoiseScale(filtered, filter * wood.angleFrequency);
            NoisePoint ringSlope = default;
            if (!filtered)
            {
                NoisePoint scaled = trunked;
                float distance = RingDistanceDerivative(ref scaled, wood, out NoisePoint distanceSlope);
                // The rings of a noise scale the point down, and the rings that vary with the angle are of the scaled point
                float scale = wood.woodType == WoodParameters.WoodType.Perlin || wood.woodType == WoodParameters.WoodType.Simplex ? 0.05f : 1f;
                NoisePoint angularSlope = PerlinDerivative(scaled.x * wood.angleFrequency, scaled.y * wood.angleFrequency, scaled.z * wood.angleFrequency * 0.5f,
                                                           wood.randomSeed + 10.6f);
                NoisePoint angularGradient = new NoisePoint(angularSlope.x * wood.angleFrequency * scale, angularSlope.y * wood.angleFrequency * scale,
                                                            angularSlope.z * wood.angleFrequency * 0.5f * scale);
                float angular = Perlin(scaled.x * wood.angleFrequency, scaled.y * wood.angleFrequency, scaled.z * wood.angleFrequency * 0.5f,
                                       wood.randomSeed + 10.6f);
                ringSlope = RingSlope(distance, distanceSlope, angular, angularGradient, wood);
            }
            else
            {
                NoisePoint angularSlope = PerlinDerivative(trunked.x * wood.angleFrequency, trunked.y * wood.angleFrequency, trunked.z * wood.angleFrequency * 0.5f,
                                                           wood.randomSeed + 10.6f);
                NoisePoint angularGradient = new NoisePoint(angularScale * angularSlope.x * wood.angleFrequency, angularScale * angularSlope.y * wood.angleFrequency,
                                                            angularScale * angularSlope.z * wood.angleFrequency * 0.5f);
                float angular = angularScale * Perlin(trunked.x * wood.angleFrequency, trunked.y * wood.angleFrequency, trunked.z * wood.angleFrequency * 0.5f,
                                                      wood.randomSeed + 10.6f);

                float samplesPerSide = wood.samples;
                NoisePoint corner = trunked + dpdx * -0.5f + dpdy * -0.5f;
                for (int i = 0; i < wood.samples; ++i)
                {
                    for (int j = 0; j < wood.samples; ++j)
                    {
                        NoisePoint sample = corner + dpdx * ((i + 0.5f) / samplesPerSide) + dpdy * ((j + 0.5f) / samplesPerSide);
                        float distance = RingDistanceDerivative(ref sample, wood, out NoisePoint distanceSlope);
                        ringSlope = ringSlope + RingSlope(distance, distanceSlope, angular, angularGradient, wood);
                    }
                }
                ringSlope = ringSlope * (1f / (wood.samples * wood.samples));
            }
            ringGradient = rowX2 * ringSlope.x + rowY2 * ringSlope.y + rowZ2 * ringSlope.z;
        }

        // The grain of a wood: the fBm of the point (4 octaves, lacunarity 2, hurst 0.5), smoothed to an amount of it. The octaves of a
        // point p have the gradient of the Perlin noise at 2^i p, times the power of the octave and the 2^i of its scale.
        public static NoisePoint GrainDerivative(NoisePoint p, float amount, float frequency)
        {
            NoisePoint scaled = new NoisePoint(p.x * frequency, p.y * frequency, p.z * frequency * 0.05f);
            float grain = (GenericFractionalBrownianMotion(scaled, 4f, 2f, 0.5f) + 1f) * 0.5f;
            float low = 1f - amount;
            float ratio = (grain - low) / (1f - low);
            if (ratio < 0f || ratio > 1f)
            {
                return default;
            }
            float smoothSlope = 6f * ratio * (1f - ratio) / (1f - low);

            float powerStep = MathF.Pow(2f, -0.5f);
            float power = 1f;
            float scale = 1f;
            NoisePoint sum = default;
            NoisePoint octave = scaled;
            for (int i = 0; i < 4; ++i)
            {
                sum = sum + PerlinDerivative(octave.x, octave.y, octave.z) * (power * scale);
                power *= powerStep;
                scale *= 2f;
                octave = octave * 2f;
            }
            // The fBm is already halved and raised by 1 (to 0 to 1), and Grain() does the same again: a quarter of the sum
            float factor = 0.25f * smoothSlope;
            return new NoisePoint(sum.x * factor * frequency, sum.y * factor * frequency, sum.z * factor * frequency * 0.05f);
        }

        // Simplex Public Methods
        public static NoisePoint SimplexDerivative(float x)
        {
            int first = FastFloor(x);
            float x0 = x - first;
            float x1 = x0 - 1f;
            return new NoisePoint((1f / 2.53125f) * (SimplexPointDerivative(x0, first) + SimplexPointDerivative(x1, first + 1)), 0f, 0f);
        }

        // The gradient of one ring of the wood by a point (the distance of the rings, in the point that it is a distance of): the slope of the
        // profile of the ring by the distance, times the gradient of the distance after the variation in width and the rings that vary with the angle
        private static NoisePoint RingSlope(float distance, NoisePoint distanceSlope, float angular, NoisePoint angularGradient, WoodParameters wood)
        {
            // The variation of the width: the distance plus a simplex noise of the distance
            float widthSlope = 1f + SimplexDerivative(distance + wood.randomSeed * 2f).x * wood.widthVariation;
            float varied = distance + Simplex(distance + wood.randomSeed * 2f) * wood.widthVariation;
            NoisePoint variedSlope = distanceSlope * widthSlope;

            // The rings that vary with the angle: a smoothstep of the distance, clamped to the angle radius, times the angular noise
            float ratio = Math.Min(varied, wood.angleRadius) / wood.angleRadius;
            NoisePoint clampedSlope = varied > wood.angleRadius ? default : variedSlope * (1f / wood.angleRadius);
            float smooth = SmoothStep(ratio);
            float smoothSlope = 6f * ratio * (1f - ratio);
            NoisePoint angleSlope = (clampedSlope * (smoothSlope * angular) + angularGradient * smooth) * wood.angleStrength;
            float total = varied + smooth * angular * wood.angleStrength;

            return (variedSlope + angleSlope) * RingProfileSlope(total, wood);
        }

        // The distance that the rings are rings of, and its gradient by the point passed in (before the scaling that the rings of a noise
        // make of it; "p" is scaled as in RingDistance())
        private static float RingDistanceDerivative(ref NoisePoint p, WoodParameters wood, out NoisePoint slope)
        {
            switch (wood.woodType)
            {
                case WoodParameters.WoodType.Radial:
                {
                    float distance = MathF.Sqrt(p.x * p.x + p.y * p.y);
                    slope = distance > 0f ? new NoisePoint(p.x / distance, p.y / distance, 0f) : default;
                    return distance;
                }
                case WoodParameters.WoodType.Perlin:
                {
                    p = p * 0.05f;
                    slope = PerlinDerivative(p.x, p.y, p.z, wood.randomSeed - 7.1f) * (30f * 0.05f);
                    return (Perlin(p.x, p.y, p.z, wood.randomSeed - 7.1f) + 1f) / 0.5f * 15f;
                }
                case WoodParameters.WoodType.Simplex:
                {
                    p = p * 0.05f;
                    slope = SimplexDerivative(p.x, p.y, p.z, wood.randomSeed + 3.15f) * (30f * 0.05f);
                    return (Simplex(p.x, p.y, p.z, wood.randomSeed + 3.15f) + 1f) / 0.5f * 15f;
                }
                default:
                {
                    slope = new NoisePoint(p.x < 0f ? -1f : 1f, 0f, 0f);
                    return p.x < 0f ? -p.x : p.x;
                }
            }
        }

        // The slope of the profile of a ring by its distance: the fraction of the ring, skewed, mirrored and smoothed to the thresholds, times the gain
        private static float RingProfileSlope(float distance, WoodParameters wood)
        {
            float whole = (float)(int)distance;
            float fraction = distance - whole;

            float skewed;
            float skewedSlope;
            if (fraction < wood.skew)
            {
                skewed = fraction * 0.5f / wood.skew;
                skewedSlope = 0.5f / wood.skew;
            }
            else
            {
                skewed = fraction * 0.5f / (1f - wood.skew) - wood.skew * (0.5f / (1f - wood.skew)) + 0.5f;
                skewedSlope = 0.5f / (1f - wood.skew);
            }

            float mirrored = skewed * 2f;
            float mirroredSlope = skewedSlope * 2f;
            if (mirrored > 1f)
            {
                mirrored = 2f - mirrored;
                mirroredSlope = -mirroredSlope;
            }

            float width = wood.highThreshold - wood.lowThreshold;
            float ratio = (mirrored - wood.lowThreshold) / width;
            float smoothSlope = 0f;
            if (ratio >= 0f && ratio <= 1f)
            {
                smoothSlope = 6f * ratio * (1f - ratio) / width * mirroredSlope;
            }

            float gain = (Simplex((whole + wood.randomSeed) * 314.134f) + 1f) * 0.5f;
            return smoothSlope * ((1f - wood.gainVariation) + gain * wood.gainVariation);
        }

        // What a filtered noise is multiplied by (see FilteredSimplex() and the others): 1 when the wood is not filtered
        private static float NoiseScale(bool filtered, float footprint)
        {
            if (!filtered)
            {
                return 1f;
            }
            float fade = FilterFade(footprint);
            return fade >= 0.9999f ? 0f : 1f - fade;
        }

        // The corner of a one dimensional simplex noise: t^4 g x with t = 1 - x^2, which has g t^3 (t - 8 x^2) for its derivative
        private static float SimplexPointDerivative(float x, int i)
        {
            float t = 1f - x * x;
            int h = permutation[i & 255] & 15;
            float gradient = 1f + (h & 7);
            if ((h & 8) != 0)
            {
                gradient = -gradient;
            }
            return gradient * t * t * t * (t - 8f * x * x);
        }
    }
}

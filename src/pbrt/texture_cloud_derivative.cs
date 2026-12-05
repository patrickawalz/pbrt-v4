// (not in pbrt-v4) texture_cloud_derivative.cs
//
// The derivative of the cloud texture of texture_math.cs by the point of its mapping, written along the steps of Evaluate():
//
//     q = p + turbulence amount * T(p)        T is a noise vector of the point, three sums of octaves of Perlin noise (pbrt.Noise(), with its
//                                             gradient in closed form), faded toward the base of the cloud and scaled by a noise mask
//     amount = shape(q)                       the hemisphere (1 - distance from its centre / radius, with the base that fades out), or 0 or 1
//                                             for the spheres, where the slope is 0
//     value = min((amount 10^0.7)^sharpness, 1)
//
// The gradient of q by p is the unit matrix plus the turbulence amount times the gradient of each component of T; the gradient of the value
// is the slope of the value by the amount times the gradient of the shape at q, laid on the rows of that matrix. Where the value is clamped
// to 1 or the amount is 0 the slope is 0.

using System;

namespace pbrt
{
    public sealed unsafe partial class FloatCloudTexture
    {
        public override bool HasAnalyticDerivatives() { return true; }

        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            TexCoord3D c = mapping.Map(ctx);
            Vector3f gradient = CloudGradient(c.p, out Float value);
            Vector3f dpdu = default, dpdv = default;
            mapping.MapDerivatives(ctx, directions, dfdu != null ? &dpdu : null, dfdv != null ? &dpdv : null);
            if (dfdu != null)
            {
                *dfdu = pbrt.Dot(gradient, dpdu);
            }
            if (dfdv != null)
            {
                *dfdv = pbrt.Dot(gradient, dpdv);
            }
            return value;
        }

        // The gradient of the value by the point, and the value
        private Vector3f CloudGradient(Point3f p, out Float value)
        {
            // The turbulence and the gradient of each of its components
            CloudTurbulenceGradient(p, firstNoiseScale, numOctaves, out Vector3f turbulence, out Vector3f gradientX, out Vector3f gradientY, out Vector3f gradientZ);
            Point3f q = p + turbulenceAmount * turbulence;
            Vector3f rowX = new Vector3f(1, 0, 0) + turbulenceAmount * gradientX;
            Vector3f rowY = new Vector3f(0, 1, 0) + turbulenceAmount * gradientY;
            Vector3f rowZ = new Vector3f(0, 0, 1) + turbulenceAmount * gradientZ;

            Float amount = CloudShape(q);
            value = std.min((Float)Math.Pow(amount * Math.Pow(10, .7), sharpness), 1);
            if (value >= 1 || amount <= 0)
            {
                return new Vector3f(0, 0, 0);
            }
            Vector3f shapeGradient = CloudShapeGradient(q);
            Float slope = (Float)(sharpness * Math.Pow(amount * Math.Pow(10, .7), sharpness - 1) * Math.Pow(10, .7));
            return slope * (shapeGradient.x * rowX + shapeGradient.y * rowY + shapeGradient.z * rowZ);
        }

        // The gradient of the sum of octaves of noise (CloudNoise()) of a point that is "scale" times the point of the texture, plus a constant
        private Vector3f CloudNoiseGradient(Point3f c, Float scale, Float omegaValue, int octaves)
        {
            Vector3f sum = new Vector3f(0, 0, 0);
            Float lambda = 1, o = 1;
            for (int i = 0; i < octaves; ++i)
            {
                Vector3f gradient;
                pbrt.Noise(new Point3f(lambda * c.x, lambda * c.y, lambda * c.z), &gradient);
                sum = sum + gradient * (o * lambda * scale);
                lambda *= 1.99f;
                o *= omegaValue;
            }
            return sum;
        }

        // The steps of CloudTurbulence() with the gradient of each of the three components of the result
        private void CloudTurbulenceGradient(Point3f p, Float noiseScale, int octaves, out Vector3f turbulence, out Vector3f gradientX, out Vector3f gradientY,
                                             out Vector3f gradientZ)
        {
            Point3f c0 = new Point3f(p.x / noiseScale, p.y / noiseScale, p.z / noiseScale);
            Point3f c1 = c0 + new Vector3f(noiseOffset, noiseOffset, noiseOffset);
            Point3f c2 = c1 + new Vector3f(noiseOffset, noiseOffset, noiseOffset);

            // The mask that scales the turbulence, and its gradient where it does not clamp
            Float noiseAmount = 1;
            Vector3f amountGradient = new Vector3f(0, 0, 0);
            if (variability < 1)
            {
                Point3f maskPoint = p + new Vector3f(noiseOffset * 4f, 0, 0);
                Float raw = (1 - variability) * 1 + variability * NoiseMask(maskPoint);
                noiseAmount = pbrt.Clamp(raw, 0, 1);
                if (raw > 0 && raw < 1)
                {
                    Vector3f maskGradient;
                    pbrt.Noise(new Point3f(maskPoint.x / radius * 1.4f, maskPoint.y / radius * 1.4f, maskPoint.z / radius * 1.4f), &maskGradient);
                    amountGradient = maskGradient * (variability * 1.4f / radius);
                }
            }

            Float valueX = CloudNoise(c0, omega, octaves) - 0.15f;
            Float valueY = CloudNoise(c1, omega, octaves) - 0.15f;
            Float valueZ = -CloudNoise(c2, omega, octaves);
            Float inverse = 1 / noiseScale;
            Vector3f slopeX = CloudNoiseGradient(c0, inverse, omega, octaves);
            Vector3f slopeY = CloudNoiseGradient(c1, inverse, omega, octaves);
            Vector3f slopeZ = -1f * CloudNoiseGradient(c2, inverse, omega, octaves);

            // The base of the cloud: the turbulence along z fades out toward it
            if (p.z < sphereCentre.z + baseFadeDistance)
            {
                Float fade = (p.z - sphereCentre.z) / (2f * baseFadeDistance);
                slopeZ = slopeZ * fade + new Vector3f(0, 0, valueZ / (2f * baseFadeDistance));
                valueZ *= fade;
            }

            turbulence = new Vector3f(valueX * noiseAmount, valueY * noiseAmount, valueZ * noiseAmount);
            gradientX = slopeX * noiseAmount + valueX * amountGradient;
            gradientY = slopeY * noiseAmount + valueY * amountGradient;
            gradientZ = slopeZ * noiseAmount + valueZ * amountGradient;
        }

        // The gradient of the amount of CloudShape() by the point: the spheres are 0 or 1, the hemisphere falls with the distance from its centre
        // and has the base that fades out
        private Vector3f CloudShapeGradient(Point3f q)
        {
            Vector3f zero = new Vector3f(0, 0, 0);
            if (numSpheres > 0)
            {
                return zero;
            }
            Vector3f fromCentre = q - sphereCentre;
            Float length = pbrt.Length(fromCentre);
            Float amount = 1 - length / radius;
            if (amount < 0 || length == 0)
            {
                return zero;
            }
            Vector3f gradient = fromCentre * (-1f / (length * radius));
            if (q.z < sphereCentre.z)
            {
                if (q.z < sphereCentre.z - radius * 0.4f)
                {
                    return zero;
                }
                Float angle = (fromCentre.z + baseFadeDistance) / baseFadeDistance * MathF.PI * 0.5f;
                Float fade = 1 - MathF.Cos(angle);
                Float fadeSlope = MathF.Sin(angle) * MathF.PI * 0.5f / baseFadeDistance;
                gradient = gradient * fade + new Vector3f(0, 0, amount * fadeSlope);
            }
            return gradient;
        }
    }
}

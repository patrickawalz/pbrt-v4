// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/color.h, color.cpp, devices/cpu/color.isph, color.ispc, math.isph, vec.isph)

using System;

namespace Oidn
{
    // Minimal three-component float vector (ispc vec3f)
    public struct vec3f
    {
        public float x, y, z;

        public vec3f(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public vec3f(float v)
        {
            this.x = v;
            this.y = v;
            this.z = v;
        }

        public static vec3f operator *(vec3f a, float s)
        {
            return new vec3f(a.x * s, a.y * s, a.z * s);
        }

        public static vec3f operator +(vec3f a, float s)
        {
            return new vec3f(a.x + s, a.y + s, a.z + s);
        }

        public static vec3f operator -(vec3f a, float s)
        {
            return new vec3f(a.x - s, a.y - s, a.z - s);
        }
    }

    public static class MathFunctions
    {
        public const float pos_max = float.MaxValue;

        // Maps nan to zero
        public static float nan_to_zero(float x)
        {
            return float.IsNaN(x) ? 0.0f : x;
        }

        public static vec3f nan_to_zero(vec3f v)
        {
            return new vec3f(nan_to_zero(v.x), nan_to_zero(v.y), nan_to_zero(v.z));
        }

        public static float clamp(float x, float minVal, float maxVal)
        {
            return Math.Min(Math.Max(x, minVal), maxVal);
        }

        public static vec3f clamp(vec3f v, float minVal, float maxVal)
        {
            return new vec3f(clamp(v.x, minVal, maxVal), clamp(v.y, minVal, maxVal), clamp(v.z, minVal, maxVal));
        }

        public static vec3f max(vec3f v, float s)
        {
            return new vec3f(Math.Max(v.x, s), Math.Max(v.y, s), Math.Max(v.z, s));
        }

        public static vec3f min(vec3f v, float s)
        {
            return new vec3f(Math.Min(v.x, s), Math.Min(v.y, s), Math.Min(v.z, s));
        }
    }

    public sealed unsafe class TransferFunction
    {
        public enum Type
        {
            Linear,
            SRGB,
            PU,
            Log
        }

        public const float yMax = 65504.0f; // maximum HDR value

        public Type type;
        public float* inputScalePtr = null;
        public float inputScale = 1.0f;
        public float outputScale = 1.0f;
        public float normScale = 1.0f;
        public float rcpNormScale = 1.0f;

        private static class SRGB
        {
            public const float a = 12.92f;
            public const float b = 1.055f;
            public const float c = 1.0f / 2.4f;
            public const float d = -0.055f;
            public const float y0 = 0.0031308f;
            public const float x0 = 0.04045f;

            public static float forward(float y)
            {
                if (y <= y0)
                {
                    return a * y;
                }
                else
                {
                    return b * MathF.Pow(y, c) + d;
                }
            }

            public static float inverse(float x)
            {
                if (x <= x0)
                {
                    return x / a;
                }
                else
                {
                    return MathF.Pow((x - d) / b, 1.0f / c);
                }
            }
        }

        private static class PU
        {
            // Fit of PU2 curve normalized at 100 cd/m^2
            // [Aydin et al., 2008, "Extending Quality Metrics to Full Luminance Range Images"]
            public const float a = 1.41283765e+03f;
            public const float b = 1.64593172e+00f;
            public const float c = 4.31384981e-01f;
            public const float d = -2.94139609e-03f;
            public const float e = 1.92653254e-01f;
            public const float f = 6.26026094e-03f;
            public const float g = 9.98620152e-01f;
            public const float y0 = 1.57945760e-06f;
            public const float y1 = 3.22087631e-02f;
            public const float x0 = 2.23151711e-03f;
            public const float x1 = 3.70974749e-01f;

            public static float forward(float y)
            {
                if (y <= y0)
                {
                    return a * y;
                }
                else if (y <= y1)
                {
                    return b * MathF.Pow(y, c) + d;
                }
                else
                {
                    return e * MathF.Log(y + f) + g;
                }
            }

            public static float inverse(float x)
            {
                if (x <= x0)
                {
                    return x / a;
                }
                else if (x <= x1)
                {
                    return MathF.Pow((x - d) / b, 1.0f / c);
                }
                else
                {
                    return MathF.Exp((x - g) / e) - f;
                }
            }
        }

        public TransferFunction(Type type = Type.Linear)
        {
            this.type = type;

            vec3f xMaxVec = forward(new vec3f(yMax));
            float xMax = Math.Max(Math.Max(xMaxVec.x, xMaxVec.y), xMaxVec.z);
            normScale = (float)(1.0 / xMax);
            rcpNormScale = xMax;
        }

        public Type getType()
        {
            return type;
        }

        public void setInputScale(float inputScale)
        {
            this.inputScalePtr = null;
            this.inputScale = inputScale;
            this.outputScale = (inputScale != 0.0f) ? (1.0f / inputScale) : 0.0f;
        }

        public void setInputScale(float* inputScalePtr)
        {
            this.inputScalePtr = inputScalePtr;
            this.inputScale = 1.0f;
            this.outputScale = 1.0f;
        }

        public float getInputScale()
        {
            return (inputScalePtr != null) ? *inputScalePtr : inputScale;
        }

        public float getOutputScale()
        {
            if (inputScalePtr != null)
            {
                float inputScale = *inputScalePtr;
                return (inputScale != 0.0f) ? (1.0f / inputScale) : 0.0f;
            }
            return outputScale;
        }

        public vec3f forward(vec3f y)
        {
            switch (type)
            {
            case Type.Linear:
                return y;
            case Type.SRGB:
                return new vec3f(SRGB.forward(y.x), SRGB.forward(y.y), SRGB.forward(y.z));
            case Type.PU:
                return new vec3f(PU.forward(y.x), PU.forward(y.y), PU.forward(y.z)) * normScale;
            case Type.Log:
                return new vec3f(MathF.Log(y.x + 1.0f), MathF.Log(y.y + 1.0f), MathF.Log(y.z + 1.0f)) * normScale;
            default:
                return new vec3f(0.0f);
            }
        }

        public vec3f inverse(vec3f x)
        {
            switch (type)
            {
            case Type.Linear:
                return x;
            case Type.SRGB:
                return new vec3f(SRGB.inverse(x.x), SRGB.inverse(x.y), SRGB.inverse(x.z));
            case Type.PU:
                return new vec3f(PU.inverse(x.x * rcpNormScale), PU.inverse(x.y * rcpNormScale), PU.inverse(x.z * rcpNormScale));
            case Type.Log:
                return new vec3f(MathF.Exp(x.x * rcpNormScale) - 1.0f, MathF.Exp(x.y * rcpNormScale) - 1.0f, MathF.Exp(x.z * rcpNormScale) - 1.0f);
            default:
                return new vec3f(0.0f);
            }
        }

        // Computes the luminance of an RGB color
        public static float luminance(vec3f c)
        {
            return 0.212671f * c.x + 0.715160f * c.y + 0.072169f * c.z;
        }
    }
}

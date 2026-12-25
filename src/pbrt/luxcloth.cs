// (not in pbrt-v4) luxcloth.cs
//
// The cloth material of SuperLuxCore (src/slg/materials/cloth.cpp), after
//
//   Kavita Bala, Steve Marschner and colleagues' woven cloth model as implemented in Lux from
//   Piti Irawan, Steve Marschner, "Specular Reflection from Woven Cloth", ACM Trans. Graph. 31, 1 (2012)
//
// A weave is a tile of yarn segments (the warp running one way, the weft the other); the tile of a preset is looked up from the
// (u, v) of the point, repeated "repeat_u" and "repeat_v" times, and a segment is a filament (a bundle of fibers along it) or a
// staple (a twisted one, psi not 0). The specular reflection of a segment is evaluated from its ellipse, parabola or hyperbola
// spine (the radius of curvature), the highlight and the attenuation, and noise (the correlated Perlin noise and the pseudo
// random TEA hash of the position) varies the inclination of the segment and the scale of the highlight. The diffuse part is the
// kd of the yarn that the point is on, and the lobe is Lambertian sampled: f = (kd + ks scale E) / pi.
//
// The six presets and the numbers of their weaves and yarns are those of cloth.cpp: "denim", "silk_shantung", "silk_charmeuse",
// "cotton_twill", "wool_gabardine" (and "wool_garbardine", its old misspelling) and "polyester_lining_cloth". The scale of the
// specular term is calibrated for each preset by the mean of E over 100000 pairs of cosine-distributed directions and random
// points of the tile, so that it averages one.
//
// The model is symmetric in its two directions (they only enter through the half vector, the phase function and the
// attenuation), so the transport mode does not matter. Scattering is depolarising.

using System;

namespace pbrt
{
    // LuxClothPreset Definition: slg::ocl::ClothPreset, in the order of the tables
    public enum LuxClothPreset
    {
        Denim,
        SilkShantung,
        SilkCharmeuse,
        CottonTwill,
        WoolGabardine,
        Polyester
    }

    // LuxYarn Definition: slg::ocl::Yarn
    public struct LuxYarn
    {
        public LuxYarn(Float psi, Float umax, Float kappa, Float width, Float length, Float centerU, Float centerV, bool warp)
        {
            this.psi = psi;
            this.umax = umax;
            this.kappa = kappa;
            this.width = width;
            this.length = length;
            this.centerU = centerU;
            this.centerV = centerV;
            this.warp = warp;
        }

        // The fiber twist angle, the maximum inclination angle, the curvature of the spine, the width and the length of the segment
        // rectangle, the center of the segment in the tile (0 <= u, v <= 1, the lower left corner of the pattern is 0, 0), and
        // whether it is of the warp (the weft otherwise)
        public Float psi, umax, kappa, width, length, centerU, centerV;
        public bool warp;
    }

    // LuxWeave Definition: slg::ocl::WeaveConfig
    public struct LuxWeave
    {
        public LuxWeave(int tileWidth, int tileHeight, Float alpha, Float beta, Float ss, Float hWidth, Float warpArea, Float weftArea,
                        Float fineness, Float dWarpUmaxOverDWarp, Float dWarpUmaxOverDWeft, Float dWeftUmaxOverDWarp,
                        Float dWeftUmaxOverDWeft, Float period)
        {
            this.tileWidth = tileWidth;
            this.tileHeight = tileHeight;
            this.alpha = alpha;
            this.beta = beta;
            this.ss = ss;
            this.hWidth = hWidth;
            this.warpArea = warpArea;
            this.weftArea = weftArea;
            this.fineness = fineness;
            this.dWarpUmaxOverDWarp = dWarpUmaxOverDWarp;
            this.dWarpUmaxOverDWeft = dWarpUmaxOverDWeft;
            this.dWeftUmaxOverDWarp = dWeftUmaxOverDWarp;
            this.dWeftUmaxOverDWeft = dWeftUmaxOverDWeft;
            this.period = period;
        }

        // The size of the weave pattern, the uniform and the forward scattering parameters, the filament smoothing, the width of
        // the highlight, the areas of the warp and the weft, and the noise parameters
        public int tileWidth, tileHeight;
        public Float alpha, beta, ss, hWidth, warpArea, weftArea, fineness;
        public Float dWarpUmaxOverDWarp, dWarpUmaxOverDWeft, dWeftUmaxOverDWarp, dWeftUmaxOverDWeft, period;
    }

    // LuxWeaves Definition: the tables of cloth.cpp
    public static class LuxWeaves
    {
        public static readonly LuxWeave[] Weaves = new LuxWeave[]
        {
            // DenimWeave
            new LuxWeave(3, 6, 0.01f, 4.0f, 0.0f, 0.5f, 5.0f, 1.0f, 3.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f),
            // SilkShantungWeave
            new LuxWeave(6, 8, 0.02f, 1.5f, 0.5f, 0.5f, 8.0f, 16.0f, 0.0f, 20.0f, 20.0f, 10.0f, 10.0f, 500.0f),
            // SilkCharmeuseWeave
            new LuxWeave(5, 10, 0.02f, 7.3f, 0.5f, 0.5f, 9.0f, 1.0f, 3.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f),
            // CottonTwillWeave
            new LuxWeave(4, 8, 0.01f, 4.0f, 0.0f, 0.5f, 6.0f, 2.0f, 4.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f),
            // WoolGabardineWeave
            new LuxWeave(6, 9, 0.01f, 4.0f, 0.0f, 0.5f, 12.0f, 6.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f),
            // PolyesterWeave
            new LuxWeave(2, 2, 0.015f, 4.0f, 0.5f, 0.5f, 1.0f, 1.0f, 0.0f, 8.0f, 8.0f, 6.0f, 6.0f, 50.0f)
        };

        public static readonly LuxYarn[][] Yarns = new LuxYarn[][]
        {
            // DenimYarn[8]
            new LuxYarn[]
            {
                new LuxYarn(-30, 12, 0, 1, 5, 0.1667f, 0.75f, true),
                new LuxYarn(-30, 12, 0, 1, 5, 0.1667f, -0.25f, true),
                new LuxYarn(-30, 12, 0, 1, 5, 0.5f, 1.0833f, true),
                new LuxYarn(-30, 12, 0, 1, 5, 0.5f, 0.0833f, true),
                new LuxYarn(-30, 12, 0, 1, 5, 0.8333f, 0.4167f, true),
                new LuxYarn(-30, 38, 0, 1, 1, 0.1667f, 0.25f, false),
                new LuxYarn(-30, 38, 0, 1, 1, 0.5f, 0.5833f, false),
                new LuxYarn(-30, 38, 0, 1, 1, 0.8333f, 0.9167f, false)
            },
            // SilkShantungYarn[5]
            new LuxYarn[]
            {
                new LuxYarn(0, 50, -0.5f, 2, 4, 0.3333f, 0.25f, true),
                new LuxYarn(0, 50, -0.5f, 2, 4, 0.8333f, 0.75f, true),
                new LuxYarn(0, 23, -0.3f, 4, 4, 0.3333f, 0.75f, false),
                new LuxYarn(0, 23, -0.3f, 4, 4, -0.1667f, 0.25f, false),
                new LuxYarn(0, 23, -0.3f, 4, 4, 0.8333f, 0.25f, false)
            },
            // SilkCharmeuseYarn[14]
            new LuxYarn[]
            {
                new LuxYarn(0, 40, 2, 1, 9, 0.1f, 0.45f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.3f, 1.05f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.3f, 0.05f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.5f, 0.65f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.5f, -0.35f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.7f, 1.25f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.7f, 0.25f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.9f, 0.85f, true),
                new LuxYarn(0, 40, 2, 1, 9, 0.9f, -0.15f, true),
                new LuxYarn(0, 60, 0, 1, 1, 0.1f, 0.95f, false),
                new LuxYarn(0, 60, 0, 1, 1, 0.3f, 0.55f, false),
                new LuxYarn(0, 60, 0, 1, 1, 0.5f, 0.15f, false),
                new LuxYarn(0, 60, 0, 1, 1, 0.7f, 0.75f, false),
                new LuxYarn(0, 60, 0, 1, 1, 0.9f, 0.35f, false)
            },
            // CottonTwillYarn[10]
            new LuxYarn[]
            {
                new LuxYarn(-30, 24, 0, 1, 6, 0.125f, 0.375f, true),
                new LuxYarn(-30, 24, 0, 1, 6, 0.375f, 1.125f, true),
                new LuxYarn(-30, 24, 0, 1, 6, 0.375f, 0.125f, true),
                new LuxYarn(-30, 24, 0, 1, 6, 0.625f, 0.875f, true),
                new LuxYarn(-30, 24, 0, 1, 6, 0.625f, -0.125f, true),
                new LuxYarn(-30, 24, 0, 1, 6, 0.875f, 0.625f, true),
                new LuxYarn(-30, 36, 0, 2, 1, 0.125f, 0.875f, false),
                new LuxYarn(-30, 36, 0, 2, 1, 0.375f, 0.625f, false),
                new LuxYarn(-30, 36, 0, 2, 1, 0.625f, 0.375f, false),
                new LuxYarn(-30, 36, 0, 2, 1, 0.875f, 0.125f, false)
            },
            // WoolGabardineYarn[7]
            new LuxYarn[]
            {
                new LuxYarn(30, 30, 0, 2, 6, 0.167f, 0.667f, true),
                new LuxYarn(30, 30, 0, 2, 6, 0.500f, 1.000f, true),
                new LuxYarn(30, 30, 0, 2, 6, 0.500f, 0.000f, true),
                new LuxYarn(30, 30, 0, 2, 6, 0.833f, 0.333f, true),
                new LuxYarn(30, 30, 0, 3, 2, 0.167f, 0.167f, false),
                new LuxYarn(30, 30, 0, 3, 2, 0.500f, 0.500f, false),
                new LuxYarn(30, 30, 0, 3, 2, 0.833f, 0.833f, false)
            },
            // PolyesterYarn[4]
            new LuxYarn[]
            {
                new LuxYarn(0, 22, -0.7f, 1, 1, 0.25f, 0.25f, true),
                new LuxYarn(0, 22, -0.7f, 1, 1, 0.75f, 0.75f, true),
                new LuxYarn(0, 16, -0.7f, 1, 1, 0.25f, 0.75f, false),
                new LuxYarn(0, 16, -0.7f, 1, 1, 0.75f, 0.25f, false)
            }
        };

        public static readonly int[][] Patterns = new int[][]
        {
            // DenimPattern[3 * 6]
            new int[] { 1, 3, 8, 1, 3, 5, 1, 7, 5, 1, 4, 5, 6, 4, 5, 2, 4, 5 },
            // SilkShantungPattern[6 * 8]
            new int[]
            {
                3, 3, 3, 3, 2, 2, 3, 3, 3, 3, 2, 2, 3, 3, 3, 3, 2, 2, 3, 3, 3, 3, 2, 2,
                4, 1, 1, 5, 5, 5, 4, 1, 1, 5, 5, 5, 4, 1, 1, 5, 5, 5, 4, 1, 1, 5, 5, 5
            },
            // SilkCharmeusePattern[5 * 10]
            new int[]
            {
                10, 2, 4, 6, 8, 1, 2, 4, 6, 8, 1, 2, 4, 13, 8, 1, 2, 4, 7, 8, 1, 11, 4, 7, 8,
                1, 3, 4, 7, 8, 1, 3, 4, 7, 14, 1, 3, 4, 7, 9, 1, 3, 12, 7, 9, 1, 3, 5, 7, 9
            },
            // CottonTwillPattern[4 * 8]
            new int[]
            {
                7, 2, 4, 6, 7, 2, 4, 6, 1, 8, 4, 6, 1, 8, 4, 6,
                1, 3, 9, 6, 1, 3, 9, 6, 1, 3, 5, 10, 1, 3, 5, 10
            },
            // WoolGabardinePattern[6 * 9]
            new int[]
            {
                1, 1, 2, 2, 7, 7, 1, 1, 2, 2, 7, 7, 1, 1, 2, 2, 7, 7,
                1, 1, 6, 6, 4, 4, 1, 1, 6, 6, 4, 4, 1, 1, 6, 6, 4, 4,
                5, 5, 3, 3, 4, 4, 5, 5, 3, 3, 4, 4, 5, 5, 3, 3, 4, 4
            },
            // PolyesterPattern[2 * 2]
            new int[] { 3, 2, 1, 4 }
        };
    }

    // LuxCloth Definition: the evaluation of the weave of one preset
    public sealed class LuxCloth
    {
        // LuxCloth Public Methods
        public LuxCloth(LuxClothPreset preset, Float repeatU, Float repeatV)
        {
            this.preset = (int)preset;
            this.repeatU = repeatU;
            this.repeatV = repeatV;
            SetPreset();
        }

        public Float SpecularNormalization() { return specularNormalization; }

        // The yarn at (u, v) of the surface, with its (u, v) on the yarn, the inclination angle of the segment and the scale of
        // its highlight (that of "scale" on entry times the noise of the position)
        public LuxYarn GetYarn(Float uIn, Float vIn, out Point2f uv, out Float umax, ref Float scale)
        {
            LuxWeave weave = LuxWeaves.Weaves[preset];
            Float u = uIn * repeatU;
            int bu = (int)MathF.Floor(u);
            Float ou = u - bu;
            Float v = vIn * repeatV;
            int bv = (int)MathF.Floor(v);
            Float ov = v - bv;
            int lx = Math.Min(weave.tileWidth - 1, FloorToUInt(ou * weave.tileWidth));
            int ly = weave.tileHeight - 1 - Math.Min(weave.tileHeight - 1, FloorToUInt(ov * weave.tileHeight));

            int yarnId = LuxWeaves.Patterns[preset][lx + weave.tileWidth * ly] - 1;
            LuxYarn yarn = LuxWeaves.Yarns[preset][yarnId];

            Point2f center = new Point2f((bu + yarn.centerU) * weave.tileWidth, (bv + yarn.centerV) * weave.tileHeight);
            Point2f xy = new Point2f((ou - yarn.centerU) * weave.tileWidth, (ov - yarn.centerV) * weave.tileHeight);

            GetYarnUV(yarn, center, xy, out uv, out umax);

            // (the number of TEA iterations: the more, the better the quality of the pseudorandom floats)
            const int teaIterations = 8;

            // Random variation and the scale of the specular component
            if (weave.fineness > 0f)
            {
                // The random number generator is initialised by the location on the texture: fineness^2 seeds per unit of it
                uint index1 = ToUInt((center.x + xy.x) * weave.fineness);
                uint index2 = ToUInt((center.y + xy.y) * weave.fineness);
                Float xi = SampleTEAFloat(index1, index2, teaIterations);
                scale *= Math.Min(-MathF.Log(xi), 10f);
            }
            return yarn;
        }

        // The specular term E for the two directions
        public Float EvalSpecular(LuxYarn yarn, Point2f uv, Float umax, Vector3f wo, Vector3f wi)
        {
            // Incident and exitant directions, in the upper hemisphere
            Vector3f omI = wi;
            if (omI.z < 0f)
            {
                omI = -omI;
            }
            Vector3f omR = wo;
            if (omR.z < 0f)
            {
                omR = -omR;
            }
            return EvalIntegrand(yarn, uv, umax, omI, omR);
        }

        // LuxCloth Private Methods
        private static int FloorToUInt(Float value)
        {
            return value > 0f ? (int)(uint)MathF.Floor(value) : 0;
        }

        // The conversion of a float to the unsigned 32 bit integer of the compiler of LuxCore: through a 64 bit one, so that a
        // negative value wraps
        private static uint ToUInt(Float value)
        {
            return unchecked((uint)(long)value);
        }

        private static ulong SampleTEA(uint v0, uint v1, int rounds)
        {
            uint sum = 0;
            for (int i = 0; i < rounds; ++i)
            {
                unchecked
                {
                    sum += 0x9e3779b9;
                    v0 += ((v1 << 4) + 0xA341316C) ^ (v1 + sum) ^ ((v1 >> 5) + 0xC8013EA4);
                    v1 += ((v0 << 4) + 0xAD90777D) ^ (v0 + sum) ^ ((v0 >> 5) + 0x7E95761E);
                }
            }
            return ((ulong)v1 << 32) + v0;
        }

        // An uniformly distributed single precision number in [1, 2) less one (the trick of MTGP)
        private static Float SampleTEAFloat(uint v0, uint v1, int rounds)
        {
            uint bits = (uint)((SampleTEA(v0, v1, rounds) & 0xFFFFFFFFUL) >> 9) | 0x3f800000U;
            return BitConverter.UInt32BitsToSingle(bits) - 1f;
        }

        // The von Mises distribution (a = 0, b > 0 the concentration)
        private static Float VonMises(Float cosX, Float b)
        {
            Float factor = MathF.Exp(b * cosX) * pbrt.Inv2Pi;
            Float absB = MathF.Abs(b);
            if (absB <= 3.75f)
            {
                Float t0 = absB / 3.75f;
                Float t = t0 * t0;
                return factor / (1.0f + t * (3.5156229f + t * (3.0899424f + t * (1.2067492f + t * (0.2659732f + t * (0.0360768f + t * 0.0045813f))))));
            }
            else
            {
                Float t = 3.75f / absB;
                return factor * MathF.Sqrt(absB) / (MathF.Exp(absB) * (0.39894228f + t * (0.01328592f + t * (0.00225319f +
                       t * (-0.00157565f + t * (0.00916281f + t * (-0.02057706f + t * (0.02635537f + t * (-0.01647633f + t * 0.00392377f)))))))));
            }
        }

        // The attenuation term
        private static Float Seeliger(Float cosTh1, Float cosTh2, Float sgA, Float sgS)
        {
            Float al = sgS / (sgA + sgS);
            Float c1 = Math.Max(0f, cosTh1);
            Float c2 = Math.Max(0f, cosTh2);
            if (c1 == 0f || c2 == 0f)
            {
                return 0f;
            }
            return al * pbrt.Inv2Pi * 0.5f * c1 * c2 / (c1 + c2);
        }

        private static Float Radians(Float degrees)
        {
            return degrees * (MathF.PI / 180f);
        }

        private static Float SmoothStep(Float min, Float max, Float value)
        {
            Float v = pbrt.Clamp((value - min) / (max - min), 0f, 1f);
            return v * v * (-2f * v + 3f);
        }

        private void GetYarnUV(LuxYarn yarn, Point2f center, Point2f xy, out Point2f uv, out Float umaxMod)
        {
            LuxWeave weave = LuxWeaves.Weaves[preset];
            umaxMod = Radians(yarn.umax);
            if (weave.period > 0f)
            {
                // (the number of TEA iterations: the more, the better the quality of the pseudorandom floats)
                const int teaIterations = 8;

                // Correlated (Perlin) noise, one seed per yarn segment
                Float random1 = pbrt.Noise((center.x * (weave.tileHeight * repeatV + SampleTEAFloat(ToUInt(center.x), ToUInt(2f * center.y), teaIterations)) +
                                            center.y) / weave.period, 0f, 0f);
                Float random2 = pbrt.Noise((center.y * (weave.tileWidth * repeatU + SampleTEAFloat(ToUInt(center.x), ToUInt(2f * center.y + 1f), teaIterations)) +
                                            center.x) / weave.period, 0f, 0f);

                if (yarn.warp)
                {
                    umaxMod += random1 * Radians(weave.dWarpUmaxOverDWarp) + random2 * Radians(weave.dWarpUmaxOverDWeft);
                }
                else
                {
                    umaxMod += random1 * Radians(weave.dWeftUmaxOverDWarp) + random2 * Radians(weave.dWeftUmaxOverDWeft);
                }
            }

            // u and v (chapter 6 of the paper), the weft rotated by pi / 2 round the z axis
            if (yarn.warp)
            {
                uv = new Point2f(xy.y * 2f * umaxMod / yarn.length, xy.x * MathF.PI / yarn.width);
            }
            else
            {
                uv = new Point2f(xy.x * 2f * umaxMod / yarn.length, -xy.y * MathF.PI / yarn.width);
            }
        }

        private static Float RadiusOfCurvature(LuxYarn yarn, Float u, Float umaxMod)
        {
            // rhat decides whether the spine is a segment of an ellipse, a parabola or a hyperbola (section 5.3)
            Float rhat = 1.0f + yarn.kappa * (1.0f + 1.0f / MathF.Tan(umaxMod));
            Float a = 0.5f * yarn.width;

            if (rhat == 1.0f)
            {
                // A circle (5.3.1)
                return 0.5f * yarn.length / MathF.Sin(umaxMod) - a;
            }
            else if (rhat > 0.0f)
            {
                // An ellipse
                Float tmax = MathF.Atan(rhat * MathF.Tan(umaxMod));
                Float bhat = (0.5f * yarn.length - a * MathF.Sin(umaxMod)) / MathF.Sin(tmax);
                Float ahat = bhat / rhat;
                Float t = MathF.Atan(rhat * MathF.Tan(u));
                return MathF.Pow(bhat * bhat * MathF.Cos(t) * MathF.Cos(t) + ahat * ahat * MathF.Sin(t) * MathF.Sin(t), 1.5f) / (ahat * bhat);
            }
            else if (rhat < 0.0f)
            {
                // A hyperbola (5.3.3)
                Float tmax = -MathF.Atanh(rhat * MathF.Tan(umaxMod));
                Float bhat = (0.5f * yarn.length - a * MathF.Sin(umaxMod)) / MathF.Sinh(tmax);
                Float ahat = bhat / rhat;
                Float t = -MathF.Atanh(rhat * MathF.Tan(u));
                return -MathF.Pow(bhat * bhat * MathF.Cosh(t) * MathF.Cosh(t) + ahat * ahat * MathF.Sinh(t) * MathF.Sinh(t), 1.5f) / (ahat * bhat);
            }
            else
            {
                // A parabola (5.3.2)
                Float tmax = MathF.Tan(umaxMod);
                Float ahat = (0.5f * yarn.length - a * MathF.Sin(umaxMod)) / (2f * tmax);
                Float t = MathF.Tan(u);
                return 2f * ahat * MathF.Pow(1f + t * t, 1.5f);
            }
        }

        private Float EvalFilamentIntegrand(LuxYarn yarn, Vector3f omI, Vector3f omR, Float u, Float v, Float umaxMod)
        {
            LuxWeave weave = LuxWeaves.Weaves[preset];

            // 0 <= ss < 1
            if (weave.ss < 0f || weave.ss >= 1f)
            {
                return 0f;
            }
            // w sin(umax) < l
            if (yarn.width * MathF.Sin(umaxMod) >= yarn.length)
            {
                return 0f;
            }
            // -1 < kappa < inf
            if (yarn.kappa < -1f)
            {
                return 0f;
            }

            // h is the half vector
            Vector3f h = pbrt.Normalize(omR + omI);

            // u_of_v is the location of the specular reflection
            Float uOfV = MathF.Atan2(h.y, h.z);

            // Whether it is within the range of the valid u
            if (MathF.Abs(uOfV) >= umaxMod)
            {
                return 0f;
            }

            // The highlight has the constant width delta_u
            Float deltaU = umaxMod * weave.hWidth;

            // |u(v) - u| < delta_u
            if (MathF.Abs(uOfV - u) >= deltaU)
            {
                return 0f;
            }

            // n is the normal of the yarn surface and t the tangent of the fibers
            Vector3f n = pbrt.Normalize(new Vector3f(MathF.Sin(v), MathF.Sin(uOfV) * MathF.Cos(v), MathF.Cos(uOfV) * MathF.Cos(v)));
            Vector3f t = pbrt.Normalize(new Vector3f(0f, MathF.Cos(uOfV), -MathF.Sin(uOfV)));

            // R is the radius of curvature
            Float R = RadiusOfCurvature(yarn, Math.Min(MathF.Abs(uOfV), (1f - weave.ss) * umaxMod), (1f - weave.ss) * umaxMod);

            // G is the geometry factor
            Float a = 0.5f * yarn.width;
            Vector3f omIPlusOmR = omI + omR;
            Vector3f tCrossH = pbrt.Cross(t, h);
            Float Gu = a * (R + a * MathF.Cos(v)) / (pbrt.Length(omIPlusOmR) * MathF.Abs(tCrossH.x));

            // fc is the phase function
            Float fc = weave.alpha + VonMises(-pbrt.Dot(omI, omR), weave.beta);

            // The attenuation function without smoothing, and with it
            Float As = Seeliger(pbrt.Dot(n, omI), pbrt.Dot(n, omR), 0f, 1f);
            if (weave.ss > 0f)
            {
                As *= SmoothStep(0f, 1f, (umaxMod - MathF.Abs(uOfV)) / (weave.ss * umaxMod));
            }

            // fs is the scattering function
            Float fs = Gu * fc * As;

            // The domain transform
            return fs * MathF.PI / weave.hWidth;
        }

        private Float EvalStapleIntegrand(LuxYarn yarn, Vector3f omI, Vector3f omR, Float u, Float v, Float umaxMod)
        {
            LuxWeave weave = LuxWeaves.Weaves[preset];

            // w sin(umax) < l
            if (yarn.width * MathF.Sin(umaxMod) >= yarn.length)
            {
                return 0f;
            }
            // -1 < kappa < inf
            if (yarn.kappa < -1f)
            {
                return 0f;
            }

            // h is the half vector
            Vector3f h = pbrt.Normalize(omI + omR);

            // v_of_u is the location of the specular reflection
            Float D = (h.y * MathF.Cos(u) - h.z * MathF.Sin(u)) /
                      (MathF.Sqrt(h.x * h.x + MathF.Pow(h.y * MathF.Sin(u) + h.z * MathF.Cos(u), 2f)) * MathF.Tan(Radians(yarn.psi)));
            if (!(MathF.Abs(D) < 1f))
            {
                return 0f;
            }
            Float vOfU = MathF.Atan2(-h.y * MathF.Sin(u) - h.z * MathF.Cos(u), h.x) + MathF.Acos(D);

            // The highlight has the constant width delta_x on the screen
            Float deltaV = 0.5f * MathF.PI * weave.hWidth;

            // |x(v(u)) - x(v)| < delta_x / 2
            if (MathF.Abs(vOfU - v) >= deltaV)
            {
                return 0f;
            }

            // n is the normal of the yarn surface
            Vector3f n = pbrt.Normalize(new Vector3f(MathF.Sin(vOfU), MathF.Sin(u) * MathF.Cos(vOfU), MathF.Cos(u) * MathF.Cos(vOfU)));

            // R is the radius of curvature
            Float R = RadiusOfCurvature(yarn, MathF.Abs(u), umaxMod);

            // G is the geometry factor
            Float a = 0.5f * yarn.width;
            Vector3f omIPlusOmR = omI + omR;
            Float Gv = a * (R + a * MathF.Cos(vOfU)) / (pbrt.Length(omIPlusOmR) * pbrt.Dot(n, h) * MathF.Abs(MathF.Sin(Radians(yarn.psi))));

            // fc is the phase function
            Float fc = weave.alpha + VonMises(-pbrt.Dot(omI, omR), weave.beta);

            // A is the attenuation function without smoothing
            Float A = Seeliger(pbrt.Dot(n, omI), pbrt.Dot(n, omR), 0f, 1f);

            // fs is the scattering function
            Float fs = Gv * fc * A;

            // The domain transform
            return fs * 2f * umaxMod / weave.hWidth;
        }

        private Float EvalIntegrand(LuxYarn yarn, Point2f uv, Float umaxMod, Vector3f omI, Vector3f omR)
        {
            LuxWeave weave = LuxWeaves.Weaves[preset];
            if (yarn.warp)
            {
                if (yarn.psi != 0f)
                {
                    return EvalStapleIntegrand(yarn, omI, omR, uv.x, uv.y, umaxMod) * (weave.warpArea + weave.weftArea) / weave.warpArea;
                }
                return EvalFilamentIntegrand(yarn, omI, omR, uv.x, uv.y, umaxMod) * (weave.warpArea + weave.weftArea) / weave.warpArea;
            }
            // The weft: rotated by pi / 2 round the z axis
            omI = new Vector3f(-omI.y, omI.x, omI.z);
            omR = new Vector3f(-omR.y, omR.x, omR.z);
            if (yarn.psi != 0f)
            {
                return EvalStapleIntegrand(yarn, omI, omR, uv.x, uv.y, umaxMod) * (weave.warpArea + weave.weftArea) / weave.weftArea;
            }
            return EvalFilamentIntegrand(yarn, omI, omR, uv.x, uv.y, umaxMod) * (weave.warpArea + weave.weftArea) / weave.weftArea;
        }

        // The calibration of the scale of the specular term: 100000 pairs of directions and points, the generator of LuxCore replaced by
        // ours (the same distribution; the number is an estimate of 1 / the mean of E, to a few parts in a thousand)
        private void SetPreset()
        {
            RNG random = new RNG(1);
            const int nSamples = 100000;
            double result = 0;
            for (int i = 0; i < nSamples; ++i)
            {
                Vector3f wi = pbrt.SampleCosineHemisphere(new Point2f(random.Uniform<Float>(), random.Uniform<Float>()));
                Vector3f wo = pbrt.SampleCosineHemisphere(new Point2f(random.Uniform<Float>(), random.Uniform<Float>()));
                Float scale = 1f;
                Point2f uv;
                Float umax;
                LuxYarn yarn = GetYarn(random.Uniform<Float>(), random.Uniform<Float>(), out uv, out umax, ref scale);
                result += EvalSpecular(yarn, uv, umax, wo, wi) * scale;
            }
            specularNormalization = result > 0 ? (Float)(nSamples / result) : 0f;
        }

        // LuxCloth Private Data
        private int preset;
        private Float repeatU, repeatV;
        private Float specularNormalization;
    }

    // LuxClothBxDF Definition
    public sealed unsafe class LuxClothBxDF : BxDF
    {
        // LuxClothBxDF Public Methods
        public LuxClothBxDF() { }

        // "diffuse" is kd and "specular" is ks times the scale and the specular term of the two directions that the BxDF is made
        // for; the term depends on the directions, so the BxDF keeps the cloth and the yarn
        public LuxClothBxDF(LuxCloth cloth, LuxYarn yarn, Point2f uv, Float umax, Float scale, SampledSpectrum kd, SampledSpectrum ks)
        {
            this.cloth = cloth;
            this.yarn = yarn;
            this.uv = uv;
            this.umax = umax;
            this.scale = scale;
            this.kd = kd;
            this.ks = ks;
        }

        public override BxDFFlags Flags() { return BxDFFlags.GlossyReflection; }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!SameHemisphere(wo, wi) || wo.z == 0 || wi.z == 0)
            {
                return default;
            }
            Float specular = scale * cloth.EvalSpecular(yarn, uv, umax, wi, wo);
            return (kd + ks * specular) * InvPi;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || MathF.Abs(wo.z) < 1e-5f)
            {
                return default;
            }
            Vector3f wi = SampleCosineHemisphere(u);
            if (wo.z < 0)
            {
                wi.z = -wi.z;
            }
            if (MathF.Abs(wi.z) < 1e-5f)
            {
                return default;
            }
            Float pdf = AbsCosTheta(wi) * InvPi;
            return new BSDFSample(f(wo, wi, mode), wi, pdf, BxDFFlags.GlossyReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !SameHemisphere(wo, wi))
            {
                return 0;
            }
            return AbsCosTheta(wi) * InvPi;
        }

        public static string Name() { return "LuxClothBxDF"; }

        public override void Regularize() { }

        public override string ToString() { return StringPrintf("[ LuxClothBxDF kd: %s ks: %s scale: %f ]", kd, ks, scale); }

        // LuxClothBxDF Private Members
        private LuxCloth cloth;
        private LuxYarn yarn;
        private Point2f uv;
        private Float umax, scale;
        private SampledSpectrum kd, ks;
    }

    // LuxClothMaterial Definition: the cloth material of LuxCore
    public sealed unsafe class LuxClothMaterial : LuxMaterial
    {
        // LuxClothMaterial Public Methods
        public LuxClothMaterial(LuxClothPreset preset, SpectrumTexture weftKd, SpectrumTexture weftKs, SpectrumTexture warpKd,
                                SpectrumTexture warpKs, Float repeatU, Float repeatV, FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.weftKd = weftKd;
            this.weftKs = weftKs;
            this.warpKd = warpKd;
            this.warpKs = warpKs;
            cloth = new LuxCloth(preset, repeatU, repeatV);
        }

        public static string Name() { return "LuxClothMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[0], new SpectrumTexture[] { weftKd, weftKs, warpKd, warpKs });
        }

        public LuxClothBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            Float scale = cloth.SpecularNormalization();
            Point2f uv;
            Float umax;
            LuxYarn yarn = cloth.GetYarn(ctx.uv.x, ctx.uv.y, out uv, out umax, ref scale);
            SpectrumTexture kdTexture = yarn.warp ? warpKd : weftKd;
            SpectrumTexture ksTexture = yarn.warp ? warpKs : weftKs;
            SampledSpectrum kd = pbrt.Clamp(texEval.Apply(kdTexture, ctx, lambda), 0, 1);
            SampledSpectrum ks = pbrt.Clamp(texEval.Apply(ksTexture, ctx, lambda), 0, 1);
            return new LuxClothBxDF(cloth, yarn, uv, umax, scale, kd, ks);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            LuxClothBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString() { return pbrt.StringPrintf("[ LuxClothMaterial displacement: %s ]", displacement); }

        // The parameters of LuxCore: "preset" (denim), weft_kd, weft_ks, warp_kd, warp_ks (0.5), repeat_u and repeat_v (100)
        public static LuxClothMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            LuxClothPreset preset = LuxClothPreset.Denim;
            string type = parameters.GetOneString("preset", "denim");
            if (type == "denim")
            {
                preset = LuxClothPreset.Denim;
            }
            else if (type == "silk_charmeuse")
            {
                preset = LuxClothPreset.SilkCharmeuse;
            }
            else if (type == "silk_shantung")
            {
                preset = LuxClothPreset.SilkShantung;
            }
            else if (type == "cotton_twill")
            {
                preset = LuxClothPreset.CottonTwill;
            }
            else if (type == "wool_gabardine" || type == "wool_garbardine")
            {
                preset = LuxClothPreset.WoolGabardine;
            }
            else if (type == "polyester_lining_cloth")
            {
                preset = LuxClothPreset.Polyester;
            }
            else
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown cloth preset; use \"denim\", \"silk_charmeuse\", \"silk_shantung\", \"cotton_twill\", \"wool_gabardine\" or \"polyester_lining_cloth\"", type));
            }
            return new LuxClothMaterial(preset, SpectrumParameter(parameters, "weft_kd", 0.5f, alloc), SpectrumParameter(parameters, "weft_ks", 0.5f, alloc),
                                        SpectrumParameter(parameters, "warp_kd", 0.5f, alloc), SpectrumParameter(parameters, "warp_ks", 0.5f, alloc),
                                        parameters.GetOneFloat("repeat_u", 100f), parameters.GetOneFloat("repeat_v", 100f),
                                        parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxClothMaterial Private Data
        private SpectrumTexture weftKd, weftKs, warpKd, warpKs;
        private LuxCloth cloth;
    }
}

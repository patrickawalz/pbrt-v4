// (not in pbrt-v4) texture_soapfilm.cs
//
// The thickness of the film of a soap bubble as it drains and swirls, for "thinfilm" (and every material with layers) through
// "texture layerthicknessscale":
//
//     Texture "soap" "float" "soapfilm" "float time" 5 "float drainage" 1100 "float swirl" 0.8 "float marangoni" 0.5 ...
//     Material "thinfilm" "float layereta" [ 1.33 ] "float layerthickness" [ 100 ] "texture layerthicknessscale" "soap"
//
// The value is the thickness in units of 100 nm (so the film above has the thickness in nanometres). The texture space is that of the
// bubble: its centre at the origin, "up" along z (the transform of the texture puts it on the bubble).
//
//   gravity     the film of a bubble whose surface is mobile drains from the top: the thickness at the depth s (0 at the top, 1 at the
//               bottom, of the diameter) and the time t (s) is h = drainage * sqrt((s + top) / t) nm (the law of Mysels, Shinoda and
//               Frankel for a film with a mobile surface; `top` keeps the very top from being of no thickness at once). With the default
//               drainage a bubble of 5 s is 70 nm thick at the top and 490 nm at the bottom, and goes through the colours of the
//               series of Newton from the top, thinning to the black film (under about 30 nm) as time goes on.
//   marangoni   the surface flow that stirs the film (the swirls): the thickness is multiplied by exp(marangoni * n) where n is fractional
//               Brownian motion (`frequency`, `octaves`) of the point turned about the vertical axis by an angle that grows with the time
//               and with the depth, `swirl` radians per second at the equator (the flow turns the pattern: a different time is a different
//               picture, and the same time is the same picture).
//   minimum     the least thickness, nm (default 2: the black film is the interference, not a hole)
//
// The texture is a function of the point and the time only, so every ray sees the same film: it is the dynamics of an instant of the
// bubble; a film in motion is a series of values of "time".

using System;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe partial class FloatSoapFilmTexture : FloatTexture
    {
        public FloatSoapFilmTexture(TextureMapping3D mapping, Float time, Float drainage, Float top, Float marangoni, Float swirl, Float frequency, int octaves,
                                    Float minimum)
        {
            this.mapping = mapping;
            this.time = time;
            this.drainage = drainage;
            this.top = top;
            this.marangoni = marangoni;
            this.swirl = swirl;
            this.frequency = frequency;
            this.octaves = octaves;
            this.minimum = minimum;
        }

        public override Float MinValue() { return minimum / 100; }

        public override Float MaxValue()
        {
            return std.max(minimum, drainage * (Float)Math.Sqrt((1 + top) / time) * (Float)Math.Exp(marangoni * FBmBound(0.5f, octaves))) / 100;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            Point3f p = c.p;
            Float radius = (Float)Math.Sqrt(p.x * p.x + p.y * p.y + p.z * p.z);
            if (radius == 0)
            {
                return minimum / 100;
            }
            // The depth below the top, from 0 to 1
            Float s = std.clamp(0.5f * (1 - p.z / radius), 0f, 1f);
            Float h = drainage * (Float)Math.Sqrt((s + top) / time);
            if (marangoni != 0)
            {
                Float angle = swirl * time * (0.3f + s);
                Float ca = (Float)Math.Cos(angle), sa = (Float)Math.Sin(angle);
                Point3f q = new Point3f(frequency * (ca * p.x - sa * p.y) / radius, frequency * (sa * p.x + ca * p.y) / radius, frequency * p.z / radius);
                h *= (Float)Math.Exp(marangoni * FBm(q, c.dpdx, c.dpdy, 0.5f, octaves));
            }
            return std.max(h, minimum) / 100;
        }

        public static FloatSoapFilmTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            Float time = parameters.GetOneFloat("time", 5f);
            Float drainage = parameters.GetOneFloat("drainage", 1100f);
            if (!(time > 0) || !(drainage > 0))
            {
                ErrorExit(loc, "\"soapfilm\": \"time\" and \"drainage\" must be positive.");
            }
            return new FloatSoapFilmTexture(map, time, drainage, parameters.GetOneFloat("top", 0.02f), parameters.GetOneFloat("marangoni", 0.5f),
                                            parameters.GetOneFloat("swirl", 0.8f), parameters.GetOneFloat("frequency", 2.5f), parameters.GetOneInt("octaves", 5),
                                            parameters.GetOneFloat("minimum", 2f));
        }

        public override string ToString() { return StringPrintf("[ FloatSoapFilmTexture time: %f drainage: %f ]", time, drainage); }

        private TextureMapping3D mapping;
        private Float time, drainage, top, marangoni, swirl, frequency, minimum;
        private int octaves;
    }
}

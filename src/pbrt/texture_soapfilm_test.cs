// (not in pbrt-v4) Tests of the soap film texture (texture_soapfilm.cs): the law of the drainage, the thinning with time, and the swirl.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class SoapFilmTests
    {
        private static Float At(FloatSoapFilmTexture texture, Float x, Float y, Float z)
        {
            TextureEvalContext ctx = new TextureEvalContext();
            ctx.p = new Point3f(x, y, z);
            return texture.Evaluate(ctx);
        }

        private static FloatSoapFilmTexture Make(Float time, Float marangoni)
        {
            return new FloatSoapFilmTexture(new PointTransformMapping(new Transform()), time, 1100, 0.02f, marangoni, 0.8f, 2.5f, 5, 2);
        }

        // h = drainage sqrt((s + top) / t) in nanometres, in units of 100 nm: 70 nm at the top and 497 nm at the bottom of a bubble of 5 s
        [TEST("SoapFilm", "DrainageLaw")]
        public static void DrainageLaw()
        {
            FloatSoapFilmTexture film = Make(5, 0);
            foreach (Float z in new Float[] { 1f, 0.5f, 0f, -0.5f, -1f })
            {
                double s = 0.5 * (1 - z);
                double expected = 1100 * Math.Sqrt((s + 0.02) / 5) / 100;
                Console.WriteLine($"soap film at z {z}: {At(film, (Float)Math.Sqrt(1 - z * z), 0, z) * 100:F1} nm (law {expected * 100:F1})");
                EXPECT_NEAR(expected, At(film, (Float)Math.Sqrt(1 - z * z), 0, z), 2e-3);
            }
            EXPECT_LT(At(film, 0, 0, 1), At(film, 0, 0, -1));
        }

        // The film thins as the square root of the time, and the swirl is a function of the point and the time
        [TEST("SoapFilm", "ThinningAndSwirl")]
        public static void ThinningAndSwirl()
        {
            FloatSoapFilmTexture early = Make(2, 0), late = Make(8, 0);
            EXPECT_NEAR(0.5, At(late, 0, 0, -1) / At(early, 0, 0, -1), 1e-3);
            FloatSoapFilmTexture a = Make(3, 0.6f), b = Make(3, 0.6f), c = Make(4, 0.6f);
            double different = 0;
            for (int i = 0; i < 50; ++i)
            {
                Float x = 0.8f * (Float)Math.Cos(i), y = 0.8f * (Float)Math.Sin(i), z = 0.6f * (Float)Math.Sin(0.37 * i);
                EXPECT_EQ(At(a, x, y, z), At(b, x, y, z));
                different += Math.Abs(At(a, x, y, z) - At(c, x, y, z));
            }
            EXPECT_GT(different, 0.1);
        }
    }
}

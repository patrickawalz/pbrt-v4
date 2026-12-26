// (not in pbrt-v4) filmvariance_test.cs: the variance layer of the film is neither calculated nor written unless the film asks for it.

using System;
using testing;

namespace pbrt
{
    using static pbrt;

    public static unsafe class FilmVarianceTests
    {
        private static RGBFilm NewFilm(bool variance)
        {
            Point2i resolution = new Point2i(8, 8);
            FilmBaseParameters p = new FilmBaseParameters(resolution, new Bounds2i(new Point2i(0, 0), resolution), new BoxFilter(), 35,
                                                          PixelSensor.CreateDefault(), "filmvariance_test.exr");
            RGBFilm film = new RGBFilm(p, RGBColorSpace.sRGB, Infinity, false);
            film.OutputVariance = variance;
            return film;
        }

        private static void Fill(RGBFilm film)
        {
            for (int pass = 0; pass < 8; ++pass)
            {
                foreach (Point2i p in film.PixelBounds())
                {
                    RNG rng = new RNG((ulong)(p.x + 100 * p.y), (ulong)pass);
                    SampledWavelengths lambda = SampledWavelengths.SampleVisible(rng.Uniform<Float>());
                    SampledSpectrum L = new SampledSpectrum(1f + 3 * rng.Uniform<Float>());
                    film.AddSample(p, L, lambda, null, 1f);
                }
            }
        }

        [TEST("FilmVariance", "OffByDefaultHasNoVarianceLayer")]
        public static void OffByDefaultHasNoVarianceLayer()
        {
            RGBFilm film = NewFilm(false);
            Fill(film);
            Image image = film.GetImage(new ImageMetadata(), 1f, LightLayers.Scene);
            EXPECT_TRUE(!image.GetChannelDesc(new string[] { "Variance.R", "Variance.G", "Variance.B" }));
            EXPECT_TRUE((bool)image.GetChannelDesc(new string[] { "R", "G", "B" }));
        }

        [TEST("FilmVariance", "AskedForItIsWritten")]
        public static void AskedForItIsWritten()
        {
            RGBFilm film = NewFilm(true);
            Fill(film);
            Image image = film.GetImage(new ImageMetadata(), 1f, LightLayers.Scene);
            ImageChannelDesc desc = image.GetChannelDesc(new string[] { "Variance.R", "Variance.G", "Variance.B" });
            EXPECT_TRUE((bool)desc);
            EXPECT_GT(image.GetChannel(new Point2i(3, 3), 3), 0f);
        }
    }
}

// (not in pbrt-v4) snee_test.cs
//
// The direction density U2 of Georgiev et al. 2013 (equation 27) that subdivision next event estimation draws its bottom-to-top directions
// from (volumepathsupport_snee.cs): the density integrates to one over the sphere, and the directions that are sampled have it.

using System;
using testing;

namespace pbrt
{
    using static pbrt;

    public static unsafe class SubdivisionNeeTests
    {
        [TEST("SubdivisionNee", "U2SamplesHaveTheDensity")]
        public static void U2SamplesHaveTheDensity()
        {
            Vector3f[] axes = { new Vector3f(0, 0, 1), Normalize(new Vector3f(0.3f, -0.8f, 0.52f)), Normalize(new Vector3f(-1, 0.2f, -0.4f)) };
            foreach (Vector3f axis in axes)
            {
                Frame frame = Frame.FromZ(axis);
                // The density over the sphere, by bands of the angle from the axis and sectors about it (midpoints)
                const int bands = 16, sectors = 4, inBand = 4000, inSector = 8;
                double[] expected = new double[bands * sectors];
                double total = 0;
                for (int b = 0; b < bands; ++b)
                {
                    for (int k = 0; k < inBand; ++k)
                    {
                        double theta = Math.PI * (b + (k + 0.5) / inBand) / bands;
                        for (int s = 0; s < sectors; ++s)
                        {
                            for (int j = 0; j < inSector; ++j)
                            {
                                double phi = 2 * Math.PI * (s + (j + 0.5) / inSector) / sectors;
                                Vector3f direction = frame.FromLocal(new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)),
                                                                                  (Float)Math.Cos(theta)));
                                double density = VolumePathSupport.SubdivisionU2Pdf(axis, direction);
                                EXPECT_TRUE(density >= 0 && !double.IsInfinity(density));
                                double weight = density * Math.Sin(theta) * (Math.PI / (bands * inBand)) * (2 * Math.PI / (sectors * inSector));
                                expected[b * sectors + s] += weight;
                                total += weight;
                            }
                        }
                    }
                }
                EXPECT_NEAR(1.0, total, 2e-3);
                const int count = 2000000;
                double[] sampled = new double[bands * sectors];
                RNG rng = new RNG(11);
                for (int i = 0; i < count; ++i)
                {
                    Vector3f direction = frame.ToLocal(VolumePathSupport.SubdivisionSampleU2(axis, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>())));
                    EXPECT_NEAR(1.0, Length(direction), 1e-4);
                    double theta = Math.Acos(Math.Max(-1.0, Math.Min(1.0, (double)direction.z)));
                    double phi = Math.Atan2(direction.y, direction.x);
                    if (phi < 0)
                    {
                        phi += 2 * Math.PI;
                    }
                    int b = Math.Min(bands - 1, (int)(theta / Math.PI * bands)), s = Math.Min(sectors - 1, (int)(phi / (2 * Math.PI) * sectors));
                    sampled[b * sectors + s] += 1.0 / count;
                }
                double worst = 0;
                for (int k = 0; k < bands * sectors; ++k)
                {
                    double error = Math.Sqrt(Math.Max(expected[k], 1e-9) / count);
                    worst = Math.Max(worst, Math.Abs(sampled[k] - expected[k]) / (error + 2e-3 * expected[k]));
                }
                Console.WriteLine("U2 about (" + axis.x + ", " + axis.y + ", " + axis.z + "): the density integrates to " + total + "; the worst of " + bands * sectors +
                                  " bins is off by " + worst + " sigma");
                EXPECT_LT(worst, 5.0);
            }
        }
    }
}

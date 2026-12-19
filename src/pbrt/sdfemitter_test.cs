// (not in pbrt-v4) Tests of sdfemitter.cs: the intervals of a line inside of the field, and the density of the directions (the paper's
// equation 13) for both ways of choosing the region, against what the samples of the light themselves do.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class SdfEmitterTests
    {
        private static ParsedParameter Parameter(string type, string name, params Float[] values)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = type;
            p.name = name;
            for (int i = 0; i < values.Length; ++i)
            {
                p.AddFloat(values[i]);
            }
            return p;
        }

        private static ParsedParameter Text(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "string";
            p.name = name;
            p.AddString(value);
            return p;
        }

        private static SdfEmitterMedium Make(string sdf, string sampling, int res)
        {
            List<ParsedParameter> list = new List<ParsedParameter>();
            list.Add(Text("sdf", sdf));
            list.Add(Text("sampling", sampling));
            list.Add(Parameter("rgb", "Le", 1, 1, 1));
            ParsedParameter nee = new ParsedParameter(new FileLoc());
            nee.type = "bool";
            nee.name = "emission_nee";
            nee.AddBool(true);
            list.Add(nee);
            ParsedParameter fnee = new ParsedParameter(new FileLoc());
            fnee.type = "bool";
            fnee.name = "emission_fnee";
            fnee.AddBool(true);
            list.Add(fnee);
            ParsedParameter resolution = new ParsedParameter(new FileLoc());
            resolution.type = "integer";
            resolution.name = "emission_nee_res";
            resolution.AddInt(res);
            list.Add(resolution);
            return (SdfEmitterMedium)Medium.Create("sdfemitter", new ParameterDictionary(list, RGBColorSpace.sRGB), new Transform(), new FileLoc(), new Allocator(), null);
        }

        // The intervals of the lines are those of a fine march (a sphere of radius 1 and a torus: the chords are known)
        [TEST("SdfEmitter", "IntervalsOfLines")]
        public static void IntervalsOfLines()
        {
            SdfEmitterMedium sphere = Make("sphere(1)", "rejection", 1);
            List<double> pairs = new List<double>();
            // A line through the centre from 3 away: inside from 2 to 4
            int count = sphere.InteriorIntervals(new Point3f(-3, 0, 0), new Vector3f(1, 0, 0), double.PositiveInfinity, pairs);
            EXPECT_EQ(1, count);
            EXPECT_TRUE(Math.Abs(pairs[0] - 2) < 1e-5);
            EXPECT_TRUE(Math.Abs(pairs[1] - 4) < 1e-5);
            // A line that misses
            EXPECT_EQ(0, sphere.InteriorIntervals(new Point3f(-3, 1.5f, 0), new Vector3f(1, 0, 0), double.PositiveInfinity, pairs));
            // From inside: the first interval starts at 0
            count = sphere.InteriorIntervals(new Point3f(0, 0, 0), new Vector3f(0, 0, 1), double.PositiveInfinity, pairs);
            EXPECT_EQ(1, count);
            EXPECT_TRUE(Math.Abs(pairs[0]) < 1e-9);
            EXPECT_TRUE(Math.Abs(pairs[1] - 1) < 1e-5);
            // A torus of R = 1, r = 0.25 along the x axis from outside: two chords, [R - r, R + r] on each side
            SdfEmitterMedium torus = Make("torus(1, 0.25)", "rejection", 1);
            count = torus.InteriorIntervals(new Point3f(-3, 0, 0), new Vector3f(1, 0, 0), double.PositiveInfinity, pairs);
            EXPECT_EQ(2, count);
            EXPECT_TRUE(Math.Abs(pairs[0] - 1.75) < 1e-5);
            EXPECT_TRUE(Math.Abs(pairs[1] - 2.25) < 1e-5);
            EXPECT_TRUE(Math.Abs(pairs[2] - 3.75) < 1e-5);
            EXPECT_TRUE(Math.Abs(pairs[3] - 4.25) < 1e-5);
        }

        // The density of the directions integrates over the sphere to the share of the points of the region that are inside, whichever way the
        // region was chosen, and the kept samples of the light are distributed by it (the mean of 1/pdf over them is the solid angle... of
        // the sphere of directions that see the field, here compared through the integral of the density itself)
        private static void DensityIntegratesToTheInsideShare(string sdf, string sampling, int res)
        {
            SdfEmitterMedium emitter = Make(sdf, sampling, res);
            SdfEmitterLight light = (SdfEmitterLight)emitter.EmissionLight();
            Point3f x = new Point3f(2.6f, -1.9f, 1.1f);
            Random random = new Random(11);
            // The share of the candidate points that are inside, from the samples of the light
            int draws = 400000;
            int kept = 0;
            double sum = 0;
            for (int i = 0; i < draws; ++i)
            {
                Vector3f w;
                Float pdf;
                if (light.SampleDirection(x, new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), (Float)random.NextDouble(), 0, out w, out pdf))
                {
                    ++kept;
                }
            }
            double share = (double)kept / draws;
            // The integral of the density of the directions over the sphere, by uniform directions
            int directions = 400000;
            for (int i = 0; i < directions; ++i)
            {
                Vector3f w = pbrt.SampleUniformSphere(new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()));
                sum += light.PdfDirection(x, w, 0);
            }
            double integral = 4 * Math.PI * sum / directions;
            double sigma = Math.Sqrt(share * (1 - share) / draws);
            // (the integral is itself an estimate, with a spread of its own: a few percent of it)
            EXPECT_TRUE(Math.Abs(integral - share) < 4 * sigma + 0.03 * share);
        }

        [TEST("SdfEmitter", "DensityRejectionTorus")]
        public static void DensityRejectionTorus()
        {
            DensityIntegratesToTheInsideShare("torus(0.8, 0.15)", "rejection", 1);
        }

        [TEST("SdfEmitter", "DensityStratifiedTorus")]
        public static void DensityStratifiedTorus()
        {
            DensityIntegratesToTheInsideShare("torus(0.8, 0.15)", "stratified", 16);
        }

        [TEST("SdfEmitter", "DensityStratifiedFrame")]
        public static void DensityStratifiedFrame()
        {
            DensityIntegratesToTheInsideShare("boxframe(0.9, 0.9, 0.9, 0.05)", "stratified", 16);
        }

        // The acceptance rates of the two ways, which the choice of the default rests on
        [TEST("SdfEmitter", "AcceptanceRates")]
        public static void AcceptanceRates()
        {
            string[] names = { "boxframe(0.9, 0.9, 0.9, 0.05)", "torus(0.8, 0.15)", "intersect(sphere(1), gyroid(0.9, 0.03))", "sphere(0.8)" };
            for (int s = 0; s < names.Length; ++s)
            {
                double[] rates = new double[2];
                for (int mode = 0; mode < 2; ++mode)
                {
                    SdfEmitterMedium emitter = Make(names[s], mode == 0 ? "rejection" : "stratified", 16);
                    SdfEmitterLight light = (SdfEmitterLight)emitter.EmissionLight();
                    Random random = new Random(5);
                    for (int i = 0; i < 200000; ++i)
                    {
                        light.SampleDirection(new Point3f(3, 3, 3), new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), (Float)random.NextDouble(), 0, out Vector3f w, out Float pdf);
                    }
                    rates[mode] = light.Acceptance();
                }
                Console.WriteLine(names[s] + ": acceptance rejection " + rates[0].ToString("F4") + ", stratified " + rates[1].ToString("F4"));
                EXPECT_TRUE(rates[1] >= rates[0] * 0.999);
            }
        }
    }
}

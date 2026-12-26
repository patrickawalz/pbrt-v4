// (not in pbrt-v4) Tests of the feather barbule (feather.cs): the energy, the colour of the lattice spacing, the blue shift with the angle, the dependence on the direction of the rods.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class FeatherTests
    {
        private static FeatherStack Stack(double spacing)
        {
            FeatherStack s = new FeatherStack();
            s.cortexThickness = 0;
            s.latticeSpacing = spacing;
            s.rodDiameter = 0.57 * spacing;
            s.rowSpacing = 0.866 * spacing;
            return s;
        }

        private static double Reflectance(FeatherStack stack, double cosine, double psi, double wavelength)
        {
            double[] m = new double[16];
            stack.Mueller(cosine, psi, wavelength, m);
            return m[0];
        }

        // The wavelength of the peak of the reflectance between 380 and 780 nm
        private static double Peak(FeatherStack stack, double cosine, double psi, out double best)
        {
            double at = 0;
            best = -1;
            for (double w = 380; w <= 780; w += 4)
            {
                double r = Reflectance(stack, cosine, psi, w);
                if (r > best)
                {
                    best = r;
                    at = w;
                }
            }
            return at;
        }

        [TEST("Feather", "TheMatrixIsPhysical")]
        public static void TheMatrixIsPhysical()
        {
            FeatherStack stack = Stack(150);
            double[] m = new double[16];
            foreach (double cosine in new double[] { 1, 0.8, 0.5, 0.2 })
            {
                foreach (double psi in new double[] { 0, 0.5, 1.0, 1.5 })
                {
                    for (double w = 400; w <= 700; w += 25)
                    {
                        stack.Mueller(cosine, psi, w, m);
                        EXPECT_GT((float)m[0], -1e-6f);
                        EXPECT_LT((float)m[0], 1.0001f);
                        for (int k = 1; k < 16; ++k)
                        {
                            EXPECT_LT((float)Math.Abs(m[k]), (float)(m[0] + 1e-4));
                        }
                    }
                }
            }
        }

        [TEST("Feather", "TheSpacingSetsTheColour")]
        public static void TheSpacingSetsTheColour()
        {
            double best;
            double blue = Peak(Stack(150), 1, 0, out best);
            double green = Peak(Stack(170), 1, 0, out best);
            double yellow = Peak(Stack(190), 1, 0, out best);
            Console.WriteLine("peaks " + blue + " " + green + " " + yellow);
            EXPECT_LT((float)blue, (float)green);
            EXPECT_LT((float)green, (float)yellow);
        }

        [TEST("Feather", "TheBandMovesToTheBlueAtAnAngle")]
        public static void TheBandMovesToTheBlueAtAnAngle()
        {
            FeatherStack stack = Stack(160);
            double best;
            double normal = Peak(stack, 1, 0, out best);
            double slanted = Peak(stack, 0.6, 0, out best);
            double grazing = Peak(stack, 0.35, 0, out best);
            Console.WriteLine("angles " + normal + " " + slanted + " " + grazing);
            EXPECT_GT((float)normal, (float)slanted);
            EXPECT_GT((float)slanted, (float)grazing);
        }

        [TEST("Feather", "TheRodsMakeTheColourDependOnTheDirection")]
        public static void TheRodsMakeTheColourDependOnTheDirection()
        {
            FeatherStack stack = Stack(160);
            double sum = 0, difference = 0;
            for (double w = 420; w <= 700; w += 10)
            {
                double along = Reflectance(stack, 0.7, 0, w), across = Reflectance(stack, 0.7, 0.5 * Math.PI, w);
                sum += along + across;
                difference += Math.Abs(along - across);
            }
            Console.WriteLine("anisotropy " + difference / sum);
            EXPECT_GT((float)(difference / sum), 0.0005f);
            // at normal incidence the plane of incidence is not defined and the two polarisations of an isotropic stack agree: the rods do not matter for the sum of the two
            double r0 = Reflectance(stack, 1, 0, 550), r1 = Reflectance(stack, 1, 0.5 * Math.PI, 550);
            EXPECT_NEAR((float)r0, (float)r1, 0.03f);
        }

        [TEST("Feather", "MoreRowsReflectMore")]
        public static void MoreRowsReflectMore()
        {
            FeatherStack few = Stack(150), many = Stack(150);
            few.rodLayers = 3;
            many.rodLayers = 10;
            double b1, b2;
            Peak(few, 1, 0, out b1);
            Peak(many, 1, 0, out b2);
            Console.WriteLine("rows " + b1 + " " + b2);
            EXPECT_GT((float)b2, (float)b1);
        }
    }
}

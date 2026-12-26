// (not in pbrt-v4) Tests of the skin spectra (skin.cs): the haemoglobin bands, melanin and the baseline.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class SkinTests
    {
        [TEST("Skin", "HaemoglobinBands")]
        public static void HaemoglobinBands()
        {
            // deoxygenated haemoglobin has one band at 556 nm, oxygenated two (542 and 577 nm); the red edge is where they differ most: Hb absorbs 10 times more at 660 nm
            EXPECT_GT((float)SkinData.Extinction(556, 1), (float)SkinData.Extinction(556, 0));
            EXPECT_GT((float)SkinData.Extinction(576, 0), (float)SkinData.Extinction(576, 1));
            EXPECT_GT((float)SkinData.Extinction(540, 0), (float)SkinData.Extinction(520, 0));
            EXPECT_GT((float)(SkinData.Extinction(660, 1) / SkinData.Extinction(660, 0)), 8f);
            // the Soret peak of the oxygenated form is at 416 nm, of the deoxygenated at 432
            EXPECT_GT((float)SkinData.Extinction(416, 0), (float)SkinData.Extinction(432, 0));
            EXPECT_GT((float)SkinData.Extinction(432, 1), (float)SkinData.Extinction(416, 1));
        }

        [TEST("Skin", "Blood")]
        public static void Blood()
        {
            // whole blood at 150 g/L absorbs about 300 1/cm at 577 nm when oxygenated, 5 to 40 1/cm in the red
            double a577 = SkinData.Blood(577, 1, 150), a650 = SkinData.Blood(650, 1, 150);
            Console.WriteLine("oxygenated blood: 577 nm " + a577 + " 1/cm, 650 nm " + a650 + " 1/cm");
            EXPECT_GT((float)a577, 250f);
            EXPECT_LT((float)a577, 350f);
            EXPECT_LT((float)a650, 10f);
            // more oxygen: less absorption in the red, a little more at the 577 band
            EXPECT_LT((float)SkinData.Blood(640, 0.9, 150), (float)SkinData.Blood(640, 0.4, 150));
        }

        [TEST("Skin", "Melanin")]
        public static void Melanin()
        {
            double m500 = SkinData.Melanin(500), m700 = SkinData.Melanin(700);
            Console.WriteLine("melanin: 500 nm " + m500 + " 1/cm, 700 nm " + m700 + " 1/cm");
            EXPECT_NEAR((float)(m500 / m700), (float)Math.Pow(1.4, 3.33), 1e-3f);
            EXPECT_GT((float)SkinData.Epidermis(550, 0.2), 5f * (float)SkinData.Epidermis(550, 0.02));
            // the baseline is high in the blue and 0.24 1/cm in the red
            EXPECT_GT((float)SkinData.Baseline(400), (float)SkinData.Baseline(700));
            EXPECT_NEAR((float)SkinData.Baseline(800), 0.244f, 0.15f);
        }
    }
}

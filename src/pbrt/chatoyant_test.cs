// (not in pbrt-v4) Tests of the chatoyant material (chatoyant.cs).

using System;
using testing;

namespace pbrt
{
    public static unsafe class ChatoyantTests
    {
        static ChatoyantBottomBxDF Bottom(Float roughness, Vector3f axis, Float body)
        {
            return new ChatoyantBottomBxDF(axis, roughness, new SampledSpectrum(0.6f), new SampledSpectrum(body));
        }

        // The fibres' lobe and the body: reciprocal, never more than it gets, and sampling, f and the density agree
        [TEST("Chatoyant", "BottomBxDF")]
        public static void BottomBxDFChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            Vector3f[] axes = new Vector3f[] { new Vector3f(1, 0, 0), Normalize(new Vector3f(0.6f, 0.5f, 0.2f)), new Vector3f(0, 0, 1) };
            Float[] roughnesses = new Float[] { 0.15f, 0.4f };
            foreach (Vector3f axis in axes)
            {
                foreach (Float roughness in roughnesses)
                {
                    string name = "ChatoyantBottom roughness " + roughness + " axis " + axis.x + " " + axis.y + " " + axis.z;
                    BxDFCheckResult result = BxDFCheck.Run(Bottom(roughness, axis, 0.1f), name, options);
                    BxDFCheck.Expect(result, name, 2e-3, 1.005, 5, axis.z > 0.99f ? 0.1f : 0.5f);
                }
            }
        }

        // The band: the light is returned on the cone of the fibre. For fibres along x, wo and wi make the same angle with x
        [TEST("Chatoyant", "Cone")]
        public static void ConeCondition()
        {
            ChatoyantBottomBxDF bottom = Bottom(0.05f, new Vector3f(1, 0, 0), 0);
            Vector3f wo = Normalize(new Vector3f(0.3f, 0.4f, 0.8f));
            Vector3f onCone = Normalize(new Vector3f(-0.3f, 0.4f, 0.8f)), offCone = Normalize(new Vector3f(0.3f, -0.4f, 0.8f));
            SampledSpectrum a = bottom.f(wo, onCone, TransportMode.Radiance), b = bottom.f(wo, offCone, TransportMode.Radiance);
            EXPECT_GT(a[0], 20 * b[0], "the band is on the cone");
        }

        static ChatoyantBottomBxDF Star(Float roughness, Float body)
        {
            Vector3f[] axes = new Vector3f[3];
            for (int i = 0; i < 3; ++i)
            {
                Float turn = i * 60 * (Pi / 180);
                axes[i] = new Vector3f(std.cos(turn), std.sin(turn), 0);
            }
            return new ChatoyantBottomBxDF(axes, new Float[] { 1, 1, 1 }, roughness, new SampledSpectrum(0.6f), new SampledSpectrum(body));
        }

        // Asterism: three families of needles at 60 degrees: reciprocal, never more than it gets, sampling, f and the density agree
        [TEST("Chatoyant", "Star")]
        public static void StarChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            foreach (Float roughness in new Float[] { 0.1f, 0.3f })
            {
                string name = "Chatoyant star roughness " + roughness;
                BxDFCheckResult result = BxDFCheck.Run(Star(roughness, 0.1f), name, options);
                BxDFCheck.Expect(result, name, 2e-3, 1.005, 5, 0.5f);
            }
        }

        // One family in the mixture is the single axis
        [TEST("Chatoyant", "OneFamily")]
        public static void OneFamilyIsTheSingleAxis()
        {
            Vector3f axis = Normalize(new Vector3f(0.6f, 0.5f, 0.2f));
            ChatoyantBottomBxDF single = Bottom(0.2f, axis, 0.05f);
            ChatoyantBottomBxDF mixture = new ChatoyantBottomBxDF(new Vector3f[] { axis }, new Float[] { 3f }, 0.2f, new SampledSpectrum(0.6f), new SampledSpectrum(0.05f));
            Vector3f wo = Normalize(new Vector3f(0.3f, 0.4f, 0.8f)), wi = Normalize(new Vector3f(-0.2f, 0.3f, 0.9f));
            EXPECT_LT(Math.Abs(single.f(wo, wi, TransportMode.Radiance)[0] - mixture.f(wo, wi, TransportMode.Radiance)[0]), 1e-6f);
            EXPECT_LT(Math.Abs(single.PDF(wo, wi, TransportMode.Radiance, BxDFReflTransFlags.All) - mixture.PDF(wo, wi, TransportMode.Radiance, BxDFReflTransFlags.All)), 1e-6f);
        }

        // The star: the light goes back along the cone of each family, and a direction on none of the three cones gets far less
        [TEST("Chatoyant", "Rays")]
        public static void TheRaysOfTheStar()
        {
            ChatoyantBottomBxDF star = Star(0.05f, 0);
            Vector3f wo = Normalize(new Vector3f(0.3f, 0.4f, 0.8f));
            // The cone of the family with the axis a: the normal of the flake is across a, so wo and wi have opposite parts along a and the same across
            Float off = star.f(wo, wo, TransportMode.Radiance)[0];
            for (int i = 0; i < 3; ++i)
            {
                Float turn = i * 60 * (Pi / 180);
                Vector3f a = new Vector3f(std.cos(turn), std.sin(turn), 0);
                Vector3f along = Dot(wo, a) * a, across = wo - along;
                Vector3f onCone = Normalize(across - along);
                Float on = star.f(wo, onCone, TransportMode.Radiance)[0];
                EXPECT_GT(on, 20 * Math.Max(off, 1e-6f), "the ray of the family " + i);
            }
        }

        [TEST("Chatoyant", "Stack")]
        public static void StackChecks()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.repeats = 4;
            options.samples = 40000;
            options.pairs = 600;
            StackBxDF stack = new StackBxDF(new DielectricBxDF(1.54f, new TrowbridgeReitzDistribution(0f, 0f)), Bottom(0.2f, new Vector3f(1, 0, 0), 0.05f),
                                            1e-4f, new SampledSpectrum(0f), 0, 10, 1, true);
            BxDFCheckResult result = BxDFCheck.Run(stack, "Chatoyant stack", options);
            EXPECT_EQ(0, result.invalid, "negative or non finite values");
            EXPECT_LT(result.albedoMax, 1.02, "albedo above one");
        }
    }
}

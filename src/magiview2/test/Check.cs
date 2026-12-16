// (not in pbrt-v4) magiview2/test/Check.cs
//
// The check of the parts of magiview2 that do not use WPF, on the scenes of footprint/ in the repository.

using System;
using System.IO;
using System.Collections.Generic;
using magiview2;

namespace magiview2_logic_test
{
    // Check Definition
    public static class Check
    {
        private static int failures;
        private static string scenes;

        public static int Main()
        {
            scenes = FindScenes();
            ReadsAndPatchesTheIntegrator();
            TechniquesThatGoTogether();
            OutlineAndInspector();
            SamplerRegularisationAndWindow();
            Statistics();
            Console.WriteLine(failures == 0 ? "ALL OK" : failures + " FAILURES");
            return failures;
        }

        private static string FindScenes()
        {
            string directory = AppContext.BaseDirectory;
            while (directory != null && !Directory.Exists(Path.Combine(directory, "scenes", "productionfinal", "footprint")))
            {
                directory = Path.GetDirectoryName(directory);
            }
            return Path.Combine(directory, "scenes", "productionfinal", "footprint") + Path.DirectorySeparatorChar;
        }

        private static void Expect(bool ok, string what)
        {
            if (!ok)
            {
                ++failures;
            }
            Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        }

        private static void ReadsAndPatchesTheIntegrator()
        {
            string text = File.ReadAllText(scenes + "hall_gallery_footprint_on.pbrt");
            RenderSetup setup = RenderSetup.FromScene(text);
            Expect(setup.Integrator == "integralbdpt" && setup.MaxDepth == 7 && setup.Footprint, "reads the integrator, its depth and footprint");
            setup.FootprintScale = 3.5;
            setup.MaxDepth = 9;
            RenderSetup again = RenderSetup.FromScene(setup.Apply(text));
            Expect(again.FootprintScale == 3.5 && again.MaxDepth == 9 && again.Footprint, "writes the scale and the depth back");
            Expect(setup.Apply(text).Split('\n').Length == text.Split('\n').Length, "the rest of the scene is as it was");
            setup.Footprint = false;
            setup.Sms = true;
            setup.Normalise();
            string patched = setup.Apply(text);
            Expect(!patched.Split('\n')[3].Contains("footprint") && patched.Contains("\"bool sms\" true"), "a technique goes off and another on");
        }

        private static void TechniquesThatGoTogether()
        {
            string text = File.ReadAllText(scenes + "hall_gallery_footprint_on.pbrt");
            string reason;
            RenderSetup setup = RenderSetup.FromScene(text);
            Expect(!setup.CanEnable(Technique.ProxyTracing, out reason) && reason.Contains("Footprint"), "proxy tracing is off while footprint is on: " + reason);
            Expect(!setup.CanEnable(Technique.SpecularNee, out reason), "specular NEE is off while footprint is on");
            setup.Integrator = "integralvolpath";
            setup.Normalise();
            Expect(!setup.Footprint && !setup.CanEnable(Technique.Footprint, out reason), "the unidirectional integrator has no footprint");
        }

        private static void OutlineAndInspector()
        {
            string text = File.ReadAllText(scenes + "room_footprint_on.pbrt");
            SceneOutline outline = SceneOutline.Read(text);
            int shapes = 0;
            int lights = 0;
            int materials = 0;
            foreach (OutlineItem item in outline.Items)
            {
                shapes += item.Kind == OutlineKind.Shape ? 1 : 0;
                lights += item.Kind == OutlineKind.Light ? 1 : 0;
                materials += item.Kind == OutlineKind.Material ? 1 : 0;
            }
            Expect(shapes == 8 && lights == 1 && materials >= 4, "the outline lists " + shapes + " shapes, " + lights + " light, " + materials + " materials");
            OutlineItem sphere = outline.Items.Find((OutlineItem i) => i.Kind == OutlineKind.Shape && i.Name.StartsWith("sphere"));
            SceneStatement material = outline.Statements[sphere.MaterialIndex];
            Expect(material.Directive == "Material" && material.Kind == "conductor", "the sphere has the conductor material in force");
            SceneParameter roughness = material.Find("roughness");
            Expect(roughness != null && roughness.Plain == "0.08", "its roughness is 0.08");
            string edited = SceneText.SetParameter(text, material, "float", "roughness", "0.25");
            SceneOutline again = SceneOutline.Read(edited);
            Expect(again.Statements[outline.Statements.IndexOf(material)].Find("roughness").Plain == "0.25", "the roughness is edited in the text");
        }

        private static void SamplerRegularisationAndWindow()
        {
            string text = File.ReadAllText(scenes + "room_footprint_on.pbrt");
            RenderSetup setup = RenderSetup.FromScene(text);
            setup.Sampler = "zsobol";
            setup.CropWindow = new double[] { 0.25, 0.75, 0.25, 0.75 };
            setup.Regularize = true;
            string patched = setup.Apply(text);
            RenderSetup back = RenderSetup.FromScene(patched);
            Expect(back.Sampler == "zsobol" && back.Regularize, "the sampler and the regularisation are written");
            Expect(patched.Contains("cropwindow"), "a region is written as the crop window of the film");
            Expect(setup.Signature() != RenderSetup.FromScene(text).Signature(), "a changed setup has another signature");
        }

        private static void Statistics()
        {
            int width = 32;
            int height = 32;
            float[] flat = new float[3 * width * height];
            float[] noisy = new float[3 * width * height];
            Random random = new Random(1);
            for (int i = 0; i < width * height; ++i)
            {
                for (int c = 0; c < 3; ++c)
                {
                    flat[3 * i + c] = 1;
                    noisy[3 * i + c] = (float)(1 + 0.5 * (random.NextDouble() - 0.5));
                }
            }
            RunRecord a = RunRecord.Make("scene", "a", 16, 1, 10, width, height, flat);
            RunRecord b = RunRecord.Make("scene", "b", 16, 1, 10, width, height, noisy);
            Expect(a.Noise < 1e-6 && b.Noise > 0.05, "a flat image has no noise and a noisy one has some: " + b.Noise);
            Expect(Math.Abs(a.Mean - 1) < 1e-6 && Math.Abs(b.Mean - 1) < 0.02, "the means");
            Expect(ImageStatistics.Efficiency(b, b) == 1, "a render is as efficient as itself");
            RunRecord slower = RunRecord.Make("scene", "c", 32, 1, 20, width, height, noisy);
            Expect(Math.Abs(ImageStatistics.Efficiency(b, slower) - 2) < 1e-6, "the same noise in half the time is twice as efficient");
            double largest;
            byte[] difference = ImageStatistics.DifferencePicture(a, b, out largest);
            Expect(difference != null && largest > 0.1, "the difference picture has its largest at " + largest);
        }
    }
}

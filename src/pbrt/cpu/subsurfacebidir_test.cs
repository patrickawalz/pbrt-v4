// (not in pbrt-v4) subsurfacebidir_test.cs
//
// The bidirectional integrators follow a transmission through a subsurface material through its BSSRDF as volpath does: the entry point and the exit
// point of the profile are two vertices of the camera subpath, and no strategy joins them or lets a light subpath cross the profile.

using System;
using System.IO;
using testing;

namespace pbrt
{
    public static unsafe class SubsurfaceBidirTests
    {
        // A sphere of a subsurface material under a light at infinity and a small area light. A subsurface scattering counts as two vertices of a
        // bidirectional path (the entry point and the exit point), and as one bounce of volpath, so volpath has one bounce less.
        static string Scene(string integrator, int maxDepth, bool environment, bool area)
        {
            return "LookAt 0 0 -4  0 0 0  0 1 0\n" +
                   "Camera \"perspective\" \"float fov\" 35\n" +
                   "Film \"rgb\" \"integer xresolution\" 32 \"integer yresolution\" 32 \"string filename\" \"out.exr\"\n" +
                   "Sampler \"independent\" \"integer pixelsamples\" 64\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" " + maxDepth + "\n" +
                   "WorldBegin\n" +
                   (environment ? "LightSource \"infinite\" \"rgb L\" [0.5 0.5 0.6]\n" : "") +
                   (area ? "AttributeBegin\nAreaLightSource \"diffuse\" \"rgb L\" [8 8 8]\nTranslate 2 3 -3\nShape \"sphere\" \"float radius\" 0.5\nAttributeEnd\n" : "") +
                   "Material \"subsurface\" \"float eta\" 1.33 \"float roughness\" 0.05 \"rgb reflectance\" [0.8 0.5 0.3] \"rgb mfp\" [0.3 0.2 0.1]\n" +
                   "Shape \"sphere\" \"float radius\" 1\n";
        }

        static double Mean(OslRender image)
        {
            double sum = 0;
            for (int i = 0; i < image.rgb.Length; ++i)
            {
                sum += image.rgb[i];
            }
            return sum / image.rgb.Length;
        }

        static void Compare(string name, bool environment, bool area, double tolerance)
        {
            string dir = Path.Combine(Path.GetTempPath(), "subsurfacebidir_test");
            Directory.CreateDirectory(dir);
            OslRender reference = OslRenderTools.Render(name + "_volpath", Scene("volpath", 1, environment, area), 64, 7, "", dir);
            if (reference == null)
            {
                return;
            }
            double expected = Mean(reference);
            EXPECT_GT(expected, 0.0);
            foreach (string integrator in new string[] { "bdpt", "integralbdpt", "jrlt" })
            {
                OslRender image = OslRenderTools.Render(name + "_" + integrator, Scene(integrator, 2, environment, area), 64, 11, "", dir);
                if (image == null)
                {
                    continue;
                }
                double mean = Mean(image);
                EXPECT_NEAR(mean, expected, tolerance * expected, integrator + " " + mean + ", volpath " + expected);
            }
        }

        [TEST("SubsurfaceBidir", "LightAtInfinity")]
        public static void SubsurfaceBidir_LightAtInfinity()
        {
            Compare("sss_env", true, false, 0.03);
        }

        [TEST("SubsurfaceBidir", "AreaLight")]
        public static void SubsurfaceBidir_AreaLight()
        {
            Compare("sss_area", false, true, 0.06);
        }
    }
}

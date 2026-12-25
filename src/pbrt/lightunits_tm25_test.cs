// (not in pbrt-v4) lightunits_tm25_test.cs
//
// Tests of the reader of TM-25 ray files (tm25file.cs) and of the light of a ray file (rayfilelight.cs): the layouts of the file (with and without a
// spectral table, with additional columns and text, with the optional columns of a ray), the errors of a bad file, the flux that the light emits, the
// densities of the light against the ones that it samples with, and the illuminance of the light against the closed form of a Lambertian square.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using testing;

namespace pbrt
{
    public static unsafe partial class LightUnitsTests
    {
        private sealed class Tm25Builder
        {
            public int version = 2013;
            public int spectralId;
            public float luminousFlux;
            public float radiantFlux;
            public bool radiant = true;
            public bool luminous;
            public bool wavelength;
            public bool stokes;
            public bool tristimulus;
            public bool spectrumIndex;
            public List<float[]> tables = new List<float[]>();
            public int additionalColumns;
            public string additionalText = "";
            public string name = "TEST LED";
            public float minimumWavelength = 400;
            public float maximumWavelength = 700;
            // x y z kx ky kz, then radiant, wavelength, luminous, index (the columns that are on)
            public List<double[]> rays = new List<double[]>();

            private static void Utf32(byte[] data, int offset, string text)
            {
                for (int i = 0; i < text.Length; ++i)
                    BitConverter.GetBytes((uint)text[i]).CopyTo(data, offset + 4 * i);
            }

            public byte[] Build()
            {
                MemoryStream ms = new MemoryStream();
                BinaryWriter w = new BinaryWriter(ms);
                byte[] head = new byte[Tm25File.FixedHeaderSize];
                Encoding.ASCII.GetBytes("TM25").CopyTo(head, 0);
                BitConverter.GetBytes(version).CopyTo(head, 4);
                BitConverter.GetBytes(-1).CopyTo(head, 8);
                BitConverter.GetBytes(luminousFlux).CopyTo(head, 12);
                BitConverter.GetBytes(radiantFlux).CopyTo(head, 16);
                BitConverter.GetBytes((ulong)rays.Count).CopyTo(head, 20);
                Encoding.ASCII.GetBytes("2026-05-12 13:57:44").CopyTo(head, 28);
                BitConverter.GetBytes(spectralId).CopyTo(head, 60);
                BitConverter.GetBytes(float.NaN).CopyTo(head, 64);
                BitConverter.GetBytes(minimumWavelength).CopyTo(head, 68);
                BitConverter.GetBytes(maximumWavelength).CopyTo(head, 72);
                BitConverter.GetBytes(tables.Count).CopyTo(head, 76);
                BitConverter.GetBytes(additionalColumns).CopyTo(head, 80);
                int textBytes = additionalText.Length == 0 ? 0 : (4 * additionalText.Length + 31) / 32 * 32;
                BitConverter.GetBytes(textBytes).CopyTo(head, 84);
                int[] flags = { 1, 1, radiant ? 1 : 0, wavelength ? 1 : 0, luminous ? 1 : 0, stokes ? 1 : 0, tristimulus ? 1 : 0, spectrumIndex ? 1 : 0 };
                for (int i = 0; i < 8; ++i)
                    BitConverter.GetBytes(flags[i]).CopyTo(head, 256 + 4 * i);
                Utf32(head, 288, name);
                Utf32(head, 288 + 4000, "Magi tests");
                w.Write(head);
                int tableBytes = 0;
                foreach (float[] table in tables)
                {
                    int n = table.Length / 2;
                    w.Write(n);
                    for (int i = 0; i < table.Length; ++i)
                        w.Write(table[i]);
                    tableBytes += 4 + 8 * n;
                }
                if (tables.Count > 0)
                    w.Write(new byte[(32 - tableBytes % 32) % 32]);
                for (int c = 0; c < additionalColumns; ++c)
                {
                    byte[] column = new byte[512];
                    Utf32(column, 0, "column " + c);
                    w.Write(column);
                }
                if (textBytes > 0)
                {
                    byte[] text = new byte[textBytes];
                    Utf32(text, 0, additionalText);
                    w.Write(text);
                }
                foreach (double[] ray in rays)
                {
                    for (int i = 0; i < 6; ++i)
                        w.Write((float)ray[i]);
                    int next = 6;
                    if (radiant)
                        w.Write((float)ray[next++]);
                    if (wavelength)
                        w.Write((float)ray[next++]);
                    if (luminous)
                        w.Write((float)ray[next++]);
                    if (stokes)
                        for (int i = 0; i < 6; ++i)
                            w.Write(0.0f);
                    if (tristimulus)
                    {
                        w.Write(0.1f);
                        w.Write(0.2f);
                    }
                    if (spectrumIndex)
                        w.Write((int)ray[next++]);
                    for (int c = 0; c < additionalColumns; ++c)
                        w.Write(7.0f);
                }
                w.Flush();
                return ms.ToArray();
            }

            public string Write()
            {
                string path = Path.Combine(Path.GetTempPath(), "magi_test_" + Guid.NewGuid().ToString("N") + ".TM25RAY");
                File.WriteAllBytes(path, Build());
                return path;
            }
        }

        private static float[] SpectrumTable(int points, float first, float step)
        {
            float[] t = new float[2 * points];
            for (int i = 0; i < points; ++i)
            {
                t[2 * i] = first + step * i;
                t[2 * i + 1] = i == points / 2 ? 100 : 1;
            }
            return t;
        }

        // A Lambertian source of the given side in millimeters: rays with cosine weighted directions from a square at z = -0.5, each of the same flux
        private static Tm25Builder LambertianSquare(int count, double side, double lumens, bool photometric, int seed)
        {
            Tm25Builder b = new Tm25Builder();
            b.radiant = !photometric;
            b.luminous = photometric;
            b.luminousFlux = photometric ? (float)lumens : 0;
            b.radiantFlux = photometric ? 0 : (float)lumens;
            Random random = new Random(seed);
            for (int i = 0; i < count; ++i)
            {
                double u = random.NextDouble();
                double v = random.NextDouble();
                double sinG = Math.Sqrt(u);
                double cosG = Math.Sqrt(1 - u);
                double phi = 2 * Math.PI * v;
                double x = (random.NextDouble() - 0.5) * side;
                double y = (random.NextDouble() - 0.5) * side;
                b.rays.Add(new double[] { x, y, -0.5, sinG * Math.Cos(phi), sinG * Math.Sin(phi), cosG, lumens / count });
            }
            return b;
        }

        private static bool Tm25Throws(string fragment, Func<byte[]> file)
        {
            string path = Path.Combine(Path.GetTempPath(), "magi_test_" + Guid.NewGuid().ToString("N") + ".TM25RAY");
            File.WriteAllBytes(path, file());
            try
            {
                Tm25File.ReadHeader(path);
            }
            catch (Tm25FormatException e)
            {
                if (e.Message.Contains(fragment))
                    return true;
                Console.WriteLine("the message \"" + e.Message + "\" does not hold \"" + fragment + "\"");
                return false;
            }
            finally
            {
                File.Delete(path);
            }
            Console.WriteLine("no error, wanted \"" + fragment + "\"");
            return false;
        }

        [TEST("LightUnits", "Tm25FileLayouts")]
        public static void Tm25FileLayouts()
        {
            // A table of 51 points, as in the files of the vendors: the rays start at 36 704
            Tm25Builder withTable = new Tm25Builder();
            withTable.spectralId = 3;
            withTable.tables.Add(SpectrumTable(51, 220, 2));
            withTable.minimumWavelength = 220;
            withTable.maximumWavelength = 320;
            withTable.radiantFlux = 0.051f;
            for (int i = 0; i < 10; ++i)
                withTable.rays.Add(new double[] { 0.1 * i, 0.2, -0.75, 0.6, 0, 0.8, 0.0051 });
            string path = withTable.Write();
            Tm25Header h = Tm25File.ReadHeader(path);
            EXPECT_EQ(h.rayStart, 36704L);
            EXPECT_EQ(h.recordSize, 28);
            EXPECT_EQ(h.rayCount, 10L);
            EXPECT_TRUE(h.spectralKind == Tm25SpectralKind.SharedTable);
            EXPECT_EQ(h.tables[0].wavelengths.Length, 51);
            EXPECT_NEAR(h.tables[0].wavelengths[50], 320, 1e-6);
            EXPECT_EQ(h.SourceName, "TEST LED");
            EXPECT_EQ(h.text[1], "Magi tests");
            EXPECT_EQ(h.dateTime, "2026-05-12 13:57:44");
            using (Tm25RayReader reader = new Tm25RayReader(path, h))
            {
                Tm25Ray ray;
                int n = 0;
                while (reader.Next(out ray))
                {
                    EXPECT_NEAR(ray.x, 0.1 * n, 1e-6);
                    EXPECT_NEAR(ray.kz, 0.8, 1e-6);
                    EXPECT_NEAR(ray.radiantFlux, 0.0051, 1e-7);
                    ++n;
                }
                EXPECT_EQ(n, 10);
            }
            File.Delete(path);

            // A table of 81 points: 652 bytes, padded to 672
            Tm25Builder wide = new Tm25Builder();
            wide.spectralId = 3;
            wide.tables.Add(SpectrumTable(81, 380, 5));
            wide.rays.Add(new double[] { 0, 0, 0, 0, 0, 1, 1 });
            path = wide.Write();
            EXPECT_EQ(Tm25File.ReadHeader(path).rayStart, 36288L + 672);
            File.Delete(path);

            // No table: the rays start right after the fixed header
            Tm25Builder plain = new Tm25Builder();
            plain.radiant = false;
            plain.luminous = true;
            plain.tristimulus = true;
            plain.luminousFlux = 24;
            plain.rays.Add(new double[] { 0, 0, 0, 0, 0, 1, 24 });
            path = plain.Write();
            h = Tm25File.ReadHeader(path);
            EXPECT_EQ(h.rayStart, 36288L);
            EXPECT_EQ(h.recordSize, 24 + 4 + 8);
            File.Delete(path);

            // Additional columns and text move the rays, and every optional column takes its place
            Tm25Builder full = new Tm25Builder();
            full.spectralId = 2;
            full.radiant = true;
            full.wavelength = true;
            full.luminous = true;
            full.stokes = true;
            full.tristimulus = true;
            full.additionalColumns = 2;
            full.additionalText = "notes";
            full.rays.Add(new double[] { 1, 2, 3, 0, 0, 1, 0.5, 555, 340 });
            path = full.Write();
            h = Tm25File.ReadHeader(path);
            EXPECT_EQ(h.rayStart, 36288L + 2 * 512 + 32);
            EXPECT_EQ(h.recordSize, 24 + 4 + 4 + 4 + 24 + 8 + 8);
            EXPECT_EQ(h.additionalColumnNames[1], "column 1");
            using (Tm25RayReader reader = new Tm25RayReader(path, h))
            {
                Tm25Ray ray;
                EXPECT_TRUE(reader.Next(out ray));
                EXPECT_NEAR(ray.radiantFlux, 0.5, 1e-7);
                EXPECT_NEAR(ray.wavelength, 555, 1e-4);
                EXPECT_NEAR(ray.luminousFlux, 340, 1e-4);
                EXPECT_NEAR(ray.z, 3, 1e-6);
            }
            File.Delete(path);
        }

        [TEST("LightUnits", "Tm25BadFilesAreErrorsWithTheirReason")]
        public static void Tm25BadFilesAreErrorsWithTheirReason()
        {
            Func<Tm25Builder> good = () =>
            {
                Tm25Builder b = LambertianSquare(20, 2, 1, true, 1);
                return b;
            };
            EXPECT_TRUE(Tm25Throws("not a TM-25", () => { byte[] d = good().Build(); d[0] = (byte)'X'; return d; }));
            EXPECT_TRUE(Tm25Throws("only 2013", () => { Tm25Builder b = good(); b.version = 2020; return b.Build(); }));
            EXPECT_TRUE(Tm25Throws("header of a TM-25 file", () => new byte[100]));
            EXPECT_TRUE(Tm25Throws("says", () => { byte[] d = good().Build(); Array.Resize(ref d, d.Length - 5); return d; }));
            EXPECT_TRUE(Tm25Throws("says", () => { byte[] d = good().Build(); Array.Resize(ref d, d.Length + 3); return d; }));
            EXPECT_TRUE(Tm25Throws("neither a radiant nor a luminous", () => { Tm25Builder b = good(); b.luminous = false; b.radiant = false; return b.Build(); }));
            EXPECT_TRUE(Tm25Throws("identifier of the spectral data", () => { Tm25Builder b = good(); b.spectralId = 7; return b.Build(); }));
            EXPECT_TRUE(Tm25Throws("number of tables is 0", () => { Tm25Builder b = good(); b.spectralId = 3; return b.Build(); }));
            EXPECT_TRUE(Tm25Throws("flag of the known data", () => { byte[] d = good().Build(); d[256 + 8] = 2; return d; }));
            EXPECT_TRUE(Tm25Throws("not Unicode", () => { byte[] d = good().Build(); d[288 + 4 * 5 + 3] = 0x7F; return d; }));
        }

        // The luminance of the flux of a light in lumens: the mean over many sets of wavelengths of the luminance that each set gives
        private static double MeanLuminance(Light light)
        {
            double sum = 0;
            int n = 200000;
            for (int i = 0; i < n; ++i)
            {
                SampledWavelengths l = SampledWavelengths.SampleVisible((i + 0.5f) / n);
                sum += light.Phi(l).y(l) * 106.856895;
            }
            return sum / n;
        }

        private static (Tm25Emission, RayFileLight) MakeRayFileLight(string path, params ParsedParameter[] extra)
        {
            List<ParsedParameter> parameters = new List<ParsedParameter>();
            parameters.Add(StringParameter("filename", path));
            parameters.AddRange(extra);
            RayFileLight light = RayFileLight.Create(new Transform(), null, Dictionary(parameters.ToArray()), RGBColorSpace.sRGB, new FileLoc(), new Allocator());
            return (null, light);
        }

        private static ParsedParameter IntParameter(string name, int value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "integer";
            p.name = name;
            p.AddInt(value);
            return p;
        }

        [TEST("LightUnits", "RayFileLightEmitsTheFluxOfItsFileAndItsDensitiesAgree")]
        public static void RayFileLightEmitsTheFluxOfItsFileAndItsDensitiesAgree()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            string path = LambertianSquare(300000, 2, 1000, true, 5).Write();
            try
            {
                // 2 mm square at 0.1: a square of 0.2 units
                ParsedParameter unit = Parameter("float", "unitscale", 0.1f);
                ParsedParameter positions = IntParameter("positionresolution", 6);
                ParsedParameter directions = IntParameter("directionresolution", 24);
                RayFileLight light = MakeRayFileLight(path, unit, positions, directions).Item2;
                // the flux of the file (1000 lm, one nit of spectrum): the light reports it and every sample carries it
                double flux = Luminous(light.Phi(lambda));
                Random random = new Random(11);
                double worst = 0;
                for (int i = 0; i < 20000; ++i)
                {
                    SampledWavelengths l = lambda;
                    Point2f u1 = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                    Point2f u2 = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                    pstd.optional<LightLeSample> s = light.SampleLe(u1, u2, ref l, 0);
                    if (!s)
                        continue;
                    LightLeSample sample = s.value();
                    double weight = Luminous(sample.L) * sample.AbsCosTheta(sample.ray.d) / (sample.pdfPos * sample.pdfDir);
                    worst = Math.Max(worst, Math.Abs(weight / flux - 1));
                    // the densities that the integrators ask for are the ones of the sample
                    Float pdfPos, pdfDir;
                    light.PDF_Le(sample.ray, &pdfPos, &pdfDir);
                    EXPECT_NEAR(pdfPos / sample.pdfPos, 1.0, 2e-3);
                    EXPECT_NEAR(pdfDir / sample.pdfDir, 1.0, 2e-3);
                    Float pdfPosI, pdfDirI;
                    light.PDF_Le(sample.intr.value(), sample.ray.d, &pdfPosI, &pdfDirI);
                    EXPECT_NEAR(pdfPosI / sample.pdfPos, 1.0, 2e-3);
                    EXPECT_NEAR(pdfDirI / sample.pdfDir, 1.0, 2e-3);
                }
                EXPECT_LT(worst, 2e-3);

                // the directions of the samples are the ones of the rays: for the Lambertian source a quarter of the flux is within 30 degrees of the axis,
                // and the mean cosine is 2/3
                int within = 0;
                double cosineSum = 0;
                int taken = 0;
                for (int i = 0; i < 100000; ++i)
                {
                    SampledWavelengths l = lambda;
                    pstd.optional<LightLeSample> s = light.SampleLe(new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()),
                                                                    new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), ref l, 0);
                    if (!s)
                        continue;
                    ++taken;
                    double c = Math.Abs(s.value().ray.d.z);
                    cosineSum += c;
                    if (c > Math.Cos(30 * Math.PI / 180))
                        ++within;
                }
                EXPECT_NEAR((double)within / taken, 0.25, 0.01);
                EXPECT_NEAR(cosineSum / taken, 2.0 / 3.0, 0.01);

                // The illuminance on the axis, 0.5 below the middle of the square, on a surface that faces up: the light is the file's 1000 lm, a Lambertian
                // square of 0.2 x 0.2 that emits to the front only, of radiance L = flux / (pi A). By the closed form of the integral over the square.
                double side = 0.2;
                double radiance = 1000 / (Math.PI * side * side);
                // (the rays of the file start 0.5 mm, 0.05 units, behind the origin of the file along its axis, and the plane of the light is there: the receiver is 0.55 from it)
                double h = 0.55;
                int steps = 400;
                double exact = 0;
                for (int i = 0; i < steps; ++i)
                {
                    for (int j = 0; j < steps; ++j)
                    {
                        double x = -side / 2 + side * (i + 0.5) / steps;
                        double y = -side / 2 + side * (j + 0.5) / steps;
                        double d2 = x * x + y * y + h * h;
                        exact += radiance * (h / Math.Sqrt(d2)) * (h / Math.Sqrt(d2)) / d2 * (side * side / (steps * steps));
                    }
                }
                Point3f receiver = new Point3f(0, 0, -0.5f);
                LightSampleContext ctx = new LightSampleContext(new Point3fi(receiver), new Normal3f(0, 0, 1), new Normal3f(0, 0, 1));
                double sum = 0;
                int count = 400000;
                for (int i = 0; i < count; ++i)
                {
                    pstd.optional<LightLiSample> s = light.SampleLi(ctx, new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), lambda);
                    if (!s)
                        continue;
                    LightLiSample sample = s.value();
                    sum += Luminous(sample.L) * Math.Abs(sample.wi.z) / sample.pdf;
                }
                // (the sample is for one wavelength: the flux of the light for that wavelength over its 1000 lm is the factor of the spectrum)
                EXPECT_NEAR(sum / count / (exact * flux / 1000.0), 1.0, 0.02);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TEST("LightUnits", "RayFileLightPowerAxisAndSpectrum")]
        public static void RayFileLightPowerAxisAndSpectrum()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            // a radiometric file with a table: the efficacy follows from the table, and a power of the scene sets the flux
            Tm25Builder b = LambertianSquare(50000, 2, 0.5, false, 3);
            b.spectralId = 3;
            b.tables.Add(SpectrumTable(41, 500, 1));
            b.minimumWavelength = 500;
            b.maximumWavelength = 540;
            string path = b.Write();
            try
            {
                RayFileLight own = MakeRayFileLight(path, Parameter("float", "unitscale", 0.1f), IntParameter("positionresolution", 4), IntParameter("directionresolution", 16)).Item2;
                // the table peaks at 520 nm (100 against 1): about 683 lm/W times the luminosity of 520 nm (0.71) for the light of the file
                double lumens = MeanLuminance(own);
                EXPECT_GT(lumens, 0.5 * 683 * 0.5);
                EXPECT_LT(lumens, 0.5 * 683);
                RayFileLight powered = MakeRayFileLight(path, Parameter("float", "unitscale", 0.1f), IntParameter("positionresolution", 4),
                                                        IntParameter("directionresolution", 16), Parameter("float", "power", 40), Parameter("float", "efficacy", 25)).Item2;
                // 1000 lm, whatever the table
                // (the same flux as a point light of the same power, whatever the way the luminance is estimated)
                PointLight point = PointLight.Create(new Transform(), null, Dictionary(Parameter("float", "power", 40), Parameter("float", "efficacy", 25)),
                                                     RGBColorSpace.sRGB, new FileLoc(), new Allocator());
                EXPECT_NEAR(MeanLuminance(powered) / MeanLuminance(point), 1.0, 8e-3);
            }
            finally
            {
                File.Delete(path);
            }

            // a radiometric file with no spectral data cannot tell its lumens: an error, unless the scene says
            Tm25Builder none = LambertianSquare(1000, 2, 0.5, false, 3);
            string nonePath = none.Write();
            try
            {
                MakeRayFileLight(nonePath, Parameter("float", "unitscale", 0.1f), IntParameter("positionresolution", 2), IntParameter("directionresolution", 8),
                                 Parameter("float", "efficacy", 100));
            }
            finally
            {
                File.Delete(nonePath);
            }
        }

        [TEST("LightUnits", "AreaLightPowerIsSharedByTheTrianglesOfTheObject")]
        public static void AreaLightPowerIsSharedByTheTrianglesOfTheObject()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            FileLoc loc = new FileLoc();
            Allocator alloc = new Allocator();
            // a quad of two triangles of different areas: 1000 lm for the quad, not for each triangle
            Point3f[] p = { new Point3f(0, 0, 0), new Point3f(2, 0, 0), new Point3f(0, 1, 0), new Point3f(0.5f, 1, 0) };
            TriangleMesh mesh = new TriangleMesh(new Transform(), false, new pstd.vector<int>(new int[] { 0, 1, 2, 2, 1, 3 }), new pstd.vector<Point3f>(p),
                                                 new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(), new pstd.vector<Point2f>(), new pstd.vector<int>(), alloc);
            pstd.vector<Shape> triangles = Triangle.CreateTriangles(mesh, alloc);
            Float total = triangles[0].Area() + triangles[1].Area();
            ParsedParameter[] power = { Parameter("float", "power", 1000) };
            PointLight reference = PointLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc);
            double flux = Luminous(reference.Phi(lambda));
            double sum = 0;
            for (int i = 0; i < 2; ++i)
            {
                DiffuseAreaLight light = DiffuseAreaLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc, triangles[i], null, null, total);
                sum += Luminous(light.Phi(lambda));
            }
            EXPECT_NEAR(sum / flux, 1.0, 2e-3);
            // alone (no object area) a shape has the whole power, as before
            DiffuseAreaLight alone = DiffuseAreaLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc, triangles[0], null);
            EXPECT_NEAR(Luminous(alone.Phi(lambda)) / flux, 1.0, 2e-3);
        }
    }
}

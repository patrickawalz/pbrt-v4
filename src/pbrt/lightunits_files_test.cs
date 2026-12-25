// (not in pbrt-v4) lightunits_files_test.cs
//
// Reads every photometric file (.ies, .ldt) of a folder that the environment variable MAGI_PHOTOMETRY_DIR names, and checks what can be checked
// of any luminaire: the file loads, the flux is positive and finite, the peak is not below the mean, and the candela are finite and not
// negative in directions all around. The summary lines go to the console. Without the variable the test does nothing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using testing;

namespace pbrt
{
    public static unsafe class LightUnitsFilesTests
    {
        [TEST("LightUnits", "PhotometricFilesOfAFolder")]
        public static void PhotometricFilesOfAFolder()
        {
            string folder = Environment.GetEnvironmentVariable("MAGI_PHOTOMETRY_DIR");
            if (string.IsNullOrEmpty(folder))
                return;
            List<string> names = new List<string>();
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension == ".ies" || extension == ".ldt" || extension == ".xml" || extension == ".json")
                    names.Add(file);
            }
            names.Sort(StringComparer.Ordinal);
            int failures = 0;
            foreach (string file in names)
            {
                try
                {
                    IesProfile profile = IesProfile.Load(file);
                    bool ok = profile.Flux > 0 && !double.IsInfinity(profile.Flux) && profile.MaxCandela >= profile.MeanCandela * 0.999;
                    Random random = new Random(1);
                    for (int i = 0; i < 2000 && ok; ++i)
                    {
                        double z = 2 * random.NextDouble() - 1;
                        double phi = 2 * Math.PI * random.NextDouble();
                        double r = Math.Sqrt(Math.Max(0, 1 - z * z));
                        double c = profile.Candela(r * Math.Cos(phi), r * Math.Sin(phi), z);
                    {
                        ok = c >= 0 && !double.IsNaN(c) && !double.IsInfinity(c) && c <= profile.MaxCandela * 1.0001;
                        if (!ok)
                            Console.WriteLine("  direction " + r * Math.Cos(phi) + " " + r * Math.Sin(phi) + " " + z + " has " + c + " candela, the peak is " + profile.MaxCandela);
                    }
                    }
                    Console.WriteLine((ok ? "ok   " : "BAD  ") + Path.GetFileName(file) + " | " + profile.version + " type " +
                                      profile.photometricType + " | lamps " + profile.lampCount + " x " +
                                      profile.lumensPerLamp.ToString("G6", CultureInfo.InvariantCulture) + " lm | flux " +
                                      profile.Flux.ToString("G6", CultureInfo.InvariantCulture) + " | peak " +
                                      profile.MaxCandela.ToString("G6", CultureInfo.InvariantCulture) + " | cosmean " +
                                      profile.CosineWeightedMean.ToString("G6", CultureInfo.InvariantCulture) + " | planes " +
                                      profile.horizontalAngles.Length + " x " + profile.verticalAngles.Length);
                    if (!ok)
                        ++failures;
                }
                catch (Exception e)
                {
                    ++failures;
                    Console.WriteLine("FAIL " + Path.GetFileName(file) + " | " + e.Message);
                }
            }
            Console.WriteLine("files: " + names.Count + ", failures: " + failures);
            if (failures > 0)
                throw new Exception(failures + " photometric files failed");
        }
    }
}

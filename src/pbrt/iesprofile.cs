// (not in pbrt-v4) iesprofile.cs
//
// The photometric data of a luminaire in the IES LM-63 format (the 1986, 1991, 1995, 2002 and 2019 files), read and evaluated for the lights.
//
//   The file       The header ("IESNA:LM-63-..." or none, as in the 1986 files), the keywords ("[MANUFAC]", "[MORE]" continuing the last one),
//                  the "TILT=" line (NONE, INCLUDE with the data that follows, or the name of a file with the tilt data), and then the numbers:
//                  lamps, lumens per lamp (-1 for the absolute photometry), candela multiplier, vertical and horizontal angle counts, photometric
//                  type (1 = C, 2 = B, 3 = A), units of the dimensions (1 = feet, 2 = meters), width, length, height of the luminous opening,
//                  ballast factor, ballast-lamp photometric factor (the "future use" of the 2002 files), input watts, the vertical angles, the
//                  horizontal angles and the table of candela, one row per horizontal angle. The numbers may be separated by commas.
//   Symmetry      Type C: one horizontal plane (the same all around), 0 to 90 (the four quadrants), 0 to 180 (the two halves), 90 to 270 (the
//                  halves about the other plane), 0 to 360 and any other range (periodic, interpolated across the gap). Types A and B: one
//                  plane, 0 to 90 or -90 to 0 (mirrored) and -90 to 90; the vertical angles from 0 are mirrored. What the table does not cover
//                  emits nothing.
//   Frame         The nadir of the luminaire (the vertical angle 0 of type C, the beam axis of the types A and B) is the +z of the frame of the
//                  profile. Type C: the vertical angle is the angle from +z and the horizontal angle the azimuth from +x toward +y. Type A: the
//                  vertical angle is the elevation toward +y and the horizontal angle the azimuth about +y from +z toward +x
//                  (direction = (cos V sin H, sin V, cos V cos H)). Type B: the horizontal angle is the angle toward +x and the vertical angle
//                  the elevation about +x (direction = (sin H, cos H sin V, cos H cos V)). Nothing leaves behind the plane z = 0 in A and B.
//   Interpolation Bilinear in the angles, between the angles of the table (they need not be regular).
//   Units         The candela of the table times the candela multiplier, the ballast factor and the ballast-lamp photometric factor.
//   Flux          Integrated over the sphere on a fine grid (the table has steps, a quadrature of the table would be wrong at them).
//   The tilt      The data of TILT=INCLUDE or of a tilt file is read and checked, and not applied: it describes how the lamp tilts in the
//                  luminaire, the photometry of the luminaire is the file as it is measured.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace pbrt
{
    public enum IesPhotometricType
    {
        TypeC = 1,
        TypeB = 2,
        TypeA = 3
    }

    public sealed class IesFormatException : Exception
    {
        public IesFormatException(string message) : base(message) { }
    }

    public sealed partial class IesProfile
    {
        // The "[KEY]" lines, the keys in upper case, a continued value joined with spaces
        public readonly Dictionary<string, string> keywords = new Dictionary<string, string>();
        public string version = "LM-63-1986";
        public string sourceName = "";

        public int lampCount;
        // -1 for the absolute photometry (the candela are the candela of the luminaire)
        public double lumensPerLamp;
        public double candelaMultiplier;
        public IesPhotometricType photometricType;
        // 1 feet, 2 meters
        public int unitsType;
        public double width, length, height;
        public double ballastFactor;
        public double ballastLampPhotometricFactor;
        public double inputWatts;

        // The angles of the table, in degrees, and its values in candela before the multipliers: values[horizontal][vertical]
        public double[] verticalAngles;
        public double[] horizontalAngles;
        public double[][] values;

        // The factor from the table to the candela of the luminaire
        public double ValueScale { get { return candelaMultiplier * ballastFactor * ballastLampPhotometricFactor; } }

        // The luminous flux of the profile in lumens, the integral of the candela over the sphere, and the largest candela
        public double Flux { get { return flux; } }
        public double MaxCandela { get { return maxCandela; } }
        // The mean candela over the sphere, Flux / 4 pi
        public double MeanCandela { get { return flux / (4 * Math.PI); } }
        // The mean of the candela times the cosine over the hemisphere z > 0, divided by pi: the radiance of a surface that emits the profile,
        // for a Lambertian surface of 1
        public double CosineWeightedMean { get { return cosineMean; } }

        // The planes of the table after the symmetry has been completed (see Symmetry above)
        private enum HorizontalSymmetry
        {
            None,
            Axial,
            Quadrant,
            Bilateral0To180,
            Bilateral90To270,
            Periodic,
            MirroredPositive,
            MirroredNegative,
            Lateral
        }

        private HorizontalSymmetry horizontalSymmetry;
        private bool verticalMirrored;
        private double flux;
        private double maxCandela;
        private double cosineMean;

        private const double AngleTolerance = 1e-3;

        // ------------------------------------------------------------------------------------------------------------------------------
        // Reading

        public static IesProfile Load(string filename)
        {
            string text;
            try
            {
                // an ATLA S001 / TM-33 file is XML or JSON in UTF-8, the others are in the Latin-1 of the old files
                byte[] bytes = File.ReadAllBytes(filename);
                int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                while (start < bytes.Length && (bytes[start] == ' ' || bytes[start] == '\t' || bytes[start] == '\r' || bytes[start] == '\n'))
                    ++start;
                bool markup = start < bytes.Length && (bytes[start] == '<' || bytes[start] == '{');
                text = (markup ? Encoding.UTF8 : Encoding.Latin1).GetString(bytes);
            }
            catch (Exception e)
            {
                throw new IesFormatException(filename + ": cannot be read (" + e.Message + ")");
            }
            string directory = Path.GetDirectoryName(Path.GetFullPath(filename));
            Func<string, string> tiltLoader = (string name) =>
            {
                string path = Path.IsPathRooted(name) ? name : Path.Combine(directory, name);
                return File.Exists(path) ? File.ReadAllText(path, Encoding.Latin1) : null;
            };
            return Parse(text, filename, tiltLoader);
        }

        public static IesProfile Parse(string text, string sourceName, Func<string, string> tiltLoader)
        {
            IesProfile profile = new IesProfile();
            profile.sourceName = sourceName;
            if (LooksLikeAtla(text))
                profile.ParseAtla(text);
            else if (LooksLikeEulumdat(text, sourceName))
                profile.ParseEulumdat(text);
            else
                profile.ParseText(text, tiltLoader);
            profile.Finish();
            return profile;
        }

        // An IES file has a TILT= line; a file with the extension .ldt, or with the lines of the EULUMDAT header and no TILT= line, is the
        // European format of the same data
        private static bool LooksLikeEulumdat(string text, string sourceName)
        {
            string[] lines = SplitLines(text);
            for (int i = 0; i < lines.Length; ++i)
            {
                if (lines[i].Trim().Replace(" ", "").Replace("\t", "").ToUpperInvariant().StartsWith("TILT="))
                    return false;
            }
            if (sourceName != null && sourceName.EndsWith(".ldt", StringComparison.OrdinalIgnoreCase))
                return true;
            if (lines.Length < 30)
                return false;
            return EulumdatInteger(lines[1], 1, 3) && EulumdatInteger(lines[2], 0, 4);
        }

        private static bool EulumdatInteger(string line, int minimum, int maximum)
        {
            string[] tokens = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return tokens.Length >= 1 && int.TryParse(tokens[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= minimum && value <= maximum;
        }

        // A number of a line of an EULUMDAT file: the first word of the line, with a comma or a point as the decimal separator
        private double EulumdatNumber(string[] lines, int index, string what, double fallback, bool required)
        {
            if (index >= lines.Length)
            {
                if (required)
                    Fail("the EULUMDAT file ends before " + what);
                return fallback;
            }
            string[] tokens = lines[index].Trim().Replace(',', '.').Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length > 0 && double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && !double.IsNaN(value) && !double.IsInfinity(value))
                return value;
            if (required)
                Fail("line " + (index + 1) + " of the EULUMDAT file (" + what + ") is not a number");
            return fallback;
        }

        // EULUMDAT (LDT): the lines of the header, the lamp sets, the ten direct ratios, then the C angles, the gamma angles and the
        // intensities in cd per 1000 lm of the lamps, plane by plane, for the planes that the symmetry leaves. The luminaire is a photometric
        // web of type C in the same frame as the IES files (gamma 0 is the nadir, the plane C0 holds the angle 0 of the azimuth).
        private void ParseEulumdat(string text)
        {
            string[] lines = SplitLines(text);
            if (lines.Length < 27)
                Fail("not an EULUMDAT file (it has " + lines.Length + " lines)");
            int symmetry = (int)Math.Round(EulumdatNumber(lines, 2, "the symmetry indicator", 0, true));
            if (symmetry < 0 || symmetry > 4)
                Fail("the EULUMDAT symmetry indicator is " + symmetry + " (0 to 4)");
            int planeCount = (int)Math.Round(EulumdatNumber(lines, 3, "the number of C planes", 0, true));
            double planeStep = EulumdatNumber(lines, 4, "the distance between the C planes", 0, false);
            int gammaCount = (int)Math.Round(EulumdatNumber(lines, 5, "the number of gamma angles", 0, true));
            if (gammaCount < 1 || gammaCount > 100000)
                Fail("the EULUMDAT file has " + gammaCount + " gamma angles");
            if (symmetry != 1 && (planeCount < 1 || planeCount > 100000))
                Fail("the EULUMDAT file has " + planeCount + " C planes");
            if (symmetry == 1 && planeCount < 1)
                planeCount = 1;
            if (!(planeStep > 0) && planeCount > 0)
                planeStep = 360.0 / planeCount;
            if (lines.Length > 8 && lines[8].Trim().Length > 0)
                keywords["LUMINAIRE"] = lines[8].Trim();
            if (lines.Length > 7 && lines[7].Trim().Length > 0)
                keywords["TEST"] = lines[7].Trim();
            if (lines.Length > 0 && lines[0].Trim().Length > 0)
                keywords["MANUFAC"] = lines[0].Trim();
            version = "EULUMDAT";

            // Milimetres in the file
            length = EulumdatNumber(lines, 12, "the length of the luminaire", 0, false) / 1000;
            width = EulumdatNumber(lines, 13, "the width of the luminaire", 0, false) / 1000;
            height = EulumdatNumber(lines, 14, "the height of the luminaire", 0, false) / 1000;
            unitsType = 2;
            double conversion = EulumdatNumber(lines, 23, "the conversion factor of the intensities", 1, false);
            if (!(conversion > 0))
                conversion = 1;

            int setCount = (int)Math.Round(EulumdatNumber(lines, 25, "the number of lamp sets", 1, true));
            if (setCount < 1 || setCount > 20)
                Fail("the EULUMDAT file has " + setCount + " lamp sets (1 to 20)");
            double totalFlux = 0;
            double totalWatts = 0;
            int totalLamps = 0;
            int line = 26;
            for (int i = 0; i < setCount; ++i)
            {
                double lamps = Math.Abs(EulumdatNumber(lines, line, "the number of lamps of a set", 1, true));
                double flux = EulumdatNumber(lines, line + 2, "the flux of the lamps of a set", 0, true);
                double watts = EulumdatNumber(lines, line + 5, "the power of the lamps of a set", 0, false);
                // (a negative flux marks a set of lamps that the luminaire does not count in its output)
                if (flux > 0)
                    totalFlux += flux;
                totalWatts += Math.Max(0, watts);
                totalLamps += (int)Math.Round(Math.Max(1, lamps));
                line += 6;
            }
            // The ten direct ratios
            line += 10;

            List<double> numbers = new List<double>();
            for (int i = line; i < lines.Length; ++i)
            {
                string[] tokens = lines[i].Trim().Replace(',', '.').Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string token in tokens)
                {
                    if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && !double.IsNaN(value) && !double.IsInfinity(value))
                        numbers.Add(value);
                    else
                        Fail("line " + (i + 1) + " of the EULUMDAT file holds \"" + token + "\", which is not a number");
                }
            }

            // The planes that the file holds, by the symmetry
            int dataPlanes;
            switch (symmetry)
            {
                case 0:
                    dataPlanes = planeCount;
                    break;
                case 1:
                    dataPlanes = 1;
                    break;
                case 2:
                case 3:
                    dataPlanes = planeCount / 2 + 1;
                    break;
                default:
                    dataPlanes = planeCount / 4 + 1;
                    break;
            }
            // Files list the angles of all the planes (Mc of them), or only those of the planes that hold data: the count of the numbers says which
            int angleCount = 0;
            if (numbers.Count == (long)planeCount + gammaCount + (long)dataPlanes * gammaCount)
                angleCount = planeCount;
            else if (numbers.Count == (long)dataPlanes + gammaCount + (long)dataPlanes * gammaCount)
                angleCount = dataPlanes;
            else
                Fail("the EULUMDAT file has " + numbers.Count + " numbers for the angles and the intensities, and its header (symmetry " + symmetry + ", " + planeCount +
                     " planes, " + gammaCount + " gamma angles) needs " + ((long)planeCount + gammaCount + (long)dataPlanes * gammaCount) + " or " +
                     ((long)dataPlanes + gammaCount + (long)dataPlanes * gammaCount));

            double[] listedAngles = new double[angleCount];
            for (int i = 0; i < angleCount; ++i)
                listedAngles[i] = numbers[i];
            verticalAngles = new double[gammaCount];
            for (int i = 0; i < gammaCount; ++i)
                verticalAngles[i] = numbers[angleCount + i];
            for (int i = 1; i < gammaCount; ++i)
            {
                if (!(verticalAngles[i] > verticalAngles[i - 1]))
                    Fail("the gamma angles are not increasing");
            }
            if (verticalAngles[0] < 0 || verticalAngles[gammaCount - 1] > 180 + AngleTolerance)
                Fail("the gamma angles are not between 0 and 180 degrees");

            // The angle of each plane of data
            double[] planeAngles = new double[dataPlanes];
            for (int k = 0; k < dataPlanes; ++k)
            {
                double angle;
                if (angleCount == dataPlanes)
                {
                    angle = listedAngles[k];
                }
                else
                {
                    switch (symmetry)
                    {
                        case 1:
                            angle = 0;
                            break;
                        case 3:
                            // The planes from C270 through C0 to C90
                            angle = 270 + k * planeStep;
                            break;
                        default:
                            angle = k * planeStep;
                            break;
                    }
                }
                angle = angle % 360;
                if (angle < 0)
                    angle += 360;
                planeAngles[k] = angle;
            }
            double[][] planes = new double[dataPlanes][];
            int cursor = angleCount + gammaCount;
            for (int k = 0; k < dataPlanes; ++k)
            {
                planes[k] = new double[gammaCount];
                for (int g = 0; g < gammaCount; ++g)
                    planes[k][g] = Math.Max(0, numbers[cursor++]);
            }

            // The symmetry about C90 to C270 is expanded to the whole circle (the IES tables have no such symmetry); the others are the
            // IES symmetries (one plane, planes from 0 to 180, from 0 to 90) or planes of a free table
            List<KeyValuePair<double, double[]>> table = new List<KeyValuePair<double, double[]>>();
            for (int k = 0; k < dataPlanes; ++k)
                table.Add(new KeyValuePair<double, double[]>(planeAngles[k], planes[k]));
            if (symmetry == 3)
            {
                for (int k = 0; k < dataPlanes; ++k)
                {
                    double mirrored = (180 - planeAngles[k]) % 360;
                    if (mirrored < 0)
                        mirrored += 360;
                    table.Add(new KeyValuePair<double, double[]>(mirrored, planes[k]));
                }
            }
            table.Sort((KeyValuePair<double, double[]> a, KeyValuePair<double, double[]> b) => a.Key.CompareTo(b.Key));
            List<KeyValuePair<double, double[]>> unique = new List<KeyValuePair<double, double[]>>();
            foreach (KeyValuePair<double, double[]> entry in table)
            {
                if (unique.Count == 0 || entry.Key - unique[unique.Count - 1].Key > AngleTolerance)
                    unique.Add(entry);
            }
            // The plane of 360 degrees (a plane that the file gives at 360 is the plane of 0)
            horizontalAngles = new double[unique.Count];
            values = new double[unique.Count][];
            for (int k = 0; k < unique.Count; ++k)
            {
                horizontalAngles[k] = unique[k].Key;
                values[k] = unique[k].Value;
            }
            if (symmetry == 2 && !(Near(horizontalAngles[0], 0) && Near(horizontalAngles[horizontalAngles.Length - 1], 180)))
                Fail("the planes of a luminaire with the symmetry about C0 to C180 are not the planes from 0 to 180 degrees");
            if (symmetry == 4 && !(Near(horizontalAngles[0], 0) && Near(horizontalAngles[horizontalAngles.Length - 1], 90)))
                Fail("the planes of a luminaire with the quadrant symmetry are not the planes from 0 to 90 degrees");

            photometricType = IesPhotometricType.TypeC;
            lampCount = Math.Max(1, totalLamps);
            lumensPerLamp = totalFlux > 0 ? totalFlux / lampCount : -1;
            // The candela of the file are per 1000 lm of the lamps: the luminaire of the lamps that it says it has. Without a flux of the lamps
            // the intensities are those of a luminaire of 1000 lm.
            candelaMultiplier = (totalFlux > 0 ? totalFlux / 1000 : 1) * conversion;
            ballastFactor = 1;
            ballastLampPhotometricFactor = 1;
            inputWatts = totalWatts;
        }

        private static string[] SplitLines(string text)
        {
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        private void Fail(string what)
        {
            throw new IesFormatException(sourceName + ": " + what);
        }

        private void ParseText(string text, Func<string, string> tiltLoader)
        {
            string[] lines = SplitLines(text);
            int tiltLine = -1;
            for (int i = 0; i < lines.Length; ++i)
            {
                string compact = lines[i].Trim().Replace(" ", "").Replace("\t", "").ToUpperInvariant();
                if (compact.StartsWith("TILT="))
                {
                    tiltLine = i;
                    break;
                }
            }
            if (tiltLine < 0)
                Fail("not an IES file (there is no TILT= line)");

            // The header and the keywords
            string lastKey = null;
            for (int i = 0; i < tiltLine; ++i)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                if (line.ToUpperInvariant().StartsWith("IESNA") || line.ToUpperInvariant().StartsWith("IES:"))
                {
                    int colon = line.IndexOf(':');
                    version = colon >= 0 ? line.Substring(colon + 1).Trim() : line;
                    continue;
                }
                int open = line.IndexOf('[');
                int close = line.IndexOf(']');
                if (open == 0 && close > open)
                {
                    string key = line.Substring(open + 1, close - open - 1).Trim().ToUpperInvariant();
                    string value = line.Substring(close + 1).Trim();
                    if (key == "MORE" && lastKey != null)
                    {
                        keywords[lastKey] = keywords[lastKey] + " " + value;
                    }
                    else
                    {
                        lastKey = key;
                        if (keywords.ContainsKey(key))
                            keywords[key] = keywords[key] + " " + value;
                        else
                            keywords[key] = value;
                    }
                }
                else if (lastKey != null && open < 0)
                {
                    // A continuation of the last keyword that has no keyword of its own (some files wrap the lines)
                    keywords[lastKey] = keywords[lastKey] + " " + line;
                }
            }

            // The tilt
            string tiltText = lines[tiltLine].Trim();
            int equals = tiltText.IndexOf('=');
            string tiltMode = tiltText.Substring(equals + 1).Trim();

            StringBuilder rest = new StringBuilder();
            for (int i = tiltLine + 1; i < lines.Length; ++i)
            {
                rest.Append(lines[i]);
                rest.Append('\n');
            }
            Queue<double> numbers = Tokenise(rest.ToString());

            if (tiltMode.ToUpperInvariant() == "INCLUDE")
            {
                ReadTilt(numbers);
            }
            else if (tiltMode.ToUpperInvariant() != "NONE")
            {
                string tiltFile = tiltLoader != null ? tiltLoader(tiltMode) : null;
                if (tiltFile != null)
                {
                    Queue<double> tiltNumbers = Tokenise(tiltFile);
                    // (a tilt file may start with a "TILT=" line of its own, which is not a number and is skipped by the tokeniser)
                    ReadTilt(tiltNumbers);
                }
                // A tilt file that is not there changes nothing: the tilt is not applied
            }

            if (numbers.Count < 13)
                Fail("the photometric header is incomplete");

            lampCount = (int)Math.Round(numbers.Dequeue());
            lumensPerLamp = numbers.Dequeue();
            candelaMultiplier = numbers.Dequeue();
            int verticalCount = (int)Math.Round(numbers.Dequeue());
            int horizontalCount = (int)Math.Round(numbers.Dequeue());
            int type = (int)Math.Round(numbers.Dequeue());
            unitsType = (int)Math.Round(numbers.Dequeue());
            width = numbers.Dequeue();
            length = numbers.Dequeue();
            height = numbers.Dequeue();
            ballastFactor = numbers.Dequeue();
            ballastLampPhotometricFactor = numbers.Dequeue();
            inputWatts = numbers.Dequeue();

            if (type < 1 || type > 3)
                Fail("the photometric type " + type + " is not 1 (C), 2 (B) or 3 (A)");
            photometricType = (IesPhotometricType)type;
            if (lampCount < 1)
                Fail("the number of lamps is " + lampCount);
            if (verticalCount < 1 || horizontalCount < 1)
                Fail("the table has " + verticalCount + " vertical and " + horizontalCount + " horizontal angles");
            if (verticalCount > 100000 || horizontalCount > 100000)
                Fail("the table is too large");
            if (!(candelaMultiplier > 0) || double.IsInfinity(candelaMultiplier))
                Fail("the candela multiplier is " + candelaMultiplier.ToString(CultureInfo.InvariantCulture));
            // Some files give 0 for the factors that they do not use: a luminaire does not emit nothing
            if (!(ballastFactor > 0) || double.IsInfinity(ballastFactor))
                ballastFactor = 1;
            if (!(ballastLampPhotometricFactor > 0) || double.IsInfinity(ballastLampPhotometricFactor))
                ballastLampPhotometricFactor = 1;

            long needed = (long)verticalCount + horizontalCount + (long)verticalCount * horizontalCount;
            if (numbers.Count < needed)
                Fail("the table needs " + needed + " numbers and the file has " + numbers.Count);

            verticalAngles = new double[verticalCount];
            for (int i = 0; i < verticalCount; ++i)
                verticalAngles[i] = numbers.Dequeue();
            horizontalAngles = new double[horizontalCount];
            for (int i = 0; i < horizontalCount; ++i)
                horizontalAngles[i] = numbers.Dequeue();
            values = new double[horizontalCount][];
            for (int h = 0; h < horizontalCount; ++h)
            {
                values[h] = new double[verticalCount];
                for (int v = 0; v < verticalCount; ++v)
                {
                    double candela = numbers.Dequeue();
                    if (double.IsNaN(candela) || double.IsInfinity(candela))
                        Fail("a candela value is not a finite number");
                    // (a negative candela is a typing error of the file, the light of a luminaire is not negative)
                    values[h][v] = Math.Max(0, candela);
                }
            }

            for (int i = 1; i < verticalCount; ++i)
                if (!(verticalAngles[i] > verticalAngles[i - 1]))
                    Fail("the vertical angles are not increasing");
            for (int i = 1; i < horizontalCount; ++i)
                if (!(horizontalAngles[i] > horizontalAngles[i - 1]))
                    Fail("the horizontal angles are not increasing");
        }

        // The tilt data: the geometry of the lamp, the number of angles, the angles and the multipliers
        private void ReadTilt(Queue<double> numbers)
        {
            if (numbers.Count < 2)
                Fail("the tilt data is incomplete");
            numbers.Dequeue();
            int count = (int)Math.Round(numbers.Dequeue());
            if (count < 0 || numbers.Count < 2L * count)
                Fail("the tilt data is incomplete");
            for (int i = 0; i < 2 * count; ++i)
                numbers.Dequeue();
        }

        // The numbers of a text, separated by blanks and commas. A token that is not a number ends the data of the line it is on: the
        // keywords and the "TILT=" line of a tilt file are not numbers.
        private static Queue<double> Tokenise(string text)
        {
            Queue<double> numbers = new Queue<double>();
            string[] lines = SplitLines(text);
            for (int i = 0; i < lines.Length; ++i)
            {
                string line = lines[i];
                int start = -1;
                bool numeric = true;
                List<double> row = new List<double>();
                for (int c = 0; c <= line.Length; ++c)
                {
                    bool separator = c == line.Length || char.IsWhiteSpace(line[c]) || line[c] == ',';
                    if (separator)
                    {
                        if (start >= 0)
                        {
                            string token = line.Substring(start, c - start);
                            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                                row.Add(value);
                            else
                                numeric = false;
                            start = -1;
                        }
                    }
                    else if (start < 0)
                    {
                        start = c;
                    }
                }
                // A line with a word in it is text (a trailing comment, a keyword): its numbers are not data
                if (numeric)
                    foreach (double value in row)
                        numbers.Enqueue(value);
            }
            return numbers;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The symmetry, the flux

        private void Finish()
        {
            int horizontalCount = horizontalAngles.Length;
            double first = horizontalAngles[0];
            double last = horizontalAngles[horizontalCount - 1];
            verticalMirrored = false;
            if (photometricType == IesPhotometricType.TypeC)
            {
                if (horizontalCount == 1)
                    horizontalSymmetry = HorizontalSymmetry.Axial;
                else if (Near(first, 0) && Near(last, 90))
                    horizontalSymmetry = HorizontalSymmetry.Quadrant;
                else if (Near(first, 0) && Near(last, 180))
                    horizontalSymmetry = HorizontalSymmetry.Bilateral0To180;
                else if (Near(first, 90) && Near(last, 270))
                    horizontalSymmetry = HorizontalSymmetry.Bilateral90To270;
                else
                    horizontalSymmetry = HorizontalSymmetry.Periodic;
            }
            else
            {
                if (horizontalCount == 1)
                    horizontalSymmetry = HorizontalSymmetry.Axial;
                else if (Near(first, 0) && last > 0)
                    horizontalSymmetry = HorizontalSymmetry.MirroredPositive;
                else if (first < 0 && Near(last, 0))
                    horizontalSymmetry = HorizontalSymmetry.MirroredNegative;
                else
                    horizontalSymmetry = HorizontalSymmetry.Lateral;
                verticalMirrored = Near(verticalAngles[0], 0) && verticalAngles.Length > 1;
            }

            IntegrateFlux();
        }

        private static bool Near(double a, double b)
        {
            return Math.Abs(a - b) <= AngleTolerance;
        }

        private void IntegrateFlux()
        {
            const int thetaSteps = 1440;
            const int phiSteps = 720;
            double sum = 0;
            double cosineSum = 0;
            double max = 0;
            for (int i = 0; i < thetaSteps; ++i)
            {
                double theta = Math.PI * (i + 0.5) / thetaSteps;
                double cosTheta = Math.Cos(theta);
                double sinTheta = Math.Sin(theta);
                double row = 0;
                for (int j = 0; j < phiSteps; ++j)
                {
                    double phi = 2 * Math.PI * (j + 0.5) / phiSteps;
                    double candela = Candela(sinTheta * Math.Cos(phi), sinTheta * Math.Sin(phi), cosTheta);
                    row += candela;
                    if (candela > max)
                        max = candela;
                }
                double weight = sinTheta * (Math.PI / thetaSteps) * (2 * Math.PI / phiSteps);
                sum += row * weight;
                if (cosTheta > 0)
                    cosineSum += row * weight * cosTheta;
            }
            flux = sum;
            // (the interpolation is bilinear, so the peak of the profile is the largest entry of the table, which the grid of directions above
            // can step over by a few parts in ten thousand)
            double tableMax = 0;
            for (int h = 0; h < values.Length; ++h)
                for (int v = 0; v < values[h].Length; ++v)
                    if (values[h][v] > tableMax)
                        tableMax = values[h][v];
            maxCandela = Math.Max(max, tableMax * ValueScale);
            // (the integral of the cosine over the hemisphere is pi)
            cosineMean = cosineSum / Math.PI;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // Evaluation

        // The candela toward the unit vector (x, y, z) of the frame of the profile
        public double Candela(double x, double y, double z)
        {
            double horizontal;
            double vertical;
            switch (photometricType)
            {
                case IesPhotometricType.TypeC:
                {
                    vertical = Math.Acos(Math.Max(-1, Math.Min(1, z))) * (180 / Math.PI);
                    horizontal = Math.Atan2(y, x) * (180 / Math.PI);
                    if (horizontal < 0)
                        horizontal += 360;
                    return Lookup(horizontal, vertical);
                }
                case IesPhotometricType.TypeA:
                {
                    if (z <= 0)
                        return 0;
                    vertical = Math.Asin(Math.Max(-1, Math.Min(1, y))) * (180 / Math.PI);
                    horizontal = Math.Atan2(x, z) * (180 / Math.PI);
                    return Lookup(horizontal, vertical);
                }
                default:
                {
                    if (z <= 0)
                        return 0;
                    horizontal = Math.Asin(Math.Max(-1, Math.Min(1, x))) * (180 / Math.PI);
                    vertical = Math.Atan2(y, z) * (180 / Math.PI);
                    return Lookup(horizontal, vertical);
                }
            }
        }

        public double Candela(Vector3f w)
        {
            return Candela(w.x, w.y, w.z);
        }

        // The index i of the interval [angles[i], angles[i + 1]] that holds a, and the position in it; false outside the angles
        private static bool Bracket(double[] angles, double a, out int i, out double t)
        {
            i = 0;
            t = 0;
            int n = angles.Length;
            if (a < angles[0] - AngleTolerance || a > angles[n - 1] + AngleTolerance)
                return false;
            if (n == 1)
                return true;
            if (a <= angles[0])
                return true;
            if (a >= angles[n - 1])
            {
                i = n - 2;
                t = 1;
                return true;
            }
            int lo = 0;
            int hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (angles[mid] <= a)
                    lo = mid;
                else
                    hi = mid;
            }
            i = lo;
            t = (a - angles[lo]) / (angles[lo + 1] - angles[lo]);
            return true;
        }

        // The table at the angles of the table (the angle in degrees, the horizontal one already folded into the range of the planes)
        private double Table(int h0, int h1, double th, int v, double tv)
        {
            int v1 = Math.Min(v + 1, verticalAngles.Length - 1);
            double a = values[h0][v] * (1 - tv) + values[h0][v1] * tv;
            if (h1 == h0 || th == 0)
                return a;
            double b = values[h1][v] * (1 - tv) + values[h1][v1] * tv;
            return a * (1 - th) + b * th;
        }

        private double Lookup(double horizontal, double vertical)
        {
            if (verticalMirrored && vertical < 0)
                vertical = -vertical;
            if (!Bracket(verticalAngles, vertical, out int v, out double tv))
                return 0;

            int h0;
            int h1;
            double th;
            int horizontalCount = horizontalAngles.Length;
            switch (horizontalSymmetry)
            {
                case HorizontalSymmetry.Axial:
                    h0 = 0;
                    h1 = 0;
                    th = 0;
                    break;

                case HorizontalSymmetry.Quadrant:
                {
                    double phi = horizontal;
                    if (phi > 180)
                        phi = 360 - phi;
                    if (phi > 90)
                        phi = 180 - phi;
                    if (!Bracket(horizontalAngles, phi, out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                case HorizontalSymmetry.Bilateral0To180:
                {
                    double phi = horizontal > 180 ? 360 - horizontal : horizontal;
                    if (!Bracket(horizontalAngles, phi, out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                case HorizontalSymmetry.Bilateral90To270:
                {
                    double phi = horizontal;
                    if (phi < 90 || phi > 270)
                    {
                        phi = 180 - phi;
                        if (phi < 0)
                            phi += 360;
                    }
                    if (!Bracket(horizontalAngles, phi, out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                case HorizontalSymmetry.MirroredPositive:
                {
                    if (!Bracket(horizontalAngles, Math.Abs(horizontal), out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                case HorizontalSymmetry.MirroredNegative:
                {
                    if (!Bracket(horizontalAngles, -Math.Abs(horizontal), out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                case HorizontalSymmetry.Lateral:
                {
                    if (!Bracket(horizontalAngles, horizontal, out h0, out th))
                        return 0;
                    h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    break;
                }

                default:
                {
                    // Periodic: the planes repeat every 360 degrees, and the gap between the last and the first plane is interpolated
                    double first = horizontalAngles[0];
                    double last = horizontalAngles[horizontalCount - 1];
                    double phi = horizontal;
                    while (phi < first)
                        phi += 360;
                    while (phi >= first + 360)
                        phi -= 360;
                    if (phi <= last)
                    {
                        Bracket(horizontalAngles, phi, out h0, out th);
                        h1 = Math.Min(h0 + 1, horizontalCount - 1);
                    }
                    else
                    {
                        h0 = horizontalCount - 1;
                        h1 = 0;
                        double gap = first + 360 - last;
                        th = gap > 0 ? (phi - last) / gap : 0;
                    }
                    break;
                }
            }
            return Table(h0, h1, th, v, tv) * ValueScale;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                                 "[ IesProfile {0} {1} type {2} {3}x{4} angles flux: {5:F3} lm max: {6:F3} cd ]", sourceName, version,
                                 photometricType, verticalAngles.Length, horizontalAngles.Length, flux, maxCandela);
        }
    }
}

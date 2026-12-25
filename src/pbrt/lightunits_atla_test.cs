// (not in pbrt-v4) lightunits_atla_test.cs
//
// The ATLA S001 / TM-33 reader (atlaprofile.cs): the dialects (IntData, IntensityData, JSON arrays), the units of the table, several emitters,
// and the errors.

using System;
using System.Text;
using testing;

namespace pbrt
{
    public static unsafe partial class LightUnitsTests
    {
        private static readonly double[] AtlaSampleCandela =
            { 109, 109, 108, 107, 104, 100, 95, 89, 83, 77, 71, 63, 53, 44, 36, 29, 22, 16, 13 };

        private static string AtlaSampleXml(string root, string intensityBlock, string extra)
        {
            return "<?xml version=\"1.1\"?>\n<" + root + ">\n<Version>1.0</Version>\n<Header><Manufacturer>Academy Lighting</Manufacturer></Header>\n" +
                   "<Luminaire><NumEmitter>1</NumEmitter></Luminaire>\n<Equipment><Gonioradiometer><Type>IES_C</Type></Gonioradiometer></Equipment>\n" +
                   "<Emitter>\n<Quantity>1</Quantity>\n<RatedLumens>0.0</RatedLumens>\n<InputWattage>35.4</InputWattage>\n" +
                   "<ColorTemperature><FixedCCT>4000</FixedCCT></ColorTemperature>\n" + intensityBlock + extra + "</Emitter>\n</" + root + ">\n";
        }

        private static string AtlaIntDataBlock(double scale, bool absolute, string flux)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<LuminousData><LuminousIntensity><AbsolutePhotometry>" + (absolute ? "true" : "false") + "</AbsolutePhotometry><Symm>Symm_Full</Symm>");
            b.Append("<NumberMeasured>19</NumberMeasured><NumberHorz>1</NumberHorz><NumberVert>19</NumberVert>\n");
            for (int i = 0; i < AtlaSampleCandela.Length; ++i)
                b.Append("<IntData h=\"0.0\" v=\"" + (5.0 * i).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\">" +
                         (AtlaSampleCandela[i] * scale).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "</IntData>\n");
            b.Append("</LuminousIntensity>" + flux + "</LuminousData>\n");
            return b.ToString();
        }

        [TEST("LightUnits", "AtlaFilesAreReadInTheirDialects")]
        public static void AtlaFilesAreReadInTheirDialects()
        {
            // the draft with IntData h= v=, and the TM-33-18 root: the same luminaire (the candela of the table, the same all around)
            foreach (string root in new string[] { "ATLA_S001_A", "IESTM33", "LuminaireOpticalData xmlns=\"http://www.ies.org/tm-33\"" })
            {
                string closing = root.Split(' ')[0];
                string text = "<?xml version=\"1.1\"?>\n<" + root + ">\n" +
                              AtlaSampleXml("Wrapper", AtlaIntDataBlock(1, true, "<LuminousFlux>1000.0</LuminousFlux>"), "")
                                  .Replace("<?xml version=\"1.1\"?>\n<Wrapper>", "").Replace("</Wrapper>", "") + "</" + closing + ">\n";
                IesProfile profile = Parse(text);
                EXPECT_NEAR(profile.Candela(Direction(0, 40)), 109.0, 1e-9);
                EXPECT_NEAR(profile.Candela(Direction(90, 200)), 13.0, 1e-9);
                EXPECT_NEAR(profile.Candela(Direction(12.5, 77)), 107.5, 1e-4);
                EXPECT_NEAR(profile.Candela(Direction(45, 3)), 77.0, 1e-4);
                EXPECT_EQ(profile.inputWatts, 35.4);
                EXPECT_TRUE(profile.keywords["ATLA_CCT"] == "4000");
            }

            // JSON with the arrays h, v, IntDataSymm
            string json = "{\"FileType\":\"ATLA_S001_A\",\"Version\":1.0,\"Equipment\":{\"Gonioradiometer\":{\"Type\":\"IES_C\"}},\"Emitter\":[{\"Quantity\":1," +
                          "\"InputWattage\":35.4,\"LuminousData\":{\"LuminousIntensity\":{\"AbsolutePhotometry\":true,\"Symm\":\"Symm_Full\",\"h\":[0.0]," +
                          "\"v\":[0,5,10,15,20,25,30,35,40,45,50,55,60,65,70,75,80,85,90],\"IntDataSymm\":[109,109,108,107,104,100,95,89,83,77,71,63,53,44,36,29,22,16,13]}," +
                          "\"LuminousFlux\":1000.0}}]}";
            IesProfile fromJson = Parse(json);
            EXPECT_NEAR(fromJson.Candela(Direction(12.5, 0)), 107.5, 1e-4);
            EXPECT_NEAR(fromJson.Candela(Direction(90, 10)), 13.0, 1e-9);

            // the IntensityDistribution of the older drafts: values per kilolumen of the rated lumens
            string distribution = AtlaSampleXml("LuminaireOpticalData",
                                                "<IntensityDistribution><PhotometryType>C</PhotometryType><Metric>Luminous</Metric><Units>Relative</Units>" +
                                                "<IntensityData horz=\"0\" vert=\"0\">475</IntensityData><IntensityData horz=\"0\" vert=\"10\">470</IntensityData>" +
                                                "<IntensityData horz=\"0\" vert=\"20\">455</IntensityData></IntensityDistribution>", "")
                                .Replace("<RatedLumens>0.0</RatedLumens>", "<RatedLumens>9500</RatedLumens>");
            IesProfile older = Parse(distribution);
            EXPECT_NEAR(older.Candela(Direction(0, 0)), 475 * 9.5, 1e-6);
            EXPECT_NEAR(older.Candela(Direction(10, 0)), 470 * 9.5, 1e-2);

            // a relative table with the flux of the emitter: the luminaire has that flux
            string relative = AtlaSampleXml("IESTM33", AtlaIntDataBlock(0.001, false, "<LuminousFlux>800</LuminousFlux>"), "");
            IesProfile normalised = Parse(relative);
            EXPECT_NEAR(normalised.Flux / 800, 1.0, 1e-9);
            // the same table, absolute: the candela as they are
            IesProfile absolute = Parse(AtlaSampleXml("IESTM33", AtlaIntDataBlock(1, true, "<LuminousFlux>800</LuminousFlux>"), ""));
            EXPECT_NEAR(absolute.Candela(Direction(0, 0)), 109.0, 1e-9);
            EXPECT_NEAR(normalised.Candela(Direction(0, 0)) / absolute.Candela(Direction(0, 0)), 800.0 / absolute.Flux, 1e-9);
        }

        [TEST("LightUnits", "AtlaEmittersAreAddedAndQuantitiesCount")]
        public static void AtlaEmittersAreAddedAndQuantitiesCount()
        {
            // an emitter with a quantity of 3 is three of them
            string one = AtlaSampleXml("IESTM33", AtlaIntDataBlock(1, true, ""), "");
            IesProfile single = Parse(one);
            IesProfile triple = Parse(one.Replace("<Quantity>1</Quantity>", "<Quantity>3</Quantity>"));
            EXPECT_NEAR(triple.Flux / (3 * single.Flux), 1.0, 1e-9);
            EXPECT_NEAR(triple.Candela(Direction(30, 0)) / single.Candela(Direction(30, 0)), 3.0, 1e-9);
            EXPECT_NEAR(triple.inputWatts / (3 * 35.4), 1.0, 1e-12);

            // two emitters with different tables: a lateral one (the planes 0 and 90 differ) and an axial one
            string lateral = "<LuminousData><LuminousIntensity><AbsolutePhotometry>true</AbsolutePhotometry>" +
                             "<IntData h=\"0\" v=\"0\">100</IntData><IntData h=\"0\" v=\"60\">50</IntData><IntData h=\"0\" v=\"90\">0</IntData>" +
                             "<IntData h=\"90\" v=\"0\">100</IntData><IntData h=\"90\" v=\"60\">20</IntData><IntData h=\"90\" v=\"90\">0</IntData>" +
                             "<IntData h=\"180\" v=\"0\">100</IntData><IntData h=\"180\" v=\"60\">50</IntData><IntData h=\"180\" v=\"90\">0</IntData>" +
                             "<IntData h=\"270\" v=\"0\">100</IntData><IntData h=\"270\" v=\"60\">20</IntData><IntData h=\"270\" v=\"90\">0</IntData>" +
                             "<IntData h=\"360\" v=\"0\">100</IntData><IntData h=\"360\" v=\"60\">50</IntData><IntData h=\"360\" v=\"90\">0</IntData>" +
                             "</LuminousIntensity></LuminousData>";
            string axial = "<LuminousData><LuminousIntensity><AbsolutePhotometry>true</AbsolutePhotometry>" +
                           "<IntData h=\"0\" v=\"0\">10</IntData><IntData h=\"0\" v=\"30\">8</IntData><IntData h=\"0\" v=\"90\">1</IntData>" +
                           "</LuminousIntensity></LuminousData>";
            IesProfile a = Parse(AtlaSampleXml("IESTM33", lateral, ""));
            IesProfile b = Parse(AtlaSampleXml("IESTM33", axial, ""));
            string both = AtlaSampleXml("IESTM33", lateral, "<Quantity>1</Quantity>");
            string second = "<Emitter><Quantity>2</Quantity>" + axial + "</Emitter>";
            both = both.Replace("</IESTM33>", second + "</IESTM33>");
            IesProfile sum = Parse(both);
            foreach (double[] at in new double[][] { new double[] { 0, 0 }, new double[] { 60, 0 }, new double[] { 60, 90 }, new double[] { 60, 180 },
                                                     new double[] { 60, 270 }, new double[] { 30, 0 }, new double[] { 90, 45 } })
            {
                Vector3f w = Direction(at[0], at[1]);
                EXPECT_NEAR(sum.Candela(w), a.Candela(w) + 2 * b.Candela(w), 1e-9);
            }
            EXPECT_NEAR(sum.Flux / (a.Flux + 2 * b.Flux), 1.0, 2e-3);
        }

        [TEST("LightUnits", "AtlaBadFilesAreErrorsWithTheirReason")]
        public static void AtlaBadFilesAreErrorsWithTheirReason()
        {
            string good = AtlaSampleXml("IESTM33", AtlaIntDataBlock(1, true, ""), "");
            EXPECT_TRUE(Throws("cannot be read", () => Parse(good.Substring(0, good.Length - 30))));
            EXPECT_TRUE(Throws("no Emitter", () => Parse("<IESTM33><Version>1.0</Version></IESTM33>")));
            EXPECT_TRUE(Throws("photon or radiant", () => Parse(AtlaSampleXml("IESTM33", "<PhotonData><PhotonIntensity><IntData h=\"0\" v=\"0\">1</IntData></PhotonIntensity></PhotonData>", ""))));
            EXPECT_TRUE(Throws("no luminous intensity", () => Parse(AtlaSampleXml("IESTM33", "", ""))));
            // a missing value of the table
            string hole = "<LuminousData><LuminousIntensity><IntData h=\"0\" v=\"0\">1</IntData><IntData h=\"0\" v=\"10\">1</IntData>" +
                          "<IntData h=\"90\" v=\"0\">1</IntData></LuminousIntensity></LuminousData>";
            EXPECT_TRUE(Throws("not complete", () => Parse(AtlaSampleXml("IESTM33", hole, ""))));
            string twice = "<LuminousData><LuminousIntensity><IntData h=\"0\" v=\"0\">1</IntData><IntData h=\"0\" v=\"0\">1</IntData></LuminousIntensity></LuminousData>";
            EXPECT_TRUE(Throws("twice", () => Parse(AtlaSampleXml("IESTM33", twice, ""))));
            string negative = "<LuminousData><LuminousIntensity><IntData h=\"0\" v=\"0\">-1</IntData></LuminousIntensity></LuminousData>";
            EXPECT_TRUE(Throws("negative", () => Parse(AtlaSampleXml("IESTM33", negative, ""))));
            string words = "<LuminousData><LuminousIntensity><IntData h=\"0\" v=\"0\">many</IntData></LuminousIntensity></LuminousData>";
            EXPECT_TRUE(Throws("not a number", () => Parse(AtlaSampleXml("IESTM33", words, ""))));
            string outside = "<LuminousData><LuminousIntensity><IntData h=\"0\" v=\"0\">1</IntData><IntData h=\"0\" v=\"200\">1</IntData></LuminousIntensity></LuminousData>";
            EXPECT_TRUE(Throws("outside 0 to 180", () => Parse(AtlaSampleXml("IESTM33", outside, ""))));
            EXPECT_TRUE(Throws("cannot be read", () => Parse("{\"Emitter\": [")));
            EXPECT_TRUE(Throws("quantity", () => Parse(good.Replace("<Quantity>1</Quantity>", "<Quantity>0</Quantity>"))));
            // an XML with an entity declaration is refused (no external content is read)
            EXPECT_TRUE(Throws("cannot be read", () => Parse("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><IESTM33>&x;</IESTM33>")));
        }
    }
}

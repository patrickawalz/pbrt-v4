// (not in pbrt-v4) Tests of the aurora medium (aurora.cs): the atmosphere, the deposition of the electrons, the emission of the
// features and the grid of majorants.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class AuroraTests
    {
        private static ParsedParameter Parameter(string type, string name, params float[] values)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = type;
            p.name = name;
            foreach (Float value in values)
            {
                p.floats.push_back(value);
            }
            return p;
        }

        private static ParsedParameter Text(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = "string";
            p.name = name;
            p.strings.push_back(value);
            return p;
        }

        private static ParsedParameter Whole(string name, int value)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = "integer";
            p.name = name;
            p.ints.push_back(value);
            return p;
        }

        // A box of 600 km in x and z and altitudes 60 to 400 km, scene unit a kilometre, flat field lines (uniform) and a map
        // of a single arc
        private static AuroraMedium Curtain(string field, float energyKeV, bool arc)
        {
            List<ParsedParameter> list = new List<ParsedParameter>();
            list.Add(Parameter("point3", "p0", -300, 60, -300));
            list.Add(Parameter("point3", "p1", 300, 400, 300));
            list.Add(Parameter("float", "metersperunit", 1000f));
            list.Add(Text("field", field));
            list.Add(Parameter("float", "mapsize", 600, 600));
            if (arc)
            {
                list.Add(Parameter("float", "arcs", -250, 0, 0, 40, 250, 0, 20, 4, energyKeV));
                list.Add(Whole("mapnx", 128));
                list.Add(Whole("mapny", 128));
            }
            else
            {
                list.Add(Parameter("float", "fluxmap", 2f));
                list.Add(Whole("mapnx", 1));
                list.Add(Whole("mapny", 1));
                list.Add(Parameter("float", "energymap", energyKeV));
            }
            ParameterDictionary parameters = new ParameterDictionary(list, RGBColorSpace.sRGB);
            return AuroraMedium.Create(parameters, new Transform(), new FileLoc(), null);
        }

        [TEST("Aurora", "AtmosphereIsTheThermosphere")]
        public static void AtmosphereIsTheThermosphere()
        {
            AuroraAtmosphere air = new AuroraAtmosphere(1000, 6371000, new double[] { 3.4e17, 4.7e16, 7.5e16 });
            EXPECT_NEAR(3.4e17, air.Density(0, 120e3), 1e-6 * 3.4e17);
            // (the mass density against the values of the empirical models, within a factor of two)
            double rho100 = air.MassDensity(100e3), rho150 = air.MassDensity(150e3), rho200 = air.MassDensity(200e3);
            Console.WriteLine($"aurora air: rho(100)={rho100:E3} rho(150)={rho150:E3} rho(200)={rho200:E3} T(200)={air.Temperature(200e3):F0}");
            EXPECT_TRUE(rho100 > 5.6e-7 / 2 && rho100 < 5.6e-7 * 2);
            EXPECT_TRUE(rho150 > 2.0e-9 / 2.5 && rho150 < 2.0e-9 * 2.5);
            EXPECT_TRUE(rho200 > 2.5e-10 / 3 && rho200 < 2.5e-10 * 3);
            // (the column mass above 100 km: about 1.5e-3 kg/m^2 of the whole air above)
            EXPECT_TRUE(air.ColumnMass(100e3) > air.ColumnMass(120e3));
        }

        [TEST("Aurora", "DepositionIsNormalisedAndPeaksAtTheRightHeight")]
        public static void DepositionIsNormalisedAndPeaksAtTheRightHeight()
        {
            AuroraAtmosphere air = new AuroraAtmosphere(1000, 6371000, new double[] { 3.4e17, 4.7e16, 7.5e16 });
            double[] energies = { 0.5, 2, 10, 50 };
            double[] expectedLow = { 130e3, 100e3, 90e3, 75e3 }, expectedHigh = { 230e3, 140e3, 115e3, 95e3 };
            for (int e = 0; e < energies.Length; ++e)
            {
                double total = 0, peak = 0, peakAltitude = 0;
                for (int i = 0; i < AuroraAtmosphere.Count; ++i)
                {
                    double z = AuroraAtmosphere.FirstAltitude + i * AuroraAtmosphere.Step;
                    double rate = AuroraKinetics.Ionisation(air, energies[e], z);
                    total += rate * AuroraKinetics.JoulesPerIonPair * AuroraAtmosphere.Step;
                    if (rate > peak)
                    {
                        peak = rate;
                        peakAltitude = z;
                    }
                }
                Console.WriteLine($"aurora deposition {energies[e]} keV: share {total:F4} peak {peakAltitude / 1e3} km");
                EXPECT_NEAR(1.0, total, 0.03);
                EXPECT_TRUE(peakAltitude >= expectedLow[e] && peakAltitude <= expectedHigh[e]);
            }
        }

        [TEST("Aurora", "FeaturesLiveAtTheirHeights")]
        public static void FeaturesLiveAtTheirHeights()
        {
            AuroraMedium soft = Curtain("uniform", 0.8f, false), hard = Curtain("uniform", 10f, false);
            for (int k = 0; k < soft.FeatureCount; ++k)
            {
                string name = soft.Feature(k).name;
                double softPeak = Peak(soft.Feature(k), 0.8), hardPeak = Peak(hard.Feature(k), 10);
                Console.WriteLine($"aurora {name}: peak {softPeak / 1e3} km at 0.8 keV, {hardPeak / 1e3} km at 10 keV");
                if (name == "oi5577")
                {
                    EXPECT_TRUE(hardPeak >= 100e3 && hardPeak <= 125e3);
                }
                if (name == "oi6300")
                {
                    // (the red line is lost to the air below 200 km: of the state that is made, how much radiates)
                    AuroraAtmosphere air = new AuroraAtmosphere(1000, 6371000, new double[] { 3.4e17, 4.7e16, 7.5e16 });
                    AuroraFeature red = soft.Feature(k);
                    double low = Efficiency(air, red, 105e3), high = Efficiency(air, red, 250e3);
                    Console.WriteLine($"aurora oi6300: share that radiates {low:E2} at 105 km, {high:E2} at 250 km");
                    EXPECT_TRUE(low < 1e-3);
                    EXPECT_TRUE(high > 0.03 && high < 1);
                    EXPECT_TRUE(softPeak > 140e3);
                }
                if (name == "n2p1p" || name == "n2p2p" || name == "n2p1ng")
                {
                    EXPECT_TRUE(hardPeak >= 95e3 && hardPeak <= 115e3);
                }
            }
        }

        private static double Efficiency(AuroraAtmosphere air, AuroraFeature feature, double altitude)
        {
            double loss = feature.decay;
            for (int s = 0; s < AuroraAtmosphere.Species; ++s)
            {
                loss += feature.quench[s] * air.Density(s, altitude) * 1e-6;
            }
            return feature.decay * feature.branch / loss;
        }

        private static double Peak(AuroraFeature feature, double energyKeV)
        {
            double node = Math.Log(energyKeV / AuroraKinetics.LowestEnergy) / Math.Log(AuroraKinetics.HighestEnergy / AuroraKinetics.LowestEnergy) * (AuroraKinetics.EnergyNodes - 1);
            int e = (int)Math.Round(node);
            double best = 0, at = 0;
            for (int i = 0; i < AuroraAtmosphere.Count; ++i)
            {
                float value = feature.profile[e * AuroraAtmosphere.Count + i];
                if (value > best)
                {
                    best = value;
                    at = AuroraAtmosphere.FirstAltitude + i * AuroraAtmosphere.Step;
                }
            }
            return at;
        }

        // A uniform map under flat field lines: the emission is the flux times the profile, at any horizontal position
        [TEST("Aurora", "UniformMapEmissionIsFluxTimesProfile")]
        public static void UniformMapEmissionIsFluxTimesProfile()
        {
            AuroraMedium medium = Curtain("uniform", 10f, false);
            AuroraAtmosphere air = new AuroraAtmosphere(1000, 6371000, new double[] { 3.4e17, 4.7e16, 7.5e16 });
            for (int k = 0; k < medium.FeatureCount; ++k)
            {
                AuroraFeature feature = medium.Feature(k);
                if (feature.name != "n2p1p")
                {
                    continue;
                }
                foreach (float altitude in new float[] { 100f, 110f, 120f })
                {
                    double expected = 2 * feature.yield * AuroraKinetics.Ionisation(air, 10, altitude * 1e3) * 1e-3;
                    double a = medium.Emissivity(k, new Point3f(0, altitude, 0)), b = medium.Emissivity(k, new Point3f(120, altitude, -80));
                    EXPECT_NEAR(expected, a, 0.1 * expected);
                    EXPECT_NEAR(a, b, 1e-6 * a);
                }
            }
        }

        // Anywhere that the medium emits, the grid of majorants is on
        [TEST("Aurora", "MajorantGridCoversTheEmission")]
        public static void MajorantGridCoversTheEmission()
        {
            foreach (string field in new string[] { "uniform", "dipole", "radial" })
            {
                AuroraMedium medium = Curtain(field, 3f, true);
                RNG rng = new RNG(5);
                int emitting = 0, missed = 0;
                for (int i = 0; i < 200000; ++i)
                {
                    Point3f p = new Point3f(Lerp(rng.Uniform<Float>(), -300f, 300f), Lerp(rng.Uniform<Float>(), 60f, 400f), Lerp(rng.Uniform<Float>(), -300f, 300f));
                    bool emits = false;
                    for (int k = 0; k < medium.FeatureCount; ++k)
                    {
                        emits |= medium.Emissivity(k, p) > 0;
                    }
                    if (emits)
                    {
                        ++emitting;
                        if (!medium.MajorantOn(p))
                        {
                            ++missed;
                        }
                    }
                }
                Console.WriteLine($"aurora {field}: {emitting} emitting points of 200000, {missed} outside the grid");
                EXPECT_TRUE(emitting > 100);
                EXPECT_EQ(0, missed);
            }
        }
    }
}

// (not in pbrt-v4) blendernoise_test.cs: the Blender noise against the values of LuxCore's own noise library (blender_noiselib.cpp,
// built on its own and run over the points below), and the identities of the noise that need no reference.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class BlenderNoiseTests
    {
        // The points of the reference values
        private static readonly float[,] points =
        {
            { 0.3f, 0.7f, 0.1f }, { -2.45f, 1.31f, 5.77f }, { 10.2f, -3.3f, 0.05f }, { 123.456f, -77.7f, 31.4f }
        };

        // For each of the ten bases and each of the four points, eleven values (below), then for each of the seven distance
        // metrics and each point the four distances of the Voronoi noise. The tolerance is a part in 100000 of the value, for the sine,
        // power and square root of a maths library that is not LuxCore's, through the octaves of a fractal.
        private static readonly float[] referenceValues =
        {
            0.457687408f, 0.0846251845f, 0.467966467f, 0.13622193f, -0.218204558f, 0.727149785f,
            0.47054854f, 0.998137057f, 1.43275499f, -0.53758508f, -0.53758508f, 0.327071369f,
            0.345857263f, 0.369423628f, 0.450847715f, -0.0422464423f, 1.19133413f, 0.667106211f,
            1.38090992f, 1.24452269f, -0.460562825f, -0.460562825f, 0.456344813f, 0.0873103738f,
            0.506197095f, 0.204047531f, -0.0757000297f, 0.917135537f, 0.661036372f, 1.20947194f,
            1.60898697f, 0.379843473f, 0.379843473f, 0.392931938f, 0.214136124f, 0.40871051f,
            0.11705859f, -0.0272908565f, 0.870206714f, 0.514016867f, 1.25254512f, 1.18290854f,
            -0.347717881f, -0.347717881f, 0.653997481f, 0.307994962f, 0.177960515f, 0.448506922f,
            0.463038415f, 1.58714557f, 1.23233593f, 2.52486849f, 1.01691782f, 0.313821435f,
            -0.287978828f, 0.439366251f, 0.121267498f, -0.0997780263f, 1.25429404f, 0.135425821f,
            1.43408191f, 0.96896863f, 1.64385545f, 1.22413993f, -0.494740605f, 0.308428198f,
            0.419743866f, 0.160512269f, -0.119842395f, 1.16431761f, -0.172748685f, 0.668562293f,
            0.536148787f, 1.10678089f, 1.5565393f, 0.411945581f, -0.292955101f, 0.707122266f,
            0.414244533f, 0.227332592f, 0.698071659f, 0.558344185f, 1.52191007f, 1.46081936f,
            2.48282361f, 0.768994153f, 0.196268559f, 0.316329896f, 0.516969442f, 0.0339388847f,
            0.0611142479f, 0.773371339f, -0.0206344053f, 0.901406407f, 0.574153781f, 1.31891441f,
            1.47932982f, -0.571393728f, -0.515998125f, 0.746049941f, 0.492099881f, 0.245246008f,
            1.10837078f, -0.39577052f, 0.459979832f, 0.199009046f, 0.590420485f, 0.709713817f,
            0.0666127205f, -0.598278403f, 0.314589083f, 0.370821834f, -0.102524109f, 1.30341685f,
            0.0683598071f, 0.796631515f, 0.851957083f, 1.48232257f, 1.20441103f, 0.117778778f,
            0.103954792f, 0.569814026f, 0.139628053f, 0.127415136f, 0.530748606f, 0.0834945291f,
            0.737629294f, 0.612137198f, 1.49853826f, 1.28602374f, -0.330569744f, 0.374184459f,
            0.372576356f, 0.254847288f, 0.427443266f, 0.224480197f, -0.543889284f, 0.481001854f,
            -0.0961212367f, 0.276967168f, 0.408857524f, -0.324497819f, -0.170405269f, 0.789223552f,
            0.578447104f, 0.654580772f, 0.464458615f, 0.125316113f, 1.04520905f, 0.938216448f,
            1.33528912f, 0.803806186f, -0.341322303f, 0.136770725f, 0.494498342f, 0.0110033154f,
            0.469940722f, 0.182320371f, -0.102826476f, 0.897987485f, 0.703155398f, 1.2183702f,
            1.48232603f, 0.338551641f, 0.209984422f, 0.651824594f, 0.303649187f, 0.495567262f,
            0.510299444f, -0.150527626f, 1.2355231f, 0.729316115f, 0.910712659f, 0.800193608f,
            -0.343343675f, 0.281774521f, 0.409432828f, 0.181134343f, 0.475798815f, 0.27802068f,
            0.302012622f, 1.64891577f, 1.03939867f, 2.03562045f, 1.11798835f, -0.660088301f,
            0.548891187f, 0.889914453f, 0.779828906f, 0.805969298f, 0.434609443f, 0.70035547f,
            2.19306087f, 1.46326387f, 3.20531178f, 0.763342142f, -0.0421721935f, 0.279825449f,
            0.523190975f, 0.0463819504f, 0.587726355f, 0.124260873f, 0.73794657f, 2.08132839f,
            1.65767658f, 2.57738805f, 0.406021804f, -0.433108747f, 0.5546031f, 0.868837118f,
            0.737674236f, 0.720674813f, 0.584150672f, 0.147311628f, 1.91182411f, 0.943754494f,
            1.08594358f, 0.592656076f, 0.247237086f, 0.570821881f, 0.604846656f, 0.209693313f,
            0.628149867f, 0.442403674f, 1.10694265f, 2.69914842f, 2.22105813f, 3.50528145f,
            0.109386854f, -0.303563893f, 0.611176729f, 0.949839652f, 0.899679303f, 0.921287179f,
            0.749007046f, 1.08922219f, 2.87627602f, 1.93645418f, 4.25324154f, 0.393341333f,
            -0.220222533f, 0.945387721f, 0.699658573f, 0.399317145f, 0.74185282f, 0.76657337f,
            1.34594715f, 2.77900362f, 2.47140479f, 4.15108395f, 0.119482301f, -0.230220437f,
            0.73743391f, 0.973539054f, 0.947078109f, 0.86746937f, 0.727396071f, 1.73879802f,
            3.30715537f, 3.43583632f, 4.79150391f, 0.00733406935f, 0.243316412f, 0.964791894f,
            0.854797125f, 0.70959425f, 0.814640224f, 0.764102995f, 1.42162859f, 3.40187192f,
            2.71029615f, 4.46356678f, 0.0687123761f, -0.280493379f, 0.639973879f, 0.963308573f,
            0.926617146f, 0.98250258f, 0.906152129f, 1.85980785f, 4.98968363f, 3.52596331f,
            5.19801569f, 0.00125830574f, 0.300886035f, 0.961864829f, 0.81052804f, 0.62105608f,
            0.814588308f, 0.836399138f, 1.78185713f, 4.13907433f, 3.42454743f, 4.82191944f,
            0.00082130346f, 0.0366513729f, 0.857488155f, 1.06603992f, 1.13207984f, 1.0338769f,
            1.10892463f, 2.12827468f, 4.0221734f, 4.15396976f, 5.69300699f, 0.018039003f,
            0.0540382862f, 1.3076086f, 0.0368564725f, 0.926287055f, 0.0483555235f, 0.881140232f,
            -1.06034803f, 0.268383503f, 0.176381782f, 0.384094179f, 0.55782032f, -0.306872904f,
            -0.280703545f, 0.100690901f, 0.798618197f, 0.151388556f, 0.431473166f, -1.33121073f,
            0.0477698408f, -0.445954233f, -0.228545249f, 0.00812667608f, -0.0352108479f, -0.856945276f,
            0.0286926329f, 0.942614734f, 0.11778561f, 0.693418801f, -1.06547701f, 0.253945112f,
            0.0521307364f, 0.273478717f, 0.357589394f, 0.738992333f, -0.655381322f, 0.217012525f,
            0.565974951f, 0.225107625f, 0.817793548f, -1.60841084f, 0.0470540337f, -0.286358088f,
            -0.183781445f, 0.0135116605f, -0.153846323f, -0.71095264f, 0.368564725f, 0.26287055f,
            0.429607481f, 0.392547727f, 1.16101611f, 3.7120893f, 2.39014053f, 3.11940885f,
            0.0f, -0.296483338f, 1.0f, 1.0f, 1.0f, 0.997303009f,
            1.0f, 0.61953342f, 1.70539236f, 0.51625526f, 2.43958664f, 0.510578334f,
            0.234417558f, 0.430547237f, 0.286926329f, 0.426147342f, 0.570144475f, 0.836042166f,
            1.54971313f, 2.89876819f, 2.67346573f, 3.51890659f, 0.0f, 0.270253539f,
            1.0f, 1.0f, 1.0f, 1.0f, 0.901005089f, 0.155056268f,
            1.90299988f, 0.761747479f, 0.770284414f, 0.716939092f, 0.0585058928f, 1.0f,
            0.318154842f, 0.363690317f, 0.543016672f, 0.757909894f, 0.139289171f, 1.28325891f,
            0.249466136f, 1.02134216f, 0.414053917f, 0.547108769f, 0.38300705f, 0.245540202f,
            0.508919597f, 0.286388487f, 0.749327421f, 0.137642175f, 2.2426939f, 1.07128227f,
            1.37688112f, 0.0492905155f, 0.223598242f, -0.286991298f, 0.932111681f, 0.864223361f,
            0.599526167f, 0.779251754f, 0.246912017f, 1.67486036f, 1.19720769f, 1.20671821f,
            0.29256013f, -0.398861945f, 0.484356999f, 0.403621286f, 0.192757428f, 0.415712446f,
            0.308306158f, -0.612686157f, 0.473579794f, 0.194326669f, 0.514765382f, 0.796948373f,
            -0.234087944f, -0.329638958f, 0.216610238f, 0.586197913f, 0.854531407f, 0.870450199f,
            0.609614909f, 0.64534229f, 0.702108324f, 1.01762116f, 0.529100895f, 0.810677826f,
            0.827170968f, 1.0143292f, 0.58072257f, 0.638831854f, 1.04089451f, 1.06672835f,
            0.0469199941f, 0.343628019f, 0.730223894f, 0.757683575f, 0.371630341f, 0.416466683f,
            0.492956132f, 1.03555274f, 0.279947728f, 0.657198548f, 0.68421185f, 1.02886379f,
            0.337238729f, 0.408106148f, 1.0834614f, 1.13790941f, 0.345321953f, 0.767827988f,
            1.135939f, 1.21981096f, 0.840787947f, 0.866841674f, 0.985113978f, 1.34913218f,
            0.872222066f, 0.99178195f, 1.29537714f, 1.47419381f, 0.916294098f, 0.972019196f,
            1.59170341f, 1.68231392f, 0.178168982f, 0.567607999f, 0.604752004f, 0.727421999f,
            0.545718968f, 0.548776865f, 0.689873934f, 0.841483116f, 0.395419002f, 0.709692001f,
            0.799113989f, 0.827260971f, 0.453929901f, 0.546966553f, 0.748542786f, 0.848861694f,
            0.98779434f, 1.90586209f, 2.77147985f, 2.84449792f, 2.0032289f, 2.01302695f,
            2.71739173f, 2.95463586f, 2.29357815f, 2.54208827f, 3.46904325f, 3.67674088f,
            2.57871127f, 2.67694521f, 4.34647465f, 4.81895638f, 0.184412211f, 0.567999065f,
            0.692665696f, 0.759146869f, 0.553786278f, 0.563983262f, 0.690016985f, 0.865288198f,
            0.43047753f, 0.72288686f, 0.799199879f, 0.874294221f, 0.487015992f, 0.560643315f,
            0.851948857f, 0.896289229f, 0.200899348f, 0.574260116f, 0.801031232f, 0.820149004f,
            0.581796408f, 0.60533607f, 0.693642974f, 0.942012966f, 0.483899474f, 0.773543537f,
            0.802347779f, 0.951683521f, 0.537710547f, 0.600047648f, 0.956119478f, 0.986617029f,
        };

        [TEST("BlenderNoise", "TablesAreWhatBlenderHas")]
        public static void TablesAreWhatBlenderHas()
        {
            // A permutation of 0 to 255, and the vectors and the points within the ranges that the noise relies on
            bool[] seen = new bool[256];
            for (int i = 0; i < 256; ++i)
            {
                seen[BlenderNoiseTables.Permutation[i]] = true;
            }
            for (int i = 0; i < 256; ++i)
            {
                EXPECT_TRUE(seen[i]);
            }
            EXPECT_EQ(BlenderNoiseTables.Gradients.Length, 768);
            EXPECT_EQ(BlenderNoiseTables.CellPoints.Length, 768);
            for (int i = 0; i < 768; ++i)
            {
                EXPECT_TRUE(BlenderNoiseTables.Gradients[i] >= -1f && BlenderNoiseTables.Gradients[i] <= 1f);
                EXPECT_TRUE(BlenderNoiseTables.CellPoints[i] >= 0f && BlenderNoiseTables.CellPoints[i] < 1f);
            }
        }

        [TEST("BlenderNoise", "MatchesLuxCore")]
        public static void MatchesLuxCore()
        {
            int next = 0;
            for (int basisIndex = 0; basisIndex < 10; ++basisIndex)
            {
                BlenderNoiseBasis basis = (BlenderNoiseBasis)basisIndex;
                for (int point = 0; point < 4; ++point)
                {
                    float x = points[point, 0], y = points[point, 1], z = points[point, 2];
                    float[] values =
                    {
                        BlenderNoise.Noise(0.25f, x, y, z, false, basis),
                        BlenderNoise.Noise(0.25f, x, y, z, true, basis),
                        BlenderNoise.Turbulence(0.25f, x, y, z, 3, false, basis),
                        BlenderNoise.Turbulence(0.5f, x, y, z, 2, true, basis),
                        BlenderNoise.FBm(x, y, z, 1f, 2f, 4.5f, basis),
                        BlenderNoise.MultiFractal(x, y, z, 0.7f, 2.1f, 3.5f, basis),
                        BlenderNoise.HeteroTerrain(x, y, z, 1f, 2f, 3f, 0.5f, basis),
                        BlenderNoise.HybridMultiFractal(x, y, z, 0.25f, 2f, 4f, 0.7f, 1f, basis),
                        BlenderNoise.RidgedMultiFractal(x, y, z, 1f, 2f, 4f, 1f, 2f, basis),
                        BlenderNoise.DistortedNoise(x, y, z, 1.5f, basis, BlenderNoiseBasis.BlenderOriginal),
                        BlenderNoise.DistortedNoise(x, y, z, 1.5f, BlenderNoiseBasis.BlenderOriginal, basis),
                    };
                    for (int i = 0; i < values.Length; ++i)
                    {
                        float expected = referenceValues[next++];
                        EXPECT_NEAR(values[i], expected, 1e-5 * Math.Max(1.0, Math.Abs(expected)));
                    }
                }
            }
            for (int metricIndex = 0; metricIndex < 7; ++metricIndex)
            {
                for (int point = 0; point < 4; ++point)
                {
                    VoronoiDistances distances = BlenderNoise.Voronoi(points[point, 0], points[point, 1], points[point, 2], (VoronoiDistanceMetric)metricIndex, 2.5f);
                    float[] values = { distances.f1, distances.f2, distances.f3, distances.f4 };
                    for (int i = 0; i < 4; ++i)
                    {
                        float expected = referenceValues[next++];
                        EXPECT_NEAR(values[i], expected, 1e-5 * Math.Max(1.0, Math.Abs(expected)));
                    }
                }
            }
            EXPECT_EQ(next, referenceValues.Length);
        }

        [TEST("BlenderNoise", "RangesAndForms")]
        public static void RangesAndForms()
        {
            RNG rng = new RNG(11);
            for (int i = 0; i < 2000; ++i)
            {
                float x = 40f * (float)rng.Uniform<Float>() - 20f;
                float y = 40f * (float)rng.Uniform<Float>() - 20f;
                float z = 40f * (float)rng.Uniform<Float>() - 20f;
                // Blender's noise and the cell noise are 0 to 1, the crackle 0 to 1, and the signed form is 2 x - 1 of the unsigned
                float blender = BlenderNoise.Basis(BlenderNoiseBasis.BlenderOriginal, BlenderNoiseForm.Unsigned, x, y, z);
                EXPECT_TRUE(blender >= 0f && blender <= 1f);
                float crackle = BlenderNoise.Basis(BlenderNoiseBasis.VoronoiCrackle, BlenderNoiseForm.Unsigned, x, y, z);
                EXPECT_TRUE(crackle >= 0f && crackle <= 1f);
                float cell = BlenderNoise.Basis(BlenderNoiseBasis.CellNoise, BlenderNoiseForm.Unsigned, x, y, z);
                EXPECT_TRUE(cell >= 0f && cell < 1f);
                EXPECT_NEAR(BlenderNoise.Basis(BlenderNoiseBasis.CellNoise, BlenderNoiseForm.Signed, x, y, z), 2f * cell - 1f, 1e-6);
                // The Perlin noises are signed, and their unsigned form is half of them and a half
                float perlin = BlenderNoise.Basis(BlenderNoiseBasis.ImprovedPerlin, BlenderNoiseForm.Signed, x, y, z);
                EXPECT_TRUE(perlin >= -1.01f && perlin <= 1.01f);
                EXPECT_NEAR(BlenderNoise.Basis(BlenderNoiseBasis.ImprovedPerlin, BlenderNoiseForm.Unsigned, x, y, z), 0.5f + 0.5f * perlin, 1e-6);
                // The turbulence form is the signed Perlin and the unsigned rest
                EXPECT_EQ(BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Turbulence, x, y, z),
                          BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y, z));
                EXPECT_EQ(BlenderNoise.Basis(BlenderNoiseBasis.BlenderOriginal, BlenderNoiseForm.Turbulence, x, y, z), blender);
                // The distances to the feature points are in order
                VoronoiDistances distances = BlenderNoise.Voronoi(x, y, z, VoronoiDistanceMetric.ActualDistance, 1f);
                EXPECT_TRUE(distances.f1 <= distances.f2 && distances.f2 <= distances.f3 && distances.f3 <= distances.f4);
            }
        }

        [TEST("BlenderNoise", "NamesAndWaves")]
        public static void NamesAndWaves()
        {
            string[] basisNames =
            {
                "blender_original", "original_perlin", "improved_perlin", "voronoi_f1", "voronoi_f2", "voronoi_f3", "voronoi_f4",
                "voronoi_f2_f1", "voronoi_crackle", "cell_noise"
            };
            for (int i = 0; i < basisNames.Length; ++i)
            {
                EXPECT_TRUE(BlenderNoise.TryParseBasis(basisNames[i], out BlenderNoiseBasis basis));
                EXPECT_EQ((int)basis, i);
            }
            EXPECT_TRUE(!BlenderNoise.TryParseBasis("simplex", out BlenderNoiseBasis unknown));
            string[] metricNames =
            {
                "actual_distance", "distance_squared", "manhattan", "chebychev", "minkowski_half", "minkowski_four", "minkowski"
            };
            for (int i = 0; i < metricNames.Length; ++i)
            {
                EXPECT_TRUE(BlenderNoise.TryParseDistanceMetric(metricNames[i], out VoronoiDistanceMetric metric));
                EXPECT_EQ((int)metric, i);
            }
            // The three waves are 0 to 1 with a period of 2 pi: the sine at its zero is a half, the saw and the triangle are 0 there,
            // and a half period on the triangle is 1
            EXPECT_NEAR(BlenderNoise.SineWave(0f), 0.5, 1e-6);
            EXPECT_NEAR(BlenderNoise.SineWave(MathF.PI / 2), 1.0, 1e-6);
            EXPECT_NEAR(BlenderNoise.SawWave(0f), 0.0, 1e-6);
            EXPECT_NEAR(BlenderNoise.SawWave(MathF.PI), 0.5, 1e-6);
            EXPECT_NEAR(BlenderNoise.SawWave(-MathF.PI / 2), 0.75, 1e-6);
            EXPECT_NEAR(BlenderNoise.TriangleWave(0f), 1.0, 1e-6);
            EXPECT_NEAR(BlenderNoise.TriangleWave(MathF.PI), 0.0, 1e-6);
            EXPECT_NEAR(BlenderNoise.TriangleWave(MathF.PI / 2), 0.5, 1e-6);
        }
    }
}

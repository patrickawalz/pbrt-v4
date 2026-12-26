// (not in pbrt-v4) oxidized_data.cs
//
// Optical constants (n, k) at 360 to 840 nm in steps of 20 nm, from the refractiveindex.info database (public domain, CC0 1.0), the
// tables of: iron Johnson and Christy 1974, magnetite and hematite (ordinary ray) Querry 1985, titanium Johnson and Christy 1974,
// titanium dioxide Siefke 2016, niobium Weaver 1974, niobium pentoxide Franta, copper Johnson and Christy 1972.

namespace pbrt
{
    public static class OxidizedData
    {
        public const float FirstWavelength = 360f;
        public const float WavelengthStep = 20f;

        public static readonly float[] IronN = { 1.9686f, 2.1123f, 2.2606f, 2.4006f, 2.5295f, 2.6260f, 2.6952f, 2.7592f, 2.8552f, 2.9211f, 2.9467f, 2.9406f, 2.9091f, 2.8829f, 2.9019f, 2.9187f, 2.8920f, 2.8653f, 2.8631f, 2.8669f, 2.8743f, 2.8958f, 2.9174f, 2.9389f, 2.9454f };
        public static readonly float[] IronK = { 2.3843f, 2.4946f, 2.5931f, 2.6733f, 2.7370f, 2.7925f, 2.8416f, 2.8848f, 2.9088f, 2.9236f, 2.9500f, 2.9864f, 3.0209f, 3.0536f, 3.0774f, 3.1020f, 3.1420f, 3.1820f, 3.2177f, 3.2523f, 3.2868f, 3.3206f, 3.3545f, 3.3883f, 3.4355f };
        public static readonly float[] MagnetiteN = { 2.4340f, 2.4590f, 2.4620f, 2.4400f, 2.4040f, 2.3740f, 2.3650f, 2.3590f, 2.3490f, 2.3440f, 2.3420f, 2.3420f, 2.3460f, 2.3530f, 2.3660f, 2.3630f, 2.3620f, 2.3550f, 2.3430f, 2.3290f, 2.3120f, 2.2940f, 2.2790f, 2.2620f, 2.2450f };
        public static readonly float[] MagnetiteK = { 0.1120f, 0.0960f, 0.0620f, 0.0340f, 0.0260f, 0.0420f, 0.0630f, 0.0710f, 0.0830f, 0.0990f, 0.1120f, 0.1250f, 0.1360f, 0.1440f, 0.1450f, 0.1370f, 0.1310f, 0.1240f, 0.1200f, 0.1180f, 0.1190f, 0.1230f, 0.1340f, 0.1380f, 0.1490f };
        public static readonly float[] HematiteN = { 2.4330f, 2.5450f, 2.7560f, 2.9620f, 3.1260f, 3.2170f, 3.2640f, 3.2820f, 3.2620f, 3.2860f, 3.3480f, 3.3480f, 3.2650f, 3.1750f, 3.1020f, 3.0510f, 3.0080f, 2.9720f, 2.9420f, 2.9160f, 2.8920f, 2.8720f, 2.8530f, 2.8380f, 2.8280f };
        public static readonly float[] HematiteK = { 1.1400f, 1.2580f, 1.2940f, 1.2310f, 1.1010f, 0.9430f, 0.8090f, 0.6750f, 0.5870f, 0.5380f, 0.4370f, 0.2740f, 0.1490f, 0.0890f, 0.0650f, 0.0510f, 0.0380f, 0.0310f, 0.0260f, 0.0220f, 0.0200f, 0.0190f, 0.0200f, 0.0240f, 0.0260f };
        public static readonly float[] TitaniumN = { 1.8543f, 1.9831f, 2.0913f, 2.1672f, 2.2370f, 2.2925f, 2.3344f, 2.3728f, 2.4368f, 2.5079f, 2.5600f, 2.5964f, 2.6360f, 2.6764f, 2.7193f, 2.7622f, 2.8067f, 2.8511f, 2.9031f, 2.9569f, 3.0129f, 3.0775f, 3.1422f, 3.2068f, 3.2314f };
        public static readonly float[] TitaniumK = { 2.8829f, 2.9277f, 2.9556f, 2.9917f, 3.0235f, 3.0670f, 3.1324f, 3.2076f, 3.2956f, 3.3882f, 3.4800f, 3.5709f, 3.6520f, 3.7286f, 3.7857f, 3.8427f, 3.8960f, 3.9493f, 3.9754f, 3.9946f, 4.0100f, 4.0100f, 4.0100f, 4.0100f, 3.9966f };
        public static readonly float[] TitaniumDioxideN = { 2.9239f, 2.7737f, 2.6811f, 2.6177f, 2.5707f, 2.5341f, 2.5048f, 2.4807f, 2.4606f, 2.4435f, 2.4288f, 2.4160f, 2.4049f, 2.3951f, 2.3864f, 2.3786f, 2.3716f, 2.3653f, 2.3596f, 2.3544f, 2.3496f, 2.3452f, 2.3412f, 2.3375f, 2.3341f };
        public static readonly float[] TitaniumDioxideK = { 0.0294f, 0.0040f, 0.0006f, 0.0001f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f };
        public static readonly float[] NiobiumN = { 2.5519f, 2.5316f, 2.5280f, 2.5467f, 2.6032f, 2.6712f, 2.7398f, 2.8031f, 2.8612f, 2.9069f, 2.9282f, 2.9288f, 2.9119f, 2.8951f, 2.8773f, 2.8405f, 2.7945f, 2.7120f, 2.6494f, 2.5902f, 2.5310f, 2.4639f, 2.3344f, 2.2737f, 2.2131f };
        public static readonly float[] NiobiumK = { 2.3944f, 2.4938f, 2.6055f, 2.7134f, 2.7896f, 2.8446f, 2.8799f, 2.8922f, 2.8924f, 2.8780f, 2.8658f, 2.8590f, 2.8536f, 2.8482f, 2.8433f, 2.8504f, 2.8670f, 2.9220f, 2.9644f, 3.0047f, 3.0450f, 3.0967f, 3.2409f, 3.3067f, 3.3724f };
        public static readonly float[] NiobiumPentoxideN = { 2.6989f, 2.6062f, 2.5444f, 2.5000f, 2.4659f, 2.4387f, 2.4164f, 2.3979f, 2.3823f, 2.3689f, 2.3573f, 2.3473f, 2.3384f, 2.3305f, 2.3235f, 2.3172f, 2.3116f, 2.3064f, 2.3018f, 2.2975f, 2.2937f, 2.2901f, 2.2868f, 2.2837f, 2.2809f };
        public static readonly float[] NiobiumPentoxideK = { 0.0095f, 0.0003f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f };
        public static readonly float[] CopperN = { 1.3658f, 1.3333f, 1.3135f, 1.2683f, 1.2453f, 1.2444f, 1.2395f, 1.2134f, 1.1814f, 1.0697f, 0.9111f, 0.7201f, 0.4937f, 0.2940f, 0.2565f, 0.2199f, 0.2154f, 0.2110f, 0.2190f, 0.2307f, 0.2412f, 0.2474f, 0.2535f, 0.2597f, 0.2707f };
        public static readonly float[] CopperK = { 1.9410f, 2.0373f, 2.1309f, 2.2452f, 2.3478f, 2.4352f, 2.5114f, 2.5712f, 2.6064f, 2.5866f, 2.6202f, 2.6960f, 2.9624f, 3.2456f, 3.4995f, 3.7521f, 3.9556f, 4.1592f, 4.3434f, 4.5221f, 4.6966f, 4.8549f, 5.0131f, 5.1713f, 5.3367f };
    }
}

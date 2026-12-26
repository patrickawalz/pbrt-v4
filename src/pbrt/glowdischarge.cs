// (not in pbrt-v4) The light of a glow discharge: a gas in a tube that an electric current excites (a neon sign, a spectral
// lamp). After Sivaram, Ramamoorthi and Li, "Modeling and Rendering Glow Discharge" (SIGGRAPH 2025), rendered as a medium
// like any other and without the approximations of the paper:
//
//   MakeNamedMedium "sign" "string type" "glowdischarge" "string gas" "neon" "point3 P" [ -1 0 0  1 0 0 ]
//       "float radius" 0.006 "float radiantpower" 2
//
// What emits. The positive column of the discharge, by Schottky's theory of it (ambipolar diffusion to the wall of a
// cylinder): the density of the electrons across the tube is J0(2.405 r / R), the same all along the tube, and the gas is
// excited in proportion to it. The light is the lines of the gas: each line is a Gaussian of its thermal Doppler width,
// sigma = lambda sqrt(k T / (m c^2)) with the temperature of the gas ("gastemperature"), and the lines stand to each other
// as g_k A_ki h nu exp(-E_k / k T_exc), the upper levels populated by a Boltzmann factor of an excitation temperature
// ("excitationtemperature"). The wavelengths, transition probabilities and levels are those of the NIST Handbook of Basic
// Atomic Spectroscopic Data (Sansonetti and Martin 2005). "float lines" [ wavelength strength ... ] (nanometres in air,
// relative radiant strengths) with "float atomicmass" gives any other spectrum.
//
// "string model" "drift" takes the paper's own model of the emission instead: the densities of the electrons and ions along
// a drift velocity (DriftModel below), with the same spectrum, brightness and rendering.
//
// How bright, per metre of tube, in the units of the other lights (lightunits.cs): "power" with an "efficacy" is the electrical power in
// watts and the tube emits power x efficacy lumens; a "power" alone is in lumens; "gain" and "scale" multiply it. "radiantpower" is the
// radiant power of the listed lines between 360 and 830 nm in watts and "luminousflux" the lumens, as before, where there is no "power". The emission coefficient is then
//   j(r, lambda) = P / (4 pi) J0(2.405 r / R) / (1.3564 R^2) phi(lambda)        W m^-3 sr^-1 nm^-1
// (1.3564 R^2 is the integral of J0 over the cross section and phi the lines, of integral one), and the radiance has the
// units of the thermal emitters: W m^-2 sr^-1 nm^-1 times 683. "metersperunit" is the size of a scene unit.
//
// How it is rendered. The gas emits and does nothing else: no scattering and, the column being optically thin in these
// lines, no absorption. The Medium interface gives the emission as sigma_a Le, so the medium has an absorption `delta`
// that is 10^-6 of its majorant and Le = j / delta: sigma_a Le is j exactly, and what the absorption takes from the light
// that crosses the tube is below 10^-5. The majorant is a control majorant, "controlsamples" collisions on the way across
// the tube, held in a grid around the centre line: the trackers gather the emission at those collisions, and every
// integrator that renders media renders this one. The emission is a light as well ("emission_nee", on here by default).
//
// The wavelengths. A line is a ten-thousandth of a nanometre wide: the wavelengths of the film would never find it. While
// a glow discharge is in the scene the film takes "wavelengthfraction" of its wavelengths from the lines themselves
// (SpectralLineSampling: the line by its share of the tristimulus sum, the wavelength by its Gaussian) and the others as
// before, with the density of the mixture. That is importance sampling of the wavelength and nothing more: unbiased for
// everything in the scene, and a scene without a glow discharge is rendered as before.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // One line of a spectrum: the wavelength in air (nm), the transition probability (10^8 s^-1), the energy of the upper
    // level (cm^-1) and its statistical weight
    public struct SpectralLine
    {
        public SpectralLine(double wavelength, double transitionProbability, double upperEnergy, int upperWeight)
        {
            this.wavelength = wavelength;
            this.transitionProbability = transitionProbability;
            this.upperEnergy = upperEnergy;
            this.upperWeight = upperWeight;
        }

        public double wavelength, transitionProbability, upperEnergy;
        public int upperWeight;
    }

    // One band of a molecule: the wavelength of its origin (nm), its photon rate as a share of the photons of its system, and
    // the width of its rotational envelope (nm)
    public struct SpectralBand
    {
        public SpectralBand(double wavelength, double photonShare, double width)
        {
            this.wavelength = wavelength;
            this.photonShare = photonShare;
            this.width = width;
        }

        public double wavelength, photonShare, width;
    }

    // The lines of the gases, from the tables of persistent lines of the NIST Handbook of Basic Atomic Spectroscopic Data
    // (each row checked: the wavenumber of the line is the difference of its levels). They are the strongest lines of each
    // atom, not all of its lines: see docs/glow-discharge.md for what is missing.
    public static class SpectralLineData
    {
        public static readonly SpectralLine[] Neon = new SpectralLine[]
        {
            new SpectralLine(540.05618, 0.009, 152970.7328, 1),
            new SpectralLine(585.24879, 0.682, 152970.7328, 1),
            // (these four: Bridges and Wiese, "Experimental Transition Probabilities for Neon I", JOSA 60, 1970; within 20%)
            new SpectralLine(588.18952, 0.122, 151038.4524, 3),
            new SpectralLine(594.48342, 0.107, 150858.5079, 5),
            new SpectralLine(609.61631, 0.172, 150858.5079, 5),
            new SpectralLine(633.44278, 0.146, 149824.2215, 5),
            new SpectralLine(602.99969, 0.0561, 151038.4524, 3),
            new SpectralLine(607.43377, 0.603, 150917.4307, 1),
            new SpectralLine(614.30626, 0.282, 150315.8612, 5),
            new SpectralLine(616.35939, 0.146, 151038.4524, 3),
            new SpectralLine(621.72812, 0.0637, 150121.5922, 3),
            new SpectralLine(626.64950, 0.249, 150772.1118, 3),
            new SpectralLine(638.29917, 0.321, 150121.5922, 3),
            new SpectralLine(640.22480, 0.514, 149657.0393, 7),
            new SpectralLine(650.65281, 0.3, 149824.2215, 5),
            new SpectralLine(659.89529, 0.232, 151038.4524, 3),
            new SpectralLine(692.94673, 0.174, 150315.8612, 5),
            new SpectralLine(703.24131, 0.253, 148257.7898, 3),
            new SpectralLine(717.39381, 0.0287, 149824.2215, 5),
            new SpectralLine(724.51666, 0.0935, 148257.7898, 3),
        };

        // NIST Atomic Spectra Database, Ar I, 380 to 830 nm (observed air wavelengths): the lines with a listed transition
        // probability whose share at 1 eV (g A / lambda exp(-Ek/kT)) is at least 2% of the strongest, and the two blue lines of
        // Martin and Wiese, "Atomic Spectroscopy" (four figures)
        public static readonly SpectralLine[] Argon = new SpectralLine[]
        {
            new SpectralLine(415.86, 0.0140, 117184, 5),
            new SpectralLine(425.94, 0.0398, 118871, 1),
            new SpectralLine(696.54310, 0.064, 107496.4166, 3),
            new SpectralLine(706.72180, 0.038, 107289.7001, 5),
            new SpectralLine(727.29360, 0.0183, 107496.4166, 3),
            new SpectralLine(738.39800, 0.085, 107289.7001, 5),
            new SpectralLine(750.38690, 0.45, 108722.6194, 1),
            new SpectralLine(751.46520, 0.4, 107054.2720, 1),
            new SpectralLine(763.51060, 0.245, 106237.5518, 5),
            new SpectralLine(772.37610, 0.052, 106087.2598, 3),
            new SpectralLine(772.42070, 0.117, 107496.4166, 3),
            new SpectralLine(794.81760, 0.186, 107131.7086, 3),
            new SpectralLine(800.61570, 0.049, 106237.5518, 5),
            new SpectralLine(801.47860, 0.093, 105617.2700, 5),
            new SpectralLine(810.36930, 0.25, 106087.2598, 3),
            new SpectralLine(811.53110, 0.33, 105462.7596, 7),
            new SpectralLine(826.45220, 0.153, 107496.4166, 3),
        };

        // NIST Atomic Spectra Database, Ar II, 380 to 830 nm: the lines with a listed transition probability whose share at 2 eV
        // above the lowest upper level is at least 10% of the strongest (the blue and green lines of an argon tube; the atom has
        // none of them, they need ions: see "ionfraction")
        public static readonly SpectralLine[] ArgonIon = new SpectralLine[]
        {
            new SpectralLine(385.05808, 0.387, 161048.7411, 4),
            new SpectralLine(386.85281, 1.4, 186891.0393, 6),
            new SpectralLine(407.20043, 0.58, 173393.4658, 6),
            new SpectralLine(410.38323, 1.3, 183090.8927, 4),
            new SpectralLine(410.39118, 1.2, 181594.1404, 6),
            new SpectralLine(426.65265, 0.164, 157673.4134, 6),
            new SpectralLine(427.75279, 0.8, 172213.8798, 4),
            new SpectralLine(433.11992, 0.574, 158167.7999, 4),
            new SpectralLine(434.80635, 1.171, 157234.0196, 8),
            new SpectralLine(437.07529, 0.66, 173347.9158, 4),
            new SpectralLine(437.13285, 0.221, 155351.1206, 4),
            new SpectralLine(437.96665, 1.004, 158428.1087, 2),
            new SpectralLine(440.09860, 0.304, 155043.1619, 6),
            new SpectralLine(442.60008, 0.817, 157673.4134, 6),
            new SpectralLine(443.01885, 0.569, 158167.7999, 4),
            new SpectralLine(448.18104, 0.455, 173393.4658, 6),
            new SpectralLine(454.50516, 0.471, 160239.4280, 4),
            new SpectralLine(457.93493, 0.8, 161089.3846, 2),
            new SpectralLine(458.98976, 0.664, 170401.0170, 6),
            new SpectralLine(460.95669, 0.789, 170530.4040, 8),
            new SpectralLine(465.79009, 0.892, 159706.5337, 2),
            new SpectralLine(472.68681, 0.588, 159393.3850, 4),
            new SpectralLine(473.59055, 0.58, 155351.1206, 4),
            new SpectralLine(476.48644, 0.64, 160239.4280, 4),
            new SpectralLine(480.60202, 0.78, 155043.1619, 6),
            new SpectralLine(484.78095, 0.849, 155708.1075, 2),
            new SpectralLine(487.98634, 0.823, 158730.2995, 6),
            new SpectralLine(496.50794, 0.394, 159393.3850, 4),
        };

        // The bands of molecular nitrogen. Each is the photon rate of the band as a share of the photons of its whole system (from
        // the Franck-Condon factors of Morse potentials of the electronic states, with the states populated from the ground
        // state by electron impact, as with the rotational constants and the electronic transition moment taken as constant:
        // see docs/glow-discharge.md), at the wavelength of its origin and with the width of its rotational envelope (nm)
        public static readonly SpectralBand[] NitrogenSecondPositive = new SpectralBand[]
        {
            new SpectralBand(363.75, 0.000821787, 1.5),   // (4,6)
            new SpectralBand(367.17, 0.00397771, 1.5),   // (3,5)
            new SpectralBand(371.05, 0.0161343, 1.5),   // (2,4)
            new SpectralBand(375.41, 0.0461646, 1.5),   // (1,3)
            new SpectralBand(380.29, 0.0563849, 1.5),   // (0,2)
            new SpectralBand(385.28, 0.00110215, 1.5),   // (4,7)
            new SpectralBand(389.55, 0.0036263, 1.5),   // (3,6)
            new SpectralBand(394.35, 0.0101587, 1.5),   // (2,5)
            new SpectralBand(399.73, 0.0198786, 1.5),   // (1,4)
            new SpectralBand(405.73, 0.0159176, 1.5),   // (0,3)
            new SpectralBand(409.05, 0.000741438, 1.5),   // (4,8)
            new SpectralBand(414.34, 0.00195049, 1.5),   // (3,7)
            new SpectralBand(420.28, 0.00429843, 1.5),   // (2,6)
            new SpectralBand(426.91, 0.00645857, 1.5),   // (1,5)
            new SpectralBand(434.29, 0.00382514, 1.5),   // (0,4)
            new SpectralBand(441.95, 0.000778698, 1.5),   // (3,8)
            new SpectralBand(449.28, 0.00142361, 1.5),   // (2,7)
            new SpectralBand(457.46, 0.0017356, 1.5),   // (1,6)
            new SpectralBand(466.56, 0.000809735, 1.5),   // (0,5)
        };

        public static readonly SpectralBand[] NitrogenFirstPositive = new SpectralBand[]
        {
            new SpectralBand(542.03, 0.00107306, 4.0),   // (10,5)
            new SpectralBand(545.83, 0.00119818, 4.0),   // (9,4)
            new SpectralBand(549.70, 0.00114468, 4.0),   // (8,3)
            new SpectralBand(572.63, 0.00165754, 4.0),   // (12,8)
            new SpectralBand(577.74, 0.00298557, 4.0),   // (11,7)
            new SpectralBand(582.96, 0.00494616, 4.0),   // (10,6)
            new SpectralBand(588.31, 0.00741488, 4.0),   // (9,5)
            new SpectralBand(593.78, 0.0098181, 4.0),   // (8,4)
            new SpectralBand(599.38, 0.0110649, 4.0),   // (7,3)
            new SpectralBand(605.11, 0.00998669, 4.0),   // (6,2)
            new SpectralBand(610.98, 0.00643987, 4.0),   // (5,1)
            new SpectralBand(616.98, 0.00223339, 4.0),   // (4,0)
            new SpectralBand(622.33, 0.00142766, 4.0),   // (11,8)
            new SpectralBand(629.49, 0.00385141, 4.0),   // (10,7)
            new SpectralBand(636.85, 0.0089451, 4.0),   // (9,6)
            new SpectralBand(644.41, 0.0179877, 4.0),   // (8,5)
            new SpectralBand(652.17, 0.0309708, 4.0),   // (7,4)
            new SpectralBand(660.16, 0.0443667, 4.0),   // (6,3)
            new SpectralBand(668.38, 0.0500418, 4.0),   // (5,2)
            new SpectralBand(676.84, 0.0398086, 4.0),   // (4,1)
            new SpectralBand(685.54, 0.0168642, 4.0),   // (3,0)
            new SpectralBand(713.76, 0.00633303, 4.0),   // (7,5)
            new SpectralBand(724.78, 0.0223041, 4.0),   // (6,4)
            new SpectralBand(736.19, 0.0531773, 4.0),   // (5,3)
            new SpectralBand(744.45, 0.00104488, 4.0),   // (10,9)
            new SpectralBand(748.00, 0.0896555, 4.0),   // (4,2)
            new SpectralBand(757.92, 0.00261975, 4.0),   // (9,8)
            new SpectralBand(760.24, 0.0999602, 4.0),   // (3,1)
            new SpectralBand(771.91, 0.00504941, 4.0),   // (8,7)
            new SpectralBand(772.93, 0.0569123, 4.0),   // (2,0)
            new SpectralBand(786.48, 0.00718174, 4.0),   // (7,6)
            new SpectralBand(801.66, 0.00642582, 4.0),   // (6,5)
            new SpectralBand(817.47, 0.00178505, 4.0),   // (5,4)
        };

        public static readonly SpectralBand[] NitrogenFirstNegative = new SpectralBand[]
        {
            new SpectralBand(388.02, 0.0310184, 1.0),   // (1,1)
            new SpectralBand(391.03, 0.655267, 1.0),   // (0,0)
            new SpectralBand(423.22, 0.0271503, 1.0),   // (1,2)
            new SpectralBand(427.39, 0.186467, 1.0),   // (0,1)
            new SpectralBand(464.74, 0.00878477, 1.0),   // (1,3)
            new SpectralBand(470.49, 0.035532, 1.0),   // (0,2)
        };

        // Wiese and Fuhr, "Accurate Atomic Transition Probabilities for Hydrogen, Helium, and Lithium" (2009), table 14: every
        // multiplet between 380 and 730 nm with a transition probability of 10^6 s^-1 or more, each as one line (the fine
        // structure of a triplet is a few hundredths of a nanometre)
        public static readonly SpectralLine[] Helium = new SpectralLine[]
        {
            new SpectralLine(381.9620, 0.064351, 195260.0710, 15),
            new SpectralLine(386.7490, 0.024466, 194936.1181, 3),
            new SpectralLine(387.1786, 0.013386, 196955.4470, 5),
            new SpectralLine(388.8640, 0.094746, 185564.6000, 9),
            new SpectralLine(392.6544, 0.019371, 196595.3723, 5),
            new SpectralLine(396.4729, 0.069507, 191492.7101, 3),
            new SpectralLine(400.9256, 0.029612, 196070.1266, 5),
            new SpectralLine(402.3980, 0.011281, 195978.8936, 1),
            new SpectralLine(402.6210, 0.116, 193917.1520, 15),
            new SpectralLine(412.0840, 0.044529, 193346.9897, 3),
            new SpectralLine(414.3759, 0.048812, 195260.7688, 5),
            new SpectralLine(416.8971, 0.018298, 195114.8672, 1),
            new SpectralLine(438.7929, 0.089889, 193918.2882, 5),
            new SpectralLine(443.7553, 0.032689, 193663.5107, 1),
            new SpectralLine(447.1500, 0.24578, 191444.4840, 15),
            new SpectralLine(471.3170, 0.095209, 190298.1115, 3),
            new SpectralLine(492.1931, 0.19863, 191446.4540, 5),
            new SpectralLine(501.5678, 0.13372, 186209.3632, 3),
            new SpectralLine(504.7738, 0.067712, 190940.2252, 1),
            new SpectralLine(587.5660, 0.70703, 186101.5540, 15),
            new SpectralLine(667.8152, 0.63705, 186104.9646, 5),
            new SpectralLine(706.5250, 0.27853, 183236.7905, 3),
            new SpectralLine(728.1350, 0.18299, 184864.8282, 1),
        };

        public static readonly SpectralLine[] Mercury = new SpectralLine[]
        {
            new SpectralLine(365.01530, 1.3, 71431.3110, 7),
            new SpectralLine(404.65630, 0.21, 62350.4560, 3),
            new SpectralLine(435.83280, 0.557, 62350.4560, 3),
            new SpectralLine(546.07350, 0.487, 62350.4560, 3),
        };

        // The Balmer lines, each as one line with the transition probability averaged over its fine structure (Wiese and
        // Fuhr 2009, table 4)
        public static readonly SpectralLine[] Hydrogen = new SpectralLine[]
        {
            new SpectralLine(434.047, 0.025304, 105291.644, 50),
            new SpectralLine(486.134, 0.084193, 102823.879, 32),
            new SpectralLine(656.283, 0.44101, 97492.283, 18),
        };

        // NIST Atomic Spectra Database, Kr I, 380 to 830 nm (observed air wavelengths): the lines with a listed transition probability whose share at 1 eV (g A / lambda exp(-Ek/kT)) is at least 2% of the strongest. The green and yellow lines at 556 to 600 nm are from Dzierzega, Volz, Nave and Griesmann, "Accurate transition rates for the 5p-5s transitions in Kr I", Phys. Rev. A 62 (2000), which has their rates (NIST lists none); their upper levels are those of the 785 and 826 nm lines.
        public static readonly SpectralLine[] Krypton = new SpectralLine[]
        {
            new SpectralLine(556.22, 0.0011, 97945.1664, 5),
            new SpectralLine(557.03, 0.0098, 97919.1468, 3),
            new SpectralLine(587.09, 0.0071, 97945.1664, 5),
            new SpectralLine(587.99, 0.00055, 97919.1468, 3),
            new SpectralLine(599.39, 0.0005, 97595.9153, 3),
            new SpectralLine(645.62889, 0.0665, 107778.8962, 9),
            new SpectralLine(758.74136, 0.431, 94092.8626, 1),
            new SpectralLine(760.15457, 0.2732, 93123.3409, 5),
            new SpectralLine(768.52459, 0.4064, 98855.0698, 1),
            new SpectralLine(769.45401, 0.0427, 92964.3943, 3),
            new SpectralLine(785.48233, 0.2041, 97919.1468, 3),
            new SpectralLine(792.85988, 0.077, 104916.4792, 7),
            new SpectralLine(805.95048, 0.1583, 97595.9153, 3),
            new SpectralLine(810.40200, 0.0652, 104630.5700, 9),
            new SpectralLine(810.43660, 0.0896, 92307.3786, 5),
            new SpectralLine(811.29012, 0.361, 92294.4012, 7),
            new SpectralLine(819.00566, 0.0894, 93123.3409, 5),
            new SpectralLine(826.32426, 0.3416, 97945.1664, 5),
            new SpectralLine(828.10522, 0.1418, 97919.1468, 3),
            new SpectralLine(829.81099, 0.2931, 92964.3943, 3),
        };

        // NIST Atomic Spectra Database, Xe I, 380 to 830 nm: the same selection as krypton
        public static readonly SpectralLine[] Xenon = new SpectralLine[]
        {
            new SpectralLine(462.42756, 0.0242, 88686.5000, 5),
            new SpectralLine(467.12258, 0.0249, 88469.2130, 7),
            new SpectralLine(473.41518, 0.0138, 89162.3560, 5),
            new SpectralLine(688.21550, 0.0583, 92646.1250, 7),
            new SpectralLine(697.61820, 0.0191, 92733.5970, 7),
            new SpectralLine(711.95980, 0.0839, 92444.9270, 9),
            new SpectralLine(728.53010, 0.0409, 92678.5160, 5),
            new SpectralLine(739.37930, 0.0489, 92733.5970, 7),
            new SpectralLine(764.20240, 0.21, 89278.7060, 3),
            new SpectralLine(788.73930, 0.35, 89860.0150, 1),
            new SpectralLine(796.73420, 0.034, 88744.5590, 3),
            new SpectralLine(806.13390, 0.0259, 90804.5380, 5),
            new SpectralLine(820.63360, 0.2, 88379.1260, 3),
            new SpectralLine(823.16336, 0.286, 79212.4650, 5),
            new SpectralLine(826.65200, 0.162, 89278.7060, 3),
            new SpectralLine(828.01162, 0.369, 80118.9620, 1),
        };

        // NIST Atomic Spectra Database, N I (the atomic lines only, not the molecular bands of N2), 380 to 830 nm: lines with a listed A whose share at 1 eV is at least 1% of the strongest
        public static readonly SpectralLine[] Nitrogen = new SpectralLine[]
        {
            new SpectralLine(409.99400, 0.0348, 110521.0500, 4),
            new SpectralLine(410.99500, 0.039, 110544.8500, 6),
            new SpectralLine(493.51200, 0.0176, 106477.8000, 2),
            new SpectralLine(575.25000, 0.0106, 112911.0790, 8),
            new SpectralLine(599.94300, 0.0364, 110245.1830, 2),
            new SpectralLine(600.84700, 0.0358, 110220.1070, 4),
            new SpectralLine(644.09400, 0.0133, 110403.2200, 8),
            new SpectralLine(648.17100, 0.0343, 110194.6540, 4),
            new SpectralLine(648.27000, 0.049, 110303.2330, 10),
            new SpectralLine(648.37500, 0.0367, 110212.3960, 6),
            new SpectralLine(648.48000, 0.042, 110247.2880, 8),
            new SpectralLine(649.95400, 0.0118, 110212.3960, 6),
            new SpectralLine(664.49600, 0.0349, 109926.6610, 6),
            new SpectralLine(665.34600, 0.0274, 109856.5200, 4),
            new SpectralLine(672.26200, 0.0356, 110403.2200, 8),
            new SpectralLine(740.61200, 0.0152, 110286.3050, 6),
            new SpectralLine(740.62400, 0.0163, 110362.4620, 8),
            new SpectralLine(742.36400, 0.0564, 96750.8400, 4),
            new SpectralLine(744.22900, 0.119, 96750.8400, 4),
            new SpectralLine(746.83100, 0.196, 96750.8400, 4),
            new SpectralLine(818.48700, 0.0821, 95532.1500, 6),
            new SpectralLine(818.80200, 0.125, 95493.6900, 4),
            new SpectralLine(820.03600, 0.0468, 95475.3100, 2),
            new SpectralLine(821.07200, 0.0523, 95493.6900, 4),
            new SpectralLine(821.63400, 0.226, 95532.1500, 6),
            new SpectralLine(822.31400, 0.262, 95475.3100, 2),
            new SpectralLine(824.23900, 0.131, 95493.6900, 4),
        };

        // (the table of selected lines)
        public static readonly SpectralLine[] Sodium = new SpectralLine[]
        {
            new SpectralLine(568.26, 0.103, 34549, 4),
            new SpectralLine(589.00, 0.611, 16973, 4),
            new SpectralLine(589.59, 0.610, 16956, 2),
        };

        // The lines of a gas by its name and the mass of its atom (unified atomic mass units); false for a name that is
        // not here
        public static bool Find(string gas, out SpectralLine[] lines, out double atomicMass)
        {
            if (gas == "neon")
            {
                lines = Neon;
                atomicMass = 20.180;
                return true;
            }
            if (gas == "argon")
            {
                lines = Argon;
                atomicMass = 39.948;
                return true;
            }
            if (gas == "helium")
            {
                lines = Helium;
                atomicMass = 4.0026;
                return true;
            }
            if (gas == "mercury")
            {
                lines = Mercury;
                atomicMass = 200.59;
                return true;
            }
            if (gas == "hydrogen")
            {
                lines = Hydrogen;
                atomicMass = 1.00794;
                return true;
            }
            if (gas == "sodium")
            {
                lines = Sodium;
                atomicMass = 22.990;
                return true;
            }
            if (gas == "krypton")
            {
                lines = Krypton;
                atomicMass = 83.798;
                return true;
            }
            if (gas == "xenon")
            {
                lines = Xenon;
                atomicMass = 131.293;
                return true;
            }
            if (gas == "nitrogen")
            {
                lines = Nitrogen;
                atomicMass = 14.007;
                return true;
            }
            lines = null;
            atomicMass = 0;
            return false;
        }
    }

    // A spectrum of lines as it is rendered: Gaussians of given centres and widths (nm) with radiant shares that sum to one
    public sealed class LineSpectrum
    {
        // The first and last wavelength that the film samples: lines outside are not rendered
        public const double FirstWavelength = 360, LastWavelength = 830;

        // The share of each line by the Boltzmann factor of its upper level, and its Doppler width
        // (`photonRate`: the paper's weights, the rates of photons g A without the energy h nu of each)
        public LineSpectrum(SpectralLine[] lines, double atomicMass, double gasTemperature, double excitationTemperature, bool photonRate = false)
        {
            List<double> centres = new List<double>();
            List<double> weights = new List<double>();
            List<double> energies = new List<double>();
            double lowest = double.MaxValue;
            foreach (SpectralLine line in lines)
            {
                if (line.wavelength > FirstWavelength && line.wavelength < LastWavelength)
                {
                    lowest = Math.Min(lowest, line.upperEnergy);
                }
            }
            foreach (SpectralLine line in lines)
            {
                if (line.wavelength <= FirstWavelength || line.wavelength >= LastWavelength)
                {
                    continue;
                }
                centres.Add(line.wavelength);
                // (g A h nu, and the energy of the upper level above the lowest one)
                weights.Add(photonRate ? line.upperWeight * line.transitionProbability : line.upperWeight * line.transitionProbability / line.wavelength);
                energies.Add(line.upperEnergy - lowest);
            }
            weight = weights.ToArray();
            energy = energies.ToArray();
            this.excitationTemperature = excitationTemperature;
            List<double> strengths = new List<double>();
            for (int i = 0; i < weight.Length; ++i)
            {
                strengths.Add(weight[i] * Math.Exp(-energy[i] * SecondRadiation / excitationTemperature));
            }
            Initialize(centres, strengths, atomicMass, gasTemperature);
        }

        // Given strengths
        public LineSpectrum(List<double> centres, List<double> strengths, double atomicMass, double gasTemperature)
        {
            List<double> keptCentres = new List<double>();
            List<double> keptStrengths = new List<double>();
            for (int i = 0; i < centres.Count; ++i)
            {
                if (centres[i] > FirstWavelength && centres[i] < LastWavelength && strengths[i] > 0)
                {
                    keptCentres.Add(centres[i]);
                    keptStrengths.Add(strengths[i]);
                }
            }
            Initialize(keptCentres, keptStrengths, atomicMass, gasTemperature);
        }

        // Given strengths and widths (nm)
        public LineSpectrum(List<double> centres, List<double> strengths, List<double> widths)
        {
            double total = 0;
            for (int i = 0; i < centres.Count; ++i)
            {
                if (centres[i] > FirstWavelength && centres[i] < LastWavelength && strengths[i] > 0)
                {
                    total += strengths[i];
                }
            }
            List<double> keptCentres = new List<double>();
            List<double> keptShares = new List<double>();
            List<double> keptWidths = new List<double>();
            for (int i = 0; i < centres.Count; ++i)
            {
                if (centres[i] > FirstWavelength && centres[i] < LastWavelength && strengths[i] > 0)
                {
                    keptCentres.Add(centres[i]);
                    keptShares.Add(strengths[i] / total);
                    keptWidths.Add(widths[i]);
                }
            }
            centre = keptCentres.ToArray();
            share = keptShares.ToArray();
            width = keptWidths.ToArray();
        }

        // The lines of spectra in a mixture: the radiant shares of the spectra are `weights` (they need not sum to one). The
        // mixture has no levels of its own, so the shares do not follow an excitation temperature any more.
        public static LineSpectrum Mix(LineSpectrum[] spectra, double[] weights)
        {
            List<double> centres = new List<double>();
            List<double> strengths = new List<double>();
            List<double> widths = new List<double>();
            for (int k = 0; k < spectra.Length; ++k)
            {
                for (int i = 0; i < spectra[k].centre.Length; ++i)
                {
                    centres.Add(spectra[k].centre[i]);
                    strengths.Add(weights[k] * spectra[k].share[i]);
                    widths.Add(spectra[k].width[i]);
                }
            }
            return new LineSpectrum(centres, strengths, widths);
        }

        // The bands of molecular systems, each system with the rate of its photons (`photonWeights`), the widths of the bands
        // times `widthScale`
        public static LineSpectrum FromBands(SpectralBand[][] systems, double[] photonWeights, double widthScale, bool photonRate)
        {
            List<double> centres = new List<double>();
            List<double> strengths = new List<double>();
            List<double> widths = new List<double>();
            for (int k = 0; k < systems.Length; ++k)
            {
                foreach (SpectralBand band in systems[k])
                {
                    centres.Add(band.wavelength);
                    strengths.Add(photonWeights[k] * band.photonShare * (photonRate ? 1.0 : 1.0 / band.wavelength));
                    widths.Add(band.width * widthScale);
                }
            }
            return new LineSpectrum(centres, strengths, widths);
        }

        // The lines wider by a Gaussian of a standard deviation (nm), in quadrature: a pressure broadening
        public void Broaden(double sigma)
        {
            for (int i = 0; i < width.Length; ++i)
            {
                width[i] = Math.Sqrt(width[i] * width[i] + sigma * sigma);
            }
            cachedOwner = null;
            scaledOwner = null;
        }

        private void Initialize(List<double> centres, List<double> strengths, double atomicMass, double gasTemperature)
        {
            const double BoltzmannOverMassEnergy = 1.380649e-23 / (1.66053906660e-27 * 299792458.0 * 299792458.0);
            double total = 0;
            for (int i = 0; i < strengths.Count; ++i)
            {
                total += strengths[i];
            }
            centre = new double[centres.Count];
            share = new double[centres.Count];
            width = new double[centres.Count];
            for (int i = 0; i < centres.Count; ++i)
            {
                centre[i] = centres[i];
                share[i] = strengths[i] / total;
                width[i] = centres[i] * Math.Sqrt(BoltzmannOverMassEnergy * gasTemperature / atomicMass);
            }
        }

        // (h c / k in cm K)
        private const double SecondRadiation = 1.438776877;

        // Whether the shares follow an excitation temperature (a table of lines) or are given
        public bool HasLevels { get { return energy != null; } }

        // The spectrum at the wavelengths of a path with the excitation temperature scaled by a factor: the shares of the
        // lines by the Boltzmann factors of that temperature, of sum one again
        public SampledSpectrum Sample(SampledWavelengths lambda, double temperatureFactor)
        {
            if (energy == null || temperatureFactor == 1)
            {
                return Sample(lambda);
            }
            if (!(scaledOwner == this && scaledLambda == lambda))
            {
                if (scaledProfile == null || scaledProfile.Length < centre.Length * NSpectrumSamples)
                {
                    scaledProfile = new double[centre.Length * NSpectrumSamples];
                }
                for (int k = 0; k < centre.Length; ++k)
                {
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        scaledProfile[k * NSpectrumSamples + i] = Gaussian(lambda[i], centre[k], width[k]);
                    }
                }
                scaledOwner = this;
                scaledLambda = lambda;
            }
            double exponent = SecondRadiation / (excitationTemperature * Math.Max(temperatureFactor, 1e-12));
            double total = 0;
            Span<double> sums = stackalloc double[NSpectrumSamples];
            sums.Clear();
            for (int k = 0; k < centre.Length; ++k)
            {
                double strength = weight[k] * Math.Exp(-energy[k] * exponent);
                total += strength;
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    sums[i] += strength * scaledProfile[k * NSpectrumSamples + i];
                }
            }
            SampledSpectrum value = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                value[i] = (Float)(sums[i] / total);
            }
            return value;
        }

        private double[] weight, energy;
        private double excitationTemperature;
        [ThreadStatic] private static LineSpectrum scaledOwner;
        [ThreadStatic] private static SampledWavelengths scaledLambda;
        [ThreadStatic] private static double[] scaledProfile;

        public int Count { get { return centre.Length; } }

        // The spectrum at a wavelength, per nanometre: its integral over the wavelengths is one
        public double Evaluate(double lambda)
        {
            double sum = 0;
            for (int i = 0; i < centre.Length; ++i)
            {
                sum += share[i] * Gaussian(lambda, centre[i], width[i]);
            }
            return sum;
        }

        public static double Gaussian(double lambda, double centre, double width)
        {
            double z = (lambda - centre) / width;
            // (beyond 39 widths the exponential is zero in double precision: nothing is cut off)
            if (Math.Abs(z) > 39)
            {
                return 0;
            }
            return Math.Exp(-0.5 * z * z) / (width * 2.5066282746310002);
        }

        // The spectrum at the wavelengths of a path. A path asks this at every collision with the same wavelengths: the last
        // answer of the thread is kept.
        public SampledSpectrum Sample(SampledWavelengths lambda)
        {
            if (cachedOwner == this && cachedLambda == lambda)
            {
                return cachedValue;
            }
            SampledSpectrum value = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                value[i] = (Float)Evaluate(lambda[i]);
            }
            cachedOwner = this;
            cachedLambda = lambda;
            cachedValue = value;
            return value;
        }

        // Lumens per watt of the spectrum: 683 times the sum of the shares by the luminous efficiency at each line
        public double LuminousEfficacy()
        {
            double sum = 0;
            for (int i = 0; i < centre.Length; ++i)
            {
                sum += share[i] * Smoothed(Spectra.Y(), centre[i], width[i]);
            }
            return 683.002 * sum;
        }

        // The tristimulus values of one watt of the spectrum (per 683 lumens: Y is the luminous efficiency), each line or band as
        // the Gaussian that it is rendered as (a line of the width of a Doppler broadening is a point)
        public void Tristimulus(out double X, out double Y, out double Z)
        {
            X = 0;
            Y = 0;
            Z = 0;
            for (int i = 0; i < centre.Length; ++i)
            {
                X += share[i] * Smoothed(Spectra.X(), centre[i], width[i]);
                Y += share[i] * Smoothed(Spectra.Y(), centre[i], width[i]);
                Z += share[i] * Smoothed(Spectra.Z(), centre[i], width[i]);
            }
        }

        // The integral of a function of the wavelength against a Gaussian of unit area (a table of every nanometre as the colour matching functions are, so the step is a tenth of one; the function is zero outside of the
        // visible wavelengths, as the part of a wide band beyond them is not rendered)
        private static double Smoothed(Spectrum f, double mean, double sigma)
        {
            if (sigma < 0.05)
            {
                return f.Evaluate((Float)mean);
            }
            double step = Math.Min(sigma / 4, 0.1);
            double sum = 0;
            for (double l = mean - 6 * sigma; l <= mean + 6 * sigma; l += step)
            {
                double z = (l - mean) / sigma;
                sum += Math.Exp(-0.5 * z * z) * f.Evaluate((Float)l);
            }
            return sum * step / (sigma * Math.Sqrt(2 * Math.PI));
        }

        public double[] centre, share, width;

        [ThreadStatic] private static LineSpectrum cachedOwner;
        [ThreadStatic] private static SampledWavelengths cachedLambda;
        [ThreadStatic] private static SampledSpectrum cachedValue;
    }

    // The paper's model of the particle densities (Sivaram et al. 2025, equations 9 and 14): the electrons, the positive and
    // the negative ions along the drift, from densities of one where the drift enters. In the coordinates of the tube (the
    // length s along the centre line and the distance r from it) the drift is either along the tube ("laminar", with the
    // speed v0 (1 - (r/R)^2)^falloff exp(-decay s)) or toward the centre line ("extruding", with the speed
    // v0 (r/R) exp(-decay s), whose divergence is -2 v0 / R: no singularity on the axis). Its integral curves are then lines
    // of constant r, or of constant s, and the paper's backward trace is exact: what remains is one system of three
    // ordinary differential equations along the curve, solved here by an adaptive Runge-Kutta method (Dormand and Prince
    // 5(4)) to a tolerance, where the paper takes a fixed number of Euler steps.
    public sealed class DriftModel
    {
        public bool laminar = true;
        public double ionization = 100, recombination = 1e-8, attachment = 0.25, ionScale = 10;
        public double speed = 1, decay = 0, falloff = 1;
        public double radius, length;
        public double tolerance = 1e-9;

        // The speed of the drift
        public double Speed(double s, double r)
        {
            double along = speed * Math.Exp(-decay * s);
            if (laminar)
            {
                double x = r / radius;
                return falloff == 0 ? along : along * Math.Pow(Math.Max(0.0, 1 - x * x), falloff);
            }
            return along * r / radius;
        }

        // The strength of the emission at a point, the speed of the drift times the density of the electrons (equation 4)
        public double Emission(double s, double r)
        {
            double integral;
            return Solve(s, r, out integral);
        }

        // The right-hand sides of equations 14 over the rate of the variable of integration: the length s along a line of
        // constant r for the laminar drift, u = ln(R / r) along a radius at the length s for the extruding one. The fourth
        // component gathers the emission over the path (laminar: per length; extruding: over the cross section).
        private void Derivative(double x, double fixedCoordinate, ReadOnlySpan<double> y, Span<double> dy)
        {
            double local, divergence, rate, measure;
            if (laminar)
            {
                local = Speed(x, fixedCoordinate);
                divergence = -decay * local;
                rate = 1 / local;
                measure = 1;
            }
            else
            {
                double along = speed * Math.Exp(-decay * fixedCoordinate);
                double r = radius * Math.Exp(-x);
                local = along * r / radius;
                divergence = -2 * along / radius;
                rate = radius / along;
                measure = 2 * Math.PI * r * r;
            }
            double e = Math.Min(y[0], 700.0), p = Math.Min(y[1], 700.0), n = Math.Min(y[2], 700.0);
            dy[0] = rate * ((ionization - attachment) * local - recombination * Math.Exp(p) - divergence);
            dy[1] = rate * (ionization / ionScale * local * Math.Exp(Math.Min(e - p, 700.0)) - recombination / ionScale * (Math.Exp(e) + Math.Exp(n)) - divergence);
            dy[2] = rate * (attachment / ionScale * local * Math.Exp(Math.Min(e - n, 700.0)) - recombination / ionScale * Math.Exp(p) - divergence);
            dy[3] = local * Math.Exp(e) * measure;
        }

        // The emission at (s, r), and the integral of the emission along the path to there (laminar: over the length from
        // the inlet; extruding: over the cross section from the wall inward)
        public double Solve(double s, double r, out double integral)
        {
            integral = 0;
            double fixedCoordinate, end;
            if (laminar)
            {
                if (!(Speed(0, r) > 0))
                {
                    return 0;
                }
                fixedCoordinate = r;
                end = s;
            }
            else
            {
                if (!(r > 0))
                {
                    return 0;
                }
                fixedCoordinate = s;
                end = Math.Log(radius / Math.Min(r, radius));
            }
            Span<double> y = stackalloc double[4];
            Span<double> trial = stackalloc double[4];
            Span<double> k1 = stackalloc double[4];
            Span<double> k2 = stackalloc double[4];
            Span<double> k3 = stackalloc double[4];
            Span<double> k4 = stackalloc double[4];
            Span<double> k5 = stackalloc double[4];
            Span<double> k6 = stackalloc double[4];
            Span<double> k7 = stackalloc double[4];
            y.Clear();
            double x = 0;
            double h = Math.Min(end, 1e-3 * Math.Max(end, 1e-12));
            bool autonomous = laminar && decay == 0;
            Derivative(x, fixedCoordinate, y, k1);
            for (int step = 0; step < 2000000 && x < end; ++step)
            {
                // (the densities no longer change: the rest of a path whose equations do not depend on the place is known)
                if (autonomous && Math.Max(Math.Abs(k1[0]), Math.Max(Math.Abs(k1[1]), Math.Abs(k1[2]))) * (end - x) < 0.1 * tolerance)
                {
                    y[3] += k1[3] * (end - x);
                    x = end;
                    break;
                }
                h = Math.Min(h, end - x);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (1.0 / 5) * k1[i];
                }
                Derivative(x + h / 5, fixedCoordinate, trial, k2);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (3.0 / 40 * k1[i] + 9.0 / 40 * k2[i]);
                }
                Derivative(x + 3 * h / 10, fixedCoordinate, trial, k3);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (44.0 / 45 * k1[i] - 56.0 / 15 * k2[i] + 32.0 / 9 * k3[i]);
                }
                Derivative(x + 4 * h / 5, fixedCoordinate, trial, k4);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (19372.0 / 6561 * k1[i] - 25360.0 / 2187 * k2[i] + 64448.0 / 6561 * k3[i] - 212.0 / 729 * k4[i]);
                }
                Derivative(x + 8 * h / 9, fixedCoordinate, trial, k5);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (9017.0 / 3168 * k1[i] - 355.0 / 33 * k2[i] + 46732.0 / 5247 * k3[i] + 49.0 / 176 * k4[i] - 5103.0 / 18656 * k5[i]);
                }
                Derivative(x + h, fixedCoordinate, trial, k6);
                for (int i = 0; i < 4; ++i)
                {
                    trial[i] = y[i] + h * (35.0 / 384 * k1[i] + 500.0 / 1113 * k3[i] + 125.0 / 192 * k4[i] - 2187.0 / 6784 * k5[i] + 11.0 / 84 * k6[i]);
                }
                Derivative(x + h, fixedCoordinate, trial, k7);
                // (the difference of the fifth and the fourth order results: the densities are logarithms, so an error
                // in them is a relative error; the gathered emission is compared with its size)
                double error = 0;
                for (int i = 0; i < 4; ++i)
                {
                    double difference = h * (71.0 / 57600 * k1[i] - 71.0 / 16695 * k3[i] + 71.0 / 1920 * k4[i] - 17253.0 / 339200 * k5[i] + 22.0 / 525 * k6[i] - 1.0 / 40 * k7[i]);
                    double size = i < 3 ? 1 : Math.Abs(trial[i]) + 1e-300;
                    error = Math.Max(error, Math.Abs(difference) / (tolerance * size));
                }
                if (error <= 1 || h <= 1e-14 * Math.Max(end, 1.0))
                {
                    x += h;
                    for (int i = 0; i < 4; ++i)
                    {
                        y[i] = trial[i];
                        k1[i] = k7[i];
                    }
                }
                h *= Math.Min(5.0, Math.Max(0.2, 0.9 * Math.Pow(Math.Max(error, 1e-10), -0.2)));
            }
            integral = y[3];
            double here = laminar ? Speed(s, r) : Speed(s, Math.Min(r, radius));
            return here * Math.Exp(Math.Min(y[0], 700.0));
        }

        // Nodes and weights of the Gauss-Legendre rule on (0, 1)
        public static void GaussLegendre(int count, out double[] nodes, out double[] weights)
        {
            nodes = new double[count];
            weights = new double[count];
            for (int i = 0; i < count; ++i)
            {
                double x = Math.Cos(Math.PI * (i + 0.75) / (count + 0.5));
                double derivative = 1;
                for (int iteration = 0; iteration < 100; ++iteration)
                {
                    double p0 = 1, p1 = x;
                    for (int k = 2; k <= count; ++k)
                    {
                        double p2 = ((2 * k - 1) * x * p1 - (k - 1) * p0) / k;
                        p0 = p1;
                        p1 = p2;
                    }
                    derivative = count * (x * p1 - p0) / (x * x - 1);
                    double change = p1 / derivative;
                    x -= change;
                    if (Math.Abs(change) < 1e-15)
                    {
                        break;
                    }
                }
                nodes[i] = 0.5 * (1 - x);
                weights[i] = 1 / ((1 - x * x) * derivative * derivative);
            }
        }

        // The integral of the emission over the volume of a straight tube, and the largest emission that the rule meets
        public double VolumeIntegral(out double largest)
        {
            const int Count = 32;
            double[] nodes, weights;
            GaussLegendre(Count, out nodes, out weights);
            double total = 0;
            largest = 0;
            if (laminar)
            {
                for (int i = 0; i < Count; ++i)
                {
                    double r = radius * nodes[i];
                    double alongLength;
                    largest = Math.Max(largest, Solve(length, r, out alongLength));
                    total += weights[i] * radius * 2 * Math.PI * r * alongLength;
                    for (int j = 1; j < 16; ++j)
                    {
                        largest = Math.Max(largest, Emission(length * j / 16, r));
                    }
                }
                return total;
            }
            int lengthCount = decay == 0 ? 1 : Count;
            for (int j = 0; j < lengthCount; ++j)
            {
                double s = decay == 0 ? 0 : length * nodes[j];
                double section;
                Solve(s, radius * 1e-13, out section);
                total += (decay == 0 ? length : weights[j] * length) * section;
                for (int i = 0; i < Count; ++i)
                {
                    largest = Math.Max(largest, Emission(s, radius * nodes[i]));
                }
            }
            return total;
        }
    }

    // GlowDischargeMedium Definition
    public sealed unsafe class GlowDischargeMedium : Medium, IMajorantMedium<DDAMajorantIterator>
    {
        // The first zero of J0, and the integral of J0(zero r) over the unit disc
        public const double BesselZero = 2.4048255576957728;
        public const double ProfileIntegral = 1.3563977298851069;

        public override string ToString()
        {
            return StringPrintf("[ GlowDischargeMedium bounds: %s radius: %f lines: %d ]", bounds, radius, spectrum.Count);
        }

        // `points`: the centre line in the space of the medium; `power`: the radiance that a scene unit of path would gather
        // if the whole power of a unit length of tube were emitted along it (683 P / (4 pi) over the metres of a scene unit);
        // `drift`: the paper's model of the densities, or null for the positive column
        public GlowDischargeMedium(Point3f[] points, Float radius, LineSpectrum spectrum, double power, Float controlSamples,
                                   Transform renderFromMedium, Allocator alloc, DriftModel drift = null, bool speedTemperature = false, int tableResolution = 0)
        {
            this.points = points;
            this.radius = radius;
            this.spectrum = spectrum;
            this.renderFromMedium = renderFromMedium;
            this.drift = drift;
            this.speedTemperature = speedTemperature && drift != null && spectrum.HasLevels;
            // (the collisions that gather the emission: `controlSamples` of them on a diameter)
            majorant = controlSamples / (2 * radius);
            absorption = 1e-6f * majorant;
            phase = new HGPhaseFunction(0f);

            // The length along the centre line at the start of each segment
            start = new double[points.Length];
            for (int i = 1; i < points.Length; ++i)
            {
                start[i] = start[i - 1] + Length(points[i] - points[i - 1]);
            }
            double length = start[points.Length - 1];

            // The emission at a point is `emission` times the source there: the source over its integral over the cross
            // section, per unit length of tube
            if (drift == null)
            {
                emission = power / (ProfileIntegral * radius * radius);
                largestSource = 1;
            }
            else
            {
                drift.radius = radius;
                drift.length = length;
                double volume = drift.VolumeIntegral(out largestSource);
                if (!(volume > 0) || double.IsInfinity(volume) || double.IsNaN(volume))
                {
                    ErrorExit("\"glowdischarge\": the drift model gives no finite emission (the ionization against the recombination).");
                }
                emission = power * length / volume;
                if (tableResolution > 0)
                {
                    BuildTable(tableResolution, length);
                }
            }
            // (the constant spectrum that has the luminance of the lines: what the light samplers weigh this light by)
            equivalent = emission * spectrum.LuminousEfficacy() / 683.002 / CIE_Y_integral;

            bounds = new Bounds3f();
            foreach (Point3f p in points)
            {
                bounds = pbrt.Union(bounds, p);
            }
            bounds = pbrt.Expand(bounds, radius * 1.001f);

            // The grid of majorants: one where the tube may be, zero elsewhere, with the segments that may be nearest
            Vector3f extent = bounds.Diagonal();
            Point3i res = new Point3i(GridCells(extent.x), GridCells(extent.y), GridCells(extent.z));
            majorantGrid = new MajorantGrid(bounds, res, alloc);
            candidates = new int[res.x * res.y * res.z][];
            List<int> near = new List<int>();
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        Bounds3f unit = majorantGrid.VoxelBounds(x, y, z);
                        Point3f low = bounds.Lerp(unit.pMin), high = bounds.Lerp(unit.pMax);
                        Point3f middle = low + 0.5f * (high - low);
                        Float reach = 0.5f * Length(high - low);
                        // (a segment can be the nearest one to a point of the voxel only if it is within the nearest
                        // distance at the middle plus the size of the voxel)
                        Float nearest = Infinity;
                        for (int s = 0; s + 1 < points.Length; ++s)
                        {
                            nearest = std.min(nearest, SegmentDistance(middle, s, out Float along));
                        }
                        near.Clear();
                        if (nearest - reach < radius)
                        {
                            for (int s = 0; s + 1 < points.Length; ++s)
                            {
                                if (SegmentDistance(middle, s, out Float along) <= nearest + 2 * reach)
                                {
                                    near.Add(s);
                                }
                            }
                        }
                        candidates[x + res.x * (y + res.y * z)] = near.Count > 0 ? near.ToArray() : null;
                        majorantGrid.Set(x, y, z, near.Count > 0 ? 1 : 0);
                    }
                }
            }
        }

        // The drift of Bezier curves (glowdriftfield.cs): the active region is the union of the capsules around the curves
        public GlowDischargeMedium(BezierDriftField field, LineSpectrum spectrum, double power, Float controlSamples,
                                   Transform renderFromMedium, Allocator alloc, bool speedTemperature, bool normalizeOverlap = false)
        {
            this.field = field;
            this.radius = (Float)field.radius;
            this.spectrum = spectrum;
            this.renderFromMedium = renderFromMedium;
            this.speedTemperature = speedTemperature && spectrum.HasLevels;
            majorant = controlSamples / (2 * radius);
            absorption = 1e-6f * majorant;
            phase = new HGPhaseFunction(0f);

            field.Build();
            if (!(field.volume > 0) || double.IsInfinity(field.volume) || double.IsNaN(field.volume))
            {
                ErrorExit("\"glowdischarge\": the drift model gives no finite emission (the ionization against the recombination).");
            }
            largestSource = field.largest;
            // (the power of a metre of curve: the total length of the curves is what the power is spread over, or with `normalizeOverlap`
            // the length of the one tube of the union of the capsules, where curves overlap)
            double spread = normalizeOverlap ? field.unionVolume / (Math.PI * field.radius * field.radius) : field.totalLength;
            emission = power * spread / field.volume;
            equivalent = emission * spectrum.LuminousEfficacy() / 683.002 / CIE_Y_integral;
            bounds = field.Bounds();

            Vector3f extent = bounds.Diagonal();
            Point3i res = new Point3i(GridCells(extent.x), GridCells(extent.y), GridCells(extent.z));
            majorantGrid = new MajorantGrid(bounds, res, alloc);
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        Bounds3f unit = majorantGrid.VoxelBounds(x, y, z);
                        double most;
                        majorantGrid.Set(x, y, z, field.Reaches(bounds.Lerp(unit.pMin), bounds.Lerp(unit.pMax), out most) ? 1 : 0);
                    }
                }
            }
        }

        private int GridCells(Float extent)
        {
            return Math.Clamp((int)Math.Ceiling(extent / (2 * radius)), 1, 96);
        }

        // The distance of a point to a segment of the centre line; `along` is where the foot of the perpendicular falls,
        // 0 to 1 on the segment and outside beyond its ends
        private Float SegmentDistance(Point3f p, int segment, out Float along)
        {
            Point3f a = points[segment];
            Vector3f d = points[segment + 1] - a;
            Float lengthSquared = LengthSquared(d);
            along = lengthSquared > 0 ? Dot(p - a, d) / lengthSquared : 0;
            Float clamped = Clamp(along, 0, 1);
            return Length(p - (a + clamped * d));
        }

        // J0 by its power series, for arguments up to its first zero
        public static double BesselJ0(double x)
        {
            double quarter = 0.25 * x * x;
            double term = 1, sum = 1;
            for (int k = 1; k < 40; ++k)
            {
                term *= -quarter / ((double)k * k);
                sum += term;
                if (Math.Abs(term) < 1e-17)
                {
                    break;
                }
            }
            return sum;
        }

        // The coordinates of a point of the space of the medium in the tube: the length along the centre line and the
        // distance from it; false outside the gas (beyond the wall, or beyond the two flat ends)
        public bool TubeCoordinates(Point3f p, out double along, out double distance)
        {
            along = 0;
            distance = 0;
            Vector3f offset = bounds.Offset(p);
            if (offset.x < 0 || offset.x > 1 || offset.y < 0 || offset.y > 1 || offset.z < 0 || offset.z > 1)
            {
                return false;
            }
            Point3i res = majorantGrid.res;
            int x = std.min((int)(offset.x * res.x), res.x - 1), y = std.min((int)(offset.y * res.y), res.y - 1), z = std.min((int)(offset.z * res.z), res.z - 1);
            int[] near = candidates[x + res.x * (y + res.y * z)];
            if (near == null)
            {
                return false;
            }
            Float nearest = Infinity, nearestAlong = 0;
            int nearestSegment = -1;
            foreach (int s in near)
            {
                Float d = SegmentDistance(p, s, out Float t);
                if (d < nearest)
                {
                    nearest = d;
                    nearestAlong = t;
                    nearestSegment = s;
                }
            }
            if (!(nearest < radius))
            {
                return false;
            }
            if ((nearestSegment == 0 && nearestAlong < 0) || (nearestSegment == points.Length - 2 && nearestAlong > 1))
            {
                return false;
            }
            along = start[nearestSegment] + Clamp(nearestAlong, 0, 1) * (start[nearestSegment + 1] - start[nearestSegment]);
            distance = nearest;
            return true;
        }

        // The source of the emission at tube coordinates. The positive column: the density of the electrons, Schottky's
        // J0(2.405 r / R). The drift model: the speed of the drift times the density of the electrons.
        public double Source(double along, double distance)
        {
            if (drift == null)
            {
                double column = Math.Max(0.0, BesselJ0(BesselZero * distance / radius));
                return electrodes == null ? column : column * electrodes.Factor(along, start[start.Length - 1]);
            }
            if (table != null)
            {
                return TableSource(along, distance);
            }
            return drift.Emission(along, distance);
        }

        // The drift model tabulated on a grid of the length along the tube (`steps` + 1 nodes) and the distance from the centre
        // line (TableDistanceNodes nodes): the emission at a point is interpolated, in its logarithm where the four nodes around
        // it are positive. The model itself costs microseconds a point (its differential equations).
        private const int TableDistanceNodes = 129;

        private void BuildTable(int steps, double length)
        {
            tableLength = length;
            tableSteps = steps;
            table = new double[(steps + 1) * TableDistanceNodes];
            DriftModel model = drift;
            System.Threading.Tasks.Parallel.For(0, steps + 1, delegate (int i)
            {
                for (int j = 0; j < TableDistanceNodes; ++j)
                {
                    table[i * TableDistanceNodes + j] = model.Emission(length * i / steps, radius * (double)j / (TableDistanceNodes - 1));
                }
            });
        }

        private double TableSource(double along, double distance)
        {
            double a = Math.Min(Math.Max(along / tableLength, 0), 1) * tableSteps;
            double r = Math.Min(Math.Max(distance / radius, 0), 1) * (TableDistanceNodes - 1);
            int i = Math.Min((int)a, tableSteps - 1), j = Math.Min((int)r, TableDistanceNodes - 2);
            double fa = a - i, fr = r - j;
            double v00 = table[i * TableDistanceNodes + j], v01 = table[i * TableDistanceNodes + j + 1];
            double v10 = table[(i + 1) * TableDistanceNodes + j], v11 = table[(i + 1) * TableDistanceNodes + j + 1];
            if (v00 > 0 && v01 > 0 && v10 > 0 && v11 > 0)
            {
                double low = Math.Log(v00) * (1 - fr) + Math.Log(v01) * fr;
                double high = Math.Log(v10) * (1 - fr) + Math.Log(v11) * fr;
                return Math.Exp(low * (1 - fa) + high * fa);
            }
            return (v00 * (1 - fr) + v01 * fr) * (1 - fa) + (v10 * (1 - fr) + v11 * fr) * fa;
        }

        private double[] table;
        private double tableLength;
        private int tableSteps;

        // The regions at the electrodes and the striations of the positive column: the emission of the column times the factor
        // along the tube, of mean one so that the power is that of the tube without them
        public void SetElectrodes(ElectrodeProfile profile)
        {
            if (drift != null || field != null)
            {
                ErrorExit("\"glowdischarge\": the electrode regions and the striations are of the positive column (\"model\" \"column\"): the drift model has its own structure along the tube.");
            }
            double mean;
            profile.Prepare(start[start.Length - 1], out mean, out electrodeLargest);
            if (!(mean > 0))
            {
                ErrorExit("\"glowdischarge\": the electrode regions leave the tube without emission.");
            }
            electrodes = profile;
            emission /= mean;
            equivalent /= mean;
        }

        // The source at a point of the space of the medium (zero outside the gas)
        public double Profile(Point3f p)
        {
            if (field != null)
            {
                return field.SourceAt(p);
            }
            double along, distance;
            if (!TubeCoordinates(p, out along, out distance))
            {
                return 0;
            }
            return Source(along, distance);
        }

        // Medium Interface
        public override bool IsEmissive() { return true; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            SampledSpectrum Le = new SampledSpectrum(0f);
            double along, distance;
            if (field != null)
            {
                Point3f local = renderFromMedium.ApplyInverse(p);
                double fieldSource = field.SourceAt(local);
                if (fieldSource > 0)
                {
                    SampledSpectrum fieldLines;
                    if (speedTemperature)
                    {
                        double ratio = field.SpeedAt(local) / field.speed;
                        fieldLines = spectrum.Sample(lambda, ratio * ratio);
                    }
                    else
                    {
                        fieldLines = spectrum.Sample(lambda);
                    }
                    Le = fieldLines * (Float)(emission * fieldSource / absorption);
                }
                return new MediumProperties { sigma_a = new SampledSpectrum(absorption), sigma_s = new SampledSpectrum(0f), phase = phase, Le = Le };
            }
            if (TubeCoordinates(renderFromMedium.ApplyInverse(p), out along, out distance))
            {
                double source = Source(along, distance);
                if (source > 0)
                {
                    // (sigma_a Le is the emission coefficient)
                    SampledSpectrum lines;
                    if (speedTemperature)
                    {
                        // (the paper: the temperature of the Boltzmann factors goes as the square of the speed of the drift)
                        double ratio = drift.Speed(along, distance) / drift.speed;
                        lines = spectrum.Sample(lambda, ratio * ratio);
                    }
                    else
                    {
                        lines = spectrum.Sample(lambda);
                    }
                    Le = lines * (Float)(emission * source / absorption);
                }
            }
            return new MediumProperties { sigma_a = new SampledSpectrum(absorption), sigma_s = new SampledSpectrum(0f), phase = phase, Le = Le };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, new SampledSpectrum(majorant));
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        // What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return new SampledSpectrum(majorant);
        }

        public override SampledSpectrum EmissionForPower(Point3f p, SampledWavelengths lambda, Float time)
        {
            return new SampledSpectrum((Float)(equivalent * Profile(renderFromMedium.ApplyInverse(p))));
        }

        // What the light of the emission asks: about how much a box of the unit cube of the bounds emits, as the constant
        // spectrum of the same luminance. It is the density of the light, positive wherever the box may hold gas.
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            Point3f low = bounds.Lerp(unitBox.pMin), high = bounds.Lerp(unitBox.pMax);
            if (field != null)
            {
                // (the largest source at the nodes within the box, and never less than a hundredth of the largest of the field)
                double fieldMost;
                if (!field.Reaches(low, high, out fieldMost))
                {
                    return 0;
                }
                return (Float)(equivalent * Math.Max(fieldMost, 0.01 * largestSource));
            }
            Point3f middle = low + 0.5f * (high - low);
            Float reach = 0.5f * Length(high - low);
            Float nearest = Infinity, nearestAlong = 0;
            int nearestSegment = 0;
            for (int s = 0; s + 1 < points.Length; ++s)
            {
                Float d = SegmentDistance(middle, s, out Float t);
                if (d < nearest)
                {
                    nearest = d;
                    nearestAlong = t;
                    nearestSegment = s;
                }
            }
            Float least = std.max(0, nearest - reach);
            if (!(least < radius))
            {
                return 0;
            }
            if (drift == null)
            {
                return (Float)(equivalent * electrodeLargest * BesselJ0(BesselZero * least / radius));
            }
            // (the drift model: the emission at the distances from the centre line that the box reaches, at the length of
            // its middle, and never less than a hundredth of the largest emission of the tube)
            double along = start[nearestSegment] + Clamp(nearestAlong, 0, 1) * (start[nearestSegment + 1] - start[nearestSegment]);
            double most = 0.01 * largestSource;
            Float greatest = std.min(nearest + reach, radius);
            for (int i = 0; i <= 4; ++i)
            {
                most = Math.Max(most, drift.Emission(along, least + (greatest - least) * i / 4.0));
            }
            return (Float)(equivalent * most);
        }

        // The radiance that the positive column adds to a ray that crosses the centre line at a right angle, per unit of
        // the line spectrum (for tests: the integral of the emission over a diameter)
        public double DiameterEmission()
        {
            double sum = 0;
            int steps = 20000;
            for (int i = 0; i < steps; ++i)
            {
                sum += BesselJ0(BesselZero * (i + 0.5) / steps);
            }
            return emission * 2 * radius * sum / steps;
        }

        // The emission coefficient per unit of the source and of the line spectrum
        public double EmissionScale() { return emission; }

        public LineSpectrum Lines() { return spectrum; }

        // Catmull-Rom curve through the points, `subdivide` segments to a span (zero: the polyline of the points)
        public static Point3f[] CentreLine(List<Point3f> given, int subdivide)
        {
            if (subdivide <= 1 || given.Count < 3)
            {
                return given.ToArray();
            }
            List<Point3f> curve = new List<Point3f>();
            for (int span = 0; span + 1 < given.Count; ++span)
            {
                Point3f p1 = given[span], p2 = given[span + 1];
                Point3f p0 = span > 0 ? given[span - 1] : p1 + (p1 - p2);
                Point3f p3 = span + 2 < given.Count ? given[span + 2] : p2 + (p2 - p1);
                for (int step = 0; step < subdivide; ++step)
                {
                    Float t = (Float)step / subdivide;
                    Float t2 = t * t, t3 = t2 * t;
                    Float w0 = 0.5f * (-t3 + 2 * t2 - t), w1 = 0.5f * (3 * t3 - 5 * t2 + 2), w2 = 0.5f * (-3 * t3 + 4 * t2 + t), w3 = 0.5f * (t3 - t2);
                    curve.Add(new Point3f(w0 * p0.x + w1 * p1.x + w2 * p2.x + w3 * p3.x, w0 * p0.y + w1 * p1.y + w2 * p2.y + w3 * p3.y,
                                          w0 * p0.z + w1 * p1.z + w2 * p2.z + w3 * p3.z));
                }
            }
            curve.Add(given[given.Count - 1]);
            return curve.ToArray();
        }

        // The spectrum of a gas by its name: the lines of a table, or the bands of molecular nitrogen ("nitrogenmolecular")
        private static LineSpectrum GasSpectrum(ParameterDictionary parameters, FileLoc loc, string gas, Float gasTemperature, Float excitationTemperature, bool photonRate)
        {
            LampComponent[] lamp;
            string lampError;
            if (LampSpectra.TryGetGas(gas, parameters.GetOneString("lamp", ""), out lamp, out lampError))
            {
                // (a discharge lamp, lampspectra.cs: the Gaussians of its lines and bands)
                if (lampError != null)
                {
                    ErrorExit(loc, lampError);
                }
                List<double> lampCentres = new List<double>();
                List<double> lampShares = new List<double>();
                List<double> lampWidths = new List<double>();
                foreach (LampComponent component in lamp)
                {
                    lampCentres.Add(component.centre);
                    lampShares.Add(component.share);
                    lampWidths.Add(component.sigma);
                }
                return new LineSpectrum(lampCentres, lampShares, lampWidths);
            }
            if (gas == "nitrogenmolecular")
            {
                Float bandWidth = parameters.GetOneFloat("bandwidth", 1f);
                double[] weights = new double[]
                {
                    parameters.GetOneFloat("n2firstpositive", 1f),
                    parameters.GetOneFloat("n2secondpositive", 0.2f),
                    parameters.GetOneFloat("n2firstnegative", 0.02f)
                };
                if (!(bandWidth > 0) || !(weights[0] >= 0) || !(weights[1] >= 0) || !(weights[2] >= 0) || !(weights[0] + weights[1] + weights[2] > 0))
                {
                    ErrorExit(loc, "\"glowdischarge\": \"bandwidth\" is positive and the rates \"n2firstpositive\", \"n2secondpositive\", \"n2firstnegative\" are not negative, not all zero.");
                }
                return LineSpectrum.FromBands(new SpectralBand[][] { SpectralLineData.NitrogenFirstPositive, SpectralLineData.NitrogenSecondPositive,
                                                                    SpectralLineData.NitrogenFirstNegative }, weights, bandWidth, photonRate);
            }
            SpectralLine[] table;
            double mass;
            if (!SpectralLineData.Find(gas, out table, out mass))
            {
                ErrorExit(loc, $"{gas}: gas unknown (neon, argon, helium, mercury, hydrogen, sodium, krypton, xenon, nitrogen, nitrogenmolecular, lowpressuresodium, highpressuresodium, highpressuremercury, fluorescent, metalhalide, or \"float lines\").");
            }
            if (gas == "argon" && parameters.GetOneFloat("ionfraction", 0f) <= 0)
            {
                Warning(loc, "\"glowdischarge\": the atom of argon has red and infrared lines and two blue ones: the blue of an argon tube is its ions (\"float ionfraction\").");
            }
            return new LineSpectrum(table, mass, gasTemperature, excitationTemperature, photonRate);
        }

        public static GlowDischargeMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            List<Point3f> given = parameters.GetPoint3fArray("P");
            List<Point3f> curves = parameters.GetPoint3fArray("curves");
            if (curves.Count > 0 && given.Count < 2)
            {
                // (a drift field of Bezier curves needs no centre line)
                given = new List<Point3f>(curves);
            }
            if (given.Count < 2)
            {
                ErrorExit(loc, "\"glowdischarge\" needs the centre line of the tube: \"point3 P\" with two points or more.");
            }
            Float radius = parameters.GetOneFloat("radius", 0.01f);
            Float metersPerUnit = parameters.GetOneFloat("metersperunit", 1f);
            Float controlSamples = parameters.GetOneFloat("controlsamples", 8f);
            Float gasTemperature = parameters.GetOneFloat("gastemperature", 300f);
            Float excitationTemperature = parameters.GetOneFloat("excitationtemperature", 11604.5f);
            Float fraction = parameters.GetOneFloat("wavelengthfraction", 0.5f);
            if (!(radius > 0) || !(metersPerUnit > 0) || !(controlSamples > 0) || !(gasTemperature > 0) || !(excitationTemperature > 0) ||
                !(fraction >= 0) || !(fraction < 1))
            {
                ErrorExit(loc, "\"glowdischarge\": \"radius\", \"metersperunit\", \"controlsamples\" and the temperatures must be positive and " +
                               "\"wavelengthfraction\" 0 to 1.");
            }

            // (the weights of the paper for the lines of a table: the rates of photons, not the powers of the lines)
            bool photonRate = parameters.GetOneBool("photonweights", false);
            LineSpectrum spectrum;
            List<Float> lines = parameters.GetFloatArray("lines");
            if (lines.Count > 0)
            {
                if (lines.Count % 2 != 0)
                {
                    ErrorExit(loc, "\"float lines\" is pairs of a wavelength (nm) and a strength.");
                }
                Float mass = parameters.GetOneFloat("atomicmass", 0f);
                if (!(mass > 0))
                {
                    ErrorExit(loc, "\"float lines\" needs \"float atomicmass\" (the width of the lines).");
                }
                List<double> centres = new List<double>();
                List<double> strengths = new List<double>();
                for (int i = 0; i < lines.Count; i += 2)
                {
                    centres.Add(lines[i]);
                    strengths.Add(lines[i + 1]);
                }
                spectrum = new LineSpectrum(centres, strengths, mass, gasTemperature);
            }
            else
            {
                string gas = parameters.GetOneString("gas", "neon");
                spectrum = GasSpectrum(parameters, loc, gas, gasTemperature, excitationTemperature, photonRate);
                string second = parameters.GetOneString("gas2", "");
                if (second != "")
                {
                    // (a mixture: the radiant share of the second gas is "mixture")
                    Float mixture = parameters.GetOneFloat("mixture", 0.1f);
                    if (!(mixture >= 0) || !(mixture <= 1))
                    {
                        ErrorExit(loc, "\"glowdischarge\": \"mixture\" is the radiant share of \"gas2\", 0 to 1.");
                    }
                    LineSpectrum other = GasSpectrum(parameters, loc, second, gasTemperature, excitationTemperature, photonRate);
                    spectrum = LineSpectrum.Mix(new LineSpectrum[] { spectrum, other }, new double[] { 1 - mixture, mixture });
                }
                // (the ions: the lines of the ion of argon, with the radiant share "ionfraction")
                Float ionFraction = parameters.GetOneFloat("ionfraction", 0f);
                if (ionFraction > 0)
                {
                    if (gas != "argon" || second != "")
                    {
                        ErrorExit(loc, "\"glowdischarge\": \"ionfraction\" is for argon alone: only its ion lines are in the tables.");
                    }
                    if (!(ionFraction < 1))
                    {
                        ErrorExit(loc, "\"glowdischarge\": \"ionfraction\" is 0 to below 1.");
                    }
                    LineSpectrum ions = new LineSpectrum(SpectralLineData.ArgonIon, 39.948, gasTemperature, parameters.GetOneFloat("ionexcitationtemperature", 23209f), photonRate);
                    spectrum = LineSpectrum.Mix(new LineSpectrum[] { spectrum, ions }, new double[] { 1 - ionFraction, ionFraction });
                }
            }
            Float broadening = parameters.GetOneFloat("broadening", 0f);
            if (!(broadening >= 0))
            {
                ErrorExit(loc, "\"glowdischarge\": \"broadening\" (the standard deviation in nm added to the widths of the lines) must not be negative.");
            }
            if (broadening > 0)
            {
                spectrum.Broaden(broadening);
            }
            if (spectrum.Count == 0)
            {
                ErrorExit(loc, "\"glowdischarge\": no line between 360 and 830 nm.");
            }

            // The power of a metre of tube, in the units of the other lights (lightunits.cs): "power" with an "efficacy" is the electrical
            // power in watts and the tube emits power x efficacy lumens per metre, a "power" without one is in lumens per metre. The
            // lines have no colour that "normalizebycolor" could change, so it is read and the flux is that of the lines in any case.
            // Without a "power" the "radiantpower" (watts of the listed lines per metre) and the "luminousflux" (lumens per metre) of
            // before are read.
            parameters.GetOneBool("normalizebycolor", true);
            double power = parameters.GetOneFloat("radiantpower", 1f);
            Float lightFlux = LightUnits.LuminousFlux(parameters);
            Float flux = lightFlux > 0 ? lightFlux : parameters.GetOneFloat("luminousflux", 0f);
            if (flux > 0)
            {
                double efficacy = spectrum.LuminousEfficacy();
                if (!(efficacy > 0))
                {
                    ErrorExit(loc, "\"power\": the lines of this spectrum give no lumens.");
                }
                power = flux / efficacy;
            }
            else if (LightUnits.Efficacy(parameters) > 0)
            {
                Warning(loc, "\"glowdischarge\": an \"efficacy\" needs a \"power\"; it is not used.");
            }
            // "gain" as in SuperLuxCore: a number, or a colour of which the luminance is the factor (the lines have no colour to tint)
            Float gain = parameters.GetOneFloat("gain", float.NaN);
            if (float.IsNaN(gain))
            {
                Spectrum gainSpectrum = parameters.GetOneSpectrum("gain", null, SpectrumType.Unbounded, alloc);
                gain = gainSpectrum == null ? 1f : LightUnits.FullPhotometric(new ProductSpectrum(RGBColorSpace.sRGB.illuminant, gainSpectrum)) /
                                                   LightUnits.FullPhotometric(RGBColorSpace.sRGB.illuminant);
            }
            power *= gain;
            power *= parameters.GetOneFloat("scale", 1f);
            if (!(power >= 0))
            {
                ErrorExit(loc, "\"glowdischarge\": the power must not be negative.");
            }

            // The source of the emission: the positive column, or the paper's model of the densities along a drift
            DriftModel drift = null;
            string model = parameters.GetOneString("model", "column");
            if (model == "drift")
            {
                drift = new DriftModel();
                string flow = parameters.GetOneString("flow", "laminar");
                if (flow != "laminar" && flow != "extruding")
                {
                    ErrorExit(loc, $"{flow}: flow unknown (laminar, extruding).");
                }
                drift.laminar = flow == "laminar";
                drift.ionization = parameters.GetOneFloat("ionization", 100f);
                drift.recombination = parameters.GetOneFloat("recombination", 1e-8f);
                drift.attachment = parameters.GetOneFloat("attachment", 0.25f);
                drift.ionScale = parameters.GetOneFloat("ionscale", 10f);
                drift.speed = parameters.GetOneFloat("driftspeed", 1f);
                drift.decay = parameters.GetOneFloat("driftdecay", 0f);
                drift.falloff = parameters.GetOneFloat("driftfalloff", 1f);
                drift.tolerance = parameters.GetOneFloat("tolerance", 1e-9f);
                if (!(drift.ionization >= 0) || !(drift.recombination >= 0) || !(drift.attachment >= 0) || !(drift.ionScale > 0) ||
                    !(drift.speed > 0) || !(drift.decay >= 0) || !(drift.falloff >= 0) || !(drift.tolerance > 0))
                {
                    ErrorExit(loc, "\"glowdischarge\": the coefficients of the drift model must not be negative, and \"ionscale\", \"driftspeed\" and \"tolerance\" positive.");
                }
            }
            else if (model != "column")
            {
                ErrorExit(loc, $"{model}: model unknown (column, drift).");
            }

            bool cubicCurves = parameters.GetOneBool("cubic", false);
            if (curves.Count > 0)
            {
                if (drift == null)
                {
                    ErrorExit(loc, "\"glowdischarge\": \"curves\" (the drift of Bezier curves) needs \"string model\" \"drift\".");
                }
                if (curves.Count % (cubicCurves ? 4 : 3) != 0)
                {
                    ErrorExit(loc, "\"point3 curves\" is three control points to each quadratic Bezier curve, or four to each cubic one (\"bool cubic\").");
                }
                BezierDriftField bezier = new BezierDriftField(curves, radius, cubicCurves);
                bezier.laminar = drift.laminar;
                bezier.ionization = drift.ionization;
                bezier.recombination = drift.recombination;
                bezier.attachment = drift.attachment;
                bezier.ionScale = drift.ionScale;
                bezier.speed = drift.speed;
                bezier.decay = drift.decay;
                bezier.falloff = drift.falloff;
                bezier.modulation = parameters.GetOneFloat("driftmodulation", 0f);
                bezier.lobes = parameters.GetOneFloat("driftlobes", 2f);
                bezier.phase = parameters.GetOneFloat("driftphase", 0f);
                bezier.maxSteps = parameters.GetOneInt("maxsteps", 1024);
                bezier.maxResolution = parameters.GetOneInt("fieldresolution", 0);
                bezier.axisCore = parameters.GetOneFloat("axiscore", 0f);
                if (!(bezier.modulation >= 0) || !(bezier.modulation < 1) || bezier.maxSteps < 1 || (bezier.maxResolution != 0 && bezier.maxResolution < 16) || !(bezier.axisCore >= 0) || !(bezier.axisCore < 1))
                {
                    ErrorExit(loc, "\"glowdischarge\": \"driftmodulation\" is 0 to below 1, \"maxsteps\" at least 1, \"fieldresolution\" 0 (automatic) or at least 16 and \"axiscore\" 0 to below 1.");
                }
                GlowDischargeMedium fieldMedium = new GlowDischargeMedium(bezier, spectrum, 683.002 * power / (4 * Math.PI * metersPerUnit), controlSamples,
                                                                          renderFromMedium, alloc, parameters.GetOneBool("speedtemperature", false), parameters.GetOneBool("normalizeoverlap", false));
                SpectralLineSampling.Add(spectrum.centre, spectrum.width, spectrum.share, fraction);
                if (parameters.GetOneBool("emission_nee", true) && power > 0)
                {
                    fieldMedium.EnableEmissionSampling(parameters.GetOneInt("emission_nee_res", 32), parameters.GetOneBool("emission_fnee", false));
                }
                return fieldMedium;
            }
            Point3f[] points = CentreLine(given, parameters.GetOneInt("subdivide", 0));
            // (683 P / (4 pi), W sr^-1 per metre of tube as radiance in the units of the thermal emitters, over the area in
            // square metres that a square scene unit is, times the metres of a scene unit of path)
            GlowDischargeMedium medium = new GlowDischargeMedium(points, radius, spectrum, 683.002 * power / (4 * Math.PI * metersPerUnit),
                                                                 controlSamples, renderFromMedium, alloc, drift,
                                                                 parameters.GetOneBool("speedtemperature", false), parameters.GetOneInt("tableresolution", 0));
            string electrodeMode = parameters.GetOneString("electrodes", "none");
            Float stratPeriod = parameters.GetOneFloat("striationperiod", 0f);
            if (electrodeMode != "none" || stratPeriod > 0)
            {
                if (electrodeMode != "none" && electrodeMode != "cathode" && electrodeMode != "anode" && electrodeMode != "both")
                {
                    ErrorExit(loc, $"{electrodeMode}: electrodes unknown (none, cathode, anode, both).");
                }
                ElectrodeProfile profile = new ElectrodeProfile();
                profile.cathode = electrodeMode == "cathode" || electrodeMode == "both";
                profile.anode = electrodeMode == "anode" || electrodeMode == "both";
                // (the lengths are in scene units, with defaults in radii of the tube)
                profile.darkSpace = parameters.GetOneFloat("darkspace", 1f * radius);
                profile.darkLevel = parameters.GetOneFloat("darkspacelevel", 0.05f);
                profile.negativeGlow = parameters.GetOneFloat("negativeglow", 2f * radius);
                profile.glowGain = parameters.GetOneFloat("negativeglowgain", 4f);
                profile.faradaySpace = parameters.GetOneFloat("faradayspace", 4f * radius);
                profile.faradayLevel = parameters.GetOneFloat("faradaylevel", 0.1f);
                profile.anodeDark = parameters.GetOneFloat("anodedarkspace", 0.5f * radius);
                profile.anodeDarkLevel = parameters.GetOneFloat("anodedarklevel", 0.2f);
                profile.anodeGlow = parameters.GetOneFloat("anodeglow", 0.5f * radius);
                profile.anodeGain = parameters.GetOneFloat("anodeglowgain", 2f);
                profile.striationPeriod = stratPeriod;
                profile.striationDepth = parameters.GetOneFloat("striationdepth", 0.5f);
                profile.striationPhase = parameters.GetOneFloat("striationphase", 0f);
                if (!(profile.darkSpace >= 0) || !(profile.negativeGlow >= 0) || !(profile.faradaySpace >= 0) || !(profile.anodeDark >= 0) ||
                    !(profile.anodeGlow >= 0) || !(profile.darkLevel >= 0) || !(profile.faradayLevel >= 0) || !(profile.anodeDarkLevel >= 0) ||
                    !(profile.glowGain >= 0) || !(profile.anodeGain >= 0) || !(stratPeriod >= 0) || !(profile.striationDepth >= 0) || !(profile.striationDepth < 1))
                {
                    ErrorExit(loc, "\"glowdischarge\": the lengths and levels of the electrode regions must not be negative and \"striationdepth\" is 0 to below 1.");
                }
                medium.SetElectrodes(profile);
            }
            SpectralLineSampling.Add(spectrum.centre, spectrum.width, spectrum.share, fraction);
            if (parameters.GetOneBool("emission_nee", true) && power > 0)
            {
                medium.EnableEmissionSampling(parameters.GetOneInt("emission_nee_res", 32), parameters.GetOneBool("emission_fnee", false));
            }
            return medium;
        }

        // GlowDischargeMedium Private Members
        private Point3f[] points;
        private double[] start;
        private Float radius, majorant, absorption;
        private LineSpectrum spectrum;
        private DriftModel drift;
        private BezierDriftField field;
        private bool speedTemperature;
        private double emission, equivalent, largestSource, electrodeLargest = 1;
        private ElectrodeProfile electrodes;
        private Bounds3f bounds;
        private Transform renderFromMedium;
        private MajorantGrid majorantGrid;
        private int[][] candidates;
        private HGPhaseFunction phase;
    }
}

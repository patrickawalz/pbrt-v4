// (not in pbrt-v4) retroreflector.cs
//
// Retroreflective sheeting: the road sign, the safety vest, the bicycle reflector. Two constructions return the light to its source:
//
//   Material "retroprism"  micro-prismatic sheeting: a plane of cube corners (three mutually perpendicular faces) behind a smooth front surface.
//   Material "retrobead"   glass-bead sheeting: a layer of glass microspheres with a mirror on the back half, over a binder.
//
// retroprism. A ray that enters the cube corner and meets its three faces leaves along the way it came (in the plastic), and so along the
// way it came in the air. The model is the geometry of the corner, traced exactly:
//   - the front surface is smooth: the light is reflected by it as by a dielectric (a delta lobe, the glare of the sheet) and refracted into
//     the plastic (index "eta");
//   - the three faces have the normals of the corner (the axis of the corner is tilted from the normal of the sheet by "tilt" degrees toward
//     the azimuth "tiltazimuth": a canted cube; the corner is turned about the normal by "rotation"), with the dihedral errors "dihedral" (arc
//     minutes, the departure from a right angle of the angle of the faces 1-2, 1-3 and 2-3, the way a mould is made);
//   - the order of the faces that a ray meets depends on where it enters: the six orders (1 2 3, 1 3 2, ...) of the three faces. Each order
//     has the entry points of a convex polygon in the triangle of the corner's opening (the conditions are linear in the entry point), and
//     the exit direction of an order does not depend on the entry point. The six areas are the shares of the sheet that return the light by each
//     order, and the six exit directions are the six spots around the direction of the source that the dihedral errors make (the same when
//     the errors are 0);
//   - the shares are cut where a face is met at less than the critical angle (the light then leaves through the back: a corner tilted too far,
//     a face at the angle of the metal: "coating" "aluminium" covers the faces with metal, with its Fresnel terms, so that it does not lose the
//     light at any angle). What is not returned by three reflections (the light that leaves after one or two) goes to other directions and is not
//     in this model: the sheet loses it;
//   - a spot is the Gaussian of the angle with the standard deviation sqrt (sigma_d^2 + divergence^2), sigma_d = 0.45 lambda / aperture the
//     diffraction at the opening of the corner (the "aperture" in millimetres, evaluated at 550 nm: the lobe has the same width for every
//     wavelength), and "divergence" (degrees) all that the faces do besides (their flatness).
// Polarisation: the Mueller matrix of the whole path, by the matrices of the refraction in, of the three reflections (TIR, with the retardance
// that it gives, or the metal) and of the refraction out, each in its own plane (they are not one plane: the frames of the Stokes vector are
// turned between them by the machinery of the renderer). The light that is linearly polarised comes back elliptical and turned.
//
//   "float eta" (1.59: polycarbonate; acrylic is 1.49), "float tilt" (0), "float tiltazimuth" (0), "float rotation" (0), "float dihedral" [ e12 e13 e23 ]
//   (5 5 5 arc minutes), "float aperture" (0.15 mm), "float divergence" (0.15 degrees), "string coating" ("none" or "aluminium").
//
// retrobead. A sphere of index n whose back is mirrored, hit by a ray at the height rho (in units of its radius) from its axis: the ray is
// refracted to the back, reflected there and refracted out; for n = 2 every ray goes back along its own way, and for the n of the glass beads
// of the sheeting (1.9) it comes back within a fraction of a degree: the cone of the "observation angle". The model follows the ray through
// the sphere exactly (a table over the angle between the way back and the way in of 60000 rays: the weights of the Fresnel terms of the
// two refractions, the cone, and the angle of incidence on the mirror) and averages over the rays of the section of the bead, which is
// the rotationally symmetric lobe about the direction of the source:
//     f = frac (cos) (W(eps) / Omega(eps)) / cos_i,   frac = 1 - exp (tau / cos_o),   tau = -ln (1 - coverage)
// (the beads are at random places, so they hide one another at the rate of the exponential: the "coverage" is the share of the sheet that they
// cover seen along the normal), W(eps) the power in the cone of the angle eps per unit of the power on the section of a bead, Omega its solid angle.
// The glare of the sphere's own surface (a sphere reflects a light uniformly in all directions, F(cos_d) / (4 pi) of the power on its section) and the binder between
// the beads ("base": a Lambertian reflectance) make up the rest. The beads are not coherent with one another, the Fresnel terms and the metal
// of the mirror give the Mueller matrix of the cone (the path is in one plane through the centre of the bead, and the plane is that of
// the two directions), the glare has that of the dielectric and the binder depolarises.
//
//   "float beadeta" (1.93), "float coverage" (0.65), "float capangle" (the half angle of the mirror seen from the centre of the bead, 90 degrees:
//   the back half), "spectrum eta", "spectrum k" (the mirror: aluminium), "spectrum base" (0.6 the binder)
//
// What these two leave out: the dispersion of the plastic and the glass (the index is that at 550 nm), the cube corners' sidewalls and the
// edges of the beads, the sheeting's colour (a spectrum of the base only), and for the prism the light that leaves after one or two reflections.

using System;
using System.Collections.Generic;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    // A vector of three doubles for the geometry of the corner cube
    public struct RetroVector
    {
        public double x, y, z;

        public RetroVector(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static RetroVector operator +(RetroVector a, RetroVector b) { return new RetroVector(a.x + b.x, a.y + b.y, a.z + b.z); }

        public static RetroVector operator -(RetroVector a, RetroVector b) { return new RetroVector(a.x - b.x, a.y - b.y, a.z - b.z); }

        public static RetroVector operator *(double s, RetroVector a) { return new RetroVector(s * a.x, s * a.y, s * a.z); }

        public double Dot(RetroVector b) { return x * b.x + y * b.y + z * b.z; }

        public RetroVector Normalized()
        {
            double length = Math.Sqrt(Dot(this));
            return new RetroVector(x / length, y / length, z / length);
        }

        public RetroVector Cross(RetroVector b) { return new RetroVector(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x); }

        // The reflection of the direction in the plane with the normal n
        public RetroVector Reflected(RetroVector n) { return this - 2 * Dot(n) * n; }
    }

    // The three faces of a corner cube and the triangle of its opening; the regions of the opening that return the light by each order of the faces
    public sealed class CubeCornerGeometry
    {
        public static readonly int[][] Orders = new int[][]
        {
            new int[] { 0, 1, 2 }, new int[] { 0, 2, 1 }, new int[] { 1, 0, 2 }, new int[] { 1, 2, 0 }, new int[] { 2, 0, 1 }, new int[] { 2, 1, 0 }
        };

        // The height of the opening above the vertex of the corner (the plane z = Height)
        public const double Height = 1;

        // The normals of the faces pointing into the cavity
        public RetroVector[] normals = new RetroVector[3];
        // The opening: the triangle (or the polygon) in the plane z = Height, as (x, y) vertices
        private double[] openingX = new double[8], openingY = new double[8];
        private int openingCount;
        public double openingArea;

        private static RetroVector Rotate(RetroVector v, RetroVector axis, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return c * v + s * axis.Cross(v) + (1 - c) * axis.Dot(v) * axis;
        }

        public CubeCornerGeometry(double tiltDegrees, double tiltAzimuthDegrees, double rotationDegrees, double dihedralE12, double dihedralE13, double dihedralE23)
        {
            // The cube with its axis (1, 1, 1) / sqrt 3 turned to z: the faces make the angle of 54.74 degrees with the axis
            RetroVector cubeAxis = new RetroVector(1, 1, 1).Normalized();
            RetroVector turnAxis = cubeAxis.Cross(new RetroVector(0, 0, 1)).Normalized();
            double turn = Math.Acos(cubeAxis.z);
            RetroVector[] n = new RetroVector[3];
            n[0] = Rotate(new RetroVector(1, 0, 0), turnAxis, turn);
            n[1] = Rotate(new RetroVector(0, 1, 0), turnAxis, turn);
            n[2] = Rotate(new RetroVector(0, 0, 1), turnAxis, turn);
            // The dihedral errors: the normals of the faces move toward each other by the angles (arc minutes to radians)
            double toRadians = Math.PI / (180.0 * 60.0);
            n[0] = (n[0] + (dihedralE12 * toRadians) * n[1] + (dihedralE13 * toRadians) * n[2]).Normalized();
            n[1] = (n[1] + (dihedralE23 * toRadians) * n[2]).Normalized();
            // The tilt of the axis toward the azimuth, then the turn about the normal of the sheet
            double azimuth = tiltAzimuthDegrees * Math.PI / 180;
            RetroVector tiltAxis = new RetroVector(-Math.Sin(azimuth), Math.Cos(azimuth), 0);
            for (int i = 0; i < 3; ++i)
            {
                n[i] = Rotate(n[i], tiltAxis, tiltDegrees * Math.PI / 180);
                n[i] = Rotate(n[i], new RetroVector(0, 0, 1), rotationDegrees * Math.PI / 180);
                normals[i] = n[i];
            }
            // The opening: the square of the plane z = Height cut by the three half planes p . n >= 0
            double[] px = new double[] { -8, 8, 8, -8 }, py = new double[] { -8, -8, 8, 8 };
            int count = 4;
            for (int i = 0; i < 3; ++i)
            {
                Clip(ref px, ref py, ref count, normals[i].x, normals[i].y, normals[i].z * Height);
            }
            openingCount = count;
            for (int i = 0; i < count; ++i)
            {
                openingX[i] = px[i];
                openingY[i] = py[i];
            }
            openingArea = Area(px, py, count);
        }

        private static double Area(double[] px, double[] py, int count)
        {
            double area = 0;
            for (int i = 0; i < count; ++i)
            {
                int j = (i + 1) % count;
                area += px[i] * py[j] - px[j] * py[i];
            }
            return 0.5 * Math.Abs(area);
        }

        // The polygon cut to the half plane a x + b y + c >= 0 (Sutherland and Hodgman)
        private static void Clip(ref double[] px, ref double[] py, ref int count, double a, double b, double c)
        {
            double[] qx = new double[count + 2], qy = new double[count + 2];
            int m = 0;
            for (int i = 0; i < count; ++i)
            {
                int j = (i + 1) % count;
                double di = a * px[i] + b * py[i] + c, dj = a * px[j] + b * py[j] + c;
                if (di >= 0)
                {
                    qx[m] = px[i];
                    qy[m] = py[i];
                    ++m;
                }
                if ((di >= 0) != (dj >= 0))
                {
                    double t = di / (di - dj);
                    qx[m] = px[i] + t * (px[j] - px[i]);
                    qy[m] = py[i] + t * (py[j] - py[i]);
                    ++m;
                }
            }
            px = qx;
            py = qy;
            count = m;
        }

        // The conditions that the ray from p in the direction d meets the faces in the order (a, b, c), as values g (p) >= 0
        private const int ConstraintCount = 6;

        private bool Constraints(int a, int b, int c, RetroVector d, RetroVector d1, RetroVector d2, RetroVector p, double[] g)
        {
            RetroVector na = normals[a], nb = normals[b], nc = normals[c];
            double ta = -p.Dot(na) / d.Dot(na);
            int other = 0;
            foreach (int x in new int[] { b, c })
            {
                double dx = d.Dot(normals[x]);
                g[other++] = dx < 0 ? -p.Dot(normals[x]) / dx - ta : 1;
            }
            RetroVector p1 = p + ta * d;
            g[2] = Height - p1.z;
            double tb = -p1.Dot(nb) / d1.Dot(nb);
            double dc = d1.Dot(nc);
            g[3] = dc < 0 ? -p1.Dot(nc) / dc - tb : 1;
            RetroVector p2 = p1 + tb * d1;
            g[4] = Height - p2.z;
            double tc = -p2.Dot(nc) / d2.Dot(nc);
            RetroVector p3 = p2 + tc * d2;
            g[5] = Height - p3.z;
            return true;
        }

        // The share of the opening that returns the light of the direction d (in the plastic, going down) by the order (a, b, c), and the direction that it
        // leaves with; false when the order is not possible for d
        public bool Region(int[] order, RetroVector d, out double share, out RetroVector exit)
        {
            share = 0;
            exit = default;
            int a = order[0], b = order[1], c = order[2];
            RetroVector d1 = d.Reflected(normals[a]), d2 = d1.Reflected(normals[b]), d3 = d2.Reflected(normals[c]);
            if (!(d.Dot(normals[a]) < 0) || !(d1.Dot(normals[b]) < 0) || !(d2.Dot(normals[c]) < 0) || !(d3.z > 0))
            {
                return false;
            }
            exit = d3;
            double[] g00 = new double[ConstraintCount], g10 = new double[ConstraintCount], g01 = new double[ConstraintCount];
            Constraints(a, b, c, d, d1, d2, new RetroVector(0, 0, Height), g00);
            Constraints(a, b, c, d, d1, d2, new RetroVector(1, 0, Height), g10);
            Constraints(a, b, c, d, d1, d2, new RetroVector(0, 1, Height), g01);
            double[] px = new double[openingCount], py = new double[openingCount];
            for (int i = 0; i < openingCount; ++i)
            {
                px[i] = openingX[i];
                py[i] = openingY[i];
            }
            int count = openingCount;
            for (int j = 0; j < ConstraintCount && count >= 3; ++j)
            {
                Clip(ref px, ref py, ref count, g10[j] - g00[j], g01[j] - g00[j], g00[j]);
            }
            if (count < 3)
            {
                return false;
            }
            share = Area(px, py, count) / openingArea;
            return share > 0;
        }
    }

    // The sheet of cube corners
    public sealed unsafe class RetroPrismBxDF : BxDF
    {
        public RetroPrismBxDF() { }

        public RetroPrismBxDF(CubeCornerGeometry geometry, Float eta, Float sigma, bool metal, SampledSpectrum metalEta, SampledSpectrum metalK)
        {
            this.geometry = geometry;
            this.eta = eta;
            this.sigma = sigma;
            this.metal = metal;
            this.metalEta = metalEta;
            this.metalK = metalK;
        }

        public static string Name() { return "RetroPrismBxDF"; }

        public override string ToString() { return StringPrintf("[ RetroPrismBxDF eta: %f sigma: %f ]", eta, sigma); }

        public override BxDFFlags Flags() { return BxDFFlags.Reflection | BxDFFlags.Glossy | BxDFFlags.Specular; }

        public override void Regularize() { }

        public override bool HasMuellerMatrix() { return true; }

        // The lobes of the light from the direction w: for each of the six orders the weight (the shares of the sheet by the Fresnel terms of the
        // refraction in, the three faces and the refraction out), the centre of the lobe and the direction in the plastic
        private struct Lobes
        {
            public int count;
            public int[] order;
            public SampledSpectrum[] weight;
            public Vector3f[] centre;
        }

        private RetroVector Refracted(Vector3f w)
        {
            double sine2 = (1 - (double)w.z * w.z) / ((double)eta * eta);
            return new RetroVector(-w.x / eta, -w.y / eta, -Math.Sqrt(Math.Max(0, 1 - sine2)));
        }

        // The Fresnel terms of the reflection by a face with the cosine of the angle of incidence (in the plastic): the intensities and the retardances
        private void Face(Float cosine, out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp)
        {
            Fs = new SampledSpectrum(0f);
            Fp = new SampledSpectrum(0f);
            Ds = new SampledSpectrum(0f);
            Dp = new SampledSpectrum(0f);
            if (!metal)
            {
                FrDielectricPolarised(cosine, 1 / eta, out Float fs, out Float fp, out Float ds, out Float dp);
                Fs = new SampledSpectrum(fs);
                Fp = new SampledSpectrum(fp);
                Ds = new SampledSpectrum(ds);
                Dp = new SampledSpectrum(dp);
                return;
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                FrComplexPolarised(cosine, new pstd.complex(metalEta[i] / eta, metalK[i] / eta), out Float fs, out Float fp, out Float ds, out Float dp);
                Fs[i] = fs;
                Fp[i] = fp;
                Ds[i] = ds;
                Dp[i] = dp;
            }
        }

        private Lobes ComputeLobes(Vector3f w)
        {
            Lobes lobes = new Lobes();
            lobes.order = new int[6];
            lobes.weight = new SampledSpectrum[6];
            lobes.centre = new Vector3f[6];
            if (!(w.z > 0))
            {
                return lobes;
            }
            FrDielectricPolarised(w.z, eta, out Float fsIn, out Float fpIn, out Float _, out Float _);
            Float transmitIn = 1 - 0.5f * (fsIn + fpIn);
            RetroVector d = Refracted(w);
            for (int k = 0; k < 6; ++k)
            {
                int[] order = CubeCornerGeometry.Orders[k];
                if (!geometry.Region(order, d, out double share, out RetroVector exit))
                {
                    continue;
                }
                // The leaving: the refraction out of the plastic
                double sine2 = eta * eta * (1 - exit.z * exit.z);
                if (!(sine2 < 1))
                {
                    continue;
                }
                Float cosOut = (Float)Math.Sqrt(1 - sine2);
                Vector3f centre = new Vector3f((Float)(eta * exit.x), (Float)(eta * exit.y), cosOut);
                FrDielectricPolarised(cosOut, eta, out Float fsOut, out Float fpOut, out Float _, out Float _);
                Float transmitOut = 1 - 0.5f * (fsOut + fpOut);
                // The three faces, with the intensities of the two polarisations averaged
                SampledSpectrum faces = new SampledSpectrum(1f);
                RetroVector direction = d;
                for (int f = 0; f < 3; ++f)
                {
                    RetroVector normal = geometry.normals[order[f]];
                    Face((Float)Math.Abs(direction.Dot(normal)), out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp);
                    faces = faces * ((Fs + Fp) * 0.5f);
                    direction = direction.Reflected(normal);
                }
                SampledSpectrum weight = faces * (Float)(share * transmitIn * transmitOut);
                if (!(weight.MaxComponentValue() > 0))
                {
                    continue;
                }
                lobes.order[lobes.count] = k;
                lobes.weight[lobes.count] = weight;
                lobes.centre[lobes.count] = centre;
                ++lobes.count;
            }
            return lobes;
        }

        private Float LobeDensity(Vector3f centre, Vector3f wi)
        {
            Float cosine = Clamp(Dot(centre, wi), -1, 1);
            if (cosine <= 0)
            {
                return 0;
            }
            Float angle2 = 2 * (1 - cosine);
            Float variance = sigma * sigma;
            if (angle2 > 40 * variance)
            {
                return 0;
            }
            return (Float)Math.Exp(-angle2 / (2 * variance)) / (2 * Pi * variance);
        }

        // The scalar value of the lobes and their pdf (without the mirror of the front surface)
        private SampledSpectrum Value(Lobes lobes, Vector3f wi)
        {
            SampledSpectrum value = new SampledSpectrum(0f);
            for (int i = 0; i < lobes.count; ++i)
            {
                value += lobes.weight[i] * LobeDensity(lobes.centre[i], wi);
            }
            return value / wi.z;
        }

        private Float LobePdf(Lobes lobes, Vector3f wi)
        {
            Float total = 0, sum = 0;
            for (int i = 0; i < lobes.count; ++i)
            {
                Float weight = lobes.weight[i].Average();
                total += weight;
                sum += weight * LobeDensity(lobes.centre[i], wi);
            }
            return total > 0 ? sum / total : 0;
        }

        private Float MirrorShare(Vector3f wo)
        {
            FrDielectricPolarised(wo.z, eta, out Float fs, out Float fp, out Float _, out Float _);
            return 0.5f * (fs + fp);
        }

        // Lobe weight total (average over the wavelengths): the chance of the lobes against the mirror of the front surface follows the albedos
        private Float LobeAlbedo(Lobes lobes)
        {
            Float total = 0;
            for (int i = 0; i < lobes.count; ++i)
            {
                total += lobes.weight[i].Average();
            }
            return total;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!(wo.z > 0) || !(wi.z > 0))
            {
                return new SampledSpectrum(0f);
            }
            return Value(ComputeLobes(wo), wi);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0) || !(wi.z > 0))
            {
                return 0;
            }
            Lobes lobes = ComputeLobes(wo);
            Float mirror = MirrorShare(wo), albedo = LobeAlbedo(lobes);
            Float lobeChance = albedo / (albedo + mirror + 1e-9f);
            return lobeChance * LobePdf(lobes, wi);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0))
            {
                return default;
            }
            Lobes lobes = ComputeLobes(wo);
            Float mirror = MirrorShare(wo), albedo = LobeAlbedo(lobes);
            if (!(albedo + mirror > 0))
            {
                return default;
            }
            Float lobeChance = albedo / (albedo + mirror);
            if (uc >= lobeChance)
            {
                // The glare of the front surface
                Vector3f specular = new Vector3f(-wo.x, -wo.y, wo.z);
                return new BSDFSample(new SampledSpectrum(mirror) / wo.z, specular, 1 - lobeChance, BxDFFlags.SpecularReflection);
            }
            // A lobe by its weight, then a direction from the Gaussian about its centre
            Float pick = uc / lobeChance * albedo, running = 0;
            int chosen = lobes.count - 1;
            for (int i = 0; i < lobes.count; ++i)
            {
                running += lobes.weight[i].Average();
                if (pick < running)
                {
                    chosen = i;
                    break;
                }
            }
            Vector3f centre = lobes.centre[chosen];
            Vector3f t1, t2;
            CoordinateSystem(centre, &t1, &t2);
            // Box and Muller from the two numbers
            Float radius = sigma * (Float)Math.Sqrt(-2 * Math.Log(Math.Max(1 - u.x, 1e-9f)));
            Float phi = 2 * Pi * u.y;
            Vector3f wi = Normalize(centre + radius * (Float)Math.Cos(phi) * t1 + radius * (Float)Math.Sin(phi) * t2);
            if (!(wi.z > 0))
            {
                return default;
            }
            Float pdf = lobeChance * LobePdf(lobes, wi);
            SampledSpectrum value = Value(lobes, wi);
            if (!(pdf > 0))
            {
                return default;
            }
            return new BSDFSample(value, wi, pdf, BxDFFlags.GlossyReflection);
        }

        // The Mueller matrix of the path of the light from wi (the source) to wo for the lobes: the refraction in, the three faces in the reverse of the order
        // of the lobe (it was traced from wo), the refraction out; each in its own plane, the frames turned between them by the Attenuation product
        private Attenuation Path(BSDF bsdf, Vector3f wi, int[] order, Vector3f wo, TransportMode mode)
        {
            RetroVector d = Refracted(wi);
            RetroVector[] directions = new RetroVector[5];
            directions[0] = d;
            int[] reverse = new int[] { order[2], order[1], order[0] };
            for (int f = 0; f < 3; ++f)
            {
                directions[f + 1] = directions[f].Reflected(geometry.normals[reverse[f]]);
            }
            // Refraction in
            FrDielectricPolarised(wi.z, eta, out Float fsIn, out Float fpIn, out Float _, out Float _);
            Vector3f inside = new Vector3f((Float)d.x, (Float)d.y, (Float)d.z);
            Attenuation chain = Attenuation.Fresnel(new SampledSpectrum(1f), 1 - fsIn, 1 - fpIn, 0, 0).Scattered(
                bsdf.LocalToRender(inside), bsdf.LocalToRender(wi), bsdf.LocalToRender(new Vector3f(0, 0, -1)), bsdf.LocalToRender(new Vector3f(0, 0, 1)), true);
            for (int f = 0; f < 3; ++f)
            {
                RetroVector dirIn = directions[f], dirOut = directions[f + 1];
                RetroVector n = geometry.normals[reverse[f]];
                Face((Float)Math.Abs(dirIn.Dot(n)), out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp);
                Vector3f vOut = new Vector3f((Float)dirOut.x, (Float)dirOut.y, (Float)dirOut.z), vIn = new Vector3f((Float)dirIn.x, (Float)dirIn.y, (Float)dirIn.z);
                Vector3f normal = new Vector3f((Float)n.x, (Float)n.y, (Float)n.z);
                Attenuation face = Attenuation.Fresnel(new SampledSpectrum(1f), Fs, Fp, Ds, Dp).Scattered(
                    bsdf.LocalToRender(vOut), bsdf.LocalToRender(-vIn), bsdf.LocalToRender(normal), true);
                chain = face * chain;
            }
            // Refraction out
            FrDielectricPolarised(wo.z, eta, out Float fsOut, out Float fpOut, out Float _, out Float _);
            Vector3f last = new Vector3f((Float)directions[3].x, (Float)directions[3].y, (Float)directions[3].z);
            Attenuation leave = Attenuation.Fresnel(new SampledSpectrum(1f), 1 - fsOut, 1 - fpOut, 0, 0).Scattered(
                bsdf.LocalToRender(wo), bsdf.LocalToRender(-last), bsdf.LocalToRender(new Vector3f(0, 0, 1)), bsdf.LocalToRender(new Vector3f(0, 0, -1)), true);
            chain = leave * chain;
            return chain;
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            if (!(wo.z > 0) || !(wi.z > 0))
            {
                return new SampledSpectrum(0f);
            }
            Lobes lobes = ComputeLobes(wo);
            SampledSpectrum value = new SampledSpectrum(0f);
            Attenuation total = default;
            bool any = false;
            for (int i = 0; i < lobes.count; ++i)
            {
                Float density = LobeDensity(lobes.centre[i], wi);
                if (!(density > 0))
                {
                    continue;
                }
                // The weight without the faces and the refractions (the chain has them): the share by the density
                SampledSpectrum share = lobes.weight[i];
                Attenuation chain = Path(bsdf, wi, CubeCornerGeometry.Orders[lobes.order[i]], wo, mode);
                SampledSpectrum chainIntensity = chain.GetIntensity();
                // The share of the sheet of the lobe, to scale the chain: weight / the unpolarised intensity of the chain
                SampledSpectrum scale = new SampledSpectrum(0f);
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    scale[c] = chainIntensity[c] > 0 ? share[c] / chainIntensity[c] : 0;
                }
                SampledSpectrum term = share * density;
                value += term;
                Attenuation scaled = chain * (scale * density);
                if (!any)
                {
                    total = scaled;
                    any = true;
                }
                else
                {
                    total += scaled;
                }
            }
            if (!any)
            {
                return new SampledSpectrum(0f);
            }
            value = value / wi.z;
            // The matrix has a first element of 1: what it holds is divided by the value
            SampledSpectrum divisor = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                divisor[c] = value[c] > 0 ? 1 / value[c] / wi.z : 0;
            }
            total = total * divisor;
            matrix = total;
            polarised = !matrix.HasNaNs();
            return value;
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            pstd.optional<BSDFSample> sample = Sample_f(wo, uc, u, mode, sampleFlags);
            if (!sample)
            {
                return sample;
            }
            BSDFSample s = sample.value();
            if ((s.flags & BxDFFlags.Specular) != 0)
            {
                FrDielectricPolarised(wo.z, eta, out Float fs, out Float fp, out Float ds, out Float dp);
                Float norm = 0.5f * (fs + fp);
                if (norm > 0)
                {
                    matrix = Attenuation.Fresnel(new SampledSpectrum(1 / norm), fs, fp, ds, dp).Scattered(
                        bsdf.LocalToRender(wo), bsdf.LocalToRender(s.wi), bsdf.LocalToRender(new Vector3f(0, 0, 1)), mode == TransportMode.Radiance);
                    polarised = !matrix.HasNaNs();
                }
                return sample;
            }
            SampledSpectrum value = f(bsdf, wo, s.wi, mode, out polarised, out matrix);
            if (!polarised)
            {
                return sample;
            }
            s.f = value;
            return new pstd.optional<BSDFSample>(s);
        }

        private CubeCornerGeometry geometry;
        private Float eta, sigma;
        private bool metal;
        private SampledSpectrum metalEta, metalK;
    }

    // The table of a glass bead with a mirror on its back: from exact traces of 2 D rays through a sphere of unit radius
    public sealed class RetroBeadTable
    {
        public const int RayCount = 60000;
        public const int BinCount = 96;
        public const Float MaxAngle = 1.2f;

        // For each bin of the angle epsilon (bins of equal steps of sqrt (epsilon / MaxAngle)): the power in the polarisations (the Fresnel terms of the two
        // refractions), the cosine at the mirror (weighted mean), the solid angle of the bin
        public Float[] weightS = new Float[BinCount], weightP = new Float[BinCount], mirrorCosine = new Float[BinCount], solidAngle = new Float[BinCount];
        public Float[] cumulative = new Float[BinCount];
        public Float total;

        private static readonly Dictionary<(Float, Float), RetroBeadTable> cache = new Dictionary<(Float, Float), RetroBeadTable>();

        public static RetroBeadTable Get(Float eta, Float capDegrees)
        {
            lock (cache)
            {
                if (!cache.TryGetValue((eta, capDegrees), out RetroBeadTable table))
                {
                    table = new RetroBeadTable(eta, capDegrees);
                    cache[(eta, capDegrees)] = table;
                }
                return table;
            }
        }

        public static Float BinLowerEdge(int bin)
        {
            Float x = (Float)bin / BinCount;
            return MaxAngle * x * x;
        }

        public static int BinOf(Float epsilon)
        {
            if (epsilon >= MaxAngle)
            {
                return BinCount;
            }
            return Math.Min(BinCount - 1, (int)(Math.Sqrt(epsilon / MaxAngle) * BinCount));
        }

        private RetroBeadTable(Float eta, Float capDegrees)
        {
            double n = eta, capCosine = Math.Cos(capDegrees * Math.PI / 180);
            double[] cosineSum = new double[BinCount], sumS = new double[BinCount], sumP = new double[BinCount];
            for (int bin = 0; bin < BinCount; ++bin)
            {
                Float lo = BinLowerEdge(bin), hi = BinLowerEdge(bin + 1);
                solidAngle[bin] = (Float)(4 * Math.PI * Math.Sin(0.5 * ((double)hi + lo)) * Math.Sin(0.5 * ((double)hi - lo)));
            }
            for (int i = 0; i < RayCount; ++i)
            {
                // The squared height uniform: the section of the sphere is a disk
                double rho = Math.Sqrt((i + 0.5) / RayCount);
                RetroVector origin = new RetroVector(rho, 0, -Math.Sqrt(1 - rho * rho));
                RetroVector d0 = new RetroVector(0, 0, 1);
                double cosIn = Math.Sqrt(1 - rho * rho);
                // Refraction in: the normal is the position (outward); the ray comes toward it
                double sinT = rho / n, cosT = Math.Sqrt(1 - sinT * sinT);
                RetroVector n1 = origin;
                RetroVector tangent = (d0 - d0.Dot(n1) * n1).Normalized();
                RetroVector d1 = (-cosT * n1 + sinT * tangent).Normalized();
                double t1 = -2 * d1.Dot(origin);
                RetroVector p2 = origin + t1 * d1;
                if (p2.z < capCosine)
                {
                    continue;
                }
                double mirrorCos = Math.Abs(d1.Dot(p2));
                RetroVector d2 = d1.Reflected(p2);
                double t2 = -2 * d2.Dot(p2);
                RetroVector p3 = p2 + t2 * d2;
                double cosInside = d2.Dot(p3);
                double sinOut = n * Math.Sqrt(Math.Max(0, 1 - cosInside * cosInside));
                if (sinOut >= 1)
                {
                    continue;
                }
                double cosOut = Math.Sqrt(1 - sinOut * sinOut);
                RetroVector tangent3 = (d2 - cosInside * p3).Normalized();
                RetroVector dOut = (cosOut * p3 + sinOut * tangent3).Normalized();
                double epsilon = Math.Acos(Math.Max(-1, Math.Min(1, -dOut.z)));
                int bin = BinOf((Float)epsilon);
                if (bin >= BinCount)
                {
                    continue;
                }
                FrDielectricPolarised((Float)cosIn, (Float)n, out Float fsIn, out Float fpIn, out Float _, out Float _);
                FrDielectricPolarised((Float)cosInside, (Float)(1 / n), out Float fsOut, out Float fpOut, out Float _, out Float _);
                double ts = (1 - fsIn) * (1 - fsOut) / RayCount, tp = (1 - fpIn) * (1 - fpOut) / RayCount;
                sumS[bin] += ts;
                sumP[bin] += tp;
                cosineSum[bin] += mirrorCos * 0.5 * (ts + tp);
            }
            Float running = 0;
            for (int bin = 0; bin < BinCount; ++bin)
            {
                weightS[bin] = (Float)sumS[bin];
                weightP[bin] = (Float)sumP[bin];
                Float power = 0.5f * (weightS[bin] + weightP[bin]);
                mirrorCosine[bin] = power > 0 ? (Float)(cosineSum[bin] / power) : 1;
                running += power;
                cumulative[bin] = running;
            }
            total = running;
        }
    }

    // The sheet of glass beads over a binder
    public sealed unsafe class RetroBeadBxDF : BxDF
    {
        public RetroBeadBxDF() { }

        public RetroBeadBxDF(Float eta, Float coverage, Float capDegrees, SampledSpectrum metalEta, SampledSpectrum metalK, SampledSpectrum baseReflectance)
        {
            this.eta = eta;
            this.tau = -(Float)Math.Log(1 - Math.Min(coverage, 0.999f));
            this.metalEta = metalEta;
            this.metalK = metalK;
            this.baseReflectance = baseReflectance;
            table = RetroBeadTable.Get(eta, capDegrees);
        }

        public static string Name() { return "RetroBeadBxDF"; }

        public override string ToString() { return StringPrintf("[ RetroBeadBxDF eta: %f tau: %f ]", eta, tau); }

        public override BxDFFlags Flags() { return BxDFFlags.Reflection | BxDFFlags.Glossy | BxDFFlags.Diffuse; }

        public override void Regularize() { }

        public override bool HasMuellerMatrix() { return true; }

        private Float Covered(Float cosine) { return 1 - (Float)Math.Exp(-tau / Math.Max(cosine, 0.05f)); }

        // The reflection of the mirror of the bead (a metal in the glass) for the two polarisations
        private void Mirror(Float cosine, out SampledSpectrum Rs, out SampledSpectrum Rp, out SampledSpectrum Ds, out SampledSpectrum Dp)
        {
            Rs = new SampledSpectrum(0f);
            Rp = new SampledSpectrum(0f);
            Ds = new SampledSpectrum(0f);
            Dp = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                FrComplexPolarised(cosine, new pstd.complex(metalEta[i] / eta, metalK[i] / eta), out Float fs, out Float fp, out Float ds, out Float dp);
                Rs[i] = fs;
                Rp[i] = fp;
                Ds[i] = ds;
                Dp[i] = dp;
            }
        }

        // The retro lobe in the bin: the intensity of the bin per solid angle (before the covered share) and the polarised terms
        private SampledSpectrum Lobe(int bin, out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp)
        {
            Mirror(table.mirrorCosine[bin], out SampledSpectrum Rs, out SampledSpectrum Rp, out Ds, out Dp);
            Fs = Rs * (table.weightS[bin] / table.solidAngle[bin]);
            Fp = Rp * (table.weightP[bin] / table.solidAngle[bin]);
            return (Fs + Fp) * 0.5f;
        }

        // The glare of the surface of the beads (the sphere reflects uniformly): the dielectric reflection at the half angle
        private SampledSpectrum Glare(Vector3f wo, Vector3f wi)
        {
            Float cosHalf = Dot(wo, wi);
            Float cosine = (Float)Math.Sqrt(Math.Max(0, 0.5f * (1 + cosHalf)));
            FrDielectricPolarised(cosine, eta, out Float fs, out Float fp, out Float _, out Float _);
            Float share = Covered(0.5f * (wo.z + wi.z)) * 0.5f * (fs + fp) / (4 * Pi);
            return new SampledSpectrum(share / Math.Max(wi.z, 1e-4f));
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!(wo.z > 0) || !(wi.z > 0))
            {
                return new SampledSpectrum(0f);
            }
            Float epsilon = (Float)Math.Acos(Clamp(Dot(wo, wi), -1, 1));
            Float mu = 0.5f * (wo.z + wi.z);
            SampledSpectrum value = baseReflectance * ((1 - Covered(mu)) * InvPi);
            value += Glare(wo, wi);
            int bin = RetroBeadTable.BinOf(epsilon);
            if (bin < RetroBeadTable.BinCount)
            {
                SampledSpectrum lobe = Lobe(bin, out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _);
                value += lobe * (Covered(mu) / (Float)Math.Sqrt(wo.z * wi.z));
            }
            return value;
        }

        private Float Shares(Vector3f wo, out Float retro, out Float glare, out Float diffuse)
        {
            Float covered = Covered(wo.z);
            retro = covered * table.total;
            FrDielectricPolarised(wo.z, eta, out Float fs, out Float fp, out Float _, out Float _);
            glare = covered * 0.5f * (fs + fp);
            diffuse = (1 - covered) * baseReflectance.Average();
            return retro + glare + diffuse + 1e-9f;
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0) || !(wi.z > 0))
            {
                return 0;
            }
            Float sum = Shares(wo, out Float retro, out Float glare, out Float diffuse);
            Float pdf = diffuse / sum * CosineHemispherePDF(wi.z) + glare / sum * CosineHemispherePDF(wi.z);
            Float epsilon = (Float)Math.Acos(Clamp(Dot(wo, wi), -1, 1));
            int bin = RetroBeadTable.BinOf(epsilon);
            if (bin < RetroBeadTable.BinCount && table.total > 0)
            {
                Float power = 0.5f * (table.weightS[bin] + table.weightP[bin]);
                pdf += retro / sum * (power / table.total) / table.solidAngle[bin];
            }
            return pdf;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0))
            {
                return default;
            }
            Float sum = Shares(wo, out Float retro, out Float glare, out Float diffuse);
            Float pick = uc * sum;
            Vector3f wi;
            BxDFFlags flags;
            if (pick < retro && table.total > 0)
            {
                // A bin by its power, then a direction in it: epsilon uniform in the cosine, azimuth uniform
                Float target = pick / retro * table.total;
                int bin = 0;
                while (bin < RetroBeadTable.BinCount - 1 && table.cumulative[bin] < target)
                {
                    ++bin;
                }
                Float lo = (Float)Math.Cos(RetroBeadTable.BinLowerEdge(bin)), hi = (Float)Math.Cos(RetroBeadTable.BinLowerEdge(bin + 1));
                Float cosEpsilon = lo + u.x * (hi - lo);
                Float sinEpsilon = (Float)Math.Sqrt(Math.Max(0, 1 - cosEpsilon * cosEpsilon));
                Float phi = 2 * Pi * u.y;
                Vector3f t1, t2;
                CoordinateSystem(wo, &t1, &t2);
                wi = Normalize(cosEpsilon * wo + sinEpsilon * ((Float)Math.Cos(phi) * t1 + (Float)Math.Sin(phi) * t2));
                flags = BxDFFlags.GlossyReflection;
            }
            else
            {
                wi = SampleCosineHemisphere(u);
                flags = BxDFFlags.DiffuseReflection;
            }
            if (!(wi.z > 0))
            {
                return default;
            }
            Float pdf = PDF(wo, wi, mode, sampleFlags);
            SampledSpectrum value = f(wo, wi, mode);
            if (!(pdf > 0) || !(value.MaxComponentValue() > 0))
            {
                return default;
            }
            return new BSDFSample(value, wi, pdf, flags);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            SampledSpectrum value = f(wo, wi, mode);
            if (!(wo.z > 0) || !(wi.z > 0) || !(value.MaxComponentValue() > 0))
            {
                return value;
            }
            Float epsilon = (Float)Math.Acos(Clamp(Dot(wo, wi), -1, 1));
            int bin = RetroBeadTable.BinOf(epsilon);
            if (bin >= RetroBeadTable.BinCount || epsilon < 1e-3f)
            {
                return value;
            }
            // The retro lobe carries the polarisation; the glare and the binder are added as unpolarised light
            Float mu = 0.5f * (wo.z + wi.z);
            SampledSpectrum lobe = Lobe(bin, out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp)
                                   * (Covered(mu) / (Float)Math.Sqrt(wo.z * wi.z));
            Float scale = Covered(mu) / (Float)Math.Sqrt(wo.z * wi.z);
            Attenuation retroMatrix = Attenuation.Fresnel(new SampledSpectrum(scale), Fs, Fp, Ds, Dp).Scattered(
                bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(Normalize(wo + wi)), mode == TransportMode.Radiance);
            SampledSpectrum rest = value - lobe;
            Attenuation restMatrix = Attenuation.Fresnel(rest, new SampledSpectrum(1f), new SampledSpectrum(1f), new SampledSpectrum(0f), new SampledSpectrum(0f)).Scattered(
                bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(Normalize(wo + wi)), mode == TransportMode.Radiance);
            Attenuation total = retroMatrix;
            total += restMatrix;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                if (!(value[c] > 0))
                {
                    return value;
                }
            }
            total = total * (new SampledSpectrum(1f) / value);
            if (total.HasNaNs())
            {
                return value;
            }
            matrix = total;
            polarised = true;
            return value;
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            pstd.optional<BSDFSample> sample = Sample_f(wo, uc, u, mode, sampleFlags);
            if (!sample)
            {
                return sample;
            }
            f(bsdf, wo, sample.value().wi, mode, out polarised, out matrix);
            return sample;
        }

        private Float eta, tau;
        private SampledSpectrum metalEta, metalK, baseReflectance;
        private RetroBeadTable table;
    }

    public sealed unsafe class RetroPrismMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            Float sigma = (Float)Math.Sqrt(diffraction * diffraction + divergence * divergence);
            RetroPrismBxDF bxdf = new RetroPrismBxDF(geometry, eta, sigma, metal, metal ? metalEta.Sample(lambda) : default, metal ? metalK.Sample(lambda) : default);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "RetroPrismMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ RetroPrismMaterial ]"; }

        public static RetroPrismMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            RetroPrismMaterial m = new RetroPrismMaterial();
            m.eta = parameters.GetOneFloat("eta", 1.59f);
            Float tilt = parameters.GetOneFloat("tilt", 0), azimuth = parameters.GetOneFloat("tiltazimuth", 0), rotation = parameters.GetOneFloat("rotation", 0);
            List<Float> dihedral = parameters.GetFloatArray("dihedral");
            Float e12 = 5, e13 = 5, e23 = 5;
            if (dihedral != null && dihedral.Count == 3)
            {
                e12 = dihedral[0];
                e13 = dihedral[1];
                e23 = dihedral[2];
            }
            m.geometry = new CubeCornerGeometry(tilt, azimuth, rotation, e12, e13, e23);
            Float aperture = parameters.GetOneFloat("aperture", 0.15f);
            m.diffraction = 0.45f * 0.55e-3f / aperture;
            m.divergence = parameters.GetOneFloat("divergence", 0.15f) * Pi / 180;
            string coating = parameters.GetOneString("coating", "none");
            m.metal = coating == "aluminium";
            m.metalEta = GetNamedSpectrum("metal-Al-eta");
            m.metalK = GetNamedSpectrum("metal-Al-k");
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private CubeCornerGeometry geometry;
        private Float eta = 1.59f, diffraction, divergence;
        private bool metal;
        private Spectrum metalEta, metalK;
        private FloatTexture displacement;
        private Image normalMap;
    }

    public sealed unsafe class RetroBeadMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            RetroBeadBxDF bxdf = new RetroBeadBxDF(beadEta, coverage, capAngle, metalEta.Sample(lambda), metalK.Sample(lambda), baseReflectance.Sample(lambda));
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "RetroBeadMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ RetroBeadMaterial ]"; }

        public static RetroBeadMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            RetroBeadMaterial m = new RetroBeadMaterial();
            m.beadEta = parameters.GetOneFloat("beadeta", 1.93f);
            m.coverage = parameters.GetOneFloat("coverage", 0.65f);
            m.capAngle = parameters.GetOneFloat("capangle", 90f);
            m.metalEta = parameters.GetOneSpectrum("eta", GetNamedSpectrum("metal-Al-eta"), SpectrumType.Unbounded, alloc);
            m.metalK = parameters.GetOneSpectrum("k", GetNamedSpectrum("metal-Al-k"), SpectrumType.Unbounded, alloc);
            Spectrum baseReflectance = parameters.GetOneSpectrum("base", null, SpectrumType.Albedo, alloc);
            m.baseReflectance = baseReflectance != null ? baseReflectance : new ConstantSpectrum(0.6f);
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private Float beadEta = 1.93f, coverage = 0.65f, capAngle = 90;
        private Spectrum metalEta, metalK, baseReflectance;
        private FloatTexture displacement;
        private Image normalMap;
    }
}

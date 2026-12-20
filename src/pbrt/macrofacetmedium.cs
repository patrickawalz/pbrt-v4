// (not in pbrt-v4) macrofacetmedium.cs: the media of Macrofacet (Huang, Cui, Wang, Yan 2026; see macrofacet.cs).
//
// A medium of a Gaussian process surface is an exponential medium whose extinction at a point is the density of the surface there,
// rho = k phi(h) / Phi(h) for the signed distance h to the surface and its standard deviation s, times the projected area of the
// normals of the surface for the direction that the light travels along. Three of them, as the code of the paper has them:
//
//   "string type" "spheremacrofacet"   a sphere (the origin of the medium, "float radius" 1)
//   "string type" "knobmacrofacet"     the signed distance function of a knob (a sphere with a cutout, an eye, an etch and a base)
//   "string type" "macrofacetvdb"      a NanoVDB file with the grids "density" (rho), "alpha" (the alpha of the normals) and
//                                      "sdf" (the signed distance, whose gradient is the normal)
//
//   "float sigma"       (sphere, knob) the standard deviation of the height of the surface (1/3): the distance is clamped at -3 sigma;
//                       the VDB file has it in its grids (plytool macrofacetvdb --sigma): its band is 3 sigma wide
//   "float k"           (sphere) a factor of the density (1)
//   "float alpha"       the roughness of the normals (1); "float alphaz" the depth of the Gaussian process of "gp" (1e-4); (macrofacetvdb:
//                       the alpha of the grid, and the "gp" of a component has that alpha for its depth too, as in the code of the paper)
//   "string ndf"        "ggx" (sphere, knob), "beckmann", "gp" (macrofacetvdb): the distribution of the normals
//   a blend of up to four of them: "ndf1", "ndf2", "ndf3" with "alpha1".. and "alphaz1".. (those of "alpha" and "alphaz" when not given;
//                       macrofacetvdb: "alphascale1".. multiply the alpha of the grid, 1 when not given) and "weight", "weight1"..
//                       (1; normalised). The facets are of each distribution in the shares of the weights
//   "spectrum albedo"   the albedo of the facets (1): the Schlick Fresnel of the phase function goes from it to 1
//   "spectrum flakek"   polarisation only: the facets are mirrors of a conductor of the index 1 + i k (none given: perfect mirrors);
//                       the Mueller matrix of a scattering is that of the reflection, divided by its reflectance: the energy is the
//                       Schlick Fresnel of the phase function, whatever k is
//   "float radius"      (sphere) 1
//   "string filename"   (macrofacetvdb) the NanoVDB file
//
// What differs from the code of the paper:
//   - the geometry is in the space of the medium, the directions are in render space (the code applies the inverse transform to the
//     direction, which is no longer of length 1 for a scaled medium), so a scaled or sheared medium has the normals it should;
//   - the majorant is a bound of the extinction found from the distribution (the largest projected area over all the directions, by
//     its values), where the code takes the projected area along the normal: a Gaussian process with a large alphaz, and the
//     isotropic GGX and Beckmann with a large alpha, have a larger area along other directions. The sphere's maximum density is
//     that of the clamped distance, where the code takes the density at the centre (a smaller one for a radius below 3 sigma);
//   - the phase function is made once for each lookup and not freed by hand, and it is made for the wavelengths of the lookup;
//   - an alpha of 0 is taken as 1e-4.
// The extinction is one-sided (macrofacet.cs, MacrofacetOrientation): the integrators say which way the photon travels.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // The bound of the projected area of a distribution of normals over all directions
    public static class MacrofacetBound
    {
        // The largest sigma(w) over the directions, with a margin for what the grid between its samples can miss
        public static Float LargestProjectedArea(NormalDistribution distribution)
        {
            Float largest = 0;
            int nTheta = 361, nPhi = 181;
            for (int i = 0; i < nTheta; ++i)
            {
                Float theta = pbrt.Pi * i / (nTheta - 1);
                Float sine = std.sin(theta), cosine = std.cos(theta);
                for (int j = 0; j < nPhi; ++j)
                {
                    // (the distributions are symmetric in x and y)
                    Float phi = 0.5f * pbrt.Pi * j / (nPhi - 1);
                    Vector3f w = new Vector3f(sine * std.cos(phi), sine * std.sin(phi), cosine);
                    largest = std.max(largest, distribution.ProjectedArea(w));
                }
            }
            return largest * 1.01f + 1e-3f;
        }
    }

    // MacrofacetMedium Definition: the part of the three media that is the same
    public abstract unsafe class MacrofacetMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        protected MacrofacetMedium(Transform renderFromMedium, Spectrum albedo, Allocator alloc)
        {
            this.renderFromMedium = renderFromMedium;
            albedoSpectrum = new DenselySampledSpectrum(albedo, alloc);
        }

        // "spectrum flakek" (polarisation only): the extinction coefficient of the conductor that the facets are mirrors of (none
        // given: perfect mirrors). Set by the factory.
        public void SetFlakeK(Spectrum flakeK, Allocator alloc)
        {
            flakeKSpectrum = flakeK != null ? new DenselySampledSpectrum(flakeK, alloc) : null;
        }

        // The surface at a point of the space of the medium: the density, the normal (of length 1) and the distribution of the normals
        protected abstract void Surface(Point3f pMedium, out Float density, out Vector3f normal, out NormalDistribution distribution);

        public override bool IsEmissive() { return false; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            throw new InvalidOperationException(Undirected);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            throw new InvalidOperationException(Undirected);
        }

        // sigma_t = rho sigma(w), sigma_s = sigma_t, the phase function of the reflection by the facets. The direction that the
        // projected area is taken for is that of the photon (MacrofacetOrientation).
        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            Float density;
            Vector3f normalInMedium;
            NormalDistribution distribution;
            Surface(renderFromMedium.ApplyInverse(p), out density, out normalInMedium, out distribution);
            Vector3f normal = pbrt.Normalize((Vector3f)renderFromMedium.Apply((Normal3f)normalInMedium));
            Frame frame = Frame.FromZ(normal);
            Float length2 = pbrt.LengthSquared(w);
            Vector3f direction = length2 > 0 ? w / std.sqrt(length2) : new Vector3f(0, 0, 1);
            Float area = length2 > 0 ? distribution.ProjectedArea(frame.ToLocal(MacrofacetOrientation.PhotonDirection(direction))) : 0;
            MediumProperties properties = new MediumProperties();
            properties.sigma_s = new SampledSpectrum(density * area);
            properties.sigma_a = new SampledSpectrum(0f);
            properties.Le = new SampledSpectrum(0f);
            properties.phase = new SpecularPhaseFunction(albedoSpectrum.Sample(lambda), distribution, frame, MacrofacetOrientation.PhotonAlongRay,
                                                         flakeKSpectrum != null ? flakeKSpectrum.Sample(lambda) : new SampledSpectrum(SpecularPhaseFunction.PerfectMirrorK));
            return properties;
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override SampledSpectrum ControlExtinction(SampledWavelengths lambda)
        {
            // (no control: the extinction depends on the direction)
            return new SampledSpectrum(0f);
        }

        // The density rho = k phi(h) / Phi(h) of the distance h to the surface, with h clamped at -3 sigma
        protected static Float GaussianDensity(Float distance, Float sigma, Float k)
        {
            if (distance <= -3 * sigma)
            {
                distance = -3 * sigma;
            }
            Float pdf = pbrt.Gaussian(distance, 0, sigma);
            Float cdf = 0.5f * (1 + (Float)pbrt.Erf(distance / (sigma * std.sqrt(2f))));
            return k * pdf / cdf;
        }

        protected static NormalDistributionType ParseDistribution(string name, string defaultName, FileLoc loc)
        {
            if (name.Length == 0)
            {
                name = defaultName;
            }
            if (name == "ggx")
            {
                return NormalDistributionType.GGX;
            }
            if (name == "beckmann")
            {
                return NormalDistributionType.Beckmann;
            }
            if (name == "gp")
            {
                return NormalDistributionType.GP;
            }
            pbrt.ErrorExit(loc, "\"" + name + "\": \"ndf\" is \"ggx\", \"beckmann\" or \"gp\".");
            return NormalDistributionType.GGX;
        }

        // The distribution of the normals of the sphere and the knob: "ndf" with "alpha" and "alphaz" and the blend "ndf1".."ndf3" with
        // their own "alpha1".., "alphaz1".. and "weight".."weight3" (the first component's alpha and alphaz when not given)
        protected static NormalDistribution ParseNormalDistribution(ParameterDictionary parameters, FileLoc loc)
        {
            NormalDistribution[] components = new NormalDistribution[4];
            Float[] weights = new Float[4];
            int count = 0;
            Float firstAlpha = 1, firstAlphaZ = 1e-4f;
            for (int i = 0; i < 4; ++i)
            {
                string suffix = i == 0 ? "" : i.ToString();
                string name = parameters.GetOneString("ndf" + suffix, i == 0 ? "ggx" : "");
                if (name.Length == 0)
                {
                    continue;
                }
                Float alpha = parameters.GetOneFloat("alpha" + suffix, i == 0 ? 1f : firstAlpha);
                Float alphaZ = parameters.GetOneFloat("alphaz" + suffix, i == 0 ? 1e-4f : firstAlphaZ);
                if (i == 0)
                {
                    firstAlpha = alpha;
                    firstAlphaZ = alphaZ;
                }
                weights[count] = parameters.GetOneFloat("weight" + suffix, 1f);
                if (!(weights[count] > 0))
                {
                    pbrt.ErrorExit(loc, "\"weight" + suffix + "\" must be positive.");
                }
                components[count] = NormalDistribution.Create(ParseDistribution(name, "ggx", loc), alpha, alpha, alphaZ);
                ++count;
            }
            if (count == 1)
            {
                return components[0];
            }
            Array.Resize(ref components, count);
            Array.Resize(ref weights, count);
            return new BlendedNormalDistribution(components, weights);
        }

        protected static Spectrum ParseAlbedo(ParameterDictionary parameters, SpectrumType type, Allocator alloc)
        {
            Spectrum albedo = parameters.GetOneSpectrum("albedo", null, type, alloc);
            if (albedo == null)
            {
                albedo = new ConstantSpectrum(1f);
            }
            return albedo;
        }

        private const string Undirected =
            "A macrofacet medium was asked for its properties at a point without the direction of travel (Medium.SamplePoint(p, w, lambda, time) " +
            "has it): the technique that asked does not carry macrofacet media yet.";

        protected Transform renderFromMedium;
        protected DenselySampledSpectrum albedoSpectrum;
        private DenselySampledSpectrum flakeKSpectrum;
    }

    // A signed distance function with the density of a Gaussian process surface about it: the sphere and the knob
    public abstract unsafe class MacrofacetDistanceMedium : MacrofacetMedium
    {
        protected MacrofacetDistanceMedium(Transform renderFromMedium, Spectrum albedo, Float k, Float sigma, NormalDistribution distribution, Allocator alloc)
            : base(renderFromMedium, albedo, alloc)
        {
            this.k = k;
            this.sigma = sigma;
            this.distribution = distribution;
            // (the density grows toward the inside of the surface, to its value at -3 sigma, which it keeps)
            largestDensity = GaussianDensity(-3 * sigma, sigma, k);
            majorant = largestDensity * MacrofacetBound.LargestProjectedArea(distribution);
        }

        protected abstract Float Distance(Point3f p);

        protected abstract Vector3f NormalAt(Point3f p);

        protected override void Surface(Point3f pMedium, out Float density, out Vector3f normal, out NormalDistribution distribution)
        {
            density = GaussianDensity(Distance(pMedium), sigma, k);
            normal = NormalAt(pMedium);
            distribution = this.distribution;
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(new HomogeneousMajorantIterator(0, tMax, new SampledSpectrum(majorant)));
        }

        protected Float k, sigma, largestDensity, majorant;
        protected NormalDistribution distribution;
    }

    // SphereMacrofacetMedium Definition: "spheremacrofacet"
    public sealed unsafe class SphereMacrofacetMedium : MacrofacetDistanceMedium
    {
        public SphereMacrofacetMedium(Transform renderFromMedium, Spectrum albedo, Float k, Float sigma, Float radius, NormalDistribution distribution, Allocator alloc)
            : base(renderFromMedium, albedo, k, sigma, distribution, alloc)
        {
            this.radius = radius;
        }

        public static SphereMacrofacetMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Spectrum albedo = ParseAlbedo(parameters, SpectrumType.Albedo, alloc);
            Float k = parameters.GetOneFloat("k", 1f);
            Float sigma = parameters.GetOneFloat("sigma", 1f / 3f);
            Float radius = parameters.GetOneFloat("radius", 1f);
            if (!(sigma > 0) || !(radius > 0))
            {
                pbrt.ErrorExit(loc, "\"spheremacrofacet\": \"sigma\" and \"radius\" must be positive.");
            }
            return new SphereMacrofacetMedium(renderFromMedium, albedo, k, sigma, radius, ParseNormalDistribution(parameters, loc), alloc);
        }

        protected override Float Distance(Point3f p)
        {
            return pbrt.Length((Vector3f)p) - radius;
        }

        protected override Vector3f NormalAt(Point3f p)
        {
            Float length = pbrt.Length((Vector3f)p);
            return length > 0 ? (Vector3f)p / length : new Vector3f(0, 0, 1);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ Sphere macrofacet medium radius: %f sigma: %f ]", radius, sigma);
        }

        private Float radius;
    }

    // SdfMacrofacetMedium Definition: "sdfmacrofacet": the surface of any signed distance field of the scene language ("string sdf", see
    // sdfshape.cs) as a Gaussian process surface about it. Outside of the box of the field, the field is the distance that it says.
    public sealed unsafe class SdfMacrofacetMedium : MacrofacetDistanceMedium
    {
        public SdfMacrofacetMedium(Transform renderFromMedium, Spectrum albedo, Float k, Float sigma, SdfNode field, NormalDistribution distribution, Allocator alloc)
            : base(renderFromMedium, albedo, k, sigma, distribution, alloc)
        {
            this.field = field;
        }

        public static SdfMacrofacetMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Spectrum albedo = ParseAlbedo(parameters, SpectrumType.Albedo, alloc);
            Float k = parameters.GetOneFloat("k", 1f);
            Float sigma = parameters.GetOneFloat("sigma", 1f / 3f);
            if (!(sigma > 0))
            {
                pbrt.ErrorExit(loc, "\"sdfmacrofacet\": \"sigma\" must be positive.");
            }
            SdfNode field = SdfExpression.Parse(parameters, loc, "sdfmacrofacet", out SdfVector lower, out SdfVector upper);
            field = SdfCompiledNode.Compile(field);
            return new SdfMacrofacetMedium(renderFromMedium, albedo, k, sigma, field, ParseNormalDistribution(parameters, loc), alloc);
        }

        protected override Float Distance(Point3f p)
        {
            return (Float)field.Evaluate(new SdfVector(p.x, p.y, p.z));
        }

        protected override Vector3f NormalAt(Point3f p)
        {
            SdfVector g = field.AnalyticGradient(new SdfVector(p.x, p.y, p.z), 1e-4);
            double length = g.Length();
            return length > 0 ? new Vector3f((Float)(g.x / length), (Float)(g.y / length), (Float)(g.z / length)) : new Vector3f(0, 0, 1);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SDF macrofacet medium sigma: %f ]", sigma);
        }

        private SdfNode field;
    }

    // KnobMacrofacetMedium Definition: "knobmacrofacet"
    public sealed unsafe class KnobMacrofacetMedium : MacrofacetDistanceMedium
    {
        public KnobMacrofacetMedium(Transform renderFromMedium, Spectrum albedo, Float sigma, NormalDistribution distribution, Allocator alloc)
            : base(renderFromMedium, albedo, 1, sigma, distribution, alloc)
        {
        }

        public static KnobMacrofacetMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Spectrum albedo = ParseAlbedo(parameters, SpectrumType.Albedo, alloc);
            Float sigma = parameters.GetOneFloat("sigma", 1f / 3f);
            if (!(sigma > 0))
            {
                pbrt.ErrorExit(loc, "\"knobmacrofacet\": \"sigma\" must be positive.");
            }
            return new KnobMacrofacetMedium(renderFromMedium, albedo, sigma, ParseNormalDistribution(parameters, loc), alloc);
        }

        // The signed distance functions of the knob (sdSphere, sdTorus, sdCone, sdCappedCylinder, sdTriPrism, opSmoothUnion and
        // ssub, sdBase, sdKnob and knob of the code of the paper)
        private static Float SphereDistance(Vector3f v, Float r)
        {
            return pbrt.Length(v) - r;
        }

        private static Float TorusDistance(Vector3f p, Float majorRadius, Float minorRadius)
        {
            Float qx = std.sqrt(p.x * p.x + p.z * p.z) - majorRadius;
            Float qy = p.y;
            return std.sqrt(qx * qx + qy * qy) - minorRadius;
        }

        // c is the sine and the cosine of the angle
        private static Float ConeDistance(Vector3f p, Float sine, Float cosine)
        {
            Float q = std.sqrt(p.x * p.x + p.y * p.y);
            return sine * q + cosine * p.z;
        }

        private static Float CappedCylinderDistance(Vector3f p, Float h, Float r)
        {
            Float dx = std.abs(std.sqrt(p.x * p.x + p.z * p.z)) - h;
            Float dy = std.abs(p.y) - r;
            Float outsideX = std.max(dx, 0f), outsideY = std.max(dy, 0f);
            return std.min(std.max(dx, dy), 0f) + std.sqrt(outsideX * outsideX + outsideY * outsideY);
        }

        private static Float TriPrismDistance(Vector3f p, Float hx, Float hy)
        {
            Float qx = std.abs(p.x), qz = std.abs(p.z);
            return std.max(qz - hy, std.max(qx * 0.866025f + p.y * 0.5f, -p.y) - hx * 0.5f);
        }

        private static Float SmoothUnion(Float d1, Float d2, Float k)
        {
            Float h = Math.Clamp(0.5f + 0.5f * (d2 - d1) / k, 0f, 1f);
            return (1 - h) * d2 + h * d1 - k * h * (1 - h);
        }

        private static Float SmoothSubtraction(Float d1, Float d2, Float k)
        {
            Float h = Math.Clamp(0.5f - 0.5f * (d2 + d1) / k, 0f, 1f);
            return (1 - h) * d2 + h * -d1 + k * h * (1 - h);
        }

        private static readonly Transform rotateMinus90 = pbrt.RotateX(-90f);
        private static readonly Transform rotatePlus90 = pbrt.RotateX(90f);
        private static readonly Transform rotateMinus45 = pbrt.RotateX(-45f);

        private static Float BaseDistance(Vector3f p)
        {
            // Intersect two cones
            Float baseDistance = SmoothUnion(
                ConeDistance(rotateMinus90.Apply(p + new Vector3f(0, 0.9f, 0)), pbrt.Pi / 3, pbrt.Pi / 3),
                ConeDistance(rotatePlus90.Apply(p - new Vector3f(0, 0.9f, 0)), pbrt.Pi / 3, pbrt.Pi / 3), 0.02f);
            // Bound the base radius
            baseDistance = std.max(baseDistance, CappedCylinderDistance(p, 1.1f, 0.25f)) * 0.7f;
            // Dig out the centre
            baseDistance = std.max(-CappedCylinderDistance(p, 0.6f, 0.3f), baseDistance);
            // Cut a slice of the pie
            baseDistance = std.max(-TriPrismDistance(rotatePlus90.Apply(p + new Vector3f(0, 0, -1)), 1.2f, 0.3f), baseDistance);
            return baseDistance;
        }

        private static Float KnobDistance(Vector3f p)
        {
            Float sphere = SphereDistance(p, 1.0f);
            Float cutout = SphereDistance(p - new Vector3f(0.0f, 0.5f, 0.5f), 0.7f);
            Float cutoutEtch = TorusDistance(rotateMinus45.Apply(p - new Vector3f(0.0f, 0.2f, 0.2f)), 1.0f, 0.05f);
            Float innerSphere = SphereDistance(p - new Vector3f(0.0f, 0.0f, 0.0f), 0.75f);

            // Cutout sphere
            Float d = SmoothSubtraction(cutout, sphere, 0.1f);
            // Add the eye, etch the sphere
            d = std.min(d, innerSphere);
            d = std.max(-cutoutEtch, d);
            // Add the base
            d = std.min(SmoothSubtraction(sphere, BaseDistance(p - new Vector3f(0f, -0.775f, 0f)), 0.1f), d);
            return d;
        }

        private static Float Knob(Vector3f p)
        {
            const Float scale = 0.8f;
            p *= 1 / scale;
            return KnobDistance(p) * scale;
        }

        protected override Float Distance(Point3f p)
        {
            return Knob(new Vector3f(p.x, p.y, p.z));
        }

        // The gradient of the distance, by forward differences
        protected override Vector3f NormalAt(Point3f p)
        {
            const Float eps = 0.001f;
            Vector3f v = new Vector3f(p.x, p.y, p.z);
            Float center = Knob(v);
            Vector3f gradient = new Vector3f(Knob(v + new Vector3f(eps, 0, 0)) - center, Knob(v + new Vector3f(0, eps, 0)) - center,
                                             Knob(v + new Vector3f(0, 0, eps)) - center);
            Float length = pbrt.Length(gradient);
            return length > 0 ? gradient / length : new Vector3f(0, 0, 1);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ Knob macrofacet medium sigma: %f ]", sigma);
        }
    }

    // MacrofacetVDBMedium Definition: "macrofacetvdb". The density, the alpha and the signed distance are grids of a NanoVDB file
    // (sampled trilinearly); the normal is the gradient of the distance.
    public sealed unsafe class MacrofacetVDBMedium : MacrofacetMedium
    {
        public MacrofacetVDBMedium(Transform renderFromMedium, Spectrum albedo, NormalDistributionType[] types, Float[] weights, Float[] alphaScales, nanovdb.GridHandle<NanoVDBBuffer> density,
                                   nanovdb.GridHandle<NanoVDBBuffer> alpha, nanovdb.GridHandle<NanoVDBBuffer> sdf, Allocator alloc, int majorantResolution)
            : base(renderFromMedium, albedo, alloc)
        {
            this.types = types;
            this.weights = weights;
            this.alphaScales = alphaScales;
            densityGrid = density;
            alphaGrid = alpha;
            sdfGrid = sdf;
            densityFloatGrid = densityGrid.grid<float>();
            alphaFloatGrid = alphaGrid.grid<float>();
            sdfFloatGrid = sdfGrid.grid<float>();
            nanovdb.BBox<double> bbox = densityFloatGrid.worldBBox();
            bounds = new Bounds3f(new Point3f((Float)bbox.min()[0], (Float)bbox.min()[1], (Float)bbox.min()[2]),
                                  new Point3f((Float)bbox.max()[0], (Float)bbox.max()[1], (Float)bbox.max()[2]));
            majorantGrid = new MajorantGrid(bounds, new Point3i(majorantResolution, majorantResolution, majorantResolution), alloc);

            // The map from index to world space, for the gradient of the distance
            nanovdb.Vec3<double> origin = sdfFloatGrid.worldToIndexF(new nanovdb.Vec3<double>(0, 0, 0));
            for (int axis = 0; axis < 3; ++axis)
            {
                nanovdb.Vec3<double> unit = new nanovdb.Vec3<double>(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0);
                nanovdb.Vec3<double> index = sdfFloatGrid.worldToIndexF(unit);
                for (int i = 0; i < 3; ++i)
                {
                    indexPerWorld[i, axis] = index[i] - origin[i];
                }
            }

            // The largest density of the grid over each cell of the grid of majorants (as NanoVDBMedium does)
            int gridSize = majorantGrid.res.x * majorantGrid.res.y * majorantGrid.res.z;
            nanovdb.NanoGrid<float> dgrid = densityFloatGrid;
            MajorantGrid mg = majorantGrid;
            Bounds3f bnds = bounds;
            pbrt.ParallelFor(0, gridSize, (long index) =>
            {
                int x = (int)(index % mg.res.x);
                int y = (int)((index / mg.res.x) % mg.res.y);
                int z = (int)(index / (mg.res.x * mg.res.y));
                Bounds3f wb = new Bounds3f(bnds.Lerp(new Point3f((Float)x / mg.res.x, (Float)y / mg.res.y, (Float)z / mg.res.z)),
                                           bnds.Lerp(new Point3f((Float)(x + 1) / mg.res.x, (Float)(y + 1) / mg.res.y, (Float)(z + 1) / mg.res.z)));
                nanovdb.Vec3<double> i0 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(wb.pMin.x, wb.pMin.y, wb.pMin.z));
                nanovdb.Vec3<double> i1 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(wb.pMax.x, wb.pMax.y, wb.pMax.z));
                nanovdb.CoordBBox ibbox = dgrid.indexBBox();
                Float delta = 1f;
                int nx0 = std.max((int)(Math.Min(i0[0], i1[0]) - delta), ibbox.min()[0]);
                int nx1 = std.min((int)(Math.Max(i0[0], i1[0]) + delta), ibbox.max()[0]);
                int ny0 = std.max((int)(Math.Min(i0[1], i1[1]) - delta), ibbox.min()[1]);
                int ny1 = std.min((int)(Math.Max(i0[1], i1[1]) + delta), ibbox.max()[1]);
                int nz0 = std.max((int)(Math.Min(i0[2], i1[2]) - delta), ibbox.min()[2]);
                int nz1 = std.min((int)(Math.Max(i0[2], i1[2]) + delta), ibbox.max()[2]);
                float maxValue = 0;
                nanovdb.ReadAccessor<float> accessor = dgrid.getAccessor();
                for (int nz = nz0; nz <= nz1; ++nz)
                    for (int ny = ny0; ny <= ny1; ++ny)
                        for (int nx = nx0; nx <= nx1; ++nx)
                            maxValue = std.max(maxValue, accessor.getValue(new nanovdb.Coord(nx, ny, nz)));
                mg.Set(x, y, z, maxValue);
            });

            // The bound of the projected area over the directions and over the alphas of the grid (the alpha is the same in the three
            // directions: 'ndf(ndfType, alpha, alpha, alpha)'): the largest of those of the alphas from the smallest to the largest of
            // the grid
            float alphaMin, alphaMax;
            alphaFloatGrid.tree().extrema(out alphaMin, out alphaMax);
            projectedAreaBound = 0;
            int steps = 24;
            for (int i = 0; i <= steps; ++i)
            {
                Float roughness = std.max(1e-4f, alphaMin + (alphaMax - alphaMin) * i / steps);
                projectedAreaBound = std.max(projectedAreaBound, MacrofacetBound.LargestProjectedArea(Distribution(roughness)));
            }
        }

        public static MacrofacetVDBMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            string filename = pbrt.ResolveFilename(parameters.GetOneString("filename", ""));
            if (filename.Length == 0)
            {
                pbrt.ErrorExit(loc, "Must supply \"filename\" to \"macrofacetvdb\" medium.");
            }
            nanovdb.GridHandle<NanoVDBBuffer> density = ReadGrid(filename, "density", loc, alloc);
            nanovdb.GridHandle<NanoVDBBuffer> alpha = ReadGrid(filename, "alpha", loc, alloc);
            nanovdb.GridHandle<NanoVDBBuffer> sdf = ReadGrid(filename, "sdf", loc, alloc);
            Spectrum albedo = ParseAlbedo(parameters, SpectrumType.Unbounded, alloc);
            // (the components of the blend: the alpha of a component is the alpha of the grid times its "alphascale")
            List<NormalDistributionType> types = new List<NormalDistributionType>();
            List<Float> weights = new List<Float>();
            List<Float> alphaScales = new List<Float>();
            for (int i = 0; i < 4; ++i)
            {
                string suffix = i == 0 ? "" : i.ToString();
                string name = parameters.GetOneString("ndf" + suffix, i == 0 ? "gp" : "");
                if (name.Length == 0)
                {
                    continue;
                }
                types.Add(ParseDistribution(name, "gp", loc));
                weights.Add(parameters.GetOneFloat("weight" + suffix, 1f));
                alphaScales.Add(parameters.GetOneFloat("alphascale" + suffix, 1f));
                if (!(weights[weights.Count - 1] > 0) || !(alphaScales[alphaScales.Count - 1] > 0))
                {
                    pbrt.ErrorExit(loc, "\"weight" + suffix + "\" and \"alphascale" + suffix + "\" must be positive.");
                }
            }
            int majorantResolution = parameters.GetOneInt("majorantres", 64);
            if (majorantResolution < 1 || majorantResolution > 512)
            {
                pbrt.ErrorExit(loc, "\"majorantres\" must be 1 to 512.");
            }
            return new MacrofacetVDBMedium(renderFromMedium, albedo, types.ToArray(), weights.ToArray(), alphaScales.ToArray(), density, alpha, sdf, alloc, majorantResolution);
        }

        private static nanovdb.GridHandle<NanoVDBBuffer> ReadGrid(string filename, string gridName, FileLoc loc, Allocator alloc)
        {
            NanoVDBBuffer buffer = new NanoVDBBuffer(alloc);
            nanovdb.GridHandle<NanoVDBBuffer> grid = new nanovdb.GridHandle<NanoVDBBuffer>();
            try
            {
                grid = nanovdb.io.IO.readGrid<NanoVDBBuffer>(filename, gridName, 0 /* not verbose */, buffer);
            }
            catch (Exception e) when (!(e is FatalException))
            {
                pbrt.ErrorExit(pbrt.StringPrintf("nanovdb: %s: %s", filename, e.Message));
            }
            if (!grid)
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: didn't find \"%s\" grid.", filename, gridName));
            }
            if (grid.grid<float>().IsNull)
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: \"%s\" isn't a float grid.", filename, gridName));
            }
            return grid;
        }

        // The trilinear value and gradient (in index space) of a grid: NanoVDB's order 1 sampler, and the derivative of what it
        // interpolates
        private static float Trilinear(nanovdb.NanoGrid<float> grid, nanovdb.Vec3<float> index, float[] gradient)
        {
            float fx = index[0], fy = index[1], fz = index[2];
            int i = (int)MathF.Floor(fx), j = (int)MathF.Floor(fy), k = (int)MathF.Floor(fz);
            float u = fx - i, v = fy - j, w = fz - k;
            nanovdb.ReadAccessor<float> accessor = grid.getAccessor();
            float v000 = accessor.getValue(new nanovdb.Coord(i, j, k)), v100 = accessor.getValue(new nanovdb.Coord(i + 1, j, k));
            float v010 = accessor.getValue(new nanovdb.Coord(i, j + 1, k)), v110 = accessor.getValue(new nanovdb.Coord(i + 1, j + 1, k));
            float v001 = accessor.getValue(new nanovdb.Coord(i, j, k + 1)), v101 = accessor.getValue(new nanovdb.Coord(i + 1, j, k + 1));
            float v011 = accessor.getValue(new nanovdb.Coord(i, j + 1, k + 1)), v111 = accessor.getValue(new nanovdb.Coord(i + 1, j + 1, k + 1));
            if (gradient != null)
            {
                gradient[0] = ((v100 - v000) * (1 - v) + (v110 - v010) * v) * (1 - w) + ((v101 - v001) * (1 - v) + (v111 - v011) * v) * w;
                gradient[1] = ((v010 - v000) * (1 - u) + (v110 - v100) * u) * (1 - w) + ((v011 - v001) * (1 - u) + (v111 - v101) * u) * w;
                gradient[2] = ((v001 - v000) * (1 - u) + (v101 - v100) * u) * (1 - v) + ((v011 - v010) * (1 - u) + (v111 - v110) * u) * v;
            }
            return (((v000 * (1 - u) + v100 * u) * (1 - v) + (v010 * (1 - u) + v110 * u) * v) * (1 - w) +
                    ((v001 * (1 - u) + v101 * u) * (1 - v) + (v011 * (1 - u) + v111 * u) * v) * w);
        }

        protected override void Surface(Point3f pMedium, out Float density, out Vector3f normal, out NormalDistribution distribution)
        {
            nanovdb.Vec3<float> index = densityFloatGrid.worldToIndexF(new nanovdb.Vec3<float>((float)pMedium.x, (float)pMedium.y, (float)pMedium.z));
            density = Trilinear(densityFloatGrid, index, null);
            Float alpha = std.max(1e-4f, Trilinear(alphaFloatGrid, index, null));
            distribution = Distribution(alpha);
            normal = new Vector3f(0, 0, 1);
            if (density > 0)
            {
                float[] gradient = new float[3];
                Trilinear(sdfFloatGrid, index, gradient);
                // (the gradient with respect to the world: the derivative with respect to the index, through the map)
                double gx = 0, gy = 0, gz = 0;
                for (int i = 0; i < 3; ++i)
                {
                    gx += indexPerWorld[i, 0] * gradient[i];
                    gy += indexPerWorld[i, 1] * gradient[i];
                    gz += indexPerWorld[i, 2] * gradient[i];
                }
                double length = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                if (length > 0)
                {
                    normal = new Vector3f((Float)(gx / length), (Float)(gy / length), (Float)(gz / length));
                }
            }
            else
            {
                density = 0;
            }
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            // Transform the ray to the space of the medium and compute the overlap with the bounds
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
            {
                return new DDAMajorantIterator();
            }
            return buf.Alloc(new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, new SampledSpectrum(projectedAreaBound)));
        }

        public override string ToString()
        {
            return "[ MacrofacetVDBMedium ]";
        }

        // The distribution of the normals where the alpha of the grid is alpha: the (alpha, alpha, alpha) of each component, scaled
        private NormalDistribution Distribution(Float alpha)
        {
            if (types.Length == 1)
            {
                Float scaled = std.max(1e-4f, alpha * alphaScales[0]);
                return NormalDistribution.Create(types[0], scaled, scaled, scaled);
            }
            NormalDistribution[] components = new NormalDistribution[types.Length];
            for (int i = 0; i < types.Length; ++i)
            {
                Float scaled = std.max(1e-4f, alpha * alphaScales[i]);
                components[i] = NormalDistribution.Create(types[i], scaled, scaled, scaled);
            }
            return new BlendedNormalDistribution(components, weights);
        }

        private NormalDistributionType[] types;
        private Float[] weights, alphaScales;
        private Bounds3f bounds;
        private MajorantGrid majorantGrid;
        private Float projectedAreaBound;
        private double[,] indexPerWorld = new double[3, 3];
        private nanovdb.GridHandle<NanoVDBBuffer> densityGrid, alphaGrid, sdfGrid;
        private nanovdb.NanoGrid<float> densityFloatGrid, alphaFloatGrid, sdfFloatGrid;
    }
}

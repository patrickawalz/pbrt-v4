// (not in pbrt-v4) scaledmedium.cs
//
// The volume that a material creates for the point where a path enters it (Fong et al., "Production Volume Rendering",
// listing 1, Material::CreateVolume(ShadingContext)): the medium that the material names, with the coefficients scaled by the
// value of the material's "volumescale" texture at the point of entry.

using System;

namespace pbrt
{

    // ScaledMajorantIterator Definition
    public sealed unsafe class ScaledMajorantIterator : RayMajorantIterator
    {
        // ScaledMajorantIterator Public Methods
        public ScaledMajorantIterator(RayMajorantIterator inner, Float scale)
        {
            this.inner = inner;
            this.scale = scale;
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            pstd.optional<RayMajorantSegment> seg = inner.Next();
            if (!seg)
                return default;
            RayMajorantSegment scaled = seg.value();
            scaled.sigma_maj = scaled.sigma_maj * scale;
            if (scaled.control != null)
            {
                // (the control component of the segment, for decomposition tracking: that of the medium at the scale)
                SegmentControl unscaled = scaled.control;
                Float factor = scale;
                SegmentControl control = new SegmentControl();
                control.sigma_a = unscaled.sigma_a * factor;
                control.sigma_s = unscaled.sigma_s * factor;
                control.phase = unscaled.phase;
                control.flatA = unscaled.flatA * factor;
                control.flatS = unscaled.flatS * factor;
                control.flatPhase = unscaled.flatPhase;
                control.residual = (Point3f p, Vector3f w, SampledWavelengths lambda, Float time, bool flat) =>
                {
                    MediumProperties left = unscaled.residual(p, w, lambda, time, flat);
                    left.sigma_a = left.sigma_a * factor;
                    left.sigma_s = left.sigma_s * factor;
                    return left;
                };
                scaled.control = control;
            }
            return scaled;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ScaledMajorantIterator scale: %f ]", scale);
        }

        // ScaledMajorantIterator Private Members
        private RayMajorantIterator inner;
        private Float scale;
    }

    // ScaledMedium Definition
    public sealed unsafe class ScaledMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        // ScaledMedium Public Methods
        public ScaledMedium(Medium medium, Float scale)
        {
            this.medium = medium;
            this.scale = scale;
            volumeIntegrator = medium.volumeIntegrator;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ScaledMedium scale: %f medium: %s ]", scale, medium);
        }

        public override bool IsEmissive() { return medium.IsEmissive(); }

        public Medium Inner() { return medium; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            MediumProperties mp = medium.SamplePoint(p, lambda);
            mp.sigma_a = mp.sigma_a * scale;
            mp.sigma_s = mp.sigma_s * scale;
            return mp;
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, new Vector3f(0, 0, 0), false, lambda, time);
        }

        // (not in pbrt-v4) With the direction of travel, for the media inside whose extinction depends on it
        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, w, true, lambda, time);
        }

        // directed: w is the direction of travel, and the media inside are asked with it
        private MediumProperties SampleAt(Point3f p, Vector3f w, bool directed, SampledWavelengths lambda, Float time)
        {
            MediumProperties mp = (directed ? medium.SamplePoint(p, w, lambda, time) : medium.SamplePoint(p, lambda, time));
            mp.sigma_a = mp.sigma_a * scale;
            mp.sigma_s = mp.sigma_s * scale;
            return mp;
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(new ScaledMajorantIterator(medium.SampleRay(ray, tMax, lambda, buf), scale));
        }

        // (the coefficients of the medium for the density 1, for decomposition tracking: those of the medium inside at the scale)
        public override bool ControlProperties(SampledWavelengths lambda, out MediumProperties unit)
        {
            if (!medium.ControlProperties(lambda, out unit))
            {
                return false;
            }
            unit.sigma_a = unit.sigma_a * scale;
            unit.sigma_s = unit.sigma_s * scale;
            return true;
        }

        public override SampledSpectrum ControlExtinction(SampledWavelengths lambda)
        {
            return medium.ControlExtinction(lambda) * scale;
        }

        // ScaledMedium Private Members
        private Medium medium;
        private Float scale;
    }

}  // namespace pbrt

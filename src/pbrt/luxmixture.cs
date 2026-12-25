// MixtureBxDF: the two materials of a mix as one BxDF that is evaluated as the mixture of the two (Kutz et al. 2017 style
// stochastic lobe selection with the density of the whole mixture, as in the quotient form of the GPC 2026 talk "Exploit
// Numerical Precision"): a lobe is chosen with the weight of its material, and the sample is given the value and the
// density of the sum of both. The mean is the one of the choice of one material per point, with less variance.

using System;

namespace pbrt
{
    // MixtureBxDF Definition
    public sealed unsafe class MixtureBxDF : BxDF
    {
        // MixtureBxDF Public Methods
        public MixtureBxDF() { }

        public MixtureBxDF(BxDF first, BxDF second, Float weightSecond)
        {
            this.first = first;
            this.second = second;
            this.weightSecond = weightSecond;
            weightFirst = 1 - weightSecond;
        }

        // Whether a BxDF can be one lobe of a mixture: a BxDF with a density of its own, no delta lobe, no Mueller matrix
        public static bool CanMix(BxDF bxdf)
        {
            if (bxdf == null || bxdf.HasMuellerMatrix() || pbrt.IsSpecular(bxdf.Flags()))
            {
                return false;
            }
            return bxdf is DiffuseBxDF || bxdf is EonDiffuseBxDF || bxdf is DiffuseTransmissionBxDF || bxdf is ConductorBxDF;
        }

        public override BxDFFlags Flags()
        {
            return first.Flags() | second.Flags();
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return first.f(wo, wi, mode) * weightFirst + second.f(wo, wi, mode) * weightSecond;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            BxDF chosen;
            Float remapped;
            if (uc < weightFirst)
            {
                chosen = first;
                remapped = uc / weightFirst;
            }
            else
            {
                chosen = second;
                remapped = Math.Min((uc - weightFirst) / weightSecond, 0.99999994f);
            }
            pstd.optional<BSDFSample> sample = chosen.Sample_f(wo, remapped, u, mode, sampleFlags);
            if (!sample.has_value() || !(bool)sample.value().f || sample.value().pdf == 0 || sample.value().wi.z == 0)
            {
                return default;
            }
            Vector3f wi = sample.value().wi;
            Float pdf = weightFirst * first.PDF(wo, wi, mode, sampleFlags) + weightSecond * second.PDF(wo, wi, mode, sampleFlags);
            if (pdf <= 0)
            {
                return default;
            }
            return new BSDFSample(f(wo, wi, mode), wi, pdf, sample.value().flags, sample.value().eta, false);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return weightFirst * first.PDF(wo, wi, mode, sampleFlags) + weightSecond * second.PDF(wo, wi, mode, sampleFlags);
        }

        public override SampledSpectrum DiffusePart(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum f)
        {
            SampledSpectrum fFirst = first.f(wo, wi, mode);
            SampledSpectrum fSecond = second.f(wo, wi, mode);
            return first.DiffusePart(wo, wi, mode, fFirst) * weightFirst + second.DiffusePart(wo, wi, mode, fSecond) * weightSecond;
        }

        public override void Regularize()
        {
            first.Regularize();
            second.Regularize();
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ MixtureBxDF first: %s second: %s weightSecond: %f ]", first, second, weightSecond);
        }

        // MixtureBxDF Private Members
        private BxDF first;
        private BxDF second;
        private Float weightFirst;
        private Float weightSecond;
    }
}

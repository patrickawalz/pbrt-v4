// (not in pbrt-v4) volumepathsupport_ensemble.cs
//
// The light of a hit of the ensemble of a sparse convolution GPIS (scensemble.cs; the shape "scgpis" with a renewal "memory"): the three strategies of Shi,
// Xu and Jarosz (EGSR 2026), combined at the vertex by the balance heuristic.
//
//   UNI      the scattering function of the vertex, which the path continues with (it finds a light by chance)
//   emitter  next event estimation by the light's own sampling
//   CPNEE    the conditional product sampling of the cone of the light (ScEnsembleHit.CpneeSample)
//
// The path always continues with UNI. The next event estimation draws the emitter strategy with the share s_e and CPNEE with the share s_c (the shares of the
// strategy "nee" of the shape: "all" is one half each, where the light has a cone), so the density of the direction of a light, as the estimator
// draws it, is the mixture
//
//        p_l(wi) = pmf(light) (s_e p_emitter(wi) + s_c p_cpnee(wi)),
//
// and the light that the path finds through UNI weighs p_uni / (p_uni + p_l) against it, as the light of next event estimation weighs p_l / (p_uni + p_l):
// balance weights of the one-sample model of the paper, whose two parts add up to 1 for every direction, so the sum is unbiased in the model of the ensemble.

using System;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    public abstract unsafe partial class VolumePathSupport
    {
        // The shares of the emitter strategy and of CPNEE for a light, and its cone (CPNEE needs the cone of an area light that the point is outside of)
        private static void EnsembleShares(ScEnsembleBxDF ensemble, Light light, out Float emitter, out Float cpnee, out SdfVector axis, out double cosHalf)
        {
            ScEnsembleHit hit = ensemble.Hit;
            bool cone = false;
            axis = default;
            cosHalf = 1;
            if (hit.model.nee == ScNeeStrategy.All || hit.model.nee == ScNeeStrategy.Cpnee)
            {
                cone = light.Type() == LightType.Area && ScEnsembleLights.Cone(light, hit.position, out axis, out cosHalf);
            }
            switch (hit.model.nee)
            {
                case ScNeeStrategy.Uni:
                    emitter = 0;
                    cpnee = 0;
                    break;
                case ScNeeStrategy.Emitter:
                    emitter = 1;
                    cpnee = 0;
                    break;
                case ScNeeStrategy.Cpnee:
                    emitter = cone ? 0 : 1;
                    cpnee = cone ? 1 : 0;
                    break;
                default:
                    emitter = cone ? 0.5f : 1;
                    cpnee = cone ? 0.5f : 0;
                    break;
            }
        }

        // The density (per solid angle, with the choice of the light) that next event estimation has of the direction wi to a light from the ensemble vertex
        protected Float EnsembleLightPdf(ScEnsembleBxDF ensemble, LightSampleContext context, Light light, Vector3f wi)
        {
            Float emitter, cpnee;
            SdfVector axis;
            double cosHalf;
            EnsembleShares(ensemble, light, out emitter, out cpnee, out axis, out cosHalf);
            Float pdf = 0;
            if (emitter > 0)
            {
                pdf += emitter * light.PDF_Li(context, wi, true);
            }
            if (cpnee > 0)
            {
                ScEnsembleHit hit = ensemble.Hit;
                pdf += cpnee * (Float)hit.CpneePdf(-hit.direction, new SdfVector(wi.x, wi.y, wi.z), axis, cosHalf);
            }
            return pointLightSampler.PMF(context, light) * pdf;
        }

        // The weight of a light that the path found through UNI, against the next event estimation of the ensemble (the balance heuristic)
        protected Float EnsembleHitWeight(Float p_b, Float p_l)
        {
            switch (version)
            {
                case PathVersion.Direct:
                case PathVersion.SpecularOnly:
                    return 1;
                case PathVersion.Light:
                    return 0;
                default:
                    return p_b + p_l > 0 ? p_b / (p_b + p_l) : 1;
            }
        }

        // The light of next event estimation at a vertex of the ensemble, for the light that the light sampler chose
        protected SampledSpectrum SampleLdEnsemble(Services rs, VolumeContext ctx, SurfaceInteraction isect, BSDF bsdf, ScEnsembleBxDF ensemble, LightSampleContext lightContext,
                                                   SampledLight sampledLight, Point2f uLight, Sampler sampler, bool lightsOnly)
        {
            Light light = sampledLight.light;
            Float emitter, cpnee;
            SdfVector axis;
            double cosHalf;
            EnsembleShares(ensemble, light, out emitter, out cpnee, out axis, out cosHalf);
            if (!(emitter + cpnee > 0))
            {
                return new SampledSpectrum(0f);
            }
            ScEnsembleHit hit = ensemble.Hit;
            Vector3f wo = isect.wo;
            SdfVector woS = new SdfVector(wo.x, wo.y, wo.z);
            Float uTechnique = sampler.Get1D();
            Vector3f wi;
            SampledSpectrum Le;
            Interaction pLight;
            Float pEmitter = 0, pCpnee = 0;
            if (cpnee > 0 && uTechnique * (emitter + cpnee) < cpnee)
            {
                SdfVector wiS;
                double density;
                if (!hit.CpneeSample(woS, axis, cosHalf, uLight.x, uLight.y, out wiS, out density))
                {
                    return new SampledSpectrum(0f);
                }
                wi = new Vector3f((Float)wiS.x, (Float)wiS.y, (Float)wiS.z);
                DiffuseAreaLight area = light as DiffuseAreaLight;
                SurfaceInteraction onLight;
                SampledSpectrum radiance;
                if (area == null || !area.Emission(new Ray(lightContext.p(), wi, isect.time), ctx.lambda, out onLight, out radiance) || !(bool)radiance)
                {
                    return new SampledSpectrum(0f);
                }
                Le = radiance;
                pLight = onLight;
                pCpnee = (Float)density;
                pEmitter = emitter > 0 ? light.PDF_Li(lightContext, wi, !lightsOnly) : 0;
            }
            else
            {
                pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, !lightsOnly);
                if (!ls || ls.value().pdf == 0 || !(bool)ls.value().L)
                {
                    return new SampledSpectrum(0f);
                }
                wi = ls.value().wi;
                Le = ls.value().L;
                pLight = ls.value().pLight;
                pEmitter = ls.value().pdf;
                pCpnee = cpnee > 0 ? (Float)hit.CpneePdf(woS, new SdfVector(wi.x, wi.y, wi.z), axis, cosHalf) : 0;
            }
            ctx.lastLightDirection = wi;
            SampledSpectrum f = bsdf.f(wo, wi) * AbsDot(wi, isect.shading.n);
            Float scatterPdf = bsdf.PDF(wo, wi);
            if (!f)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum beamR;
            SampledSpectrum T = ShadowTransmittance(rs, ctx, isect, pLight, rs.stack, out beamR);
            if (!T)
            {
                return new SampledSpectrum(0f);
            }
            Float p_l = sampledLight.p * (emitter * pEmitter + cpnee * pCpnee);
            if (!(p_l > 0))
            {
                return new SampledSpectrum(0f);
            }
            Float w = lightsOnly || version == PathVersion.Light || IsDeltaLight(light.Type()) ? 1 : p_l / (p_l + scatterPdf);
            SampledSpectrum r = ctx.r * beamR;
            if (!r)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum lit = DirectWeight(null, light, sampler, ctx.lambda) * w * f * Le * T / p_l / r.Average();
            rs.NoteLayer(light.layer, lit);
            if (ctx.polar != null && (bool)lit)
            {
                PLight arriving = PolarisedEmission.AtPoint(light, pLight, -wi, ctx.lambda, lit);
                ctx.polar.Add(lit, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, isect, wo, wi, TransportMode.Radiance) * arriving);
            }
            return lit;
        }
    }
}

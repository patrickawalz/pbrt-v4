// (not in pbrt-v4) volumepathsupport_nnee.cs
//
// Next-next event estimation (Chen, Guo, Yuan, Zhou, Feng and Guo 2026, "A fast rendering method for optically thick participating media
// based on next-next event estimation"), "bool nnee": the light that a point p of a medium takes through one more point p' of the medium
// that the light reaches straight. The path alone finds p' by the phase function at p and the transmittance, which seldom puts p' where a
// small or near light lights the medium most. Here (section 3.1) p' is also drawn from a proxy: a direction of a Henyey-Greenstein lobe
// (g = 0.8) about the direction of the light from p, and a distance in proportion to the transmittance, kept inside the medium (up to the
// first surface). The light of p' is that of one light, the one that p chose for the aim, sampled from p'.
//
// The points that the proxy drew earlier on the path are kept and used again at the later points of the path (section 3.2): a kept point
// lights the point p through the segment from p to it, whose scattering and transmittance are found anew; its own light is the one that
// was found when it was drawn. Its density about p is its density about the point that drew it, over the same volume (equation 2). Only
// the kept points within "float nneeradius" mean free paths of p are used (the effective distance of the paper).
//
// All the ways of finding p' for the light at p are combined by their densities: the proxy at p, the proxies at the earlier points of the
// path (for a point within the radius), and the path itself, whose light at its next point keeps its share (NneeForwardShare). The weights
// are taken with the distance of the proxies over the whole line, not the one kept inside the medium (section 3.2.2: no ray is traced for a
// weight); the estimate is divided by the density that the point was drawn with. A weight is the same function of the path wherever it is
// asked, so the sum is the light of the path alone in the mean, whatever the proxies are.
//
// The choice of the next point of the path among the kept points by resampling (section 3.3) is not in this file.

using System;
using System.Collections.Generic;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    // A point that the proxy of next-next event estimation drew from a point of the path, with the light that it found
    public sealed class NextNextEventRecord
    {
        // The point of the path that drew it, the extinction that its densities take there, and the light that it aimed at
        public Point3f centre;
        public LightSampleContext centreContext;
        public double sigma;
        // The point: whether it has light, where it is, the medium there, the direction of the light and the light over the density of the
        // point of the light (with the transmittance to it), and the density that the light and the point were drawn with (over the volume)
        public bool lit;
        public Light light;
        public Point3f point;
        public Float time;
        public Medium medium;
        public PhaseFunction phase;
        public SampledSpectrum sigmaS;
        public Vector3f toLight;
        public SampledSpectrum direct;
        public SampledSpectrum beamR;
        public Interaction lightPoint;
        public double density;
    }

    public abstract unsafe partial class VolumePathSupport
    {
        // ("bool nnee") Next-next event estimation at the points of the volumes
        protected bool nextNextEvent;
        // ("float nneeradius") The kept points are used again within this many mean free paths
        protected Float nneeRadius = 5;
        // (the asymmetry of the lobe of the proxy)
        const Float NneeProxyAsymmetry = 0.8f;

        // The direction from a point to where it aims for a light: the middle of the light as the point samples it
        bool NneeAim(Light light, LightSampleContext context, SampledWavelengths lambda, out Vector3f axis)
        {
            axis = default;
            pstd.optional<LightLiSample> middle = light.SampleLi(context, new Point2f(0.5f, 0.5f), lambda, true);
            if (!middle || LengthSquared(middle.value().wi) == 0)
            {
                return false;
            }
            axis = Normalize(middle.value().wi);
            return true;
        }

        // The density that the weights take for the proxy of a point of the path (`centre`, with its extinction `sigma`) to choose the light
        // and draw the point `x`: over the volume, with the distance over the whole line
        double NneeProxyDensity(Point3f centre, LightSampleContext centreContext, double sigma, Light light, Point3f x, SampledWavelengths lambda)
        {
            if (!(sigma > 0))
            {
                return 0;
            }
            Vector3f direction = x - centre;
            double far = Length(direction);
            if (!(far > 0))
            {
                return 0;
            }
            direction /= (Float)far;
            double pLight = pointLightSampler.PMF(centreContext, light);
            if (!(pLight > 0) || !NneeAim(light, centreContext, lambda, out Vector3f axis))
            {
                return 0;
            }
            double lobe = HenyeyGreenstein(Dot(-axis, direction), NneeProxyAsymmetry);
            return pLight * lobe * sigma * Math.Exp(-sigma * far) / (far * far);
        }

        // The density that the weights take for the path itself to scatter from p to the point `x` and choose the light there
        double NneeForwardDensity(MediumInteraction p, PhaseFunction phaseP, double sigma, Light light, Point3f x)
        {
            if (!(sigma > 0))
            {
                return 0;
            }
            Vector3f direction = x - p.p();
            double far = Length(direction);
            if (!(far > 0))
            {
                return 0;
            }
            direction /= (Float)far;
            LightSampleContext there = new LightSampleContext(new Point3fi(x), default, default, p.time);
            return phaseP.PDF(p.wo, direction) * sigma * Math.Exp(-sigma * far) / (far * far) * pointLightSampler.PMF(there, light);
        }

        // The sum of the densities of every way of finding the point `x` with the light, for the light at p: the path, the proxy at p, and
        // the proxies of the first `count` kept points' centres where `x` is within the radius of p
        double NneeAllDensities(VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, double sigma, List<NextNextEventRecord> records, int count, Light light, Point3f x,
                                out double forward, out double own)
        {
            LightSampleContext context = new LightSampleContext(p);
            forward = NneeForwardDensity(p, phaseP, sigma, light, x);
            own = NneeProxyDensity(p.p(), context, sigma, light, x, ctx.lambda);
            double sum = forward + own;
            if (sigma > 0 && Distance(x, p.p()) < nneeRadius / sigma)
            {
                for (int k = 0; k < count; ++k)
                {
                    NextNextEventRecord record = records[k];
                    sum += NneeProxyDensity(record.centre, record.centreContext, record.sigma, light, x, ctx.lambda);
                }
            }
            return sum;
        }

        // The light that the point p of a medium takes through the points of the proxies: the one that it draws now (kept in `records`) and
        // the kept ones near it. What SampleLd returns for a light, with the weights.
        protected SampledSpectrum SampleLdNextNextEvent(Services rs, VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, List<NextNextEventRecord> records)
        {
            SampledSpectrum total = new SampledSpectrum(0f);
            Medium medium = MediumTracking.Current(rs.stack);
            if (medium == null)
            {
                return total;
            }
            double sigma = SubdivisionSigma(medium, p, ctx.lambda);
            if (!(sigma > 0))
            {
                return total;
            }
            SurfaceInteraction savedBlocker = ctx.blocker;
            int earlier = records.Count;
            LightSampleContext context = new LightSampleContext(p);
            // The kept points near p
            double radius = nneeRadius / sigma;
            for (int k = 0; k < earlier; ++k)
            {
                NextNextEventRecord record = records[k];
                if (!record.lit)
                {
                    continue;
                }
                Vector3f direction = record.point - p.p();
                Float far = Length(direction);
                if (!(far > 0) || !(far < radius))
                {
                    continue;
                }
                direction /= far;
                double all = NneeAllDensities(ctx, p, phaseP, sigma, records, earlier, record.light, record.point, out double forward, out double own);
                double mine = NneeProxyDensity(record.centre, record.centreContext, record.sigma, record.light, record.point, ctx.lambda);
                if (!(mine > 0) || !(all > 0))
                {
                    continue;
                }
                MediumInteraction target = new MediumInteraction(record.point, -direction, p.time, record.medium, record.phase);
                SampledSpectrum beam;
                SampledSpectrum through = ShadowTransmittance(rs, ctx, p, target, rs.stack, out beam);
                if (!through)
                {
                    continue;
                }
                SampledSpectrum r = ctx.r * beam * record.beamR;
                if (!r)
                {
                    continue;
                }
                SampledSpectrum lit = phaseP.pSpectral(p.wo, direction) * through * record.sigmaS * record.phase.pSpectral(-direction, record.toLight) * record.direct *
                                      (Float)(mine / all / ((double)far * far * record.density)) / r.Average();
                if (!(bool)lit)
                {
                    continue;
                }
                ManifoldStats.Count("nnee-reused");
                NneeAdd(rs, ctx, p, phaseP, record, direction, lit);
                total += lit;
            }
            // The point of the proxy at p
            NextNextEventRecord made = new NextNextEventRecord();
            made.centre = p.p();
            made.centreContext = context;
            made.sigma = sigma;
            made.time = p.time;
            records.Add(made);
            Float uLight = rs.GenerateRandomNumber();
            Point2f uDirection = new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber());
            double uDistance = rs.GenerateRandomNumber();
            Point2f uLightPoint = new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber());
            pstd.optional<SampledLight> sampledLight = pointLightSampler.Sample(context, uLight);
            if (!sampledLight || sampledLight.value().light is VolumeEmissionLight || !NneeAim(sampledLight.value().light, context, ctx.lambda, out Vector3f axis))
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            Light light = sampledLight.value().light;
            Float pDirection;
            Vector3f toPoint = SampleHenyeyGreenstein(-axis, NneeProxyAsymmetry, uDirection, &pDirection);
            if (!(pDirection > 0))
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            double reach = SubdivisionReach(tracer, p.SpawnRay(toPoint));
            double inside = double.IsInfinity(reach) ? 1 : 1 - Math.Exp(-sigma * reach);
            if (!(inside > 0))
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            double t = -Math.Log(1 - uDistance * inside) / sigma;
            if (!(t > 0) || t > reach)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            made.light = light;
            made.point = p.p() + toPoint * (Float)t;
            made.density = sampledLight.value().p * pDirection * (sigma * Math.Exp(-sigma * t) / inside) / (t * t);
            MediumInteraction first = new MediumInteraction(made.point, -toPoint, p.time, medium, phaseP);
            SampledSpectrum beamFirst;
            BoundaryStack stackThere;
            SampledSpectrum reaches = ShadowTransmittance(rs, ctx, p, first, rs.stack, out beamFirst, out stackThere);
            Medium mediumThere = MediumTracking.Current(stackThere);
            if (!reaches || mediumThere == null)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            MediumProperties there = mediumThere.SamplePoint(made.point, -toPoint, ctx.lambda, p.time);
            if (!(bool)there.sigma_s || there.phase == null)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            made.medium = mediumThere;
            made.phase = there.phase;
            made.sigmaS = there.sigma_s;
            // The light of the point: the light that p chose, sampled from the point
            MediumInteraction at = new MediumInteraction(made.point, -toPoint, p.time, mediumThere, there.phase);
            LightSampleContext thereContext = new LightSampleContext(at);
            pstd.optional<LightLiSample> ls = light.SampleLi(thereContext, uLightPoint, ctx.lambda, true);
            if (!ls || ls.value().pdf == 0 || !(bool)ls.value().L)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            SampledSpectrum beamLight;
            SampledSpectrum toTheLight = ShadowTransmittance(rs, ctx, at, ls.value().pLight, stackThere, out beamLight);
            if (!toTheLight)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            made.toLight = ls.value().wi;
            made.direct = ls.value().L * toTheLight / ls.value().pdf;
            made.beamR = beamLight;
            made.lightPoint = ls.value().pLight;
            made.lit = true;
            double allNew = NneeAllDensities(ctx, p, phaseP, sigma, records, earlier, light, made.point, out double forwardNew, out double ownNew);
            SampledSpectrum rNew = ctx.r * beamFirst * beamLight;
            if (ownNew > 0 && allNew > 0 && (bool)rNew)
            {
                SampledSpectrum lit = phaseP.pSpectral(p.wo, toPoint) * reaches * made.sigmaS * made.phase.pSpectral(-toPoint, made.toLight) * made.direct *
                                      (Float)(ownNew / allNew / (t * t * made.density)) / rNew.Average();
                if ((bool)lit)
                {
                    ManifoldStats.Count("nnee-lit");
                    NneeAdd(rs, ctx, p, phaseP, made, toPoint, lit);
                    total += lit;
                }
            }
            ctx.blocker = savedBlocker;
            return total;
        }

        // (the layer of the light and the polarisation of a light that a kept point gave to p)
        void NneeAdd(Services rs, VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, NextNextEventRecord record, Vector3f direction, SampledSpectrum lit)
        {
            rs.NoteLayer(record.light.layer, lit);
            if (ctx.polar != null)
            {
                PLight arriving = PolarisedEmission.AtPoint(record.light, record.lightPoint, -record.toLight, ctx.lambda, lit);
                arriving = (PolarisedGather.PhaseMatrix(record.phase, -direction, record.toLight, out PAttenuation atPoint) ? atPoint : PAttenuation.Lambert(new SampledSpectrum(1f))) * arriving;
                arriving = (PolarisedGather.PhaseMatrix(phaseP, p.wo, direction, out PAttenuation atP) ? atP : PAttenuation.Lambert(new SampledSpectrum(1f))) * arriving;
                ctx.polar.Add(lit, arriving);
            }
        }

        // What the path keeps of the light of the light `light` at its point `x`, which it reached by scattering from the point p of a medium
        // where next-next event estimation drew its point: the density of the path over all the densities (`count`: the kept points of the
        // centres before p)
        protected Float NneeForwardShare(VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, BoundaryStack stackP, List<NextNextEventRecord> records, int count,
                                         Point3f x, Light light)
        {
            if (light is VolumeEmissionLight)
            {
                return 1;
            }
            Medium medium = MediumTracking.Current(stackP);
            if (medium == null)
            {
                return 1;
            }
            double sigma = SubdivisionSigma(medium, p, ctx.lambda);
            double all = NneeAllDensities(ctx, p, phaseP, sigma, records, count, light, x, out double forward, out double own);
            if (!(forward > 0) || !(all > 0))
            {
                return 1;
            }
            return (Float)(forward / all);
        }
    }
}

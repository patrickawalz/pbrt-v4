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
// The next point of the path is chosen among the point that the path itself drew and the kept points near p by resampling (section 3.3,
// NneeResample, "bool nneeresample"): each has a weight in proportion to a target, the path's own scattering and transmittance times one
// plus the diffusion profile of the paper for the light that enters the medium towards the point, and the one that is taken carries the
// sum of the weights over its target. The paper weighs a candidate by 1/N of its target over its own density, which holds the mean only
// where every candidate's density reaches every point; here the weight of a candidate has its share among the densities of all of them at
// its point in it (the same densities as above, each for the light that its centre chose), which holds the mean without that. A kept point
// that became a point of the path is not used again, nor are its centre's densities: used as a sample for the light of a later point it
// would count a path that comes back to the same point.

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
        // (the point is there, with its medium, whether or not it has light: with the density that it was drawn with given the light, and
        // the volumes about it; `selectedDepth`: it became a point of the path, at the resampling after the point of the path of this depth, -1 if not)
        public bool hasPoint;
        public double pointDensity;
        public BoundaryStack stack;
        public int selectedDepth = -1;
    }

    public abstract unsafe partial class VolumePathSupport
    {
        // ("bool nnee") Next-next event estimation at the points of the volumes
        protected bool nextNextEvent;
        // ("float nneeradius") The kept points are used again within this many mean free paths
        protected Float nneeRadius = 5;
        // ("bool nneeresample") The next point of the path is chosen among the kept points and its own by resampling
        protected bool nneeResample;
        // ("float nneeboost") The diffusion profile in the target of the resampling is taken this many times (1: as the paper has it; 0: the
        // target is the path's own scattering and transmittance alone)
        protected Float nneeBoost = 1;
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
        // (`withLight`: with the probability of the light; without it, the density of the point given the light)
        double NneeProxyDensity(Point3f centre, LightSampleContext centreContext, double sigma, Light light, Point3f x, SampledWavelengths lambda, bool withLight = true)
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
            double pLight = withLight ? pointLightSampler.PMF(centreContext, light) : 1;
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

        // A kept point that became a point of the path before the point of the path of the depth `depth` scattered: it and the densities of
        // its centre are not used for the light of that point or of the later ones (for the point of the path that it was resampled after,
        // it is used as it was when that point drew its light)
        static bool NneeGone(NextNextEventRecord record, int depth)
        {
            return record.selectedDepth >= 0 && record.selectedDepth < depth;
        }

        // The sum of the densities of every way of finding the point `x` with the light, for the light at p: the path, the proxy at p, and
        // the proxies of the first `count` kept points' centres where `x` is within the radius of p
        double NneeAllDensities(VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, double sigma, List<NextNextEventRecord> records, int count, int depth, Light light, Point3f x,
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
                    if (NneeGone(record, depth))
                    {
                        continue;
                    }
                    sum += NneeProxyDensity(record.centre, record.centreContext, record.sigma, light, x, ctx.lambda);
                }
            }
            return sum;
        }

        // The light that the point p of a medium takes through the points of the proxies: the one that it draws now (kept in `records`) and
        // the kept ones near it. What SampleLd returns for a light, with the weights.
        protected SampledSpectrum SampleLdNextNextEvent(Services rs, VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, List<NextNextEventRecord> records, int depth)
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
                if (!record.lit || NneeGone(record, depth))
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
                double all = NneeAllDensities(ctx, p, phaseP, sigma, records, earlier, depth, record.light, record.point, out double forward, out double own);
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
            made.hasPoint = true;
            made.pointDensity = pDirection * (sigma * Math.Exp(-sigma * t) / inside) / (t * t);
            made.stack = stackThere;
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
            double allNew = NneeAllDensities(ctx, p, phaseP, sigma, records, earlier, depth, light, made.point, out double forwardNew, out double ownNew);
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
        // centres before p; `depth`: the depth of p)
        protected Float NneeForwardShare(VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, BoundaryStack stackP, List<NextNextEventRecord> records, int count,
                                         int depth, Point3f x, Light light)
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
            double all = NneeAllDensities(ctx, p, phaseP, sigma, records, count, depth, light, x, out double forward, out double own);
            if (!(forward > 0) || !(all > 0))
            {
                return 1;
            }
            return (Float)(forward / all);
        }

        // The boost of the target of the resampling at a point `x` (section 3.3): the diffusion profile w (e^(-s r / l) + e^(-s r / (3 l))) /
        // (8 pi l r) |N . wl| of the light that enters the medium at the surface towards the light, r from that surface point to `x`
        double NneeBoost(Point3f x, Float time, Medium medium, Light light, LightSampleContext centreContext, SampledWavelengths lambda)
        {
            if (light == null || medium == null || !(nneeBoost > 0))
            {
                return 0;
            }
            LightSampleContext there = new LightSampleContext(new Point3fi(x), default, default, time);
            pstd.optional<LightLiSample> middle = light.SampleLi(there, new Point2f(0.5f, 0.5f), lambda, true);
            if (!middle || LengthSquared(middle.value().wi) == 0)
            {
                return 0;
            }
            Vector3f toLight = Normalize(middle.value().wi);
            pstd.optional<ShapeIntersection> entry = Intersect(new Ray(x, toLight, time), Infinity);
            if (!entry)
            {
                return 0;
            }
            MediumProperties here = medium.SamplePoint(x, toLight, lambda, time);
            double sigmaT = (here.sigma_a + here.sigma_s).Average();
            if (!(sigmaT > 0))
            {
                return 0;
            }
            double albedo = here.sigma_s.Average() / sigmaT;
            double shape = 1.85 - albedo + 7 * Math.Pow(Math.Abs(albedo - 0.8), 3);
            double length = 1 / sigmaT;
            double r = Math.Max(Distance(entry.value().intr.p(), x), 1e-6 * length);
            double profile = albedo * shape * (Math.Exp(-shape * r / length) + Math.Exp(-shape * r / (3 * length))) / (8 * Math.PI * length * r);
            return nneeBoost * profile * AbsDot(entry.value().intr.n, toLight);
        }

        // The resampling of the next point of the path after the point p of a medium (section 3.3). The path itself drew `classicPoint` (a
        // point of a medium where `classicInMedium`; otherwise a surface or nothing, which no proxy draws), with the throughput and the
        // densities of the wavelengths `betaClassic` and `rClassic`. `betaP`, `rP`: those of the path at p before its scattering there (with
        // what Russian roulette has divided by since). `own`: the index of the kept point that p drew; the ones before it are of earlier
        // centres. Returns the kept point that the path goes on from (null: its own), and the factor of the throughput (`scale`) or the new
        // throughput and densities (`betaNew`, `rNew`).
        protected NextNextEventRecord NneeResample(Services rs, VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, BoundaryStack stackP,
                                                   List<NextNextEventRecord> records, int own, int depth, bool classicInMedium, Point3f classicPoint, SampledSpectrum betaClassic,
                                                   SampledSpectrum rClassic, SampledSpectrum betaP, SampledSpectrum rP, out Float scale, out SampledSpectrum betaNew,
                                                   out SampledSpectrum rNew)
        {
            scale = 1;
            betaNew = betaClassic;
            rNew = rClassic;
            Medium medium = MediumTracking.Current(stackP);
            if (medium == null || own < 0 || own >= records.Count)
            {
                return null;
            }
            double sigma = SubdivisionSigma(medium, p, ctx.lambda);
            if (!(sigma > 0))
            {
                return null;
            }
            NextNextEventRecord mine = records[own];
            double radius = nneeRadius / sigma;
            // The candidates among the kept points, and the densities of all the ways of drawing a point given the lights of their centres
            List<NextNextEventRecord> candidates = new List<NextNextEventRecord>();
            for (int k = 0; k <= own; ++k)
            {
                NextNextEventRecord record = records[k];
                if (record.selectedDepth >= 0 || !record.hasPoint)
                {
                    continue;
                }
                Float far = Distance(record.point, p.p());
                if (!(far > 0) || (k < own && !(far < radius)))
                {
                    continue;
                }
                candidates.Add(record);
            }
            double weightClassic = 0, valueClassic = 0, boostClassic = 0;
            double averageR = rClassic.Average();
            if ((bool)betaClassic && averageR > 0)
            {
                valueClassic = betaClassic.Average() / averageR;
                double share = 1;
                if (classicInMedium)
                {
                    double forward = NneePointDensities(ctx, p, phaseP, sigma, records, own, depth, classicPoint, out double all);
                    share = all > 0 ? forward / all : 1;
                    boostClassic = NneeBoost(classicPoint, p.time, medium, mine.light, mine.centreContext, ctx.lambda);
                }
                weightClassic = share * (1 + boostClassic) * valueClassic;
            }
            int count = candidates.Count;
            double[] weights = new double[count];
            double[] values = new double[count];
            double[] boosts = new double[count];
            SampledSpectrum[] betas = new SampledSpectrum[count];
            SampledSpectrum[] rs2 = new SampledSpectrum[count];
            double total = weightClassic;
            SurfaceInteraction savedBlocker = ctx.blocker;
            for (int i = 0; i < count; ++i)
            {
                NextNextEventRecord record = candidates[i];
                Vector3f direction = record.point - p.p();
                Float far = Length(direction);
                direction /= far;
                MediumInteraction target = new MediumInteraction(record.point, -direction, p.time, record.medium, record.phase);
                SampledSpectrum beam;
                SampledSpectrum through = ShadowTransmittance(rs, ctx, p, target, stackP, out beam);
                if (!through || !(record.pointDensity > 0))
                {
                    continue;
                }
                NneePointDensities(ctx, p, phaseP, sigma, records, own, depth, record.point, out double all);
                double proxy = NneeProxyDensity(record.centre, record.centreContext, record.sigma, record.light, record.point, ctx.lambda, false);
                if (!(all > 0) || !(proxy > 0))
                {
                    continue;
                }
                betas[i] = betaP * phaseP.pSpectral(p.wo, direction) * through * record.sigmaS / (Float)((double)far * far * record.pointDensity);
                rs2[i] = rP * beam;
                double averageBeam = rs2[i].Average();
                if (!(bool)betas[i] || !(averageBeam > 0))
                {
                    continue;
                }
                values[i] = betas[i].Average() / averageBeam;
                boosts[i] = NneeBoost(record.point, p.time, record.medium, mine.light, mine.centreContext, ctx.lambda);
                weights[i] = proxy / all * (1 + boosts[i]) * values[i];
                total += weights[i];
            }
            ctx.blocker = savedBlocker;
            if (!(total > 0) || double.IsInfinity(total) || double.IsNaN(total))
            {
                return null;
            }
            double target2 = rs.GenerateRandomNumber() * total;
            if (target2 < weightClassic || count == 0)
            {
                if (!(valueClassic > 0))
                {
                    return null;
                }
                scale = (Float)(total / ((1 + boostClassic) * valueClassic));
                ManifoldStats.Count("nnee-resample-own");
                return null;
            }
            double running = weightClassic;
            int chosen = -1;
            for (int i = 0; i < count; ++i)
            {
                if (!(weights[i] > 0))
                {
                    continue;
                }
                running += weights[i];
                chosen = i;
                if (running > target2)
                {
                    break;
                }
            }
            if (chosen < 0)
            {
                return null;
            }
            betaNew = betas[chosen] * (Float)(total / ((1 + boosts[chosen]) * values[chosen]));
            rNew = rs2[chosen];
            ManifoldStats.Count("nnee-resample-kept");
            return candidates[chosen];
        }

        // The density of the path itself to scatter from p to the point `x` of the medium, and (in `all`) the sum of it and of the densities
        // of the proxies that give candidates at p for `x`, each given the light of its centre: the one of p (the kept point `own`) and the
        // earlier ones where `x` is within the radius of p
        double NneePointDensities(VolumeContext ctx, MediumInteraction p, PhaseFunction phaseP, double sigma, List<NextNextEventRecord> records, int own, int depth, Point3f x,
                                  out double all)
        {
            Vector3f direction = x - p.p();
            double far = Length(direction);
            all = 0;
            if (!(far > 0))
            {
                return 0;
            }
            direction /= (Float)far;
            double forward = phaseP.PDF(p.wo, direction) * sigma * Math.Exp(-sigma * far) / (far * far);
            all = forward;
            bool near = far < nneeRadius / sigma;
            for (int k = 0; k <= own; ++k)
            {
                NextNextEventRecord record = records[k];
                if (NneeGone(record, depth) || record.light == null || (k < own && !near))
                {
                    continue;
                }
                all += NneeProxyDensity(record.centre, record.centreContext, record.sigma, record.light, x, ctx.lambda, false);
            }
            return forward;
        }

        // ("nnee") Next-next event estimation is on
        public bool NextNextEvent
        {
            get { return nextNextEvent; }
        }

        // The connection of SampleLdNextNextEvent from the vertex of a camera subpath in a medium: its light at the vertex (the scattering at
        // the vertex in it, with the weight of the strategy), the light that it chose and the point of it. The vertex draws its own point
        // only: the points kept along a path of integralvolpath are that path's, and a weight that every strategy of the two subpaths can
        // evaluate has none of them.
        public SampledSpectrum NneeEyeConnect(Vertex pt, Float uSeed, SampledWavelengths lambda, bool polarised, out PLight arriving, out Light light,
                                              out Interaction lightPoint)
        {
            arriving = default;
            light = null;
            lightPoint = null;
            if (!nextNextEvent || pt.type != VertexType.Medium || pt.mi == null || pt.mi.phase == null)
            {
                return new SampledSpectrum(0f);
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(new Point3f(uSeed, pt.time(), 2))));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            List<NextNextEventRecord> records = new List<NextNextEventRecord>();
            SampledSpectrum lit = SampleLdNextNextEvent(rs, ctx, pt.mi, pt.mi.phase, records, 0);
            if (!(bool)lit || records.Count == 0 || !records[records.Count - 1].lit)
            {
                return new SampledSpectrum(0f);
            }
            if (polarised)
            {
                arriving = ctx.polar.Take(lit);
            }
            light = records[records.Count - 1].light;
            lightPoint = records[records.Count - 1].lightPoint;
            return lit;
        }

        // The weight of a path of the two subpaths whose last vertices before the light are the vertices `p` and `x` of a medium, where the
        // connection of SampleLdNextNextEvent from `p` takes its share of the path (NneeForwardShare, without kept points); `before`: the
        // vertex before `p` on the side of the camera
        public Float NneePathWeight(Vertex before, Vertex p, Vertex x, Light light, SampledWavelengths lambda)
        {
            if (light == null || p.type != VertexType.Medium || x.type != VertexType.Medium || p.mi == null || x.mi == null || p.mi.phase == null)
            {
                return 1;
            }
            Vector3f back = before.p() - p.p();
            if (LengthSquared(back) == 0)
            {
                return 1;
            }
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = p.time();
            MediumInteraction from = new MediumInteraction(p.p(), Normalize(back), p.time(), p.mi.medium, p.mi.phase);
            return NneeForwardShare(ctx, from, p.mi.phase, p.stack, new List<NextNextEventRecord>(), 0, 0, x.p(), light);
        }
    }
}

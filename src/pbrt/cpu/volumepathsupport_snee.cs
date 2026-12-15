// (not in pbrt-v4) volumepathsupport_snee.cs
//
// Subdivision next event estimation (Koerner, Novak, Kutz, Habel and Jarosz 2016), "bool snee": the light that a point xi of a medium takes
// through one more point xj of the medium and one point xk of the boundary of the medium that the light is refracted at. The path of the
// scattering alone finds xj, then xk, then the light, in that order, and seldom finds a small light behind a boundary that scatters narrowly;
// here the order is turned round (section 4):
//
//   - xk is the first surface along a direction drawn uniformly from xi: p(xk | xi) = cos / (4 pi d^2) over the area (equation 5);
//   - the light is sampled from xk, on the far side of the boundary;
//   - xj is drawn twice (section 4.2), top to bottom on the ray that the scattering function of the boundary refracts the light along, and
//     bottom to top on a ray from xi in a direction of the phase function or of the density U2 of Georgiev et al. 2013 about the direction
//     of xk, (pi - theta) / (pi^3 sin theta), half and half; the distance on either ray is drawn in proportion to the
//     transmittance or equiangularly about the other end, half and half; the two samples are weighed by their densities (equations 6 to 8).
//
// The estimate is combined with the paths of the scattering alone (section 5): the weight of a path xi, xj, xk, light is the same function
// wherever it is asked, the density of this estimate over the sum of it and of the density that the scattering has for xj and xk
// (SubdivisionDensities); the light that the surface point xk samples, and the light that its scattering reaches, keep the rest
// (SubdivisionShare). The transmittances of the estimate are those of the volumes themselves (ShadowTransmittance); the densities of the
// distances take the extinction at xi for the whole of the medium, which is what they are in a medium that is the same everywhere and
// otherwise only decides where the samples go and how the two strategies share.
//
// A smooth boundary refracts the light along one ray, so xj is drawn top to bottom alone, and the density of xj has the change of the solid
// angle across the boundary in it (n^2 cos d(omega) is the same on both sides). With a light at a position or of one direction the
// scattering alone never finds such a path; the manifold strategies ("mnee", "sms") do, from xj, so with one of them on a smooth boundary is
// left to it.
//
// Not sampled here, and left whole to the paths of the scattering (the weight of this estimate is 0 there): a boundary that is not seen from
// xi.

using System;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    public abstract unsafe partial class VolumePathSupport
    {
        // ("bool snee") Subdivision next event estimation at the points of the volumes
        protected bool subdivisionNee;

        // The density of the distance t on a ray (origin o, direction d, up to tMax): half in proportion to exp(-sigma t), half equiangular
        // about the point `pivot`
        static double SubdivisionDistancePdf(double t, double tMax, double sigma, Point3f o, Vector3f d, Point3f pivot)
        {
            if (!(t > 0) || t > tMax)
            {
                return 0;
            }
            double exponential = 0;
            if (sigma > 0)
            {
                double all = double.IsInfinity(tMax) ? 1 : 1 - Math.Exp(-sigma * tMax);
                exponential = all > 0 ? sigma * Math.Exp(-sigma * t) / all : 0;
            }
            double along = Dot(pivot - o, d);
            double away = Distance(pivot, o + d * (Float)along);
            double equiangular = 0;
            if (away > 0)
            {
                double first = Math.Atan2(-along, away), last = double.IsInfinity(tMax) ? 0.5 * Math.PI : Math.Atan2(tMax - along, away);
                equiangular = last > first ? away / ((last - first) * (away * away + (t - along) * (t - along))) : 0;
            }
            if (!(exponential > 0))
            {
                return equiangular;
            }
            if (!(equiangular > 0))
            {
                return exponential;
            }
            return 0.5 * (exponential + equiangular);
        }

        // A distance with the density of SubdivisionDistancePdf (negative where there is none)
        static double SubdivisionSampleDistance(double uChoice, double u, double tMax, double sigma, Point3f o, Vector3f d, Point3f pivot)
        {
            double along = Dot(pivot - o, d);
            double away = Distance(pivot, o + d * (Float)along);
            bool hasExponential = sigma > 0, hasEquiangular = away > 0;
            if (!hasExponential && !hasEquiangular)
            {
                return -1;
            }
            if (hasExponential && (!hasEquiangular || uChoice < 0.5))
            {
                double all = double.IsInfinity(tMax) ? 1 : 1 - Math.Exp(-sigma * tMax);
                return -Math.Log(1 - u * all) / sigma;
            }
            double first = Math.Atan2(-along, away), last = double.IsInfinity(tMax) ? 0.5 * Math.PI : Math.Atan2(tMax - along, away);
            return along + away * Math.Tan(first + u * (last - first));
        }

        // The density U2 of Georgiev, Krivanek, Hachisuka, Nowrouzezahrai and Jarosz 2013 (equation 27) of a direction at the angle theta from the
        // direction of the other end of the connection: (pi - theta) / (pi^3 sin theta)
        public static double SubdivisionU2Pdf(Vector3f axis, Vector3f direction)
        {
            double cosine = Math.Max(-1.0, Math.Min(1.0, Dot(axis, direction)));
            double theta = Math.Acos(cosine);
            double sine = Math.Sqrt(Math.Max(0.0, 1 - cosine * cosine));
            if (!(sine > 1e-12))
            {
                return 0;
            }
            return (Math.PI - theta) / (Math.PI * Math.PI * Math.PI * sine);
        }

        // A direction with the density U2 about the axis: the angle has the density 2 (pi - theta) / pi^2
        public static Vector3f SubdivisionSampleU2(Vector3f axis, Point2f u)
        {
            double theta = Math.PI * (1 - Math.Sqrt(1 - u.x));
            double phi = 2 * Math.PI * u.y;
            Frame frame = Frame.FromZ(axis);
            return frame.FromLocal(new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)), (Float)Math.Cos(theta)));
        }

        // The distance to the first surface along a ray (infinite where there is none)
        static double SubdivisionReach(IntegratorManifoldTracer tracer, Ray ray)
        {
            if (!tracer.Trace(ray, Infinity, out SurfaceInteraction intr, out BSDF bsdf))
            {
                return double.PositiveInfinity;
            }
            return Distance(ray.o, intr.p());
        }

        // The boundary takes the connection: it scatters through itself (a smooth one where no manifold strategy has its paths)
        bool SubdivisionBoundary(BSDF bsdf)
        {
            if (!(bool)bsdf || !IsTransmissive(bsdf.Flags()))
            {
                return false;
            }
            return !SubdivisionSmooth(bsdf) || manifold == null;
        }

        // The boundary refracts as a smooth surface does
        static bool SubdivisionSmooth(BSDF bsdf)
        {
            return IsSpecular(bsdf.Flags()) && !IsNonSpecular(bsdf.Flags());
        }

        // The extinction that the densities of the distances take for the medium about a point: the mean of the wavelengths there
        static double SubdivisionSigma(Medium medium, MediumInteraction xi, SampledWavelengths lambda)
        {
            MediumProperties here = medium.SamplePoint(xi.p(), xi.wo, lambda, xi.time);
            return (here.sigma_a + here.sigma_s).Average();
        }

        // The densities of the path xi, xj, xk, light (`toLight`: the direction of the light at xk), over the volume about xj and the area
        // about xk: `mine` of the estimate (its two samples of xj together), `other` of the scattering alone. `phaseJ`: the phase function at
        // xj. False where the estimate has no such path.
        // (`lightDensity`: the density of the direction of the light at xk with the probability of the light, and `deltaLight`: the light is at
        // a position or of one direction; a smooth boundary needs them)
        bool SubdivisionDensities(IntegratorManifoldTracer tracer, MediumInteraction xi, PhaseFunction phaseI, double sigma, Point3f xj, PhaseFunction phaseJ,
                                  SurfaceInteraction xk, BSDF bk, Vector3f toLight, double lightDensity, bool deltaLight, out double mine, out double other)
        {
            mine = 0;
            other = 0;
            Vector3f toK = xk.p() - xi.p();
            double farK = Length(toK);
            Vector3f toJ = xj - xi.p();
            double farJ = Length(toJ);
            Vector3f back = xj - xk.p();
            double farBack = Length(back);
            if (!(farK > 0) || !(farJ > 0) || !(farBack > 0))
            {
                return false;
            }
            toK /= (Float)farK;
            toJ /= (Float)farJ;
            back /= (Float)farBack;
            // (the light is on the far side of the boundary)
            if (!(Dot(toLight, xk.n) * Dot(toK, xk.n) > 0))
            {
                return false;
            }
            double pBoundary = AbsDot(toK, xk.n) / (4 * Math.PI * farK * farK);
            if (SubdivisionSmooth(bk))
            {
                // The one ray that the boundary refracts the light along: xj is on it
                pstd.optional<BSDFSample> through = bk.Sample_f(toLight, 0.5f, new Point2f(0.5f, 0.5f), TransportMode.Importance, BxDFReflTransFlags.Transmission);
                if (!through || through.value().pdf == 0 || !(Dot(through.value().wi, back) > 1 - 1e-4f))
                {
                    return false;
                }
                double reachSmooth = SubdivisionReach(tracer, xk.SpawnRay(back));
                double onRay = SubdivisionDistancePdf(farBack, reachSmooth, sigma, xk.p(), back, xi.p());
                if (!(onRay > 0))
                {
                    return false;
                }
                if (deltaLight)
                {
                    // (the scattering alone has no such path)
                    mine = pBoundary * onRay;
                    return mine > 0 && !double.IsInfinity(mine) && !double.IsNaN(mine);
                }
                // (the solid angle about the refracted ray over the solid angle about the direction of the light)
                double etaThrough = through.value().eta;
                double cosineInside = AbsDot(back, xk.shading.n), cosineOutside = AbsDot(toLight, xk.shading.n);
                if (!(cosineInside > 0) || !(cosineOutside > 0))
                {
                    return false;
                }
                double spread = cosineOutside / (etaThrough * etaThrough * cosineInside);
                mine = pBoundary * lightDensity / spread * onRay / (farBack * farBack);
                // (the scattering alone goes through the boundary with the probability of the transmission)
                pstd.optional<BSDFSample> leaves = bk.Sample_f(back, 0.999999f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                double pLeaves = leaves && leaves.value().IsTransmission() ? leaves.value().pdf : 0;
                other = phaseI.PDF(xi.wo, toJ) * sigma * Math.Exp(-sigma * farJ) / (farJ * farJ) *
                        phaseJ.PDF(-toJ, -back) * Math.Exp(-sigma * farBack) * AbsDot(back, xk.n) / (farBack * farBack) * pLeaves;
                return mine > 0 && !double.IsInfinity(mine) && !double.IsNaN(mine);
            }
            double pRefracted = bk.PDF(toLight, back, TransportMode.Importance, BxDFReflTransFlags.Transmission);
            double down = 0;
            if (pRefracted > 0)
            {
                double reach = SubdivisionReach(tracer, xk.SpawnRay(back));
                down = pRefracted * SubdivisionDistancePdf(farBack, reach, sigma, xk.p(), back, xi.p()) / (farBack * farBack);
            }
            double pPhase = phaseI.PDF(xi.wo, toJ);
            double pUp = 0.5 * (pPhase + SubdivisionU2Pdf(toK, toJ));
            double up = 0;
            if (pUp > 0)
            {
                double reach = SubdivisionReach(tracer, xi.SpawnRay(toJ));
                up = pUp * SubdivisionDistancePdf(farJ, reach, sigma, xi.p(), toJ, xk.p()) / (farJ * farJ);
            }
            mine = pBoundary * (down + up);
            other = pPhase * sigma * Math.Exp(-sigma * farJ) / (farJ * farJ) *
                    phaseJ.PDF(-toJ, -back) * Math.Exp(-sigma * farBack) * AbsDot(back, xk.n) / (farBack * farBack);
            return mine > 0 && !double.IsInfinity(mine) && !double.IsNaN(mine);
        }

        // The light that the point xi of a medium takes through a point xj of the medium and a point xk of its boundary: what SampleLd returns
        // for a light, with the weight of the estimate against the paths of the scattering alone
        protected SampledSpectrum SampleLdSubdivision(Services rs, VolumeContext ctx, MediumInteraction xi, PhaseFunction phaseI)
        {
            SampledSpectrum total = new SampledSpectrum(0f);
            Medium medium = MediumTracking.Current(rs.stack);
            if (medium == null)
            {
                return total;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            // The point of the boundary
            Vector3f probe = SampleUniformSphere(new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber()));
            if (!tracer.Trace(xi.SpawnRay(probe), Infinity, out SurfaceInteraction xk, out BSDF bk) || !SubdivisionBoundary(bk))
            {
                return total;
            }
            // The light, from the far side of the boundary
            LightSampleContext boundaryContext = new LightSampleContext(xk);
            boundaryContext.pi = xk.OffsetRayOrigin(probe);
            Float uLight = rs.GenerateRandomNumber();
            Point2f uLightPoint = new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber());
            pstd.optional<SampledLight> sampledLight = pointLightSampler.Sample(boundaryContext, uLight);
            if (!sampledLight || sampledLight.value().light is VolumeEmissionLight)
            {
                return total;
            }
            Light light = sampledLight.value().light;
            pstd.optional<LightLiSample> ls = light.SampleLi(boundaryContext, uLightPoint, ctx.lambda, true);
            if (!ls || ls.value().pdf == 0 || !(bool)ls.value().L)
            {
                return total;
            }
            Vector3f toLight = ls.value().wi;
            if (!(Dot(toLight, xk.n) * Dot(probe, xk.n) > 0))
            {
                return total;
            }
            SurfaceInteraction savedBlocker = ctx.blocker;
            SampledSpectrum beamOut;
            SampledSpectrum outside = ShadowTransmittance(rs, ctx, xk, ls.value().pLight, rs.stack, out beamOut);
            if (!outside)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            double sigma = SubdivisionSigma(medium, xi, ctx.lambda);
            double pLight = sampledLight.value().p * ls.value().pdf;
            bool smooth = SubdivisionSmooth(bk);
            bool deltaLight = IsDeltaLight(light.Type());
            for (int strategy = 0; strategy < (smooth ? 1 : 2); ++strategy)
            {
                // (a smooth boundary: what it carries of the light into the medium along its one ray)
                SampledSpectrum carried = new SampledSpectrum(1f);
                pstd.optional<BSDFSample> smoothSample = default;
                double uChoice = rs.GenerateRandomNumber(), uDistance = rs.GenerateRandomNumber();
                Float uComponent = rs.GenerateRandomNumber();
                Point2f uDirection = new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber());
                Point3f xj;
                if (strategy == 0)
                {
                    // Top to bottom: on the ray that the boundary refracts the light along
                    pstd.optional<BSDFSample> refracted = bk.Sample_f(toLight, uComponent, uDirection, TransportMode.Importance, BxDFReflTransFlags.Transmission);
                    if (!refracted || refracted.value().pdf == 0)
                    {
                        continue;
                    }
                    Vector3f down = refracted.value().wi;
                    carried = refracted.value().f * AbsDot(down, xk.shading.n) / refracted.value().pdf;
                    smoothSample = refracted;
                    double reach = SubdivisionReach(tracer, xk.SpawnRay(down));
                    double t = SubdivisionSampleDistance(uChoice, uDistance, reach, sigma, xk.p(), down, xi.p());
                    if (!(t > 0) || t > reach)
                    {
                        continue;
                    }
                    xj = xk.p() + down * (Float)t;
                }
                else
                {
                    // Bottom to top: on a ray from xi in a direction of the phase function or of U2 about the direction of xk
                    Vector3f up;
                    if (uComponent < 0.5f)
                    {
                        pstd.optional<PhaseFunctionSample> scattered = phaseI.Sample_p(xi.wo, uDirection);
                        if (!scattered || scattered.value().pdf == 0)
                        {
                            continue;
                        }
                        up = scattered.value().wi;
                    }
                    else
                    {
                        up = SubdivisionSampleU2(Normalize(xk.p() - xi.p()), uDirection);
                    }
                    double reach = SubdivisionReach(tracer, xi.SpawnRay(up));
                    double t = SubdivisionSampleDistance(uChoice, uDistance, reach, sigma, xi.p(), up, xk.p());
                    if (!(t > 0) || t > reach)
                    {
                        continue;
                    }
                    xj = xi.p() + up * (Float)t;
                }
                Vector3f toJ = xj - xi.p();
                Float farJ = Length(toJ);
                Vector3f toK = xk.p() - xj;
                Float farK = Length(toK);
                if (!(farJ > 0) || !(farK > 0))
                {
                    continue;
                }
                toJ /= farJ;
                toK /= farK;
                // The two segments in the medium, and the medium at xj
                MediumInteraction target = new MediumInteraction(xj, -toJ, xi.time, medium, phaseI);
                SampledSpectrum beamFirst, beamSecond;
                BoundaryStack stackJ;
                SampledSpectrum first = ShadowTransmittance(rs, ctx, xi, target, rs.stack, out beamFirst, out stackJ);
                if (!first)
                {
                    continue;
                }
                Medium mediumJ = MediumTracking.Current(stackJ);
                if (mediumJ == null)
                {
                    continue;
                }
                MediumProperties there = mediumJ.SamplePoint(xj, -toJ, ctx.lambda, xi.time);
                if (!(bool)there.sigma_s || there.phase == null)
                {
                    continue;
                }
                MediumInteraction middle = new MediumInteraction(xj, -toJ, xi.time, mediumJ, there.phase);
                SampledSpectrum second = ShadowTransmittance(rs, ctx, middle, xk, stackJ, out beamSecond);
                if (!second)
                {
                    continue;
                }
                if (!SubdivisionDensities(tracer, xi, phaseI, sigma, xj, there.phase, xk, bk, toLight, pLight, deltaLight, out double mine, out double other))
                {
                    continue;
                }
                if (smooth)
                {
                    // The beam that the boundary refracts into the medium: the estimate over the area about xk and the distance on the ray
                    SampledSpectrum rSmooth = ctx.r * beamFirst * beamSecond * beamOut;
                    if (!rSmooth)
                    {
                        continue;
                    }
                    double onRay = SubdivisionDistancePdf(farK, SubdivisionReach(tracer, xk.SpawnRay(-toK)), sigma, xk.p(), -toK, xi.p());
                    double pBoundary = AbsDot(Normalize(xk.p() - xi.p()), xk.n) / (4 * Math.PI * DistanceSquared(xk.p(), xi.p()));
                    if (!(onRay > 0) || !(pBoundary > 0))
                    {
                        continue;
                    }
                    double weightSmooth = mine / (mine + other);
                    SampledSpectrum litSmooth = phaseI.pSpectral(xi.wo, toJ) * first * there.sigma_s * there.phase.pSpectral(-toJ, toK) * second * carried * ls.value().L * outside *
                                                (Float)(weightSmooth * AbsDot(toLight, xk.shading.n) / ((double)farJ * farJ * pBoundary * onRay * pLight)) / rSmooth.Average();
                    if (!(bool)litSmooth)
                    {
                        continue;
                    }
                    ManifoldStats.Count("snee-lit-smooth");
                    rs.NoteLayer(light.layer, litSmooth);
                    if (ctx.polar != null)
                    {
                        PLight entering = PolarisedEmission.AtPoint(light, ls.value().pLight, -toLight, ctx.lambda, litSmooth);
                        if (PolarisedPathIntegrator.SpecularAttenuation(bk, xk, toLight, smoothSample.value(), TransportMode.Importance, out PAttenuation atK))
                        {
                            entering = atK * entering;
                        }
                        entering = (PolarisedGather.PhaseMatrix(there.phase, -toJ, toK, out PAttenuation smoothJ) ? smoothJ : PAttenuation.Lambert(new SampledSpectrum(1f))) * entering;
                        entering = (PolarisedGather.PhaseMatrix(phaseI, xi.wo, toJ, out PAttenuation smoothI) ? smoothI : PAttenuation.Lambert(new SampledSpectrum(1f))) * entering;
                        ctx.polar.Add(litSmooth, entering);
                    }
                    ctx.subdivisionLight = light;
                    ctx.subdivisionLightPoint = ls.value().pLight;
                    total += litSmooth;
                    continue;
                }
                SampledSpectrum fBoundary = bk.f(-toK, toLight) * AbsDot(toLight, xk.shading.n);
                if (!fBoundary)
                {
                    continue;
                }
                SampledSpectrum r = ctx.r * beamFirst * beamSecond * beamOut;
                if (!r)
                {
                    continue;
                }
                double geometry = AbsDot(toK, xk.n) / ((double)farJ * farJ * farK * farK);
                double weight = mine / (mine + other);
                SampledSpectrum lit = phaseI.pSpectral(xi.wo, toJ) * first * there.sigma_s * there.phase.pSpectral(-toJ, toK) * second * fBoundary * ls.value().L * outside *
                                      (Float)(weight * geometry / (mine * pLight)) / r.Average();
                if (!(bool)lit)
                {
                    continue;
                }
                ManifoldStats.Count("snee-lit");
                rs.NoteLayer(light.layer, lit);
                if (ctx.polar != null)
                {
                    PLight arriving = PolarisedPathIntegrator.ConnectionAttenuation(bk, xk, -toK, toLight, TransportMode.Radiance) *
                                      PolarisedEmission.AtPoint(light, ls.value().pLight, -toLight, ctx.lambda, lit);
                    if (PolarisedGather.PhaseMatrix(there.phase, -toJ, toK, out PAttenuation atJ))
                    {
                        arriving = atJ * arriving;
                    }
                    else
                    {
                        arriving = PAttenuation.Lambert(new SampledSpectrum(1f)) * arriving;
                    }
                    if (PolarisedGather.PhaseMatrix(phaseI, xi.wo, toJ, out PAttenuation atI))
                    {
                        arriving = atI * arriving;
                    }
                    else
                    {
                        arriving = PAttenuation.Lambert(new SampledSpectrum(1f)) * arriving;
                    }
                    ctx.polar.Add(lit, arriving);
                }
                ctx.subdivisionLight = light;
                ctx.subdivisionLightPoint = ls.value().pLight;
                total += lit;
            }
            ctx.blocker = savedBlocker;
            return total;
        }

        // What the paths of the scattering alone keep of the light that the surface point xk takes from the direction `toLight` of a light,
        // where the two points of the path before xk are the points xi and xj of a medium: 1 less the weight of SampleLdSubdivision for the path
        // (`lightDensity`: the density of the direction of the light at xk, with the probability of the light)
        protected Float SubdivisionShare(VolumeContext ctx, MediumInteraction xi, PhaseFunction phaseI, BoundaryStack stackI, MediumInteraction xj, PhaseFunction phaseJ,
                                         SurfaceInteraction xk, BSDF bk, Light light, Vector3f toLight, Float lightDensity)
        {
            if (light is VolumeEmissionLight || !SubdivisionBoundary(bk))
            {
                return 1;
            }
            Medium medium = MediumTracking.Current(stackI);
            if (medium == null)
            {
                return 1;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            // (the estimate finds the boundary where xi sees it)
            Vector3f toK = xk.p() - xi.p();
            Float farK = Length(toK);
            if (!(farK > 0))
            {
                return 1;
            }
            toK /= farK;
            if (!tracer.Trace(xi.SpawnRay(toK), Infinity, out SurfaceInteraction seen, out BSDF seenBsdf) || Distance(seen.p(), xk.p()) > 1e-3f * (farK + 1e-3f))
            {
                return 1;
            }
            double sigma = SubdivisionSigma(medium, xi, ctx.lambda);
            if (!SubdivisionDensities(tracer, xi, phaseI, sigma, xj.p(), phaseJ, xk, bk, toLight, lightDensity, IsDeltaLight(light.Type()), out double mine, out double other))
            {
                return 1;
            }
            return (Float)(other / (mine + other));
        }

        // ("snee") Subdivision next event estimation is on
        public bool SubdivisionNee
        {
            get
            {
                return subdivisionNee;
            }
        }

        // The connection of SampleLdSubdivision from the vertex of a camera subpath in a medium: its light at the vertex (the scattering at
        // the vertex in it, with the weight of the strategy), the light that it chose and the point of it
        public SampledSpectrum SubdivisionEyeConnect(Vertex pt, Float uSeed, SampledWavelengths lambda, bool polarised, out PLight arriving, out Light light,
                                                     out Interaction lightPoint)
        {
            arriving = default;
            light = null;
            lightPoint = null;
            if (!subdivisionNee || pt.type != VertexType.Medium || pt.mi == null || pt.mi.phase == null)
            {
                return new SampledSpectrum(0f);
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(new Point3f(uSeed, pt.time(), 1))));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            SampledSpectrum lit = SampleLdSubdivision(rs, ctx, pt.mi, pt.mi.phase);
            if (!(bool)lit)
            {
                return new SampledSpectrum(0f);
            }
            if (polarised)
            {
                arriving = ctx.polar.Take(lit);
            }
            light = ctx.subdivisionLight;
            lightPoint = ctx.subdivisionLightPoint;
            return lit;
        }

        // The weight of a path of the two subpaths whose last vertices before the light are the vertices `xi` and `xj` of a medium and the
        // boundary `xk`, where the connection of SampleLdSubdivision from `xi` takes its share of the path (SubdivisionShare); `before`: the
        // vertex before `xi` on the side of the camera
        public Float SubdivisionPathWeight(Vertex before, Vertex xi, Vertex xj, Vertex xk, Light light, Vector3f toLight, SampledWavelengths lambda)
        {
            if (light == null || xi.type != VertexType.Medium || xj.type != VertexType.Medium || xk.type != VertexType.Surface || xk.bsdf == null ||
                xi.mi == null || xj.mi == null || xi.mi.phase == null || xj.mi.phase == null || LengthSquared(toLight) == 0)
            {
                return 1;
            }
            Vector3f back = before.p() - xi.p();
            if (LengthSquared(back) == 0)
            {
                return 1;
            }
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = xi.time();
            toLight = Normalize(toLight);
            MediumInteraction from = new MediumInteraction(xi.p(), Normalize(back), xi.time(), xi.mi.medium, xi.mi.phase);
            LightSampleContext boundary = new LightSampleContext(xk.si);
            boundary.pi = xk.si.OffsetRayOrigin(toLight);
            Float lightDensity = pointLightSampler.PMF(boundary, light) * (IsDeltaLight(light.Type()) ? 1 : light.PDF_Li(boundary, toLight, true));
            return SubdivisionShare(ctx, from, xi.mi.phase, xi.stack, xj.mi, xj.mi.phase, xk.si, xk.bsdf, light, toLight, lightDensity);
        }
    }
}

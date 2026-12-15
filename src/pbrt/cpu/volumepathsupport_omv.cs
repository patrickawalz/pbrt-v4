// (not in pbrt-v4) volumepathsupport_omv.cs
//
// One-more-vertex next event estimation in the path integrators (Garcia-Pueyo, Monzon, Jarabo and Munoz 2026; geometrysampling.cs): at a
// surface point x_s a light is connected through one more point x_n of the surfaces of the scene, which the hierarchy of the surfaces samples
// for x_s and a point x_e of the light. The same path is sampled by the path itself, where the scattering at x_s sends it to x_n and x_n
// takes the light (by its own sample of the light, or by the scattering that hits it): the two are combined by the balance heuristic, as
// in the paper, each with the density of x_n that it has (over the solid angle at x_s) times the probability of the light where it
// chooses it.
//
// What differs from the paper: there x_e is taken first, uniformly on a light taken uniformly, and is the end of the path. Here the light
// is taken uniformly as in the paper, the hierarchy is guided by the light that arrives at the points of its nodes
// from the middle of the light, and the end of the path is then sampled on the light from x_n, as every other light sample of the integrator is: this is
// what makes every kind of light a light of the connection (a light at a position, of one direction, a surface that emits, the
// surroundings), and the two strategies have the density of the point of the light in common. The surfaces that specular manifold sampling
// connects through ("sms") are left to it.
//
// Options of the integrator: "bool omvnee" (false), "integer omvdepth" (16, the depth of the hierarchy), "float omvthreshold" (pi / 100,
// below which a node is one point).

using System;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class VolumePathSupport
    {
        protected GeometrySampler geometrySampler;

        protected void ParseOneMoreVertex(ParameterDictionary parameters, Primitive aggregate)
        {
            bool enabled = parameters.GetOneBool("omvnee", false);
            int depth = Math.Max(1, parameters.GetOneInt("omvdepth", 16));
            Float threshold = parameters.GetOneFloat("omvthreshold", Pi * 0.01f);
            if (enabled && aggregate != null)
            {
                geometrySampler = GeometrySampler.Create(aggregate, depth, threshold);
            }
        }

        // ("omvnee") The connection is on
        public bool OneMoreVertex
        {
            get { return geometrySampler != null; }
        }

        bool OmvLight(Light light)
        {
            return light.Type() == LightType.DeltaPosition || light.Type() == LightType.DeltaDirection || light.Type() == LightType.Area ||
                   light.Type() == LightType.Infinite;
        }

        // The surfaces that the connection leaves to specular manifold sampling
        bool OmvLeaves(SurfaceInteraction hit)
        {
            return manifold != null && manifold.sms != null && manifold.sms.Knows(hit);
        }

        // The scattering at a surface point towards a direction, with the cosine, as one number
        // (`wo`: the direction back along the path there)
        static GeometrySampler.Scatter OmvScatter(SurfaceInteraction isect, BSDF bsdf, Vector3f wo)
        {
            return (Vector3f direction) =>
            {
                return (bsdf.f(wo, direction) * AbsDot(direction, isect.shading.n)).Average();
            };
        }

        // The light that arrives at a point from the light, for the weights of the hierarchy: by the light's own sample from the point (the
        // middle of the light); a light of the surroundings is its direction `direction`, the same at every point
        GeometrySampler.Arriving OmvArriving(Light light, SampledWavelengths lambda, Vector3f direction)
        {
            bool surroundings = light.Type() == LightType.Infinite;
            bool distant = surroundings || light.Type() == LightType.DeltaDirection;
            return (Point3f at, out Vector3f toLight, out Point3f lightPoint, out double distanceSquared) =>
            {
                distanceSquared = double.PositiveInfinity;
                lightPoint = default;
                if (surroundings)
                {
                    toLight = direction;
                    return 1;
                }
                toLight = default;
                LightSampleContext context = new LightSampleContext(new Point3fi(at), default, default);
                pstd.optional<LightLiSample> ls = light.SampleLi(context, new Point2f(0.5f, 0.5f), lambda, true);
                if (!ls || ls.value().pdf == 0)
                {
                    return 0;
                }
                toLight = ls.value().wi;
                if (!distant)
                {
                    lightPoint = ls.value().pLight.p();
                    distanceSquared = DistanceSquared(lightPoint, at);
                }
                return (ls.value().L / ls.value().pdf).Average();
            };
        }

        // The light that reaches the surface point through one more point of the surfaces of the scene: what SampleLd returns for a light
        // (f L T / p, over the mean density of the wavelengths), with the weight of the strategy
        protected SampledSpectrum SampleLdOneMoreVertex(Services rs, VolumeContext ctx, SurfaceInteraction isect, BSDF bsdf, LightSampleContext lightContext,
                                                        Float uLight)
        {
            SampledSpectrum total = new SampledSpectrum(0f);
            if (ChainBudget(ctx) < 1)
            {
                return total;
            }
            // (a light taken uniformly, as in the paper: the light sampler of the integrator gives a point that a light does not reach
            // directly no chance of that light, and those are the points that the connection is for)
            if (lights.Count == 0)
            {
                return total;
            }
            Light light = lights[Math.Min((int)(uLight * lights.Count), lights.Count - 1)];
            Float lightProbability = 1f / lights.Count;
            if (!OmvLight(light))
            {
                return total;
            }
            bool area = light.Type() == LightType.Area;
            bool surroundings = light.Type() == LightType.Infinite;
            // (a light of the surroundings is one direction for the scene: the direction that is sampled here)
            Point2f uSurroundings = surroundings ? new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber()) : new Point2f(0.5f, 0.5f);
            Vector3f surroundingsDirection = new Vector3f(0, 0, 1);
            if (surroundings)
            {
                pstd.optional<LightLiSample> fromHere = light.SampleLi(lightContext, uSurroundings, ctx.lambda, false);
                if (!fromHere || fromHere.value().pdf == 0)
                {
                    return total;
                }
                surroundingsDirection = fromHere.value().wi;
            }
            ManifoldStats.Count("omv-try");
            Point3f pv = isect.p();
            Interaction sampled;
            int primitive;
            double areaDensity;
            if (!geometrySampler.Sample(pv, OmvScatter(isect, bsdf, isect.wo), OmvArriving(light, ctx.lambda, surroundingsDirection), () => rs.GenerateRandomNumber(),
                                        out sampled, out primitive, out areaDensity))
            {
                return total;
            }
            ManifoldStats.Count("omv-sampled");
            Vector3f direction = sampled.p() - pv;
            Float distance = Length(direction);
            if (!(distance > 0))
            {
                return total;
            }
            direction /= distance;
            SampledSpectrum fHere = bsdf.f(isect.wo, direction) * AbsDot(direction, isect.shading.n);
            if (!fHere)
            {
                return total;
            }
            // The surface at the sampled point: the first one along the segment
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            SurfaceInteraction savedBlocker = ctx.blocker;
            Ray ray = new Ray(ManifoldSolver.RayOrigin(isect, direction), direction, isect.time);
            if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hit, out BSDF hitBsdf) || hit.geometryIndex != primitive ||
                Distance(hit.p(), sampled.p()) > 1e-3f * (distance + 1e-3f) || !(bool)hitBsdf || OmvLeaves(hit))
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            ManifoldStats.Count("omv-hit");
            Float cosine = AbsDot(direction, hit.n);
            if (!(cosine > 0))
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            // (the light is asked from the side of the surface that it is on)
            LightSampleContext hitContext = new LightSampleContext(hit);
            Point2f uLightPoint = area ? new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber()) : uSurroundings;
            pstd.optional<LightLiSample> ls = light.SampleLi(hitContext, uLightPoint, ctx.lambda, !surroundings);
            if (!ls || ls.value().pdf == 0)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            bool sameSide = Dot(ls.value().wi, hit.n) * Dot(hit.wo, hit.n) > 0;
            hitContext.pi = hit.OffsetRayOrigin(sameSide ? hit.wo : -hit.wo);
            ls = light.SampleLi(hitContext, uLightPoint, ctx.lambda, !surroundings);
            if (!ls || ls.value().pdf == 0)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            if (surroundings && !(Dot(ls.value().wi, surroundingsDirection) > 0.999999f))
            {
                // (a light of the surroundings whose sampling depends on the point: not one direction for the scene)
                ctx.blocker = savedBlocker;
                return total;
            }
            Vector3f wi = ls.value().wi;
            SampledSpectrum arrives = ls.value().L / ls.value().pdf;
            Interaction lightInteraction = ls.value().pLight;
            SampledSpectrum fHit = hitBsdf.f(hit.wo, wi) * AbsDot(wi, hit.shading.n);
            if (!(bool)arrives || !fHit)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            SampledSpectrum beamFirst, beamSecond;
            SampledSpectrum first = ShadowTransmittance(rs, ctx, isect, hit, rs.stack, out beamFirst);
            if (!first)
            {
                ctx.blocker = savedBlocker;
                return total;
            }
            SampledSpectrum second = ShadowTransmittance(rs, ctx, hit, lightInteraction, rs.stack, out beamSecond);
            ctx.blocker = savedBlocker;
            if (!second)
            {
                return total;
            }
            // The two strategies of the path, over the solid angle at the point, each with the probability of the light where it chooses it
            Float mine = lightProbability * (Float)(areaDensity * distance * distance / cosine);
            Float other = pointLightSampler.PMF(hitContext, light) * bsdf.PDF(isect.wo, direction);
            if (!(mine > 0) || Float.IsInfinity(mine))
            {
                return total;
            }
            Float weight = mine / (mine + other);
            SampledSpectrum r = ctx.r * beamFirst * beamSecond;
            if (!r)
            {
                return total;
            }
            SampledSpectrum lit = weight * fHere * fHit * arrives * first * second / mine / r.Average();
            if (!(bool)lit)
            {
                return total;
            }
            ManifoldStats.Count("omv-lit");
            rs.NoteLayer(light.layer, lit);
            if (ctx.polar != null)
            {
                PLight arriving = PolarisedEmission.AtPoint(light, lightInteraction, -wi, ctx.lambda, lit);
                ctx.polar.Add(lit, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, isect, isect.wo, direction, TransportMode.Radiance) *
                                       (PolarisedPathIntegrator.ConnectionAttenuation(hitBsdf, hit, hit.wo, wi, TransportMode.Radiance) * arriving));
            }
            ctx.omvLight = light;
            ctx.omvLightPoint = lightInteraction;
            return lit;
        }

        // The weight of the light that the surface point `isect` takes from a light (by its own sample of the light, or by the scattering
        // that hits the light), where the surface point `before` connected to the same light through this point (SampleLdOneMoreVertex): 1
        // where it did not. `beforeDensity`: the density of this point by the scattering at `before`; `lightHere`: the probability of the
        // light at this point; `toLight`: the direction of the light at this point (a light of the surroundings is taken by it).
        // (`beforeWo`: the direction back along the path at `before`)
        protected Float OmvScatterWeight(VolumeContext ctx, SurfaceInteraction before, BSDF beforeBsdf, Vector3f beforeWo, Float beforeDensity,
                                         SurfaceInteraction isect, Light light, Float lightHere, Vector3f toLight)
        {
            if (!OmvLight(light) || isect.geometryIndex < 0 || OmvLeaves(isect) || !(bool)beforeBsdf)
            {
                return 1;
            }
            Vector3f direction = isect.p() - before.p();
            Float distance = Length(direction);
            if (!(distance > 0))
            {
                return 1;
            }
            direction /= distance;
            Float cosine = AbsDot(direction, isect.n);
            if (!(cosine > 0))
            {
                return 1;
            }
            LightSampleContext beforeContext = new LightSampleContext(before);
            Vector3f surroundingsDirection = new Vector3f(0, 0, 1);
            if (light.Type() == LightType.Infinite)
            {
                if (LengthSquared(toLight) == 0)
                {
                    return 1;
                }
                surroundingsDirection = Normalize(toLight);
            }
            double areaDensity = geometrySampler.Density(before.p(), OmvScatter(before, beforeBsdf, beforeWo), OmvArriving(light, ctx.lambda, surroundingsDirection),
                                                         isect.geometryIndex, isect);
            Float connection = (Float)(areaDensity * distance * distance / cosine) / lights.Count;
            Float mine = lightHere * beforeDensity;
            if (!(connection > 0) || Float.IsInfinity(connection) || !(mine > 0))
            {
                return 1;
            }
            return mine / (mine + connection);
        }

        // The connection of SampleLdOneMoreVertex from the vertex of a camera subpath: its light at the vertex (the scattering at the vertex in
        // it, with the weight of the strategy), the light that it chose and the point of it
        public SampledSpectrum OmvEyeConnect(Vertex pt, Float uLight, SampledWavelengths lambda, bool polarised, out PLight arriving, out Light light,
                                             out Interaction lightPoint)
        {
            arriving = default;
            light = null;
            lightPoint = null;
            if (!OneMoreVertex || pt.type != VertexType.Surface || pt.bsdf == null)
            {
                return new SampledSpectrum(0f);
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(new Point3f(uLight, pt.time(), 1))));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            SampledSpectrum lit = SampleLdOneMoreVertex(rs, ctx, pt.si, pt.bsdf, new LightSampleContext(pt.si), uLight);
            if (!(bool)lit)
            {
                return new SampledSpectrum(0f);
            }
            if (polarised)
            {
                arriving = ctx.polar.Take(lit);
            }
            light = ctx.omvLight;
            lightPoint = ctx.omvLightPoint;
            return lit;
        }

        // The weight of a path of the two subpaths whose last vertices before the light are `pv` and then `pn`, where the connection of
        // SampleLdOneMoreVertex from `pv` takes its share of the path (OmvScatterWeight); `before`: the vertex before `pv` on the side of the camera
        public Float OmvPathWeight(Vertex before, Vertex pv, Vertex pn, Light light, Vector3f toLight, SampledWavelengths lambda)
        {
            if (light == null || pv.type != VertexType.Surface || pv.bsdf == null || pn.type != VertexType.Surface || pn.bsdf == null)
            {
                return 1;
            }
            Vector3f wo = before.p() - pv.p();
            Vector3f wi = pn.p() - pv.p();
            if (LengthSquared(wo) == 0 || LengthSquared(wi) == 0)
            {
                return 1;
            }
            Float scatterDensity = pv.bsdf.PDF(Normalize(wo), Normalize(wi));
            if (!(scatterDensity > 0))
            {
                return 1;
            }
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pv.time();
            return OmvScatterWeight(ctx, pv.si, pv.bsdf, Normalize(wo), scatterDensity, pn.si, light, pointLightSampler.PMF(new LightSampleContext(pn.si), light), toLight);
        }
    }
}

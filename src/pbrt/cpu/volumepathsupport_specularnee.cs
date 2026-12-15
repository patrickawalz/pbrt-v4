// (not in pbrt-v4) volumepathsupport_specularnee.cs
//
// Specular next event estimation in the path integrators (specularnee.cs): at a surface point pv, a light at a position or of one direction is connected
// through one
// reflection on each rough conductor or dielectric of triangles, or one refraction through a rough dielectric, at a point ps that is sampled on
// the object. The same path is sampled by the path
// itself, where the scattering function at pv sends it to ps and ps takes the light directly: the two are combined by the balance
// heuristic, each with the density of ps that it has (over the solid angle at pv) times the probability of the light at the point
// where it chooses it.
//
// Option of the integrator: "bool specularNee" (false), with "bool sms" true (the objects are those that specular manifold sampling gathers).

using System;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class VolumePathSupport
    {
        // The lights that the connection takes: those at a position, those of one direction and the surfaces that emit
        bool SpecularNeeLight(Light light)
        {
            if (light.Type() == LightType.Infinite)
            {
                // (a light of the surroundings: with the boxes of the triangles and a threshold for them, "specularneeactivation", which keeps
                // the boxes to where its bright directions send light; without one every triangle would be a candidate at every point, and
                // the light is left to the other strategies)
                return manifold.specularNeeBounds && manifold.sms.specularNeeActivation > 0;
            }
            return light.Type() == LightType.DeltaPosition || light.Type() == LightType.DeltaDirection || light.Type() == LightType.Area;
        }

        // The point of the light for the connection: its position, or for a light of one direction a point far along that direction from the
        // origin of the scene (the same from every point of the scene, so that the densities of the two strategies are those of one point)
        Point3f SpecularNeeFarPoint(Vector3f toLight)
        {
            return new Point3f(0, 0, 0) + toLight * (1e5f * (1 + manifold.sceneRadius));
        }

        // (a light of the surroundings is taken as a light of one direction: the direction that is sampled, the same from every point of the
        // scene, which the sampling of the light must be for the two strategies to have the density of the direction in common)
        Point3f SpecularNeeLightPoint(Light light, LightLiSample ls)
        {
            if (light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite)
            {
                return SpecularNeeFarPoint(ls.wi);
            }
            return ls.pLight.p();
        }

        // The ray of the light to a point, for the boxes of the triangles (specularneebounds.cs)
        SpecularManifoldSampler.SpecularNeeLightRay SpecularNeeRayOf(Light light, SampledWavelengths lambda)
        {
            return (Point3f at, Float u0, Float u1, out Point3f origin, out Float arriving) =>
            {
                origin = at;
                arriving = 0;
                LightSampleContext context = new LightSampleContext(new Point3fi(at), default, default);
                pstd.optional<LightLiSample> ls = light.SampleLi(context, new Point2f(u0, u1), lambda, light.Type() != LightType.Infinite);
                if (!ls || ls.value().pdf == 0)
                {
                    return false;
                }
                arriving = (ls.value().L / ls.value().pdf).Average();
                origin = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite ? at + ls.value().wi * (2 * manifold.sceneRadius + 1) : ls.value().pLight.p();
                return true;
            };
        }

        // The light of the lights at a position that reaches the surface point through one reflection on a rough conductor: what SampleLd
        // returns for a light (f L T / p, over the mean density of the wavelengths), with the weight of the strategy
        protected SampledSpectrum SampleLdSpecularNee(Services rs, VolumeContext ctx, SurfaceInteraction isect, BSDF bsdf, LightSampleContext lightContext, Float uLight)
        {
            SampledSpectrum total = new SampledSpectrum(0f);
            if (ChainBudget(ctx) < 1 || manifold.sms.SpecularNeeCount == 0)
            {
                return total;
            }
            pstd.optional<SampledLight> sampledLight = pointLightSampler.Sample(lightContext, uLight);
            if (!sampledLight || !SpecularNeeLight(sampledLight.value().light))
            {
                return total;
            }
            Light light = sampledLight.value().light;
            // (a surface that emits: the point of the object is chosen for the middle point of the light as this point samples it, and the point
            // of the light is then sampled from the point of the object)
            bool area = light.Type() == LightType.Area;
            bool surroundings = light.Type() == LightType.Infinite;
            Point2f uSurroundings = surroundings ? new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber()) : new Point2f(0.5f, 0.5f);
            // (a light of the surroundings is sampled with its whole density here: no other strategy is left a part of it)
            pstd.optional<LightLiSample> fromHere = light.SampleLi(lightContext, uSurroundings, ctx.lambda, !surroundings);
            if (!fromHere || fromHere.value().pdf == 0)
            {
                return total;
            }
            Point3f lightPoint = SpecularNeeLightPoint(light, fromHere.value());
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            Point3f pv = isect.p();
            SurfaceInteraction savedBlocker = ctx.blocker;
            for (int index = 0; index < manifold.sms.SpecularNeeCount; ++index)
            {
                CasterKey key = manifold.sms.KeyAt(index);
                if (!manifold.sms.SpecularNeeTakes(tracer, key))
                {
                    continue;
                }
                double uTriangle = rs.GenerateRandomNumber(), u0 = rs.GenerateRandomNumber(), u1 = rs.GenerateRandomNumber();
                Point3f sampled;
                double areaDensity;
                if (manifold.specularNeeBounds
                    ? !manifold.sms.SpecularNeeSampleBounded(tracer, key, light, SpecularNeeRayOf(light, ctx.lambda), pv, lightPoint, () => rs.GenerateRandomNumber(), uTriangle, u0, u1,
                                                      out sampled, out areaDensity)
                    : !manifold.sms.SpecularNeeSample(tracer, key, pv, lightPoint, uTriangle, u0, u1, out sampled, out areaDensity))
                {
                    continue;
                }
                Vector3f direction = sampled - pv;
                Float distance = Length(direction);
                if (!(distance > 0))
                {
                    continue;
                }
                direction /= distance;
                SampledSpectrum fHere = bsdf.f(isect.wo, direction) * AbsDot(direction, isect.shading.n);
                if (!fHere)
                {
                    continue;
                }
                // The surface at the sampled point: the first one along the segment
                Ray ray = new Ray(ManifoldSolver.RayOrigin(isect, direction), direction, isect.time);
                if (!tracer.Trace(ray, Infinity, out SurfaceInteraction hit, out BSDF hitBsdf) || !key.Matches(hit) ||
                    Distance(hit.p(), sampled) > 1e-3f * (distance + 1e-3f) || !(bool)hitBsdf)
                {
                    continue;
                }
                Float cosine = AbsDot(direction, hit.n);
                if (!(cosine > 0))
                {
                    continue;
                }
                // (the light is asked from the side of the surface that it is on: the side of the path for a reflection, the other for a refraction)
                LightSampleContext hitContext = new LightSampleContext(hit);
                bool sameSide = Dot(lightPoint - hit.p(), hit.n) * Dot(hit.wo, hit.n) > 0;
                hitContext.pi = hit.OffsetRayOrigin(sameSide ? hit.wo : -hit.wo);
                // (a surface that emits is sampled from the point of the object)
                Point2f uLightPoint = area ? new Point2f(rs.GenerateRandomNumber(), rs.GenerateRandomNumber()) : uSurroundings;
                pstd.optional<LightLiSample> ls = light.SampleLi(hitContext, uLightPoint, ctx.lambda, !surroundings);
                if (!ls || ls.value().pdf == 0)
                {
                    continue;
                }
                if (surroundings && !(Dot(ls.value().wi, fromHere.value().wi) > 0.999999f))
                {
                    // (a light of the surroundings whose sampling depends on the point: not one direction for the scene)
                    ManifoldStats.Count("specularnee-surroundings-moved");
                    continue;
                }
                Vector3f wi = ls.value().wi;
                SampledSpectrum arrives = ls.value().L / ls.value().pdf;
                Interaction lightInteraction = ls.value().pLight;
                if (!(bool)arrives)
                {
                    continue;
                }
                SampledSpectrum fHit = hitBsdf.f(hit.wo, wi) * AbsDot(wi, hit.shading.n);
                if (!fHit)
                {
                    continue;
                }
                SampledSpectrum beamFirst, beamSecond;
                SampledSpectrum first = ShadowTransmittance(rs, ctx, isect, hit, rs.stack, out beamFirst);
                if (!first)
                {
                    continue;
                }
                SampledSpectrum second = ShadowTransmittance(rs, ctx, hit, lightInteraction, rs.stack, out beamSecond);
                if (!second)
                {
                    continue;
                }
                // The two strategies of the path, over the solid angle at pv, each with the probability of the light where it chooses it
                Float specularNeeDensity = (Float)(areaDensity * distance * distance / cosine);
                Float scatterDensity = bsdf.PDF(isect.wo, direction);
                Float lightHere = sampledLight.value().p;
                Float lightAtHit = pointLightSampler.PMF(hitContext, light);
                Float divisor = lightHere * specularNeeDensity;
                if (!(divisor > 0) || Float.IsInfinity(divisor))
                {
                    continue;
                }
                // (with the boxes the weight has the density that the other strategies of the path find for this point: SpecularNeeScatterWeight)
                Float mine = divisor;
                if (manifold.specularNeeBounds)
                {
                    mine = lightHere * (Float)(manifold.sms.SpecularNeeDensityBounded(tracer, key, light, SpecularNeeRayOf(light, ctx.lambda), pv, lightPoint, hit.p()) * distance * distance / cosine);
                    if (!(mine > 0) || Float.IsInfinity(mine))
                    {
                        continue;
                    }
                }
                Float other = lightAtHit * scatterDensity;
                Float weight = mine / (mine + other);
                SampledSpectrum r = ctx.r * beamFirst * beamSecond;
                if (!r)
                {
                    continue;
                }
                SampledSpectrum lit = weight * fHere * fHit * arrives * first * second / divisor / r.Average();
                if (!(bool)lit)
                {
                    continue;
                }
                ManifoldStats.Count("specularnee-lit");
                rs.NoteLayer(light.layer, lit);
                if (ctx.polar != null)
                {
                    PLight arriving = PolarisedEmission.AtPoint(light, lightInteraction, -wi, ctx.lambda, lit);
                    ctx.polar.Add(lit, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, isect, isect.wo, direction, TransportMode.Radiance) *
                                           (PolarisedPathIntegrator.ConnectionAttenuation(hitBsdf, hit, hit.wo, wi, TransportMode.Radiance) * arriving));
                }
                ctx.specularNeeLight = light;
                ctx.specularNeeLightPoint = lightInteraction;
                total += lit;
            }
            ctx.blocker = savedBlocker;
            return total;
        }

        // The weight of the light that the surface point `isect` takes from a light (by its own sample of the light, or by the scattering that
        // hits a surface that emits), where the surface point `before` connected to the same light through this surface (SampleLdSpecularNee): 1 where
        // it did not. The connection has the probability of the light at `before` times its density of this point; this strategy has the
        // density of this point by the scattering at `before` times the probability `lightHere` of the light at this point. (The density of
        // the point of a surface that emits is the same in both: both sample it from this point.)
        // (`toLight`: the direction of the light at this point, which a light of the surroundings is taken by)
        protected Float SpecularNeeScatterWeight(VolumeContext ctx, SurfaceInteraction before, Float beforeDensity, SurfaceInteraction isect, Light light, Float lightHere,
                                                 Vector3f toLight)
        {
            if (!SpecularNeeLight(light))
            {
                return 1;
            }
            CasterKey key = new CasterKey(isect.material, isect.areaLight);
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            if (!manifold.sms.Knows(isect) || !manifold.sms.SpecularNeeTakes(tracer, key))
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
            // (the point of the light that the connection chose its point for)
            LightSampleContext beforeContext = new LightSampleContext(before);
            Point3f lightPoint;
            if (light.Type() == LightType.Infinite)
            {
                if (LengthSquared(toLight) == 0)
                {
                    return 1;
                }
                lightPoint = SpecularNeeFarPoint(Normalize(toLight));
            }
            else
            {
                pstd.optional<LightLiSample> fromBefore = light.SampleLi(beforeContext, new Point2f(0.5f, 0.5f), ctx.lambda, true);
                if (!fromBefore || fromBefore.value().pdf == 0)
                {
                    return 1;
                }
                lightPoint = SpecularNeeLightPoint(light, fromBefore.value());
            }
            double areaDensity = manifold.specularNeeBounds
                ? manifold.sms.SpecularNeeDensityBounded(tracer, key, light, SpecularNeeRayOf(light, ctx.lambda), before.p(), lightPoint, isect.p())
                : manifold.sms.SpecularNeeDensity(tracer, key, before.p(), lightPoint, isect.p());
            Float specularNee = pointLightSampler.PMF(beforeContext, light) * (Float)(areaDensity * distance * distance / cosine);
            Float mine = lightHere * beforeDensity;
            if (!(specularNee > 0) || Float.IsInfinity(specularNee) || !(mine > 0))
            {
                return 1;
            }
            return mine / (mine + specularNee);
        }

        // ("specularnee") The connection is on
        public bool SpecularNee
        {
            get
            {
                return manifold != null && manifold.specularNee && manifold.sms != null;
            }
        }

        // The connection of SampleLdSpecularNee from the vertex of a camera subpath: its light at the vertex (the scattering at the vertex in it, with
        // the weight of the strategy), the light that it chose and the point of it
        public SampledSpectrum SpecularNeeEyeConnect(Vertex pt, Float uLight, SampledWavelengths lambda, bool polarised, out PLight arriving, out Light light,
                                              out Interaction lightPoint)
        {
            arriving = default;
            light = null;
            lightPoint = null;
            if (!SpecularNee || pt.type != VertexType.Surface || pt.bsdf == null)
            {
                return new SampledSpectrum(0f);
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(new Point3f(uLight, pt.time(), 0))));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            SampledSpectrum lit = SampleLdSpecularNee(rs, ctx, pt.si, pt.bsdf, new LightSampleContext(pt.si), uLight);
            if (!(bool)lit)
            {
                return new SampledSpectrum(0f);
            }
            if (polarised)
            {
                arriving = ctx.polar.Take(lit);
            }
            light = ctx.specularNeeLight;
            lightPoint = ctx.specularNeeLightPoint;
            return lit;
        }

        // The weight of a path of the two subpaths whose last vertices before the light are `pv` and then `ps`, where the connection of
        // SampleLdSpecularNee from `pv` takes its share of the path (SpecularNeeScatterWeight); `before`: the vertex before `pv` on the side of the camera
        public Float SpecularNeePathWeight(Vertex before, Vertex pv, Vertex ps, Light light, Vector3f toLight, SampledWavelengths lambda)
        {
            if (light == null || pv.type != VertexType.Surface || pv.bsdf == null || ps.type != VertexType.Surface || ps.bsdf == null)
            {
                return 1;
            }
            Vector3f wo = before.p() - pv.p();
            Vector3f wi = ps.p() - pv.p();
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
            return SpecularNeeScatterWeight(ctx, pv.si, scatterDensity, ps.si, light, pointLightSampler.PMF(new LightSampleContext(ps.si), light), toLight);
        }
    }
}

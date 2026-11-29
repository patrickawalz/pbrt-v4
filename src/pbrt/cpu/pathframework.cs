// (not in pbrt-v4) cpu/pathframework.cs
//
// MOCK-UP of the unified integration framework: the types and signatures only, with a sketch of a path tracer written on
// them. Nothing here is called by the renderer yet.
//
// Four layers:
//   0  volumes           VolumeSegments: the only code that touches a medium (today's Volume.Integrate / Transmittance /
//                        EmissionOver with one result type, SegmentRecord)
//   1  support           PathSupport: Advance, Occluded, Scatter, Emitted, Measure. Every integrator moves, scatters and
//                        measures through these and through nothing else
//   2  direct lighting   DirectLightSampler (one estimator) and DirectLighting (all estimators of the scene)
//   3  weights           VertexDensities per vertex and PathWeights, one function for volpath, bdpt and mlt
//
// Everything is polarised and spectral: a camera subpath carries an Importance, a light subpath a Light, everything between
// them is an Attenuation, and a measurement is Importance * Attenuation * Light.
//
// What each type replaces:
//   SubpathState        PathState (pa, pl, r_u, r_l, segU, segL, vtx)
//   SegmentRecord       the outputs in VolumeContext (r, segU, segL, vtx, walked, emissionWeight) and PolarisedGather
//   VolumeRequest       the inputs in VolumeContext
//   VolumeSegments      Volume.Integrate, Volume.Transmittance, Volume.EmissionOver
//   PathSupport         the loop of ProductionPathIntegrator.Li, PathWalk.Run, ShadowRay, ShadowTransmittance,
//                       VolumeServices and its three implementations, MeasureCameraRay
//   DirectLighting      SampleLd, ChooseLight, SampleEmission, the one-light-vertex connection of bdpt, VolumeJoint
//   PathWeights         VolumeDirectWeight, MISWeight of bdpt

using System;
using static pbrt.pbrt;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;
using PImportance = pbrt.PolarisedLightSystem.Importance;

namespace pbrt
{

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared types
    // ---------------------------------------------------------------------------------------------------------------------

    // PathEventKind Definition
    public enum PathEventKind
    {
        Surface,
        Medium,
        Escape
    }

    // SegmentTechniques Definition: for each strategy that can put the end of a segment where it is, its density over that
    // of the wavelength that sampled the segment. Zero where the strategy does not apply.
    public struct SegmentTechniques
    {
        public SampledSpectrum tracking;
        public SampledSpectrum equiangular;
        public SampledSpectrum uniform;
        public SampledSpectrum shadowAware;
        // The medium lights the segment by itself ("scattering" other than "multiple"): no other strategy owns these paths
        public bool gatheredByVolume;
    }

    // SegmentRecord Definition: what a ray crossed between two events, through every medium on it.
    public struct SegmentRecord
    {
        // The attenuation of the segment, not divided by any density
        public PAttenuation throughput;
        // The emission of the media on the segment, and the light that a volume gathered by itself, as it arrives at the
        // start of the segment
        public PLight gathered;
        // The density of the segment as it was sampled, and as it would be sampled from its other end, each relative to the
        // wavelength that sampled it
        public SampledSpectrum forward;
        public SampledSpectrum reverse;
        public SegmentTechniques techniques;
        public Float length;

        public static SegmentRecord Empty()
        {
            SegmentRecord segment = default;
            segment.throughput = PAttenuation.Identity();
            segment.gathered = PLight.Zero();
            segment.forward = new SampledSpectrum(1.0f);
            segment.reverse = new SampledSpectrum(1.0f);
            return segment;
        }
    }

    // PathEvent Definition: where a ray ends. A phase function is a BSDF (BSDF(PhaseFunction)), so the three kinds are
    // scattered, lit and weighted by the same calls.
    public struct PathEvent
    {
        public PathEventKind kind;
        // A SurfaceInteraction or a MediumInteraction; null for an escape
        public Interaction interaction;
        public BSDF bsdf;
        public Vector3f wo;
        public SegmentRecord segment;
    }

    // VertexDensities Definition: what the weight of a path needs of one vertex.
    public struct VertexDensities
    {
        // Per area or per volume at the vertex, for the wavelength that samples
        public Float forward;
        public Float reverse;
        // The same for the other wavelengths, relative to it
        public SampledSpectrum forwardRatio;
        public SampledSpectrum reverseRatio;
        public SegmentTechniques techniques;
        public bool specular;
        public bool onEmitter;
    }

    // SubpathState Definition: what a subpath carries. `mode` says which of importance and light is live.
    public struct SubpathState
    {
        public TransportMode mode;
        public PImportance importance;
        public PLight light;
        public BoundaryStack stack;
        public SampledWavelengths lambda;
        public Float time;
        public int depth;
        public bool specularBounce;
        public bool anyNonSpecularBounces;

        public void Apply(PAttenuation attenuation)
        {
            if (mode == TransportMode.Radiance)
            {
                importance *= attenuation;
            }
            else
            {
                light = attenuation * light;
            }
        }
    }

    // ScatterSample Definition: a direction drawn from the BSDF of an event.
    public struct ScatterSample
    {
        public Vector3f wi;
        // The BSDF with its cosine, not divided by the density
        public PAttenuation attenuation;
        public SampledSpectrum density;
        public SampledSpectrum reverseDensity;
        public bool specular;
        public bool transmission;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Layer 0: volumes
    // ---------------------------------------------------------------------------------------------------------------------

    // VolumeRequest Definition: what a volume is told about the ray that it is given.
    public sealed class VolumeRequest
    {
        public Ray ray;
        public Float tMax;
        public Medium medium;
        public SampledWavelengths lambda;
        public TransportMode mode;
        public int depth;
        public bool mayScatter;
        // The throughput of the path so far (spectral tracking sets its probabilities by it)
        public SampledSpectrum carried;
        public VolumeSegmentOptions segment;
        // What a volume that lights its own points calls, as any event does
        public PathSupport support;
        public DirectLighting direct;
        public SubpathState state;
    }

    // EmissionPointWeight Definition: the weight of the emission of one point of a ray against the other strategies that find
    // it (light subpaths that start in the medium, connections to its points).
    public abstract class EmissionPointWeight
    {
        public abstract Float At(Point3f point, Vector3f direction);
    }

    // VolumeSegments Definition: the volume framework as the layers above see it. The estimators, trackers, scattering
    // modes and spectral tracking are behind it, chosen by the medium's parameters as today.
    public abstract class VolumeSegments
    {
        // Follows the ray to tMax. True: a point of the medium was sampled, and the segment ends there. False: the ray
        // passed. The segment record is multiplied on, so a ray through several media accumulates.
        public abstract bool Integrate(VolumeRequest request, Sampler sampler, ref SegmentRecord segment, out MediumInteraction point);

        // The same without an event: the attenuation over [0, tMax] and its two densities, for a shadow ray
        public abstract void Transmittance(VolumeRequest request, Sampler sampler, ref SegmentRecord segment);

        // The emission over [0, tMax] into segment.gathered, each point with the weight given (null: one)
        public abstract void Emission(VolumeRequest request, Sampler sampler, EmissionPointWeight weight, ref SegmentRecord segment);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Layer 1: support functions
    // ---------------------------------------------------------------------------------------------------------------------

    // AdvanceMode Definition
    public enum AdvanceMode
    {
        // Find the next event: a surface, a point in a medium, or an escape
        Sample,
        // Go to the first surface or out of the scene and gather only (line sampling of emission)
        Gather
    }

    // PathSupport Definition: the functions that every integrator is built on. One implementation, for scenes with and
    // without media.
    public abstract class PathSupport
    {
        // The only way along a ray. Intersects, keeps the boundary stack of the state, and hands each piece of the ray
        // that is in a medium to VolumeSegments.
        public abstract PathEvent Advance(Ray ray, ref SubpathState state, Sampler sampler, AdvanceMode mode);

        // The shadow ray: Advance without an event. False: visible, and the segment is what lies between.
        public abstract bool Occluded(PathEvent from, Point3f to, SubpathState state, Sampler sampler, out SegmentRecord segment);

        // A direction from the BSDF or phase function of the event; the state crosses the boundary on a transmission.
        public abstract bool Scatter(PathEvent at, ref SubpathState state, Sampler sampler, out ScatterSample sample);

        // The BSDF or phase function of the event for a given direction, with both densities
        public abstract PAttenuation Evaluate(PathEvent at, SubpathState state, Vector3f wi, out SampledSpectrum density,
                                              out SampledSpectrum reverseDensity);

        // What the event emits towards where the ray came from: an area light, or the infinite lights for an escape
        public abstract PLight Emitted(PathEvent at, SubpathState state);

        // Russian roulette on the carried quantity; false: the path ends
        public abstract bool Continue(ref SubpathState state, Sampler sampler);

        // What the sensor is asked for ("measure", "analyser"), of a sum of Stokes vectors
        public abstract SampledSpectrum Reduce(StokesVector measured);

        // The one place where a measurement is formed
        public static StokesVector Measure(PImportance importance, PAttenuation attenuation, PLight light)
        {
            return (importance * attenuation) * light;
        }

        public static StokesVector Measure(PImportance importance, PLight light)
        {
            return importance * light;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Layer 2: direct lighting
    // ---------------------------------------------------------------------------------------------------------------------

    // DirectConnection Definition: what a direct-light sample connects to: a point of an emitter, or a whole ray that
    // gathers (line sampling of the emission of a medium).
    public struct DirectConnection
    {
        public Vector3f direction;
        public bool hasPoint;
        public Point3f point;
        public Light light;
        public Medium medium;
    }

    // DirectSample Definition: a direct-light sample in its parts.
    public struct DirectSample
    {
        public DirectConnection connection;
        // What the emitter sends towards the event (for a line sample: what the ray gathered)
        public PLight arriving;
        // The BSDF or phase function of the event for the direction
        public PAttenuation scatter;
        // The shadow ray (identity for a line sample, whose attenuation is in what it gathered)
        public PAttenuation segment;
        // The density of the sample, with the probability of its emitter, and the density with which Scatter would have
        // drawn the direction; each relative to the wavelength that samples
        public SampledSpectrum lightDensity;
        public SampledSpectrum scatterDensity;
        // A point or a direction that no other strategy finds
        public bool delta;
    }

    // DirectLightSampler Definition: one way of estimating direct light at an event.
    public abstract class DirectLightSampler
    {
        // Whether the estimator answers at this event (joint importance sampling: only in a medium)
        public abstract bool Accepts(PathEvent at);

        // Whether the emitter is one of those that the estimator covers
        public abstract bool Covers(Light light);

        // The samples for the event; the number written
        public abstract int Sample(PathEvent at, SubpathState state, Sampler sampler, PathSupport support, Span<DirectSample> samples);

        // The density with which Sample would have made the connection, for a path that was found another way
        public abstract SampledSpectrum Density(PathEvent at, SubpathState state, DirectConnection connection);

        // False: Density cannot be evaluated, and the estimator must be the only strategy for the paths it makes
        public abstract bool HasDensity();
    }

    // The estimators that exist today, and where their code is now:
    //   OneLightSampler         SampleLd of the path tracers, the one-light-vertex connection of bdpt
    //   EmissionPointSampler    VolumeEmissionLight.SampleLi ("emission_nee")
    //   EmissionLineSampler     SampleEmission / Volume.EmissionOver ("emission_fnee")
    //   JointScatterSampler     VolumeJoint
    // Later: SeveralLightsSampler, ResampledLightSampler, SpecularConnectionSampler.

    // DirectLighting Definition: every estimator of the scene. Setup assigns each emitter to its estimators and stops with
    // an error where an emitter has none, or two that cannot be weighed against each other.
    public abstract class DirectLighting
    {
        public abstract int Sample(PathEvent at, SubpathState state, Sampler sampler, PathSupport support, Span<DirectSample> samples);

        // The density of all estimators for a connection that a scattered ray found
        public abstract SampledSpectrum Density(PathEvent at, SubpathState state, DirectConnection connection);

        // Whether a scattered ray that reaches the emitter may count it (false: an estimator without a density owns it)
        public abstract bool FoundByScattering(DirectConnection connection);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Layer 3: weights
    // ---------------------------------------------------------------------------------------------------------------------

    // PathWeights Definition: the weight of a path as one strategy made it, against all strategies that could have.
    public abstract class PathWeights
    {
        // A path of a camera subpath and a light subpath, joined between their last vertices (bdpt, mlt)
        public abstract Float Connection(ReadOnlySpan<VertexDensities> camera, ReadOnlySpan<VertexDensities> light);

        // A direct-light sample at the last vertex of a camera subpath, against scattering to the emitter
        public abstract Float Direct(ReadOnlySpan<VertexDensities> camera, DirectSample sample);

        // An emitter that a scattered ray reached, against direct-light sampling of it from the vertex before
        public abstract Float Scattered(ReadOnlySpan<VertexDensities> camera, SampledSpectrum directDensity);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Sketch: a path tracer on the four layers. volpath and path are this loop; bdpt builds two subpaths with Advance and
    // Scatter and joins them with Occluded and PathWeights.Connection; mlt sits on bdpt.
    // ---------------------------------------------------------------------------------------------------------------------

    public sealed class PathTracerSketch
    {
        public PathTracerSketch(PathSupport support, DirectLighting direct, PathWeights weights, int maxDepth)
        {
            this.support = support;
            this.direct = direct;
            this.weights = weights;
            this.maxDepth = maxDepth;
        }

        public SampledSpectrum Li(Ray ray, SubpathState state, Sampler sampler)
        {
            StokesVector measured = new StokesVector(new SampledSpectrum(0.0f));
            VertexDensities[] vertices = new VertexDensities[maxDepth + 2];
            DirectSample[] samples = new DirectSample[8];
            SampledSpectrum directDensity = new SampledSpectrum(0.0f);
            int count = 0;

            while (true)
            {
                PathEvent at = support.Advance(ray, ref state, sampler, AdvanceMode.Sample);

                // What the media on the segment emitted, and what a volume gathered by itself
                measured += PathSupport.Measure(state.importance, at.segment.gathered);
                state.Apply(at.segment.throughput);

                vertices[count].techniques = at.segment.techniques;
                vertices[count].forwardRatio = at.segment.forward;
                vertices[count].reverseRatio = at.segment.reverse;
                ++count;

                // An emitter that the ray reached
                PLight emitted = support.Emitted(at, state);
                Float found = state.depth == 0 || state.specularBounce
                                  ? 1
                                  : weights.Scattered(new ReadOnlySpan<VertexDensities>(vertices, 0, count), directDensity);
                measured += PathSupport.Measure(state.importance, emitted) * new SampledSpectrum(found);

                if (at.kind == PathEventKind.Escape || state.depth >= maxDepth)
                {
                    break;
                }

                // Direct light, by whichever estimators answer at this event
                int n = direct.Sample(at, state, sampler, support, new Span<DirectSample>(samples));
                for (int i = 0; i < n; ++i)
                {
                    Float weight = weights.Direct(new ReadOnlySpan<VertexDensities>(vertices, 0, count), samples[i]);
                    StokesVector lit = PathSupport.Measure(state.importance, samples[i].scatter * samples[i].segment, samples[i].arriving);
                    measured += lit * new SampledSpectrum(weight);
                }

                // The next direction
                if (!support.Scatter(at, ref state, sampler, out ScatterSample scattered))
                {
                    break;
                }
                state.Apply(scattered.attenuation);
                state.specularBounce = scattered.specular;
                state.anyNonSpecularBounces |= !scattered.specular;
                ++state.depth;

                DirectConnection next = default;
                next.direction = scattered.wi;
                directDensity = direct.Density(at, state, next);

                if (!support.Continue(ref state, sampler))
                {
                    break;
                }
                ray = at.interaction.SpawnRay(scattered.wi);
            }

            return support.Reduce(measured);
        }

        private readonly PathSupport support;
        private readonly DirectLighting direct;
        private readonly PathWeights weights;
        private readonly int maxDepth;
    }

}

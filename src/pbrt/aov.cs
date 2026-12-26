// (not in pbrt-v4) Arbitrary output variables (AOVs): extra images that the film writes beside the beauty image, as named layers of
// the same OpenEXR file.
//
//   - geometry of the first visible surface (depth, position, normals, uv, albedo, material id, alpha, sample count),
//   - the Stokes vector of the light that the sensor sees (S0 to S3) and what comes of it (degree and angle of linear
//     polarisation, degree of circular polarisation),
//   - the radiance of light paths, selected by light path expressions (the LPEs of OSL, "C<RD>L") with the names of LuxCoreRender
//     for the usual ones ("lux:direct_diffuse", "lux:indirect_glossy", ...),
//   - the outputs of the OSL shader of the first visible surface that the shader names in its renderer_outputs.
//
// The film option is one string array:
//     Film "rgb" "string aovs" [ "depth" "normal" "stokes" "dolp" "aolp" "lux:direct_diffuse" "lpe:glass=C<RS>.*L" "osl:mask" ]

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace pbrt
{

    // AovKind Definition
    public enum AovKind
    {
        Depth,
        Position,
        GeometryNormal,
        ShadingNormal,
        UV,
        Albedo,
        MaterialId,
        Alpha,
        SampleCount,
        SampleHeat,
        StokesS0,
        StokesS1,
        StokesS2,
        StokesS3,
        DegreeOfLinearPolarisation,
        AngleOfLinearPolarisation,
        DegreeOfCircularPolarisation,
        LightPath,
        Osl,
        // (not in pbrt-v4) A map that the integrator hands over (see AovBuffer.SetLayer): one channel, the value of the pixel
        Layer
    }

    // AovDescription Definition
    public sealed class AovDescription
    {
        public AovDescription(string name, AovKind kind, int channelCount, string[] channelNames, string expression)
        {
            this.name = name;
            this.kind = kind;
            this.channelCount = channelCount;
            this.channelNames = channelNames;
            this.expression = expression;
        }

        // The name of the layer in the file
        public string name;
        public AovKind kind;
        public int channelCount;
        // The channel names without the layer ("R", "G", "B")
        public string[] channelNames;
        // The light path expression of a LightPath AOV
        public string expression;
        // Where the channels of this AOV start in the accumulated values of a pixel
        public int firstChannel;
        // The index of a LightPath AOV among the light path AOVs, of an Osl AOV among the Osl AOVs
        public int slot;
    }

    // LightPathExpression Definition
    // The events of a path are written as three characters each, the type, the direction and the lobe:
    //     camera "C__", light "L__", a scattering "S" + direction (R reflection, T transmission, V volume) + lobe (D diffuse,
    //     G glossy, S specular)
    // The expression is the one of OSL: C and L (the ends), <RD> (a scattering: direction then lobe, each a letter, "." for any,
    // [..] a set or [^..] the complement of one), "." (any event), and ( ) | * + ? for the structure.
    public sealed class LightPathExpression
    {
        public LightPathExpression(string expression)
        {
            this.expression = expression;
            string pattern = "^" + Translate(expression) + "$";
            regex = new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
        }

        public bool Matches(string events)
        {
            return regex.IsMatch(events);
        }

        public override string ToString()
        {
            return expression;
        }

        static string Translate(string expression)
        {
            StringBuilder builder = new StringBuilder();
            int position = 0;
            while (position < expression.Length)
            {
                char c = expression[position];
                if (c == ' ')
                {
                    ++position;
                }
                else if (c == 'C')
                {
                    builder.Append("(?:C__)");
                    ++position;
                }
                else if (c == 'L')
                {
                    builder.Append("(?:L__)");
                    ++position;
                }
                else if (c == '.')
                {
                    builder.Append("(?:[CL]__|S[RTV][DGS](?:'[^']*')?)");
                    ++position;
                }
                else if (c == '(')
                {
                    builder.Append("(?:");
                    ++position;
                }
                else if (c == ')' || c == '|' || c == '*' || c == '+' || c == '?')
                {
                    builder.Append(c);
                    ++position;
                }
                else if (c == '<')
                {
                    ++position;
                    string direction = ReadSet(expression, ref position, "RTV");
                    string lobe = ReadSet(expression, ref position, "DGS");
                    // the label of the lobe (the "label" keyword of an OSL closure) in quotes: the event has exactly that label
                    string label = "(?:'[^']*')?";
                    if (position < expression.Length && (expression[position] == '\'' || expression[position] == '"'))
                    {
                        char quote = expression[position];
                        int close = expression.IndexOf(quote, position + 1);
                        if (close < 0)
                        {
                            throw new ArgumentException("light path expression \"" + expression + "\": a label is not closed");
                        }
                        label = "'" + Regex.Escape(expression.Substring(position + 1, close - position - 1)) + "'";
                        position = close + 1;
                    }
                    if (position >= expression.Length || expression[position] != '>')
                    {
                        throw new ArgumentException("light path expression \"" + expression + "\": expected '>' in a scattering event");
                    }
                    ++position;
                    builder.Append("(?:S" + direction + lobe + label + ")");
                }
                else
                {
                    throw new ArgumentException("light path expression \"" + expression + "\": unexpected '" + c + "' at " + position);
                }
            }
            return builder.ToString();
        }

        // One letter, ".", or a set [..] / [^..] of letters of the alphabet, as a regular expression character class
        static string ReadSet(string expression, ref int position, string alphabet)
        {
            if (position >= expression.Length)
            {
                throw new ArgumentException("light path expression \"" + expression + "\": a scattering event is not closed");
            }
            char c = expression[position];
            if (c == '.')
            {
                ++position;
                return "[" + alphabet + "]";
            }
            if (c == '[')
            {
                ++position;
                bool negate = position < expression.Length && expression[position] == '^';
                if (negate)
                {
                    ++position;
                }
                StringBuilder letters = new StringBuilder();
                while (position < expression.Length && expression[position] != ']')
                {
                    if (alphabet.IndexOf(expression[position]) < 0)
                    {
                        throw new ArgumentException("light path expression \"" + expression + "\": '" + expression[position] + "' is not one of " + alphabet);
                    }
                    letters.Append(expression[position]);
                    ++position;
                }
                if (position >= expression.Length)
                {
                    throw new ArgumentException("light path expression \"" + expression + "\": a set is not closed");
                }
                ++position;
                if (!negate)
                {
                    return "[" + letters + "]";
                }
                StringBuilder complement = new StringBuilder();
                foreach (char letter in alphabet)
                {
                    if (letters.ToString().IndexOf(letter) < 0)
                    {
                        complement.Append(letter);
                    }
                }
                return "[" + complement + "]";
            }
            if (alphabet.IndexOf(c) < 0)
            {
                throw new ArgumentException("light path expression \"" + expression + "\": '" + c + "' is not one of " + alphabet);
            }
            ++position;
            return "[" + c + "]";
        }

        string expression;
        Regex regex;
    }

    // PathOption Definition
    // One way that a scattering can be classified for the light path AOVs: the text of its event and the share of the scattering
    // (for each wavelength) that has it
    public struct PathOption
    {
        public PathOption(string text, SampledSpectrum weight)
        {
            this.text = text;
            this.weight = weight;
        }

        public string text;
        public SampledSpectrum weight;
    }

    // AovSample Definition
    // What one camera sample records for the AOVs. The integrators fill the parts they know (everything is optional); the film adds
    // the sample to the pixel.
    public sealed unsafe class AovSample
    {
        // The sample of the camera path that this thread is tracing, for the shading of OSL surfaces (the outputs of the shader are
        // recorded at the first surface that is shaded)
        [ThreadStatic] public static AovSample Current;

        public AovSample(AovBuffer buffer)
        {
            this.buffer = buffer;
            events = new char[3 * 16];
            eventLength = 0;
            lightPathRadiance = new SampledSpectrum[buffer.LightPathCount];
            for (int i = 0; i < lightPathRadiance.Length; ++i)
            {
                lightPathRadiance[i] = new SampledSpectrum(0.0f);
            }
            oslValues = new float[buffer.OslChannelCount];
            oslSet = new bool[buffer.OslCount];
            Reset();
        }

        void Reset()
        {
            eventLength = 0;
            AppendEvent('C', '_', '_');
        }

        // The first visible surface: its geometry is recorded once
        public void SetSurface(Point3f p, Normal3f n, Normal3f ns, Point2f uv, Float depth, int materialId, SampledSpectrum albedo)
        {
            if (hit)
            {
                return;
            }
            hit = true;
            this.p = p;
            this.n = n;
            this.ns = ns;
            this.uv = uv;
            this.depth = depth;
            this.materialId = materialId;
            this.albedo = albedo;
        }

        // The light that the sensor measures as a Stokes vector (one spectrum per element, in the frame of the sensor)
        public void SetStokes(SampledSpectrum s0, SampledSpectrum s1, SampledSpectrum s2, SampledSpectrum s3)
        {
            stokesSet = true;
            this.s0 = s0;
            this.s1 = s1;
            this.s2 = s2;
            this.s3 = s3;
        }

        // The output of the shader at the first visible surface (one of the renderer_outputs of an OSL group)
        public void SetOsl(int slot, float x, float y, float z)
        {
            AovDescription description = buffer.OslDescription(slot);
            int first = buffer.OslFirstChannel(slot);
            oslValues[first] = x;
            if (description.channelCount > 1)
            {
                oslValues[first + 1] = y;
            }
            if (description.channelCount > 2)
            {
                oslValues[first + 2] = z;
            }
            oslSet[slot] = true;
        }

        // A scattering of the path: reflection or transmission, diffuse, glossy or specular. The next contributions are of the path
        // that continues after this one.
        public void AddScattering(bool transmission, bool volume, BxDFFlags lobes, string label = null)
        {
            AppendText(ScatteringText(volume ? 'V' : (transmission ? 'T' : 'R'), LobeCode(lobes), label));
        }

        // The event of a scattering as it is in the text of a path: "S", the direction (R, T or V), the lobe (D, G or S) and the label of
        // the lobe in quotes if it has one
        public static string ScatteringText(char direction, char lobe, string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return "S" + direction + lobe;
            }
            return "S" + direction + lobe + "'" + label.Replace('\'', '_') + "'";
        }

        // The options of a surface scattering for a pair of directions: the diffuse and the glossy part of each labelled lobe of the
        // BSDF, as the text of the event and the share of the value of the BSDF that it has, for each wavelength
        public static void SurfaceOptions(BSDF bsdf, Vector3f wo, Vector3f wi, bool transmission, List<PathOption> options)
        {
            options.Clear();
            List<LobePart> parts = new List<LobePart>();
            bsdf.LobeParts(wo, wi, TransportMode.Radiance, parts);
            SampledSpectrum total = new SampledSpectrum(0f);
            for (int i = 0; i < parts.Count; ++i)
            {
                total += parts[i].diffuse + parts[i].glossy;
            }
            char direction = transmission ? 'T' : 'R';
            for (int i = 0; i < parts.Count; ++i)
            {
                AddOption(options, ScatteringText(direction, 'D', parts[i].label), parts[i].diffuse, total);
                AddOption(options, ScatteringText(direction, 'G', parts[i].label), parts[i].glossy, total);
            }
            if (options.Count == 0)
            {
                options.Add(new PathOption(ScatteringText(direction, 'D', null), new SampledSpectrum(1f)));
            }
        }

        static void AddOption(List<PathOption> options, string text, SampledSpectrum value, SampledSpectrum total)
        {
            SampledSpectrum weight = new SampledSpectrum(0f);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                weight[i] = total[i] > 0 ? pbrt.Clamp(value[i] / total[i], 0, 1) : 0;
            }
            if (!(bool)weight)
            {
                return;
            }
            for (int i = 0; i < options.Count; ++i)
            {
                if (options[i].text == text)
                {
                    options[i] = new PathOption(text, options[i].weight + weight);
                    return;
                }
            }
            options.Add(new PathOption(text, weight));
        }

        // The lobe of a scattering: S where only delta lobes scatter, G where a glossy lobe does, D otherwise
        public static char LobeCode(BxDFFlags lobes)
        {
            if (pbrt.IsSpecular(lobes) && !pbrt.IsDiffuse(lobes) && !pbrt.IsGlossy(lobes))
            {
                return 'S';
            }
            if (pbrt.IsGlossy(lobes))
            {
                return 'G';
            }
            return 'D';
        }

        // A complete path given as its events (the camera "C__", the scatterings "S" + direction + lobe, the light "L__"): the
        // radiance goes to every light path AOV that the path matches. For the integrators that build the path from its vertices
        // (the bidirectional ones).
        public void AddPath(SampledSpectrum radiance, string events)
        {
            for (int i = 0; i < lightPathRadiance.Length; ++i)
            {
                if (buffer.LightPathMatches(i, events))
                {
                    lightPathRadiance[i] += radiance;
                }
            }
        }

        // The light path and Stokes parts of the sample multiplied by a factor of the radiance of the path (the weight of the camera
        // ray, the number of strategies of Metropolis light transport)
        public void Scale(Float factor)
        {
            for (int i = 0; i < lightPathRadiance.Length; ++i)
            {
                lightPathRadiance[i] = lightPathRadiance[i] * factor;
            }
            s0 = s0 * factor;
            s1 = s1 * factor;
            s2 = s2 * factor;
            s3 = s3 * factor;
        }

        public void Scale(SampledSpectrum factor)
        {
            for (int i = 0; i < lightPathRadiance.Length; ++i)
            {
                lightPathRadiance[i] = lightPathRadiance[i] * factor;
            }
            s0 = s0 * factor;
            s1 = s1 * factor;
            s2 = s2 * factor;
            s3 = s3 * factor;
        }

        // Light that the sensor measures, added to the Stokes vector of the sample (the bidirectional integrators add the strategies)
        public void AddStokes(SampledSpectrum e0, SampledSpectrum e1, SampledSpectrum e2, SampledSpectrum e3)
        {
            if (!stokesSet)
            {
                stokesSet = true;
                s0 = e0;
                s1 = e1;
                s2 = e2;
                s3 = e3;
                return;
            }
            s0 += e0;
            s1 += e1;
            s2 += e2;
            s3 += e3;
        }

        // Light of the path so far (the events added) scattered as the last event, with the light as the end of the path. The radiance
        // is added to every light path AOV whose expression the path matches. A last scattering that is not on the path yet
        // (the direction to a light sample) is given as extraScattering, a character triple, or null.
        // Light that a surface scattered toward wi from a light sample: each lobe of the BSDF with a label of its own, diffuse and
        // glossy, is an event of its own, with the share of the BSDF of the pair of directions
        public void AddSurfaceLight(SampledSpectrum radiance, bool transmission, BSDF bsdf, Vector3f wo, Vector3f wi)
        {
            if (buffer.LightPathCount == 0)
            {
                return;
            }
            List<PathOption> options = new List<PathOption>();
            SurfaceOptions(bsdf, wo, wi, transmission, options);
            for (int i = 0; i < options.Count; ++i)
            {
                SampledSpectrum part = radiance * options[i].weight;
                if ((bool)part)
                {
                    AddLight(part, options[i].text);
                }
            }
        }

        // A scattering of a surface that sampled the direction wi: a specular one is its own kind (with the label of the lobe that
        // made it); for the others the options of the pair of directions are chosen between with their shares as probabilities, the
        // light that the path finds weighted by the share over the probability, so that each kind has its unbiased part of the light
        public void AddSurfaceScattering(BSDF bsdf, Vector3f wo, Vector3f wi, bool transmission, BxDFFlags flags, string label)
        {
            if (buffer.LightPathCount == 0)
            {
                return;
            }
            if (pbrt.IsSpecular(flags))
            {
                AddScattering(transmission, false, flags, label);
                return;
            }
            List<PathOption> options = new List<PathOption>();
            SurfaceOptions(bsdf, wo, wi, transmission, options);
            if (options.Count == 1)
            {
                AppendText(options[0].text);
                return;
            }
            Float total = 0;
            for (int i = 0; i < options.Count; ++i)
            {
                total += options[i].weight.Average();
            }
            Float target = NextUniform() * total;
            Float accumulated = 0;
            int chosen = options.Count - 1;
            for (int i = 0; i < options.Count; ++i)
            {
                accumulated += options[i].weight.Average();
                if (target < accumulated)
                {
                    chosen = i;
                    break;
                }
            }
            Float probability = options[chosen].weight.Average() / total;
            AppendText(options[chosen].text);
            if (probability > 0)
            {
                pathWeight = pathWeight * options[chosen].weight / (probability * total);
            }
        }

        // The uniform number for the choice of the kind of a scattering: from a generator of its own, so the samplers of the
        // integrators (and with them the image) are not touched
        Float NextUniform()
        {
            randomState ^= randomState << 13;
            randomState ^= randomState >> 17;
            randomState ^= randomState << 5;
            return (Float)(randomState >> 8) * (1.0f / 16777216.0f);
        }

        static int nextSeed = 0x1234567;
        uint randomState = unchecked((uint)System.Threading.Interlocked.Add(ref nextSeed, unchecked((int)0x9E3779B1))) | 1u;
        SampledSpectrum pathWeight = new SampledSpectrum(1f);

        public void AddLight(SampledSpectrum radiance, bool transmission, bool volume, BxDFFlags lobes, bool hasLastScattering)
        {
            AddLight(radiance, hasLastScattering ? ScatteringText(volume ? 'V' : (transmission ? 'T' : 'R'), LobeCode(lobes), null) : null);
        }

        // Light with the text of a last scattering that is not on the path yet (null for light that nothing scattered)
        public void AddLight(SampledSpectrum radiance, string lastScattering)
        {
            if (buffer.LightPathCount == 0)
            {
                return;
            }
            int savedLength = eventLength;
            if (lastScattering != null)
            {
                AppendText(lastScattering);
            }
            AppendEvent('L', '_', '_');
            string text = new string(events, 0, eventLength);
            eventLength = savedLength;
            for (int i = 0; i < lightPathRadiance.Length; ++i)
            {
                if (buffer.LightPathMatches(i, text))
                {
                    lightPathRadiance[i] += radiance * pathWeight;
                }
            }
        }

        void AppendText(string text)
        {
            while (eventLength + text.Length > events.Length)
            {
                Array.Resize(ref events, events.Length * 2);
            }
            text.CopyTo(0, events, eventLength, text.Length);
            eventLength += text.Length;
        }

        void AppendEvent(char type, char direction, char lobe)
        {
            if (eventLength + 3 > events.Length)
            {
                Array.Resize(ref events, events.Length * 2);
            }
            events[eventLength++] = type;
            events[eventLength++] = direction;
            events[eventLength++] = lobe;
        }

        public AovBuffer buffer;
        public bool hit;
        // (Kulla 2017) A volume at the first scattering of the camera path counts as opaque for the alpha, and the amount of
        // the camera ray that a volume holds out (the background visibility, volumeholdout.cs) is taken from it: alpha is
        // one minus the held out amount where something is seen
        public bool volumeHit;
        public Float holdout;

        public void SetVolumeHit()
        {
            volumeHit = true;
        }

        public void AddHoldout(Float amount)
        {
            holdout += amount;
        }
        public Point3f p;
        public Normal3f n, ns;
        public Point2f uv;
        public Float depth;
        public int materialId;
        public SampledSpectrum albedo;
        public bool stokesSet;
        public SampledSpectrum s0, s1, s2, s3;
        public SampledSpectrum[] lightPathRadiance;
        public bool oslRecorded;
        public float[] oslValues;
        public bool[] oslSet;
        char[] events;
        int eventLength;
    }

    // AovCapture Definition
    // The first visible surface of a camera path, for the integrators that do not have the code of pbrt's PathIntegrator inline
    public static unsafe class AovCapture
    {
        // (not in pbrt-v4) The geometry AOVs (depth, normals, albedo, alpha, material id, ...) of a film whose integrator has no camera
        // ray of a pixel (the ones that splat: Metropolis light transport, the light tracer): each pixel gets a few camera rays of its
        // own, which find the first visible surface (the materials that bound a medium are skipped)
        public static void GeometryPass(Integrator integrator, Camera camera, int samplesPerPixel)
        {
            Film film = camera.GetFilm();
            AovBuffer aovBuffer = film.GetAovBuffer();
            if (aovBuffer == null || !aovBuffer.NeedsGeometry)
            {
                return;
            }
            ThreadLocal<ScratchBuffer> geometryScratchBuffers =
                new ThreadLocal<ScratchBuffer>(() => new ScratchBuffer());
            pbrt.ParallelFor2D(film.PixelBounds(), (Bounds2i tileBounds) =>
            {
                ScratchBuffer scratchBuffer = geometryScratchBuffers.Get();
                IndependentSampler geometrySampler = new IndependentSampler(samplesPerPixel, 11);
                foreach (Point2i pPixel in tileBounds)
                {
                    for (int sampleIndex = 0; sampleIndex < samplesPerPixel; ++sampleIndex)
                    {
                        geometrySampler.StartPixelSample(pPixel, sampleIndex);
                        SampledWavelengths lambda = film.SampleWavelengths(geometrySampler.Get1D());
                        CameraSample cameraSample = pbrt.GetCameraSample(geometrySampler, pPixel, film.GetFilter());
                        pstd.optional<CameraRayDifferential> cameraRay = camera.GenerateRayDifferential(cameraSample, ref lambda);
                        VisibleSurface visibleSurface = new VisibleSurface();
                        visibleSurface.aov = aovBuffer.CreateSample();
                        if (cameraRay)
                        {
                            RayDifferential ray = cameraRay.value().ray;
                            for (int skip = 0; skip < 64; ++skip)
                            {
                                pstd.optional<ShapeIntersection> shapeIntersection = integrator.Intersect(new Ray(ray));
                                if (!shapeIntersection)
                                {
                                    break;
                                }
                                SurfaceInteraction isect = shapeIntersection.value().intr;
                                BSDF bsdf = isect.GetBSDF(ray, ref lambda, camera, scratchBuffer, geometrySampler);
                                if (!bsdf)
                                {
                                    isect.SkipIntersection(ref ray, shapeIntersection.value().tHit);
                                    continue;
                                }
                                Surface(visibleSurface, isect, bsdf, lambda, shapeIntersection.value().tHit);
                                if (aovBuffer.NeedsAlbedo && IsSmoothTransmissive(bsdf.Flags()))
                                {
                                    visibleSurface.aov.albedo = AlbedoBehind(integrator, camera, ray, isect, bsdf, lambda, scratchBuffer, geometrySampler);
                                }
                                break;
                            }
                        }
                        aovBuffer.AddSample(pPixel, visibleSurface.aov, cameraSample.filterWeight, film, lambda);
                        scratchBuffer.Reset();
                    }
                }
            });
        }

        // (not in pbrt-v4) A surface that only reflects and refracts in the mirror direction and lets light through (smooth glass, water)
        private static bool IsSmoothTransmissive(BxDFFlags flags)
        {
            return pbrt.IsTransmissive(flags) && !pbrt.IsNonSpecular(flags);
        }

        // (not in pbrt-v4) The albedo of a pixel whose first surface is smooth glass or water is that of what is seen through it, as it is
        // for the albedo that a denoiser is given: the ray goes on through the surfaces that are smooth and transmissive (up to eight) and
        // the albedo is that of the first that is not. A ray that is lost (it leaves the scene) gives white
        private static SampledSpectrum AlbedoBehind(Integrator integrator, Camera camera, RayDifferential ray, SurfaceInteraction isect, BSDF bsdf,
                                                    SampledWavelengths lambda, ScratchBuffer scratchBuffer, Sampler sampler)
        {
            Float[] ucRho = new Float[]
            {
                0.75741637f, 0.37870818f, 0.7083487f, 0.18935409f, 0.9149363f, 0.35417435f, 0.5990858f, 0.09467703f,
                0.8578725f, 0.45746812f, 0.686759f, 0.17708716f, 0.9674518f, 0.2995429f, 0.5083201f, 0.047338516f
            };
            Point2f[] uRho = new Point2f[]
            {
                new Point2f(0.855985f, 0.570367f), new Point2f(0.381823f, 0.851844f), new Point2f(0.285328f, 0.764262f),
                new Point2f(0.733380f, 0.114073f), new Point2f(0.542663f, 0.344465f), new Point2f(0.127274f, 0.414848f),
                new Point2f(0.964700f, 0.947162f), new Point2f(0.594089f, 0.643463f), new Point2f(0.095109f, 0.170369f),
                new Point2f(0.825444f, 0.263359f), new Point2f(0.429467f, 0.454469f), new Point2f(0.244460f, 0.816459f),
                new Point2f(0.756135f, 0.731258f), new Point2f(0.516165f, 0.152852f), new Point2f(0.180888f, 0.214174f),
                new Point2f(0.898579f, 0.503897f)
            };
            RayDifferential current = ray;
            SurfaceInteraction at = isect;
            BSDF surface = bsdf;
            for (int step = 0; step < 8; ++step)
            {
                pstd.optional<BSDFSample> through = surface.Sample_f(at.wo, 0.5f, new Point2f(0.5f, 0.5f), TransportMode.Radiance,
                                                                     BxDFReflTransFlags.Transmission);
                if (!through)
                {
                    break;
                }
                current = at.SpawnRay(current, surface, through.value().wi, through.value().flags, through.value().eta);
                pstd.optional<ShapeIntersection> next = integrator.Intersect(new Ray(current));
                if (!next)
                {
                    break;
                }
                at = next.value().intr;
                surface = at.GetBSDF(current, ref lambda, camera, scratchBuffer, sampler);
                if (!surface)
                {
                    // (the surface of a medium: through it, on the same ray)
                    at.SkipIntersection(ref current, next.value().tHit);
                    next = integrator.Intersect(new Ray(current));
                    if (!next)
                    {
                        break;
                    }
                    at = next.value().intr;
                    surface = at.GetBSDF(current, ref lambda, camera, scratchBuffer, sampler);
                    if (!surface)
                    {
                        break;
                    }
                }
                if (!IsSmoothTransmissive(surface.Flags()))
                {
                    return surface.rho(at.wo, ucRho, uRho);
                }
            }
            return new SampledSpectrum(1f);
        }

        // Records the surface the first time it is given one (the albedo is estimated as pbrt's PathIntegrator does)
        public static void Surface(VisibleSurface visibleSurface, SurfaceInteraction isect, BSDF bsdf, SampledWavelengths lambda,
                                   Float tHit)
        {
            if (visibleSurface == null || visibleSurface.aov == null || visibleSurface.aov.hit)
            {
                return;
            }
            Float[] ucRho = new Float[]
            {
                0.75741637f, 0.37870818f, 0.7083487f, 0.18935409f, 0.9149363f, 0.35417435f, 0.5990858f, 0.09467703f,
                0.8578725f, 0.45746812f, 0.686759f, 0.17708716f, 0.9674518f, 0.2995429f, 0.5083201f, 0.047338516f
            };
            Point2f[] uRho = new Point2f[]
            {
                new Point2f(0.855985f, 0.570367f), new Point2f(0.381823f, 0.851844f), new Point2f(0.285328f, 0.764262f),
                new Point2f(0.733380f, 0.114073f), new Point2f(0.542663f, 0.344465f), new Point2f(0.127274f, 0.414848f),
                new Point2f(0.964700f, 0.947162f), new Point2f(0.594089f, 0.643463f), new Point2f(0.095109f, 0.170369f),
                new Point2f(0.825444f, 0.263359f), new Point2f(0.429467f, 0.454469f), new Point2f(0.244460f, 0.816459f),
                new Point2f(0.756135f, 0.731258f), new Point2f(0.516165f, 0.152852f), new Point2f(0.180888f, 0.214174f),
                new Point2f(0.898579f, 0.503897f)
            };
            SampledSpectrum albedo = visibleSurface.aov.buffer.NeedsAlbedo ? bsdf.rho(isect.wo, ucRho, uRho) : new SampledSpectrum(0f);
            visibleSurface.Assign(new VisibleSurface(isect, albedo, lambda));
            visibleSurface.RecordAov(tHit);
        }
    }

    // AovBuffer Definition
    // The accumulated AOVs of the pixels of a film. A pixel is added to by one thread at a time (the same rule as the pixels of the
    // film), so no locks are needed.
    public sealed unsafe class AovBuffer
    {
        public AovBuffer(Bounds2i pixelBounds, List<string> requests)
        {
            this.pixelBounds = pixelBounds;
            Vector2i diagonal = pixelBounds.Diagonal();
            width = diagonal.x;
            height = diagonal.y;
            descriptions = new List<AovDescription>();
            lightPathExpressions = new List<LightPathExpression>();
            oslDescriptions = new List<AovDescription>();
            materialNames = new List<string>();

            foreach (string request in requests)
            {
                AddRequest(request);
            }

            // The Stokes elements are accumulated whenever one of the polarisation AOVs is asked for
            needsStokes = false;
            foreach (AovDescription description in descriptions)
            {
                if (description.kind >= AovKind.StokesS0 && description.kind <= AovKind.DegreeOfCircularPolarisation)
                {
                    needsStokes = true;
                }
            }
            if (needsStokes)
            {
                stokesFirstChannel = totalChannels;
                totalChannels += 12;
            }

            int pixelCount = width * height;
            splatChannels = 3 * lightPathExpressions.Count + (needsStokes ? 12 : 0);
            splatSums = new double[(long)pixelCount * splatChannels];
            sums = new double[(long)pixelCount * totalChannels];
            weightSum = new double[pixelCount];
            hitWeightSum = new double[pixelCount];
            alphaWeightSum = new double[pixelCount];
            nearestDepth = new float[pixelCount];
            sampleCount = new int[pixelCount];
            splatCount = new int[pixelCount];
            for (int i = 0; i < pixelCount; ++i)
            {
                nearestDepth[i] = float.PositiveInfinity;
            }
        }

        // The buffer for the "aovs" option of a film, or null where there is none. The beauty image and the AOVs are layers of one
        // OpenEXR file, so a film with AOVs only writes to an EXR file.
        public static AovBuffer Create(ParameterDictionary parameters, string filename, Bounds2i pixelBounds, FileLoc loc)
        {
            List<string> requests = parameters.GetStringArray("aovs");
            if (requests != null)
            {
                // ("pixel_variance" is the variance layer of the film, which the film itself writes: it is not an AOV of the buffer)
                requests = requests.FindAll((string request) => !IsPixelVarianceRequest(request));
            }
            if (requests == null || requests.Count == 0)
            {
                return null;
            }
            if (!pbrt.HasExtension(filename, "exr"))
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: AOVs can only be written to an EXR file.", filename));
            }
            return new AovBuffer(pixelBounds, requests);
        }

        // (not in pbrt-v4) The name that asks the film for its layer of the variance of the mean of every pixel ("Variance.R", "Variance.G", "Variance.B"),
        // as the other layers are asked for in "aovs": without it the variance is neither calculated nor written
        public static bool IsPixelVarianceRequest(string request)
        {
            string lower = request.ToLowerInvariant();
            return lower == "pixel_variance" || lower == "film_variance";
        }

        public static bool WantsPixelVariance(ParameterDictionary parameters)
        {
            List<string> requests = parameters.GetStringArray("aovs");
            return requests != null && requests.Exists(IsPixelVarianceRequest);
        }

        // The filter of the film, for the splats of the camera connections of the bidirectional integrators
        public void SetFilter(Filter filter)
        {
            this.filter = filter;
            filterIntegral = filter.Integral();
        }

        // Adds a sample that has no pixel of its own (a connection to the camera of a bidirectional integrator) at the film point p,
        // as Film.AddSplat does: the light path and Stokes parts of the sample are spread by the filter of the film. The geometry of
        // a splat is not known (it is of the camera ray of another pixel): it is not added.
        public void AddSplat(Point2f p, AovSample sample, Film film, SampledWavelengths lambda, Float scale = 1)
        {
            if (splatChannels == 0)
            {
                return;
            }
            Point2f pDiscrete = p + new Vector2f(0.5f, 0.5f);
            Vector2f radius = filter.Radius();
            Bounds2i splatBounds = new Bounds2i((Point2i)pbrt.Floor(pDiscrete - radius),
                                                (Point2i)pbrt.Floor(pDiscrete + radius) + new Vector2i(1, 1));
            splatBounds = pbrt.Intersect(splatBounds, pixelBounds);
            RGB[] values = new RGB[LightPathCount + (needsStokes ? 4 : 0)];
            for (int i = 0; i < LightPathCount; ++i)
            {
                values[i] = film.ToOutputRGB(sample.lightPathRadiance[i], lambda);
            }
            if (needsStokes && sample.stokesSet)
            {
                values[LightPathCount] = film.ToOutputRGB(sample.s0, lambda);
                values[LightPathCount + 1] = film.ToOutputRGB(sample.s1, lambda);
                values[LightPathCount + 2] = film.ToOutputRGB(sample.s2, lambda);
                values[LightPathCount + 3] = film.ToOutputRGB(sample.s3, lambda);
            }
            if (film.SplatsJittered && SplatJitterMemory.Valid && SplatJitterMemory.P.x == p.x && SplatJitterMemory.P.y == p.y)
            {
                // (the film put the sample in one pixel, with a weight: so do the light paths, or the images of one sample would not be the same)
                Point2i pixelJittered = SplatJitterMemory.Pixel;
                if (pbrt.InsideExclusive(pixelJittered, pixelBounds) && SplatJitterMemory.Weight != 0)
                {
                    long jitterIndex = (long)((pixelJittered.y - pixelBounds.pMin.y) * width + (pixelJittered.x - pixelBounds.pMin.x)) * splatChannels;
                    for (int v = 0; v < values.Length; ++v)
                    {
                        AtomicAdd(ref splatSums[jitterIndex + 3 * v], scale * SplatJitterMemory.Weight * values[v].r);
                        AtomicAdd(ref splatSums[jitterIndex + 3 * v + 1], scale * SplatJitterMemory.Weight * values[v].g);
                        AtomicAdd(ref splatSums[jitterIndex + 3 * v + 2], scale * SplatJitterMemory.Weight * values[v].b);
                    }
                }
                return;
            }
            foreach (Point2i pi in splatBounds)
            {
                Float weight = filter.Evaluate((Point2f)(p - (Point2f)pi - new Vector2f(0.5f, 0.5f)));
                if (weight == 0)
                {
                    continue;
                }
                long baseIndex = (long)((pi.y - pixelBounds.pMin.y) * width + (pi.x - pixelBounds.pMin.x)) * splatChannels;
                for (int v = 0; v < values.Length; ++v)
                {
                    AtomicAdd(ref splatSums[baseIndex + 3 * v], scale * weight * values[v].r);
                    AtomicAdd(ref splatSums[baseIndex + 3 * v + 1], scale * weight * values[v].g);
                    AtomicAdd(ref splatSums[baseIndex + 3 * v + 2], scale * weight * values[v].b);
                }
            }
        }

        static void AtomicAdd(ref double target, double value)
        {
            double initial, computed;
            do
            {
                initial = target;
                computed = initial + value;
            }
            while (System.Threading.Interlocked.CompareExchange(ref target, computed, initial) != initial);
        }

        public int LightPathCount { get { return lightPathExpressions.Count; } }
        public int OslCount { get { return oslDescriptions.Count; } }
        public int OslChannelCount { get; private set; }
        public bool NeedsStokes { get { return needsStokes; } }
        public bool NeedsGeometry { get; private set; }
        // (not in pbrt-v4) Whether an AOV is the albedo (its estimate is 16 samples of the BSDF at each sample, of a pearlescent surface, say, a lot)
        public bool NeedsAlbedo { get; private set; }
        public int Count { get { return descriptions.Count; } }

        public AovSample CreateSample()
        {
            return new AovSample(this);
        }

        public bool LightPathMatches(int index, string events)
        {
            return lightPathExpressions[index].Matches(events);
        }

        public AovDescription OslDescription(int slot)
        {
            return oslDescriptions[slot];
        }

        public int OslFirstChannel(int slot)
        {
            return oslFirstChannels[slot];
        }

        // The slot of the OSL output of this name, or -1 where no AOV asks for it
        public int FindOslSlot(string name)
        {
            for (int i = 0; i < oslDescriptions.Count; ++i)
            {
                if (oslDescriptions[i].name == "osl." + name)
                {
                    return i;
                }
            }
            return -1;
        }

        // The ids of materials are their positions in the scene (the unnamed ones first, then the named ones in the order of the
        // file); a surface with no material has id 0
        public void RegisterMaterials(List<Material> materials, IEnumerable<KeyValuePair<string, Material>> namedMaterials)
        {
            materialIds = new Dictionary<Material, int>();
            materialNames.Clear();
            materialNames.Add("(none)");
            foreach (Material material in materials)
            {
                if (material != null && !materialIds.ContainsKey(material))
                {
                    materialIds[material] = materialNames.Count;
                    materialNames.Add("material " + materialNames.Count);
                }
            }
            foreach (KeyValuePair<string, Material> named in namedMaterials)
            {
                if (named.Value != null && !materialIds.ContainsKey(named.Value))
                {
                    materialIds[named.Value] = materialNames.Count;
                    materialNames.Add(named.Key);
                }
            }
        }

        public int MaterialId(Material material)
        {
            if (material == null || materialIds == null)
            {
                return 0;
            }
            int id;
            if (materialIds.TryGetValue(material, out id))
            {
                return id;
            }
            return 0;
        }

        public List<string> MaterialLegend()
        {
            return materialNames;
        }

        // Adds a camera sample of weight weight to the pixel p. toRGB converts a spectrum to the output colour space (the film's).
        public void AddSample(Point2i p, AovSample sample, Float weight, Film film, SampledWavelengths lambda)
        {
            int pixel = (p.y - pixelBounds.pMin.y) * width + (p.x - pixelBounds.pMin.x);
            long baseIndex = (long)pixel * totalChannels;
            weightSum[pixel] += weight;
            ++sampleCount[pixel];
            System.Threading.Interlocked.Increment(ref totalCounted);

            if (sample.hit)
            {
                hitWeightSum[pixel] += weight;
            }
            if (sample.hit || sample.volumeHit)
            {
                alphaWeightSum[pixel] += weight;
            }
            alphaWeightSum[pixel] -= weight * sample.holdout;

            foreach (AovDescription description in descriptions)
            {
                long channel = baseIndex + description.firstChannel;
                switch (description.kind)
                {
                case AovKind.Depth:
                    if (sample.hit)
                    {
                        sums[channel] += weight * sample.depth;
                    }
                    break;
                case AovKind.Position:
                    if (sample.hit)
                    {
                        sums[channel] += weight * sample.p.x;
                        sums[channel + 1] += weight * sample.p.y;
                        sums[channel + 2] += weight * sample.p.z;
                    }
                    break;
                case AovKind.GeometryNormal:
                    if (sample.hit)
                    {
                        sums[channel] += weight * sample.n.x;
                        sums[channel + 1] += weight * sample.n.y;
                        sums[channel + 2] += weight * sample.n.z;
                    }
                    break;
                case AovKind.ShadingNormal:
                    if (sample.hit)
                    {
                        sums[channel] += weight * sample.ns.x;
                        sums[channel + 1] += weight * sample.ns.y;
                        sums[channel + 2] += weight * sample.ns.z;
                    }
                    break;
                case AovKind.UV:
                    if (sample.hit)
                    {
                        sums[channel] += weight * sample.uv.x;
                        sums[channel + 1] += weight * sample.uv.y;
                    }
                    break;
                case AovKind.Albedo:
                    if (sample.hit)
                    {
                        // (a spectrum of reflectance 1 gives the sensor the integral of the matching function, 106.86: it is divided by that, so that
                        // a white surface is 1, as the radiance of a light of a luminance of 1 is)
                        RGB albedo = film.ToOutputRGB(sample.albedo, lambda) / pbrt.CIE_Y_integral;
                        sums[channel] += weight * albedo.r;
                        sums[channel + 1] += weight * albedo.g;
                        sums[channel + 2] += weight * albedo.b;
                    }
                    break;
                case AovKind.MaterialId:
                    // An identifier cannot be averaged: the value of the sample nearest to the camera is kept
                    if (sample.hit && sample.depth < nearestDepth[pixel])
                    {
                        nearestDepth[pixel] = sample.depth;
                        sums[channel] = sample.materialId;
                    }
                    break;
                case AovKind.LightPath:
                {
                    RGB radiance = film.ToOutputRGB(sample.lightPathRadiance[description.slot], lambda);
                    sums[channel] += weight * radiance.r;
                    sums[channel + 1] += weight * radiance.g;
                    sums[channel + 2] += weight * radiance.b;
                    break;
                }
                case AovKind.Osl:
                    if (sample.oslSet[description.slot])
                    {
                        int first = oslFirstChannels[description.slot];
                        for (int c = 0; c < description.channelCount; ++c)
                        {
                            sums[channel + c] += weight * sample.oslValues[first + c];
                        }
                    }
                    break;
                }
            }

            if (needsStokes && sample.stokesSet)
            {
                long channel = baseIndex + stokesFirstChannel;
                AddSpectrum(channel, weight, sample.s0, film, lambda);
                AddSpectrum(channel + 3, weight, sample.s1, film, lambda);
                AddSpectrum(channel + 6, weight, sample.s2, film, lambda);
                AddSpectrum(channel + 9, weight, sample.s3, film, lambda);
            }
        }

        void AddSpectrum(long channel, Float weight, SampledSpectrum value, Film film, SampledWavelengths lambda)
        {
            RGB rgb = film.ToOutputRGB(value, lambda);
            sums[channel] += weight * rgb.r;
            sums[channel + 1] += weight * rgb.g;
            sums[channel + 2] += weight * rgb.b;
        }

        // (not in pbrt-v4) The map of a layer AOV ("variance" and so on): one value for every pixel of the film, row after row. The
        // integrator replaces the whole array, so a film thread that reads it sees the one map or the other.
        public void SetLayer(string name, float[] map)
        {
            lock (layerMaps)
            {
                layerMaps[name] = map;
            }
        }

        public bool HasLayer(string name)
        {
            foreach (AovDescription description in descriptions)
            {
                if (description.kind == AovKind.Layer && description.name == name)
                {
                    return true;
                }
            }
            return false;
        }

        readonly Dictionary<string, float[]> layerMaps = new Dictionary<string, float[]>();

        // The names of the channels of the file, in the order that WritePixel gives their values
        public List<string> ChannelNames()
        {
            List<string> names = new List<string>();
            foreach (AovDescription description in descriptions)
            {
                foreach (string channelName in description.channelNames)
                {
                    names.Add(description.name + "." + channelName);
                }
            }
            return names;
        }

        // The final values of the channels of a pixel
        public void WritePixel(Point2i p, Float[] values, int offset, Float splatScale = 1)
        {
            int pixel = (p.y - pixelBounds.pMin.y) * width + (p.x - pixelBounds.pMin.x);
            long baseIndex = (long)pixel * totalChannels;
            long splatBase = (long)pixel * splatChannels;
            double hitWeight = hitWeightSum[pixel];
            double totalWeight = weightSum[pixel];
            int at = offset;

            foreach (AovDescription description in descriptions)
            {
                long channel = baseIndex + description.firstChannel;
                switch (description.kind)
                {
                case AovKind.Depth:
                case AovKind.Position:
                case AovKind.UV:
                case AovKind.Albedo:
                case AovKind.Osl:
                    for (int c = 0; c < description.channelCount; ++c)
                    {
                        values[at++] = hitWeight > 0 ? (Float)(sums[channel + c] / hitWeight) : 0;
                    }
                    break;
                case AovKind.GeometryNormal:
                case AovKind.ShadingNormal:
                {
                    // The average of unit vectors, made a unit vector again
                    Vector3f normal = new Vector3f((Float)sums[channel], (Float)sums[channel + 1], (Float)sums[channel + 2]);
                    Float length = pbrt.Length(normal);
                    if (length > 0)
                    {
                        normal /= length;
                    }
                    values[at++] = normal.x;
                    values[at++] = normal.y;
                    values[at++] = normal.z;
                    break;
                }
                case AovKind.MaterialId:
                    values[at++] = (Float)sums[channel];
                    break;
                case AovKind.Alpha:
                    values[at++] = totalWeight > 0 ? (Float)(alphaWeightSum[pixel] / totalWeight) : 0;
                    break;
                case AovKind.SampleHeat:
                {
                    Float count = countsSplats ? System.Threading.Volatile.Read(ref splatCount[pixel]) : (countsPixelSamples ? System.Threading.Volatile.Read(ref countedSamples[pixel]) : sampleCount[pixel]);
                    Float mean = (Float)(System.Threading.Interlocked.Read(ref totalCounted) / (double)Math.Max(1, width * height));
                    Float t = mean > 0 && count > 0 ? Math.Clamp(0.5f + 0.5f * MathF.Log(count / mean) / MathF.Log(HeatRange), 0f, 1f) : 0f;
                    HeatColour(t, out values[at], out values[at + 1], out values[at + 2]);
                    at += 3;
                    break;
                }
                case AovKind.SampleCount:
                    // (the integrators that splat count the states that went to the pixel: the camera samples of the geometry pass are
                    // the same few in every pixel, and say nothing of where the render went)
                    values[at++] = countsSplats ? System.Threading.Volatile.Read(ref splatCount[pixel]) : (countsPixelSamples ? System.Threading.Volatile.Read(ref countedSamples[pixel]) : sampleCount[pixel]);
                    break;
                case AovKind.Layer:
                {
                    for (int c = 0; c < description.channelCount; ++c)
                    {
                        float[] map;
                        lock (layerMaps)
                        {
                            layerMaps.TryGetValue(description.channelCount == 1 ? description.name : description.name + "." + description.channelNames[c], out map);
                        }
                        values[at++] = map != null && pixel < map.Length ? map[pixel] : 0;
                    }
                    break;
                }
                case AovKind.LightPath:
                    for (int c = 0; c < 3; ++c)
                    {
                        values[at++] = (totalWeight > 0 ? (Float)(sums[channel + c] / totalWeight) : 0) +
                                       SplatValue(splatBase + 3 * description.slot + c, splatScale);
                    }
                    break;
                case AovKind.StokesS0:
                case AovKind.StokesS1:
                case AovKind.StokesS2:
                case AovKind.StokesS3:
                {
                    int element = description.kind - AovKind.StokesS0;
                    for (int c = 0; c < 3; ++c)
                    {
                        values[at++] = StokesValue(baseIndex, splatBase, splatScale, element, c, totalWeight);
                    }
                    break;
                }
                case AovKind.DegreeOfLinearPolarisation:
                    for (int c = 0; c < 3; ++c)
                    {
                        Float s0 = StokesValue(baseIndex, splatBase, splatScale, 0, c, totalWeight);
                        Float s1 = StokesValue(baseIndex, splatBase, splatScale, 1, c, totalWeight);
                        Float s2 = StokesValue(baseIndex, splatBase, splatScale, 2, c, totalWeight);
                        values[at++] = s0 > 0 ? std.sqrt(s1 * s1 + s2 * s2) / s0 : 0;
                    }
                    break;
                case AovKind.AngleOfLinearPolarisation:
                    for (int c = 0; c < 3; ++c)
                    {
                        Float s1 = StokesValue(baseIndex, splatBase, splatScale, 1, c, totalWeight);
                        Float s2 = StokesValue(baseIndex, splatBase, splatScale, 2, c, totalWeight);
                        values[at++] = 0.5f * MathF.Atan2(s2, s1);
                    }
                    break;
                case AovKind.DegreeOfCircularPolarisation:
                    for (int c = 0; c < 3; ++c)
                    {
                        Float s0 = StokesValue(baseIndex, splatBase, splatScale, 0, c, totalWeight);
                        Float s3 = StokesValue(baseIndex, splatBase, splatScale, 3, c, totalWeight);
                        values[at++] = s0 > 0 ? s3 / s0 : 0;
                    }
                    break;
                }
            }
        }

        Float StokesValue(long baseIndex, long splatBase, Float splatScale, int element, int c, double totalWeight)
        {
            Float value = totalWeight > 0 ? (Float)(sums[baseIndex + stokesFirstChannel + 3 * element + c] / totalWeight) : 0;
            return value + SplatValue(splatBase + 3 * LightPathCount + 3 * element + c, splatScale);
        }

        Float SplatValue(long index, Float splatScale)
        {
            return splatScale * (Float)(splatSums[index] / filterIntegral);
        }

        // The AOVs that a request names
        void AddRequest(string request)
        {
            string text = request.Trim();
            string lower = text.ToLowerInvariant();
            string[] rgb = { "R", "G", "B" };
            string[] xyz = { "X", "Y", "Z" };
            switch (lower)
            {
            case "depth":
                AddDescription(new AovDescription("depth", AovKind.Depth, 1, new string[] { "Z" }, null));
                NeedsGeometry = true;
                return;
            case "position":
                AddDescription(new AovDescription("position", AovKind.Position, 3, xyz, null));
                NeedsGeometry = true;
                return;
            case "normal":
            case "geometry_normal":
                AddDescription(new AovDescription("geometry_normal", AovKind.GeometryNormal, 3, xyz, null));
                NeedsGeometry = true;
                return;
            case "shading_normal":
                AddDescription(new AovDescription("shading_normal", AovKind.ShadingNormal, 3, xyz, null));
                NeedsGeometry = true;
                return;
            case "uv":
                AddDescription(new AovDescription("uv", AovKind.UV, 2, new string[] { "U", "V" }, null));
                NeedsGeometry = true;
                return;
            case "albedo":
                AddDescription(new AovDescription("albedo", AovKind.Albedo, 3, rgb, null));
                NeedsAlbedo = true;
                NeedsGeometry = true;
                return;
            case "material_id":
                AddDescription(new AovDescription("material_id", AovKind.MaterialId, 1, new string[] { "id" }, null));
                NeedsGeometry = true;
                return;
            case "alpha":
                AddDescription(new AovDescription("alpha", AovKind.Alpha, 1, new string[] { "A" }, null));
                return;
            case "variance":
            case "firefly":
            case "noise_importance":
            case "tail_importance":
            case "user_mask":
            case "painted_mask":
            case "importance":
            case "target_importance":
            case "mlt_variance":
            case "mlt_firefly":
            case "mlt_noise_importance":
            case "mlt_tail_importance":
            case "mlt_user_mask":
            case "mlt_painted_mask":
            case "mlt_importance":
                // (not in pbrt-v4) The maps of the noise-aware mlt: the variance that the importance follows, the pixels that the firefly mask flags,
                // the weights of the noise and of the tail stages (with the mask the user painted mixed in) and the mask
                // ("importance", once "mlt_importance", is the weight of the whole mix of the pilot, noise and tail stages, in grey)
                AddDescription(new AovDescription(lower.StartsWith("mlt_") ? lower.Substring(4) : lower, AovKind.Layer, 1, new string[] { "V" }, null));
                return;
            case "samplecount":
            case "sample_count":
                AddDescription(new AovDescription("sample_count", AovKind.SampleCount, 1, new string[] { "N" }, null));
                return;
            case "sampleheat":
            case "sample_heat":
                // (not in pbrt-v4) The sample count of every pixel as a heat map, blue (few) through green and yellow to red (many), on a logarithmic
                // scale around the mean count of the film (which is a green-yellow): a render with the same count everywhere is that colour all over
                AddDescription(new AovDescription("sample_heat", AovKind.SampleHeat, 3, rgb, null));
                return;
            case "stokes":
                AddDescription(new AovDescription("stokes.S0", AovKind.StokesS0, 3, rgb, null));
                AddDescription(new AovDescription("stokes.S1", AovKind.StokesS1, 3, rgb, null));
                AddDescription(new AovDescription("stokes.S2", AovKind.StokesS2, 3, rgb, null));
                AddDescription(new AovDescription("stokes.S3", AovKind.StokesS3, 3, rgb, null));
                return;
            case "dolp":
                AddDescription(new AovDescription("dolp", AovKind.DegreeOfLinearPolarisation, 3, rgb, null));
                return;
            case "aolp":
                AddDescription(new AovDescription("aolp", AovKind.AngleOfLinearPolarisation, 3, rgb, null));
                return;
            case "docp":
                AddDescription(new AovDescription("docp", AovKind.DegreeOfCircularPolarisation, 3, rgb, null));
                return;
            }

            if (lower.StartsWith("lux:"))
            {
                string name = lower.Substring(4);
                string expression = LuxExpression(name);
                if (expression == null)
                {
                    pbrt.ErrorExit("Film AOV \"" + text + "\": unknown LuxCore light path AOV. Known: " + string.Join(", ", LuxNames()));
                }
                AddLightPath("lux." + name, expression);
                return;
            }
            if (lower.StartsWith("lpe:"))
            {
                string body = text.Substring(4);
                int equals = body.IndexOf('=');
                if (equals <= 0)
                {
                    pbrt.ErrorExit("Film AOV \"" + text + "\": a light path expression AOV is \"lpe:name=expression\".");
                }
                AddLightPath("lpe." + body.Substring(0, equals), body.Substring(equals + 1));
                return;
            }
            if (lower.StartsWith("osl:") || lower.StartsWith("oslf:"))
            {
                // "osl:name" is a colour, a vector, a point or a normal of three components, "oslf:name" a float or an int
                bool scalar = lower.StartsWith("oslf:");
                string name = text.Substring(scalar ? 5 : 4);
                AovDescription description = new AovDescription("osl." + name, AovKind.Osl, scalar ? 1 : 3,
                                                                scalar ? new string[] { "V" } : rgb, null);
                description.slot = oslDescriptions.Count;
                oslDescriptions.Add(description);
                oslFirstChannels.Add(OslChannelCount);
                OslChannelCount += description.channelCount;
                AddDescription(description);
                NeedsGeometry = true;
                return;
            }
            pbrt.ErrorExit("Film AOV \"" + text + "\" is not known.");
        }

        void AddLightPath(string name, string expression)
        {
            AovDescription description = new AovDescription(name, AovKind.LightPath, 3, new string[] { "R", "G", "B" }, expression);
            description.slot = lightPathExpressions.Count;
            lightPathExpressions.Add(new LightPathExpression(expression));
            AddDescription(description);
        }

        void AddDescription(AovDescription description)
        {
            description.firstChannel = totalChannels;
            if (description.kind >= AovKind.StokesS0 && description.kind <= AovKind.StokesS3)
            {
                // The Stokes elements are accumulated in one block of their own; these descriptions only name the channels written
                description.firstChannel = 0;
            }
            else if (description.kind == AovKind.Layer)
            {
                // Nothing is accumulated: the map comes from the integrator
                description.firstChannel = 0;
            }
            else if (description.kind == AovKind.DegreeOfLinearPolarisation || description.kind == AovKind.AngleOfLinearPolarisation ||
                     description.kind == AovKind.DegreeOfCircularPolarisation)
            {
                description.firstChannel = 0;
            }
            else
            {
                totalChannels += description.channelCount;
            }
            descriptions.Add(description);
        }

        // The light path expressions of the AOVs of LuxCoreRender
        public static string LuxExpression(string name)
        {
            switch (name)
            {
            case "emission": return "CL";
            case "direct_diffuse": return "C<.D>L";
            case "direct_diffuse_reflect": return "C<RD>L";
            case "direct_diffuse_transmit": return "C<TD>L";
            case "direct_glossy": return "C<.G>L";
            case "direct_glossy_reflect": return "C<RG>L";
            case "direct_glossy_transmit": return "C<TG>L";
            case "indirect_diffuse": return "C<.D>.+L";
            case "indirect_diffuse_reflect": return "C<RD>.+L";
            case "indirect_diffuse_transmit": return "C<TD>.+L";
            case "indirect_glossy": return "C<.G>.+L";
            case "indirect_glossy_reflect": return "C<RG>.+L";
            case "indirect_glossy_transmit": return "C<TG>.+L";
            case "indirect_specular": return "C<.S>.+L";
            case "indirect_specular_reflect": return "C<RS>.+L";
            case "indirect_specular_transmit": return "C<TS>.+L";
            }
            return null;
        }

        public static string[] LuxNames()
        {
            return new string[] { "emission", "direct_diffuse", "direct_diffuse_reflect", "direct_diffuse_transmit", "direct_glossy",
                                  "direct_glossy_reflect", "direct_glossy_transmit", "indirect_diffuse", "indirect_diffuse_reflect",
                                  "indirect_diffuse_transmit", "indirect_glossy", "indirect_glossy_reflect", "indirect_glossy_transmit",
                                  "indirect_specular", "indirect_specular_reflect", "indirect_specular_transmit" };
        }

        Bounds2i pixelBounds;
        Filter filter;
        Float filterIntegral = 1;
        double[] splatSums;
        int splatChannels;
        int width, height;
        List<AovDescription> descriptions;
        List<LightPathExpression> lightPathExpressions;
        List<AovDescription> oslDescriptions;
        List<int> oslFirstChannels = new List<int>();
        List<string> materialNames;
        Dictionary<Material, int> materialIds;
        bool needsStokes;
        int stokesFirstChannel;
        int totalChannels;
        double[] sums;
        double[] weightSum, hitWeightSum, alphaWeightSum;
        float[] nearestDepth;
        int[] sampleCount;
        int[] splatCount;
        bool countsSplats;
        int[] countedSamples;
        bool countsPixelSamples;
        long totalCounted;

        // The ends of the heat map as a factor of the mean count (blue: a quarter of the mean, red: four times it)
        public const Float HeatRange = 4;

        // Blue, green, yellow, red for t from 0 to 1
        static void HeatColour(Float t, out Float r, out Float g, out Float b)
        {
            Float x = t * 3;
            if (x < 1)
            {
                r = 0; g = x; b = 1 - x;
            }
            else if (x < 2)
            {
                r = x - 1; g = 1; b = 0;
            }
            else
            {
                r = 1; g = 3 - x; b = 0;
            }
        }

        // (not in pbrt-v4) The pixel p has taken calls samples more: the counts of the film are then the samples that the pixel really took (the
        // noise aware importance gives pixels different numbers), not the camera samples of the geometry pass
        public void CountPixelSamples(Point2i p, int calls)
        {
            if (!countsPixelSamples)
            {
                lock (layerMaps)
                {
                    if (countedSamples == null)
                    {
                        countedSamples = new int[width * height];
                    }
                    countsPixelSamples = true;
                }
            }
            int pixel = (p.y - pixelBounds.pMin.y) * width + (p.x - pixelBounds.pMin.x);
            System.Threading.Interlocked.Add(ref countedSamples[pixel], calls);
            System.Threading.Interlocked.Add(ref totalCounted, calls);
        }

        // (not in pbrt-v4) A state of a chain that is splatted at p: the sample count of the film is then the number of them a pixel has
        public void CountSplat(Point2f p)
        {
            countsSplats = true;
            int x = (int)MathF.Floor(p.x) - pixelBounds.pMin.x;
            int y = (int)MathF.Floor(p.y) - pixelBounds.pMin.y;
            if (x < 0 || y < 0 || x >= width || y >= height)
            {
                return;
            }
            System.Threading.Interlocked.Increment(ref splatCount[y * width + x]);
            System.Threading.Interlocked.Increment(ref totalCounted);
        }
    }

}  // namespace pbrt

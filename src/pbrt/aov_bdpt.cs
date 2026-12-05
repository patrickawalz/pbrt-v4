// (not in pbrt-v4) The light path of a bidirectional connection, for the light path AOVs of the film (aov.cs)

using System.Collections.Generic;
using System.Text;

namespace pbrt
{

    public static unsafe class BDPTAov
    {
        // Adds the radiance of the path of the (s, t) strategy to the light path AOVs of the sample. The camera subpath has t
        // vertices (the first is the camera) and the light subpath s vertices (the first is the light); a vertex that the strategy
        // samples instead of taking from a subpath is given as sampled (the camera for t = 1, the light for s = 1). A vertex whose
        // BSDF has labelled, diffuse and glossy lobes at its pair of directions splits the radiance between them.
        public static void AddPath(AovSample aov, SampledSpectrum radiance, Vertex[] lightVertices, Vertex[] cameraVertices,
                                   int s, int t, Vertex sampled)
        {
            int count = s + t;
            Vertex[] path = new Vertex[count];
            int n = 0;
            if (t == 1)
            {
                path[n++] = sampled;
            }
            else
            {
                for (int i = 0; i < t; ++i)
                {
                    path[n++] = cameraVertices[i];
                }
            }
            if (s == 1 && t > 1)
            {
                path[n++] = sampled;
            }
            else
            {
                for (int i = s - 1; i >= 0; --i)
                {
                    path[n++] = lightVertices[i];
                }
            }

            List<PathOption>[] vertices = new List<PathOption>[n - 2];
            for (int i = 1; i < n - 1; ++i)
            {
                Vertex v = path[i];
                List<PathOption> options = new List<PathOption>();
                vertices[i - 1] = options;
                if (v.type == VertexType.Medium)
                {
                    options.Add(new PathOption("SVD", new SampledSpectrum(1f)));
                    continue;
                }
                Vector3f wo = pbrt.Normalize(path[i - 1].p() - v.p());
                Vector3f wi = pbrt.Normalize(path[i + 1].p() - v.p());
                bool transmission = false;
                if (v.type == VertexType.Surface)
                {
                    Vector3f ng = (Vector3f)v.si.n;
                    transmission = pbrt.Dot(wo, ng) * pbrt.Dot(wi, ng) < 0;
                }
                if (v.delta)
                {
                    options.Add(new PathOption(AovSample.ScatteringText(transmission ? 'T' : 'R', 'S', null), new SampledSpectrum(1f)));
                    continue;
                }
                if (v.type == VertexType.Surface && v.bsdf != null)
                {
                    AovSample.SurfaceOptions(v.bsdf, wo, wi, transmission, options);
                    continue;
                }
                options.Add(new PathOption(AovSample.ScatteringText(transmission ? 'T' : 'R', 'D', null), new SampledSpectrum(1f)));
            }
            AddOptions(aov, radiance, vertices);
        }

        // The radiance of a path from the camera to the light whose interior vertices each have the options given: the radiance goes
        // to every combination of the options, times the shares of its options
        public static void AddOptions(AovSample aov, SampledSpectrum radiance, List<PathOption>[] vertices)
        {
            Enumerate(aov, radiance, vertices, 0, new StringBuilder("C__"));
        }

        static void Enumerate(AovSample aov, SampledSpectrum radiance, List<PathOption>[] vertices, int k, StringBuilder events)
        {
            if (!(bool)radiance)
            {
                return;
            }
            if (k == vertices.Length)
            {
                aov.AddPath(radiance, events + "L__");
                return;
            }
            int length = events.Length;
            foreach (PathOption option in vertices[k])
            {
                events.Append(option.text);
                Enumerate(aov, radiance * option.weight, vertices, k + 1, events);
                events.Length = length;
            }
        }
    }

}  // namespace pbrt

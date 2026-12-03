// (not in pbrt-v4) vertexmotion.cs
//
// The motion of the vertices of a shape (docs/deformation-motion-blur.md): by keys, the positions at several times ("P1", "P2", ... after
// "P", at the "Ptimes"), or by velocities ("V", and "A", at "Vtime", for the "shutter"). A triangle mesh, a bilinear patch mesh and the
// control points of a curve read it the same way, and ask for the position of a vertex at a time.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed unsafe class VertexMotion
    {
        // The positions at the first key (in render space), and (by keys) all the keys, which are at the times (keys[0] is positions)
        public Point3f[] positions;
        public Point3f[][] keys = null;
        public Float[] times = null;

        // By velocities (in render space, for a unit of the time of the rays): the position at a time is positions + s velocity +
        // 1/2 s^2 acceleration, s the time (clamped to the shutter) minus velocityTime. The acceleration may be null.
        public Vector3f[] velocity = null;
        public Vector3f[] acceleration = null;
        public Float velocityTime = 0;
        public Float shutterOpen = 0;
        public Float shutterClose = 1;

        // Reads the motion of the vertices from the parameters (the positions in render space are already made); null for no motion
        // (or an error: it is reported, and the shape does not move). readKey(k) gives the positions of the key k (1, 2, ...) in object
        // space, null where there is no such key.
        public static VertexMotion Read(ParameterDictionary parameters, Point3f[] positions, Transform renderFromObject, string what,
                                        FileLoc loc, Func<int, Point3f[]> readKey)
        {
            VertexMotion motion = new VertexMotion();
            motion.positions = positions;

            // Deformation motion blur: the vertex positions "P1", "P2", ... after the first ones "P", at the times "Ptimes" (one for
            // every set of positions; they default to 0 to 1, evenly spaced)
            List<Point3f[]> keys = new List<Point3f[]> { positions };
            for (int k = 1; ; ++k)
            {
                Point3f[] key = readKey(k);
                if (key == null)
                    break;
                if (key.Length != positions.Length)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("Number of positions of the key %d for %s must match the first ones (%d). Discarding " +
                                                      "the deformation.", k, what, positions.Length));
                    return null;
                }
                Point3f[] transformed = (Point3f[])key.Clone();
                for (int i = 0; i < transformed.Length; ++i)
                    transformed[i] = renderFromObject.Apply(transformed[i]);
                keys.Add(transformed);
            }
            if (keys.Count > 1)
            {
                List<Float> times = parameters.GetFloatArray("Ptimes");
                bool valid = times.Count == 0 || times.Count == keys.Count;
                for (int k = 1; valid && k < times.Count; ++k)
                    valid = times[k] > times[k - 1];
                if (!valid)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("\"Ptimes\" must give one increasing time for each of the %d sets of " +
                                                      "positions. Discarding the deformation.", keys.Count));
                    return null;
                }
                motion.keys = keys.ToArray();
                motion.times = new Float[keys.Count];
                for (int k = 0; k < keys.Count; ++k)
                    motion.times[k] = times.Count != 0 ? times[k] : (Float)k / (keys.Count - 1);
                if (parameters.GetVector3fArray("V").Count != 0)
                    pbrt.Error(loc, pbrt.StringPrintf("%s with \"P1\", ... and \"V\": the velocities are ignored.", what));
                return motion;
            }

            // Velocity motion blur: the velocities "V" of the vertices (and their accelerations "A"), in the units of the object space
            // for a unit of the time of the rays, at the time "Vtime" of the positions "P" (0), for the times of the shutter "shutter"
            // ([ 0 1 ], the time of a ray is clamped to it)
            List<Vector3f> velocities = parameters.GetVector3fArray("V");
            if (velocities.Count == 0)
                return null;
            List<Vector3f> accelerations = parameters.GetVector3fArray("A");
            List<Float> shutter = parameters.GetFloatArray("shutter");
            if (velocities.Count != positions.Length || (accelerations.Count != 0 && accelerations.Count != positions.Length))
            {
                pbrt.Error(loc, pbrt.StringPrintf("Number of \"V\"s (and \"A\"s) for %s must match the positions (%d). Discarding the " +
                                                  "velocities.", what, positions.Length));
                return null;
            }
            if (shutter.Count != 0 && (shutter.Count != 2 || !(shutter[1] > shutter[0])))
            {
                pbrt.Error(loc, "\"shutter\" must be the two times the shutter opens and closes. Discarding the velocities.");
                return null;
            }
            motion.velocity = new Vector3f[positions.Length];
            for (int i = 0; i < positions.Length; ++i)
                motion.velocity[i] = renderFromObject.Apply(velocities[i]);
            if (accelerations.Count != 0)
            {
                motion.acceleration = new Vector3f[positions.Length];
                for (int i = 0; i < positions.Length; ++i)
                    motion.acceleration[i] = renderFromObject.Apply(accelerations[i]);
            }
            motion.velocityTime = parameters.GetOneFloat("Vtime", 0);
            if (shutter.Count == 2)
            {
                motion.shutterOpen = shutter[0];
                motion.shutterClose = shutter[1];
            }
            return motion;
        }

        // The position of a vertex at a time
        public Point3f Point(int v, Float time)
        {
            if (velocity != null)
            {
                Float s = std.min(std.max(time, shutterOpen), shutterClose) - velocityTime;
                Point3f result = positions[v] + s * velocity[v];
                if (acceleration != null)
                    result = result + (0.5f * s * s) * acceleration[v];
                return result;
            }
            int last = times.Length - 1;
            if (time <= times[0])
                return keys[0][v];
            if (time >= times[last])
                return keys[last][v];
            int k = 0;
            while (time >= times[k + 1])
                ++k;
            Float dt = (time - times[k]) / (times[k + 1] - times[k]);
            return (1 - dt) * keys[k][v] + dt * keys[k + 1][v];
        }

        // The times that stand for the motion: the keys, or the opening, the middle and the closing of the shutter
        public Float[] RepresentativeTimes()
        {
            if (velocity == null)
                return times;
            return new Float[] { shutterOpen, 0.5f * (shutterOpen + shutterClose), shutterClose };
        }

        // The box of a vertex at every time, joined to a box
        public Bounds3f Union(Bounds3f bounds, int v)
        {
            if (velocity == null)
            {
                // between the keys the vertex moves on straight lines, so the box of its positions at the keys holds it
                for (int k = 0; k < keys.Length; ++k)
                    bounds = pbrt.Union(bounds, keys[k][v]);
                return bounds;
            }
            // by velocities it moves on a parabola: its box holds the positions at the ends of the shutter and at the extreme of each axis
            bounds = pbrt.Union(bounds, Point(v, shutterOpen));
            bounds = pbrt.Union(bounds, Point(v, shutterClose));
            if (acceleration != null)
            {
                for (int axis = 0; axis < 3; ++axis)
                {
                    if (acceleration[v][axis] == 0)
                        continue;
                    Float time = velocityTime - velocity[v][axis] / acceleration[v][axis];
                    if (time > shutterOpen && time < shutterClose)
                        bounds = pbrt.Union(bounds, Point(v, time));
                }
            }
            return bounds;
        }
    }
}

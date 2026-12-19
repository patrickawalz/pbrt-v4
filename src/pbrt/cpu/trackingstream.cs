// (not in pbrt-v4) cpu/trackingstream.cs
//
// The random numbers of the volumes while Metropolis light transport ("mlt", "jrlt") evaluates a path, taken from the sample vector that
// the chain mutates. A volume draws the distances and the collisions of its tracking from a generator (RNG) that the walk seeds with a
// hash of its ray: a small step of the chain moves the ray a little, the hash is another one, and everything inside the volume is drawn
// anew, as after a large step. With "samplertracking" the generator of a segment of the walk, and of a connection, reads its numbers from
// dimensions of the MLTSampler instead, so that a small step changes them a little and the path through the volume stays near the one of
// before.
//
// The path is still a function of the sample vector alone, which is all that Metropolis light transport needs, so the estimate is
// unbiased as before; only how far a small step moves a path changes.
//
//  * Each stream of the sampler (camera subpath, light subpath, connection) has a second stream for the tracking.
//  * Each segment of a walk, and each connection, has a block of "trackingdimensions" numbers in it, so that the number of collisions of
//    one segment does not move the numbers of the next. A segment that needs more than its block goes on with a generator that is seeded
//    by the last number of the block.
//  * The path tracer and bidirectional path tracing do not use it: their generators are the ones they were.
//
// Parameters of "mlt" and "jrlt": "bool samplertracking" (false), "integer trackingdimensions" (16).

using System;

namespace pbrt
{
    public static class TrackingStream
    {
        // The number of streams of the sampler: those of the path, and one more for each while the tracking reads from the sampler
        public static int SampleStreams
        {
            get
            {
                return enabled ? 2 * MLTPathEvaluator.nSampleStreams : MLTPathEvaluator.nSampleStreams;
            }
        }

        // Whether the path that this thread evaluates takes the numbers of its volumes from the sampler
        public static bool Active
        {
            get
            {
                return current != null;
            }
        }

        public static void Configure(bool samplerTracking, int trackingDimensions)
        {
            enabled = samplerTracking;
            blockSize = Math.Max(1, trackingDimensions);
        }

        // The evaluation of a path of the sampler begins on this thread
        public static void Begin(MLTSampler sampler)
        {
            if (!enabled)
            {
                return;
            }
            current = sampler;
            if (nextBlock == null)
            {
                nextBlock = new int[MLTPathEvaluator.nSampleStreams];
            }
            for (int i = 0; i < nextBlock.Length; ++i)
            {
                nextBlock[i] = 0;
            }
        }

        // The evaluation has ended: a generator that still reads from the sampler goes on with numbers of its own
        public static void End()
        {
            current = null;
        }

        // The generator of the next segment or connection of the stream that the sampler is in
        public static RNG NextBlock()
        {
            int stream = current.CurrentStream;
            int block = nextBlock[stream]++;
            return RNG.FromTrackingStream(stream, block * blockSize, blockSize);
        }

        // The generator of a walk or of a connection: the one of the two hashes, or the next block of the sampler
        public static RNG Generator(ulong sequence, ulong seed)
        {
            if (current != null)
            {
                return NextBlock();
            }
            return new RNG(sequence, seed);
        }

        // The number at a dimension of the tracking of a stream; false when no path is evaluated on this thread
        internal static bool Read(int stream, int dimension, out float value)
        {
            MLTSampler sampler = current;
            if (sampler == null)
            {
                value = 0;
                return false;
            }
            value = sampler.GetTracking(MLTPathEvaluator.nSampleStreams + stream, dimension);
            return true;
        }

        private static bool enabled;
        private static int blockSize = 16;
        [ThreadStatic] private static MLTSampler current;
        [ThreadStatic] private static int[] nextBlock;
    }
}

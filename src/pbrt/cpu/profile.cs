// (not in pbrt-v4) profile.cs
//
// A profile of a render by counters, with the environment variable PBRT_PROFILE=1: the time inside the nearest hit and any hit queries of
// the integrators (all the threads together), the numbers of queries and of surface interactions made, and what the garbage collector did.

using System;
using System.Diagnostics;
using System.Threading;

namespace pbrt
{
    // (not in pbrt-v4) Whether a shadow ray of a connection (Integrator.ShadowRay) is stopped by the first surface it meets, whatever it is: a scene without
    // media, interfaces (primitives without a material, media on a shape) and thin coats (which a ray may pass) is such a scene, and the ray then needs only
    // to know whether anything is in its way (the query of any hit) and not the nearest hit
    public static class ShadowRays
    {
        public static volatile bool AnyHitIsEnough;
        private static volatile bool sawPassable;

        public static void Reset()
        {
            sawPassable = false;
            AnyHitIsEnough = false;
        }

        public static void Note(Material material, MediumInterface mediumInterface)
        {
            if (material == null || material is ThinCoatMaterial || mediumInterface.IsMediumTransition())
            {
                sawPassable = true;
            }
        }

        public static void Finish(int mediaCount)
        {
            AnyHitIsEnough = !sawPassable && mediaCount == 0 && Environment.GetEnvironmentVariable("PBRT_NO_SHADOW_ANYHIT") != "1";
        }
    }

    public static class RenderProfile
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("PBRT_PROFILE") == "1";

        public static long nearestTicks, anyTicks, nearestCount, anyCount, interactionCount, alphaTicks, alphaCount, finishTicks, finishCount, packetTests, instanceEntries, instanceApplyTicks, nearestAllocated, nodeVisits, inverseTicks, innerTicks;

        public static void Report()
        {
            if (!Enabled)
            {
                return;
            }
            double frequency = Stopwatch.Frequency;
            Console.Error.WriteLine("PROFILE nearest: " + (nearestTicks / frequency).ToString("f1") + " s thread time, " + nearestCount + " queries, " +
                                    (nearestTicks / frequency * 1e9 / Math.Max(1, nearestCount)).ToString("f0") + " ns each");
            Console.Error.WriteLine("PROFILE any: " + (anyTicks / frequency).ToString("f1") + " s thread time, " + anyCount + " queries, " +
                                    (anyTicks / frequency * 1e9 / Math.Max(1, anyCount)).ToString("f0") + " ns each");
            Console.Error.WriteLine("PROFILE surface interactions made: " + interactionCount + " (" + (interactionCount / (double)Math.Max(1, nearestCount)).ToString("f2") +
                                    " a nearest query)");
            Console.Error.WriteLine("PROFILE alpha tests: " + alphaCount + " (" + (alphaCount / (double)Math.Max(1, nearestCount)).ToString("f2") + " a query), " + (alphaTicks / frequency).ToString("f1") + " s, " +
                                    (alphaTicks / frequency * 1e9 / Math.Max(1, alphaCount)).ToString("f0") + " ns each");
            Console.Error.WriteLine("PROFILE finish (interaction of the final hit): " + finishCount + ", " + (finishTicks / frequency).ToString("f1") + " s, " +
                                    (finishTicks / frequency * 1e9 / Math.Max(1, finishCount)).ToString("f0") + " ns each");
            Console.Error.WriteLine("PROFILE packet tests: " + packetTests + " (" + (packetTests / (double)Math.Max(1, nearestCount)).ToString("f1") + " a query)");
            Console.Error.WriteLine("PROFILE instance entries: " + instanceEntries + " (" + (instanceEntries / (double)Math.Max(1, nearestCount)).ToString("f1") + " a query), transform of hits " +
                                    (instanceApplyTicks / frequency).ToString("f1") + " s; ray transform " + (inverseTicks / frequency).ToString("f1") + " s; inside the instances " + (innerTicks / frequency).ToString("f1") + " s");
            Console.Error.WriteLine("PROFILE nearest allocation: " + (nearestAllocated / 1e9).ToString("f1") + " GB, " + (nearestAllocated / (double)Math.Max(1, nearestCount)).ToString("f0") + " bytes a query; BVH8 nodes visited " +
                                    (nodeVisits / (double)Math.Max(1, nearestCount)).ToString("f1") + " a query");
            Console.Error.WriteLine("PROFILE gc: gen0 " + GC.CollectionCount(0) + " gen1 " + GC.CollectionCount(1) + " gen2 " + GC.CollectionCount(2) + ", pause " +
                                    GC.GetTotalPauseDuration().TotalSeconds.ToString("f1") + " s, allocated " + (GC.GetTotalAllocatedBytes() / 1e9).ToString("f1") + " GB");
        }
    }
}

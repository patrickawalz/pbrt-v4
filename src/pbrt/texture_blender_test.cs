// (not in pbrt-v4) texture_blender_test.cs: the brick pattern against the geometry of LuxCore's brick texture (brick.cpp, with its own
// point type and run over the points below), and the Blender textures against what they are made of.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class BlenderTextureTests
    {
        // For each of the seven bonds, six heights, two depths and seven places along the wall: whether the point is a brick, then the
        // course and the place in the course of it (three numbers a point), and then the noise of that brick
        private static readonly int[] brickReference =
        {
            1,1,-4, 0,1,-3, 1,1,-3, 1,1,-3, 1,1,-2, 1,1,-2, 1,1,-1,
            1,1,-4, 0,1,-3, 1,1,-3, 1,1,-3, 1,1,-2, 1,1,-2, 1,1,-1,
            1,0,-3, 1,0,-3, 1,0,-2, 1,0,-2, 1,0,-1, 1,0,-1, 1,0,0,
            1,0,-3, 1,0,-3, 1,0,-2, 1,0,-2, 1,0,-1, 1,0,-1, 1,0,0,
            1,-1,-2, 1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0,
            1,-1,-2, 1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0,
            1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,0, 1,-2,0, 1,-2,1, 1,-2,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,0, 1,-2,0, 1,-2,1, 1,-2,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-2,-1, 0,-2,0, 1,-2,0, 1,-2,0, 1,-2,1, 1,-2,1, 1,-2,2,
            1,-2,-1, 0,-2,0, 1,-2,0, 1,-2,0, 1,-2,1, 1,-2,1, 1,-2,2,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-2,-2, 0,-2,-2, 1,-2,-2, 1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,-1,
            1,-2,-2, 0,-2,-2, 1,-2,-2, 1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,-1,
            1,-2,-2, 1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,0, 1,-2,0,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0,
            1,-1,-1, 0,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0,
            1,-1,-1, 0,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0,
            1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,1,
            1,0,-1, 1,0,-1, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1,
            1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,1,
            1,0,-1, 1,0,-1, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1,
            1,0,0, 0,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1, 1,0,1,
            1,0,0, 0,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1, 1,0,1,
            1,0,-2, 0,0,-2, 1,0,-2, 1,0,-1, 1,0,-1, 1,0,0, 1,0,0,
            1,0,-2, 0,0,-2, 1,0,-2, 1,0,-1, 1,0,-1, 1,0,0, 1,0,0,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1,
            1,0,-2, 1,0,-2, 1,0,-1, 1,0,-1, 1,0,0, 1,0,0, 1,0,1,
            1,-1,-2, 0,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1,
            1,-1,-2, 0,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-2, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-1, 0,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            1,-1,-1, 0,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,1, 1,-1,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,-1,-2, 0,-1,-2, 1,-1,-1, 1,-2,-1, 0,-1,0, 0,-1,0, 0,0,1,
            1,-1,-2, 1,-1,-2, 1,-1,-1, 1,-2,-1, 1,-1,0, 1,-1,0, 1,0,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            0,0,-1, 1,-1,-1, 1,-1,0, 0,0,1, 0,0,1, 1,-1,1, 1,-1,1,
            1,0,-1, 1,-1,-1, 1,-1,0, 1,0,1, 1,0,1, 1,-1,1, 1,-1,1,
            1,-2,-2, 1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,-1,
            1,-2,-2, 1,-2,-2, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,-1,
            1,-2,-1, 0,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,-1, 1,-2,0, 1,-2,0,
            1,-1,-1, 0,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0,
            1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0,
            1,-1,-1, 1,-1,-1, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0,
            1,-1,0, 0,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0,
            1,0,0, 0,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0,
            1,-1,0, 0,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0, 1,-1,0,
            1,0,0, 0,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0,
            1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1, 1,0,1,
            1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,0, 1,0,1, 1,0,1,
        };

        private static readonly float[] brickNoiseReference =
        {
            0.307724446f, 0.932208359f, 0.932208359f, 0.932208359f, 0.877891898f, 0.877891898f, 0.144944057f,
            0.307724446f, 0.932208359f, 0.932208359f, 0.932208359f, 0.877891898f, 0.877891898f, 0.144944057f,
            0.859031379f, 0.859031379f, 0.0480060391f, 0.0480060391f, 0.485806614f, 0.485806614f, 0.263250649f,
            0.859031379f, 0.859031379f, 0.0480060391f, 0.0480060391f, 0.485806614f, 0.485806614f, 0.263250649f,
            0.148377374f, 0.148377374f, 0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f,
            0.148377374f, 0.148377374f, 0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f,
            0.886399209f, 0.699188054f, 0.699188054f, 0.908162415f, 0.908162415f, 0.613341868f, 0.613341868f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.886399209f, 0.699188054f, 0.699188054f, 0.908162415f, 0.908162415f, 0.613341868f, 0.613341868f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.699188054f, 0.908162415f, 0.908162415f, 0.908162415f, 0.613341868f, 0.613341868f, 0.99326539f,
            0.699188054f, 0.908162415f, 0.908162415f, 0.908162415f, 0.613341868f, 0.613341868f, 0.99326539f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.886399209f, 0.886399209f, 0.886399209f, 0.886399209f, 0.699188054f, 0.699188054f, 0.699188054f,
            0.886399209f, 0.886399209f, 0.886399209f, 0.886399209f, 0.699188054f, 0.699188054f, 0.699188054f,
            0.886399209f, 0.886399209f, 0.699188054f, 0.699188054f, 0.699188054f, 0.908162415f, 0.908162415f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f,
            0.620292187f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.620292187f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.122411497f,
            0.485806614f, 0.485806614f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f,
            0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.122411497f,
            0.485806614f, 0.485806614f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f, 0.0774217919f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f, 0.0774217919f,
            0.0480060391f, 0.0480060391f, 0.0480060391f, 0.485806614f, 0.485806614f, 0.263250649f, 0.263250649f,
            0.0480060391f, 0.0480060391f, 0.0480060391f, 0.485806614f, 0.485806614f, 0.263250649f, 0.263250649f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f,
            0.0480060391f, 0.0480060391f, 0.485806614f, 0.485806614f, 0.263250649f, 0.263250649f, 0.0774217919f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.122411497f, 0.122411497f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.148377374f, 0.148377374f, 0.620292187f, 0.699188054f, 0.111135773f, 0.111135773f, 0.0774217919f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.485806614f, 0.620292187f, 0.111135773f, 0.0774217919f, 0.0774217919f, 0.122411497f, 0.122411497f,
            0.886399209f, 0.886399209f, 0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f,
            0.886399209f, 0.886399209f, 0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f,
            0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f, 0.699188054f, 0.908162415f, 0.908162415f,
            0.620292187f, 0.620292187f, 0.620292187f, 0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f,
            0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.620292187f, 0.620292187f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f,
            0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f, 0.111135773f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f, 0.0774217919f,
            0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.263250649f, 0.0774217919f, 0.0774217919f,
        };

        private static TextureEvalContext ContextAt(float x, float y, float z)
        {
            TextureEvalContext ctx = new TextureEvalContext();
            ctx.p = new Point3f(x, y, z);
            return ctx;
        }

        private static TextureMapping3D IdentityMapping()
        {
            return new PointTransformMapping(Scale(1f, 1f, 1f));
        }

        [TEST("BrickTexture", "MatchesLuxCore")]
        public static void MatchesLuxCore()
        {
            string[] bonds = { "running", "stacked", "flemish", "english", "herringbone", "basket", "chain link" };
            int next = 0;
            for (int bondIndex = 0; bondIndex < bonds.Length; ++bondIndex)
            {
                BrickPattern pattern = new BrickPattern(bonds[bondIndex], 0.3f, 0.1f, 0.15f, 0.01f, 0.75f, out bool known);
                EXPECT_TRUE(known);
                for (int iz = 0; iz < 6; ++iz)
                {
                    for (int iy = 0; iy < 2; ++iy)
                    {
                        for (int ix = 0; ix < 7; ++ix)
                        {
                            bool brick = pattern.Evaluate(-0.37f + 0.137f * ix, -0.11f + 0.061f * iy, -0.23f + 0.0771f * iz, out int course, out int brickInCourse);
                            EXPECT_EQ(brick ? 1 : 0, brickReference[3 * next]);
                            EXPECT_EQ(course, brickReference[3 * next + 1]);
                            EXPECT_EQ(brickInCourse, brickReference[3 * next + 2]);
                            EXPECT_NEAR(BrickPattern.BrickNoise(course, brickInCourse), brickNoiseReference[next], 1e-7);
                            ++next;
                        }
                    }
                }
            }
            EXPECT_EQ(next, brickNoiseReference.Length);
            BrickPattern unknown = new BrickPattern("diagonal", 0.3f, 0.1f, 0.15f, 0.01f, 0.75f, out bool unknownKnown);
            EXPECT_TRUE(!unknownKnown);
        }

        [TEST("BrickTexture", "BiasSelectsTheColours")]
        public static void BiasSelectsTheColours()
        {
            BrickPattern pattern = new BrickPattern("running", 0.3f, 0.1f, 0.15f, 0.01f, 0.75f, out bool known);
            FloatTexture brick = new FloatConstantTexture(0.8f), mortar = new FloatConstantTexture(0.2f), modulation = new FloatConstantTexture(0.4f);
            // A point on a brick, and one in the mortar, found along the wall
            TextureEvalContext inBrick = ContextAt(0f, 0f, 0f);
            TextureEvalContext inMortar = ContextAt(0f, 0f, 0f);
            bool foundBrick = false, foundMortar = false;
            for (int i = 0; i < 200 && !(foundBrick && foundMortar); ++i)
            {
                float x = 0.0173f * i;
                if (pattern.Evaluate(x, 0.05f, 0.05f, out int course, out int brickInCourse))
                {
                    inBrick = ContextAt(x, 0.05f, 0.05f);
                    foundBrick = true;
                }
                else
                {
                    inMortar = ContextAt(x, 0.05f, 0.05f);
                    foundMortar = true;
                }
            }
            EXPECT_TRUE(foundBrick && foundMortar);
            Float[] biases = { -1f, 0f, 0.3f, 1f };
            for (int i = 0; i < biases.Length; ++i)
            {
                FloatBrickTexture texture = new FloatBrickTexture(IdentityMapping(), pattern, brick, mortar, modulation, biases[i]);
                EXPECT_NEAR(texture.Evaluate(inMortar), 0.2, 1e-6);
                Float value = texture.Evaluate(inBrick);
                if (biases[i] == -1f)
                {
                    EXPECT_NEAR(value, 0.8, 1e-6);
                }
                else if (biases[i] == 1f)
                {
                    EXPECT_NEAR(value, 0.4, 1e-6);
                }
                else
                {
                    EXPECT_TRUE(value >= 0.4f - 1e-6f && value <= 0.8f + 1e-6f);
                }
            }
            // The bounds are those of what is in the wall
            FloatBrickTexture bounded = new FloatBrickTexture(IdentityMapping(), pattern, brick, mortar, modulation, 0f);
            EXPECT_NEAR(bounded.MinValue(), 0.2, 1e-6);
            EXPECT_NEAR(bounded.MaxValue(), 0.8, 1e-6);
            FloatBrickTexture stacked = new FloatBrickTexture(IdentityMapping(), pattern, brick, mortar, modulation, -1f);
            EXPECT_NEAR(stacked.MaxValue(), 0.8, 1e-6);
            FloatBrickTexture modulated = new FloatBrickTexture(IdentityMapping(), pattern, brick, mortar, modulation, 1f);
            EXPECT_NEAR(modulated.MaxValue(), 0.4, 1e-6);
        }

        [TEST("BlenderTexture", "ComposedOfTheNoise")]
        public static void ComposedOfTheNoise()
        {
            TextureMapping3D mapping = IdentityMapping();
            RNG rng = new RNG(5);
            for (int i = 0; i < 200; ++i)
            {
                float x = 4f * (float)rng.Uniform<Float>() - 2f, y = 4f * (float)rng.Uniform<Float>() - 2f, z = 4f * (float)rng.Uniform<Float>() - 2f;
                TextureEvalContext ctx = ContextAt(x, y, z);

                // The clouds are the turbulence, then 0 to 1 by the brightness and the contrast
                BlenderCloudsTexture clouds = new BlenderCloudsTexture(mapping, BlenderNoiseBasis.ImprovedPerlin, 0.4f, 3, false, 1f, 1f);
                float turbulence = BlenderNoise.Turbulence(0.4f, x, y, z, 3, false, BlenderNoiseBasis.ImprovedPerlin);
                EXPECT_NEAR(clouds.Evaluate(ctx), Math.Clamp(turbulence, 0f, 1f), 1e-6);
                BlenderCloudsTexture contrasted = new BlenderCloudsTexture(mapping, BlenderNoiseBasis.ImprovedPerlin, 0.4f, 3, false, 0.8f, 2f);
                EXPECT_NEAR(contrasted.Evaluate(ctx), Math.Clamp((turbulence - 0.5f) * 2f + 0.8f - 0.5f, 0f, 1f), 1e-6);

                // The default Voronoi is the distance to the nearest point
                BlenderVoronoiTexture voronoi = new BlenderVoronoiTexture(mapping, 1f, 2f, 1f, 0f, 0f, 0f, VoronoiDistanceMetric.ActualDistance, 0.25f, 1f, 1f);
                VoronoiDistances distances = BlenderNoise.Voronoi(4f * x, 4f * y, 4f * z, VoronoiDistanceMetric.ActualDistance, 2f);
                EXPECT_NEAR(voronoi.Evaluate(ctx), Math.Clamp(distances.f1, 0f, 1f), 1e-6);

                // The wood with bands is the wave of 10 (x + y + z), the linear blend is (1 + x) / 2
                BlenderWoodTexture bands = new BlenderWoodTexture(mapping, BlenderWoodTexture.WoodType.Bands, BlenderNoiseBasis.BlenderOriginal, BlenderWave.Sine, 0.25f, 5f, false, 1f, 1f);
                EXPECT_NEAR(bands.Evaluate(ctx), 0.5f + 0.5f * MathF.Sin((x + y + z) * 10f), 1e-5);
                BlenderWoodTexture rings = new BlenderWoodTexture(mapping, BlenderWoodTexture.WoodType.Rings, BlenderNoiseBasis.BlenderOriginal, BlenderWave.Saw, 0.25f, 5f, false, 1f, 1f);
                EXPECT_NEAR(rings.Evaluate(ctx), BlenderNoise.SawWave(MathF.Sqrt(x * x + y * y + z * z) * 20f), 1e-5);
                BlenderBlendTexture blend = new BlenderBlendTexture(mapping, BlenderBlendTexture.Progression.Linear, false, 1f, 1f);
                EXPECT_NEAR(blend.Evaluate(ctx), Math.Clamp((1f + x) / 2f, 0f, 1f), 1e-6);
                BlenderBlendTexture vertical = new BlenderBlendTexture(mapping, BlenderBlendTexture.Progression.Linear, true, 1f, 1f);
                EXPECT_NEAR(vertical.Evaluate(ctx), Math.Clamp((1f + y) / 2f, 0f, 1f), 1e-6);
            }
        }

        [TEST("BlenderTexture", "AllTenAreZeroToOne")]
        public static void AllTenAreZeroToOne()
        {
            TextureMapping3D mapping = IdentityMapping();
            BlenderTexture[] textures =
            {
                new BlenderBlendTexture(mapping, BlenderBlendTexture.Progression.Halo, false, 1f, 1f),
                new BlenderCloudsTexture(mapping, BlenderNoiseBasis.BlenderOriginal, 0.25f, 4, true, 1f, 1.5f),
                new BlenderDistortedNoiseTexture(mapping, BlenderNoiseBasis.ImprovedPerlin, BlenderNoiseBasis.VoronoiF1, 1f, 0.25f, 1f, 1f),
                new BlenderMagicTexture(mapping, 6, 5f, 1f, 1f),
                new BlenderMarbleTexture(mapping, BlenderMarbleTexture.Sharpness.Sharper, BlenderNoiseBasis.OriginalPerlin, BlenderWave.Triangle, 0.25f, 5f, 2, false, 1f, 1f),
                new BlenderMusgraveTexture(mapping, BlenderMusgraveTexture.FractalType.HybridMultiFractal, BlenderNoiseBasis.BlenderOriginal, 1f, 1f, 2f, 1f, 1f, 3.5f, 0.25f, 1f, 1f),
                new BlenderNoiseTexture(3, 1f, 1f),
                new BlenderStucciTexture(mapping, BlenderStucciTexture.StucciType.WallIn, BlenderNoiseBasis.BlenderOriginal, 0.25f, 5f, false, 1f, 1f),
                new BlenderVoronoiTexture(mapping, 1f, 2f, 1f, -0.5f, 0.25f, 0f, VoronoiDistanceMetric.Minkowski, 0.25f, 1f, 1f),
                new BlenderWoodTexture(mapping, BlenderWoodTexture.WoodType.RingNoise, BlenderNoiseBasis.BlenderOriginal, BlenderWave.Sine, 0.25f, 5f, true, 1f, 1f),
            };
            RNG rng = new RNG(9);
            for (int i = 0; i < textures.Length; ++i)
            {
                EXPECT_NEAR(textures[i].MinValue(), 0.0, 0.0);
                EXPECT_NEAR(textures[i].MaxValue(), 1.0, 0.0);
                bool varies = false;
                Float first = textures[i].Evaluate(ContextAt(0.3f, 0.2f, 0.1f));
                for (int k = 0; k < 400; ++k)
                {
                    TextureEvalContext ctx = ContextAt(6f * (float)rng.Uniform<Float>() - 3f, 6f * (float)rng.Uniform<Float>() - 3f, 6f * (float)rng.Uniform<Float>() - 3f);
                    Float value = textures[i].Evaluate(ctx);
                    EXPECT_TRUE(value >= 0f && value <= 1f);
                    RGB color = textures[i].Color(ctx);
                    EXPECT_TRUE(color.r >= 0f && color.r <= 1f && color.g >= 0f && color.g <= 1f && color.b >= 0f && color.b <= 1f);
                    varies |= value != first;
                }
                EXPECT_TRUE(varies);
            }
        }

        [TEST("BlenderTexture", "NoiseIsAFunctionOfThePoint")]
        public static void NoiseIsAFunctionOfThePoint()
        {
            BlenderNoiseTexture noise = new BlenderNoiseTexture(2, 1f, 1f);
            EXPECT_EQ(noise.Evaluate(ContextAt(0.5f, 1.5f, 2.5f)), noise.Evaluate(ContextAt(0.5f, 1.5f, 2.5f)));
            // The value is one of the products of draws over 27: a number of ninths of ninths of thirds
            int different = 0;
            Float previous = noise.Evaluate(ContextAt(0f, 0f, 0f));
            for (int i = 1; i < 200; ++i)
            {
                Float value = noise.Evaluate(ContextAt(0.01f * i, 0f, 0f));
                different += (value != previous) ? 1 : 0;
                previous = value;
            }
            EXPECT_TRUE(different > 20);
        }

        [TEST("BlenderTexture", "MagicIsTheColourOfNestedWaves")]
        public static void MagicIsTheColourOfNestedWaves()
        {
            BlenderMagicTexture magic = new BlenderMagicTexture(IdentityMapping(), 0, 5f, 1f, 1f);
            // With no depth the colour is 0.5 less the three waves, each over the 2 turb of the scale
            float x = 0.3f, y = -0.2f, z = 0.6f;
            RGB color = magic.Color(ContextAt(x, y, z));
            EXPECT_NEAR(color.r, 0.5 - MathF.Sin((x + y + z) * 5f) / 2f, 1e-5);
            EXPECT_NEAR(color.g, 0.5 - MathF.Cos((-x + y - z) * 5f) / 2f, 1e-5);
            EXPECT_NEAR(color.b, 0.5 + MathF.Cos((-x - y + z) * 5f) / 2f, 1e-5);
            EXPECT_NEAR(magic.Evaluate(ContextAt(x, y, z)), 0.212671f * color.r + 0.715160f * color.g + 0.072169f * color.b, 1e-6);
        }
    }
}

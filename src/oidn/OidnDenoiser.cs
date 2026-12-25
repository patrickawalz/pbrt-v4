// (not in Open Image Denoise) src/oidn/OidnDenoiser.cs
//
// A small entry point to the port, for programs that have their images as float arrays (the viewer): the "RT" filter on the CPU
// device, with the colour (and the albedo and normal, where there are) as arrays of RGB triples, row by row from the top.
//
//     float[] denoised = OidnDenoiser.Denoise(color, albedo, normal, width, height, true, Quality.High, false, progress);

using System;
using System.Runtime.InteropServices;

namespace Oidn
{
    public static unsafe class OidnDenoiser
    {
        // Denoises the colour image. albedo and normal may be null; each is width * height * 3 floats, as the colour is. The result is
        // returned as a new array of the same size. progress (may be null) is called with the fraction done and returns false to cancel.
        public static float[] Denoise(float[] color, float[] albedo, float[] normal, int width, int height,
                                      bool hdr, Quality quality, bool cleanAux, Func<double, bool> progress)
        {
            if (color == null || width <= 0 || height <= 0 || color.Length != width * height * 3)
            {
                throw new ArgumentException("invalid colour image");
            }
            if ((albedo != null && albedo.Length != color.Length) || (normal != null && normal.Length != color.Length))
            {
                throw new ArgumentException("the albedo and the normal must be the size of the colour image");
            }
            if (normal != null && albedo == null)
            {
                throw new ArgumentException("a normal image needs an albedo image");
            }

            float[] result = new float[color.Length];

            GCHandle colorHandle = GCHandle.Alloc(color, GCHandleType.Pinned);
            GCHandle albedoHandle = albedo != null ? GCHandle.Alloc(albedo, GCHandleType.Pinned) : default(GCHandle);
            GCHandle normalHandle = normal != null ? GCHandle.Alloc(normal, GCHandleType.Pinned) : default(GCHandle);
            GCHandle resultHandle = GCHandle.Alloc(result, GCHandleType.Pinned);
            try
            {
                using (CPUDevice device = new CPUDevice())
                {
                    device.commit();

                    ulong w = (ulong)width;
                    ulong h = (ulong)height;
                    Filter filter = device.newFilter("RT");

                    filter.setImage("color", new Image((void*)colorHandle.AddrOfPinnedObject(), Format.Float3, w, h, 0, 0, 0));
                    if (albedo != null)
                    {
                        filter.setImage("albedo", new Image((void*)albedoHandle.AddrOfPinnedObject(), Format.Float3, w, h, 0, 0, 0));
                    }
                    if (normal != null)
                    {
                        filter.setImage("normal", new Image((void*)normalHandle.AddrOfPinnedObject(), Format.Float3, w, h, 0, 0, 0));
                    }
                    filter.setImage("output", new Image((void*)resultHandle.AddrOfPinnedObject(), Format.Float3, w, h, 0, 0, 0));
                    filter.setInt("hdr", hdr ? 1 : 0);
                    filter.setInt("quality", (int)quality);
                    filter.setInt("cleanAux", cleanAux ? 1 : 0);

                    if (progress != null)
                    {
                        filter.setProgressMonitorFunction(delegate (object userPtr, double n)
                        {
                            return progress(n);
                        }, null);
                    }

                    filter.commit();
                    filter.execute();
                }
            }
            finally
            {
                colorHandle.Free();
                if (albedo != null)
                {
                    albedoHandle.Free();
                }
                if (normal != null)
                {
                    normalHandle.Free();
                }
                resultHandle.Free();
            }

            return result;
        }
    }
}

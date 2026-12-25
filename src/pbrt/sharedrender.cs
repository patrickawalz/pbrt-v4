// (not in pbrt-v4) sharedrender.cs
//
// SharedRender: the memory that a render process and the viewer that started it share, in two files that both map.
//
// The header file (32 KB) holds, at fixed places, what the viewer asks of the render (pause, stop, the threads, the settings of
// the light layers, a new image now, and the end of it all) and what the render tells the viewer (its state, the passes, the
// seconds, the samples of a pixel of the image, the names of the channels and of the light layers, and the words of an error).
// A number is written by one side only, with a volatile write, and what a count says has been written is written last.
//
// The image file, made by the render once it knows the size of its film, holds two images of float pixels (the channels of a
// pixel together, row by row), the one the viewer is reading and the one that is being written. The render writes the image of
// the next number into the slot that number selects (its number and 1), and then makes the number of the last image that.
// A viewer that finds that the number has gone up by two while it copied an image reads it again.
//
//     viewer:   SharedRender shared = SharedRender.Create(path);  (starts the render process with the path)
//               shared.ReadImage(ref generation) → the new image, or null;  shared.Pause = true;  shared.Quit = true
//     render:   SharedRender shared = SharedRender.Open(path);  shared.Publish(image, ...);  shared.Pause, Stop ...

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;

namespace pbrt
{
    // RenderState Definition
    public enum RenderState
    {
        Starting = 0,
        Rendering = 1,
        Paused = 2,
        Finished = 3,
        Failed = 4
    }

    // SharedRender Definition
    public sealed unsafe class SharedRender : IDisposable
    {
        // SharedRender Public Members
        public const int MaxLayers = 64;

        // SharedRender Public Methods

        // (the viewer) A header file of this path, whole and empty
        public static SharedRender Create(string path)
        {
            FileStream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            stream.SetLength(HeaderSize);
            SharedRender shared = new SharedRender(path, stream, MemoryMappedFileAccess.ReadWrite);
            shared.Write(OffMagic, Magic);
            return shared;
        }

        // (the render) The header file that the viewer made
        public static SharedRender Open(string path)
        {
            FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            SharedRender shared = new SharedRender(path, stream, MemoryMappedFileAccess.ReadWrite);
            if (shared.Read(OffMagic) != Magic)
            {
                shared.Dispose();
                throw new InvalidDataException("not a file of a render: " + path);
            }
            return shared;
        }

        public string Path
        {
            get { return path; }
        }

        // The files of a render of this path are deleted (the mapping is closed first)
        public static void Delete(string path)
        {
            foreach (string name in new string[] { path, path + ImageSuffix, path + MaskSuffix })
            {
                try
                {
                    File.Delete(name);
                }
                catch (Exception)
                {
                }
            }
        }

        // What the viewer asks for
        public bool Quit
        {
            get { return Read(OffQuit) != 0; }
            set { Write(OffQuit, value ? 1 : 0); }
        }

        public bool PauseRequested
        {
            get { return Read(OffPause) != 0; }
            set { Write(OffPause, value ? 1 : 0); }
        }

        public bool StopRequested
        {
            get { return Read(OffStop) != 0; }
            set { Write(OffStop, value ? 1 : 0); }
        }

        // The threads that render (0: as many as there are)
        public int ThreadsWanted
        {
            get { return Read(OffThreadsWanted); }
            set { Write(OffThreadsWanted, value); }
        }

        public int HaltSpp
        {
            get { return Read(OffHaltSpp); }
            set { Write(OffHaltSpp, value); }
        }

        public double HaltTime
        {
            get { return ReadDouble(OffHaltTime); }
            set { WriteDouble(OffHaltTime, value); }
        }

        public double DevelopInterval
        {
            get { return ReadDouble(OffDevelopInterval); }
            set { WriteDouble(OffDevelopInterval, value); }
        }

        // The number of the asks for an image now: the render makes one when it goes up
        public int DevelopRequests
        {
            get { return Read(OffDevelopRequests); }
        }

        public void RequestDevelop()
        {
            Write(OffDevelopRequests, Read(OffDevelopRequests) + 1);
        }

        public int ViewerProcess
        {
            get { return Read(OffViewerPid); }
            set { Write(OffViewerPid, value); }
        }

        // What the render tells
        public RenderState State
        {
            get { return (RenderState)Read(OffState); }
            set { Write(OffState, (int)value); }
        }

        public int RenderProcess
        {
            get { return Read(OffWorkerPid); }
            set { Write(OffWorkerPid, value); }
        }

        public int Passes
        {
            get { return Read(OffPasses); }
        }

        public int Threads
        {
            get { return Read(OffThreads); }
        }

        public double Elapsed
        {
            get { return ReadDouble(OffElapsed); }
        }

        // The samples of a pixel that the last image has
        public double ImageSpp
        {
            get { return ReadDouble(OffImageSpp); }
        }

        // The number of the last image (0: there is none)
        public int Generation
        {
            get { return Read(OffGeneration); }
        }

        // (the render) The status, without an image
        public void SetStatus(int passes, double elapsed, int threads)
        {
            Write(OffPasses, passes);
            WriteDouble(OffElapsed, elapsed);
            Write(OffThreads, threads);
        }

        // What the render is doing before it has passes ("Generating bootstrap paths"), and the share of it that is done; empty when it is
        // doing nothing of the kind
        public string Phase
        {
            get { return ReadText(OffPhase, PhaseSize); }
            set { WriteText(OffPhase, PhaseSize, value); }
        }

        public double PhaseFraction
        {
            get { return ReadDouble(OffPhaseFraction); }
            set { WriteDouble(OffPhaseFraction, value); }
        }

        // The words of an error, or of a state
        public string Message
        {
            get
            {
                return ReadText(OffMessage, MessageSize);
            }
            set
            {
                WriteText(OffMessage, MessageSize, value);
            }
        }

        // (the render) A new image, with what goes with it
        public void Publish(Image image, double spp, int passes, double elapsed, int threads)
        {
            int width = image.Resolution().x;
            int height = image.Resolution().y;
            int channels = image.NChannels();
            if (imageView == null)
            {
                MakeImageFile(width, height, channels);
                WriteText(OffChannelNames, ChannelNamesSize, string.Join("\n", image.ChannelNames()));
                Write(OffWidth, width);
                Write(OffHeight, height);
                Write(OffChannels, channels);
                Write(OffImageReady, 1);
            }
            long count = (long)width * height * channels;
            if (staging == null || staging.Length != count)
            {
                staging = new float[count];
            }
            image.CopyPixelsTo(staging, 0);
            int next = Read(OffGeneration) + 1;
            byte* slot = imagePointer + (long)(next & 1) * slotBytes;
            fixed (float* source = staging)
            {
                Buffer.MemoryCopy(source, slot, slotBytes, count * sizeof(float));
            }
            WriteDouble(OffImageSpp, spp);
            SetStatus(passes, elapsed, threads);
            Write(OffGeneration, next);
        }

        // (the viewer) The image of the last number, if it is not the one of the number given; the number is then that of this one
        public Image ReadImage(ref int known)
        {
            for (int attempt = 0; attempt < 4; ++attempt)
            {
                int generation = Read(OffGeneration);
                if (generation == 0 || generation == known || Read(OffImageReady) == 0)
                {
                    return null;
                }
                int width = Read(OffWidth);
                int height = Read(OffHeight);
                int channels = Read(OffChannels);
                if (imageView == null)
                {
                    OpenImageFile(width, height, channels);
                }
                long count = (long)width * height * channels;
                float[] pixels = new float[count];
                byte* slot = imagePointer + (long)(generation & 1) * slotBytes;
                fixed (float* target = pixels)
                {
                    Buffer.MemoryCopy(slot, target, count * sizeof(float), count * sizeof(float));
                }
                if (Read(OffGeneration) - generation >= 2)
                {
                    continue;
                }
                known = generation;
                return Image.FromPixels(pixels, width, height, new List<string>(ReadText(OffChannelNames, ChannelNamesSize).Split('\n')));
            }
            return null;
        }

        // (the render) The names of the light layers and the lights in each, with the settings they start with
        public void PublishLayers(LightLayers layers)
        {
            int count = Math.Min(layers.Count, MaxLayers);
            for (int i = 0; i < count; ++i)
            {
                int at = OffLayers + i * LayerSize;
                WriteText(at, LayerNameSize, layers[i].name);
                Write(at + OffLayerLights, layers[i].lights);
                WriteLayerSettings(at, layers[i]);
            }
            Write(OffLayerCount, count);
        }

        // (the viewer) The layers of the render, once it has told them: the names, the lights in each. False if it has not.
        public bool ReadLayers(LightLayers target)
        {
            int count = Read(OffLayerCount);
            if (count == 0)
            {
                return false;
            }
            target.Reset();
            for (int i = 0; i < count; ++i)
            {
                int at = OffLayers + i * LayerSize;
                int index = i == 0 ? 0 : target.Index(ReadText(at, LayerNameSize));
                target[index].lights = Read(at + OffLayerLights);
                ReadLayerSettings(at, target[index]);
            }
            return true;
        }

        // (the viewer) The settings of the layers, for the render to take
        public void WriteLayerSettings(LightLayers source)
        {
            int count = Math.Min(Math.Min(source.Count, MaxLayers), Read(OffLayerCount));
            for (int i = 0; i < count; ++i)
            {
                WriteLayerSettings(OffLayers + i * LayerSize, source[i]);
            }
            Write(OffLayerSettings, Read(OffLayerSettings) + 1);
        }

        // (the render) The settings that the viewer last wrote, if they are not those of the number given
        public bool ReadLayerSettings(LightLayers target, ref int known)
        {
            int generation = Read(OffLayerSettings);
            if (generation == known)
            {
                return false;
            }
            int count = Math.Min(target.Count, MaxLayers);
            for (int i = 0; i < count; ++i)
            {
                ReadLayerSettings(OffLayers + i * LayerSize, target[i]);
            }
            known = generation;
            return true;
        }

        // (not in pbrt-v4) The importance mask that the viewer paints: one byte a pixel of the image (0 black, 255 white), row by row, in a
        // file of its own. The viewer makes it once it knows the size of the image, and writes into it; every write is followed by a
        // number that goes up, and the render reads the mask again when the number is not the one it knows.
        public int ImageWidth
        {
            get { return Read(OffWidth); }
        }

        public int ImageHeight
        {
            get { return Read(OffHeight); }
        }

        // How much of the importance the mask is (0 to 1: the importancemaskblend of the integrator)
        public double MaskBlend
        {
            get { return ReadDouble(OffMaskBlend); }
            set { WriteDouble(OffMaskBlend, value); }
        }

        // (the viewer) The firefly settings of the noise aware importance: the share of the weight that the pixels with fireflies are given on top
        // of what they have (0: none), and how many pixels around them take part; the render reads them at the end of its next epoch
        // and the shares of the mixture of the pilot (the flat importance with the mask), the noise and the tail stages
        public void SetNoiseSettings(double fireflyBoost, int fireflyGrow, double pilotShare, double noiseShare, double tailShare)
        {
            WriteDouble(OffFireflyBoost, fireflyBoost);
            Write(OffFireflyGrow, fireflyGrow);
            WriteDouble(OffMixture, pilotShare);
            WriteDouble(OffMixture + 8, noiseShare);
            WriteDouble(OffMixture + 16, tailShare);
            Write(OffNoiseGeneration, Read(OffNoiseGeneration) + 1);
        }

        // (the render) The settings, when they have changed since the generation that is known
        public bool ReadNoiseSettings(ref int known, out float fireflyBoost, out int fireflyGrow, out float pilotShare, out float noiseShare, out float tailShare)
        {
            fireflyBoost = 0;
            fireflyGrow = 0;
            pilotShare = 0;
            noiseShare = 0;
            tailShare = 0;
            int generation = Read(OffNoiseGeneration);
            if (generation == known)
            {
                return false;
            }
            known = generation;
            fireflyBoost = (float)ReadDouble(OffFireflyBoost);
            fireflyGrow = Read(OffFireflyGrow);
            pilotShare = (float)ReadDouble(OffMixture);
            noiseShare = (float)ReadDouble(OffMixture + 8);
            tailShare = (float)ReadDouble(OffMixture + 16);
            return true;
        }

        // (the render) The render uses the noise aware importance; the viewer shows its controls for such a render only
        public bool NoiseAware
        {
            get { return Read(OffNoiseAware) != 0; }
            set { Write(OffNoiseAware, value ? 1 : 0); }
        }

        // (the viewer) How much of the luminance of a state the chains or the pixels follow besides the importance weight (0 to 1, as a share of the exponent
        // of the stage; 0 the weight alone); the render takes it at the end of its next epoch, with the other noise aware settings
        public void SetLuminanceScale(double scale)
        {
            WriteDouble(OffTargetWanted, scale + 1);
            Write(OffNoiseGeneration, Read(OffNoiseGeneration) + 1);
        }

        // (the render) What the viewer asked for, below 0 when it has not asked
        // (the viewer) Whether the outlier paths of the render mark their pixels on the firefly map; the render takes it with the other noise aware settings
        public void SetPathOutliers(bool on)
        {
            Write(OffPathOutliersWanted, on ? 2 : 1);
            Write(OffNoiseGeneration, Read(OffNoiseGeneration) + 1);
        }

        public int PathOutliersWanted
        {
            get { return Read(OffPathOutliersWanted); }
        }

        public float LuminanceScaleWanted
        {
            get { return (float)(ReadDouble(OffTargetWanted) - 1); }
        }

        // (the render) What the render follows now, for the viewer to show (below 0 until the render has said)
        public float LuminanceScaleOfRender
        {
            get { return (float)(ReadDouble(OffTargetOfRender) - 1); }
            set { WriteDouble(OffTargetOfRender, value + 1); }
        }

        public int MaskGeneration
        {
            get { return Read(OffMaskGeneration); }
        }

        // (the viewer) The mask file, of the size of the image, made if there is none; false while the image has no size yet
        public bool OpenMask()
        {
            int width = Read(OffWidth);
            int height = Read(OffHeight);
            if (width <= 0 || height <= 0)
            {
                return false;
            }
            if (maskPointer != null)
            {
                return true;
            }
            maskBytes = (long)width * height;
            FileStream stream = new FileStream(path + MaskSuffix, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < maskBytes)
            {
                stream.SetLength(maskBytes);
            }
            maskFile = MemoryMappedFile.CreateFromFile(stream, null, maskBytes, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
            maskView = maskFile.CreateViewAccessor(0, maskBytes, MemoryMappedFileAccess.ReadWrite);
            byte* pointer = null;
            maskView.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            maskPointer = pointer + maskView.PointerOffset;
            maskWidth = width;
            stream.Dispose();
            return true;
        }

        // (the viewer) The pixels of a rectangle of the mask (width x height bytes, row by row) are written at (x, y), and the render told
        public void WriteMask(byte[] pixels, int x, int y, int width, int height)
        {
            if (!OpenMask())
            {
                return;
            }
            for (int row = 0; row < height; ++row)
            {
                int target = (y + row) * maskWidth + x;
                for (int column = 0; column < width; ++column)
                {
                    maskPointer[target + column] = pixels[row * width + column];
                }
            }
            Write(OffMaskGeneration, Read(OffMaskGeneration) + 1);
        }

        // (the render) The mask and its blend, if the viewer has written it since the number given (and then the number is the new one)
        public bool ReadMask(ref int known, out float[] mask, out float blend)
        {
            mask = null;
            blend = 0.5f;
            int generation = Read(OffMaskGeneration);
            if (generation == known)
            {
                return false;
            }
            int width = Read(OffWidth);
            int height = Read(OffHeight);
            if (width <= 0 || height <= 0 || !File.Exists(path + MaskSuffix))
            {
                return false;
            }
            long bytes = (long)width * height;
            FileStream stream = new FileStream(path + MaskSuffix, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < bytes)
            {
                stream.Dispose();
                return false;
            }
            MemoryMappedFile file = MemoryMappedFile.CreateFromFile(stream, null, bytes, MemoryMappedFileAccess.Read, HandleInheritability.None, false);
            MemoryMappedViewAccessor view = file.CreateViewAccessor(0, bytes, MemoryMappedFileAccess.Read);
            byte* pointer = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            byte* source = pointer + view.PointerOffset;
            mask = new float[bytes];
            for (long i = 0; i < bytes; ++i)
            {
                mask[i] = source[i] / 255f;
            }
            view.SafeMemoryMappedViewHandle.ReleasePointer();
            view.Dispose();
            file.Dispose();
            stream.Dispose();
            double wanted = ReadDouble(OffMaskBlend);
            blend = wanted > 0 ? (float)Math.Min(1.0, wanted) : 0.5f;
            known = generation;
            return true;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Release(ref maskView, ref maskFile, ref maskPointer);
            Release(ref imageView, ref imageFile, ref imagePointer);
            Release(ref headerView, ref headerFile, ref headerPointer);
        }

        // SharedRender Private Methods
        private SharedRender(string path, FileStream stream, MemoryMappedFileAccess access)
        {
            this.path = path;
            headerFile = MemoryMappedFile.CreateFromFile(stream, null, HeaderSize, access, HandleInheritability.None, false);
            headerView = headerFile.CreateViewAccessor(0, HeaderSize, access);
            byte* pointer = null;
            headerView.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            headerPointer = pointer + headerView.PointerOffset;
            stream.Dispose();
        }

        private static void Release(ref MemoryMappedViewAccessor view, ref MemoryMappedFile file, ref byte* pointer)
        {
            if (view != null)
            {
                if (pointer != null)
                {
                    view.SafeMemoryMappedViewHandle.ReleasePointer();
                    pointer = null;
                }
                view.Dispose();
                view = null;
            }
            if (file != null)
            {
                file.Dispose();
                file = null;
            }
        }

        private void MakeImageFile(int width, int height, int channels)
        {
            slotBytes = (long)width * height * channels * sizeof(float);
            FileStream stream = new FileStream(path + ImageSuffix, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            stream.SetLength(2 * slotBytes);
            imageFile = MemoryMappedFile.CreateFromFile(stream, null, 2 * slotBytes, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
            imageView = imageFile.CreateViewAccessor(0, 2 * slotBytes, MemoryMappedFileAccess.ReadWrite);
            byte* pointer = null;
            imageView.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            imagePointer = pointer + imageView.PointerOffset;
            stream.Dispose();
        }

        private void OpenImageFile(int width, int height, int channels)
        {
            slotBytes = (long)width * height * channels * sizeof(float);
            FileStream stream = new FileStream(path + ImageSuffix, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            imageFile = MemoryMappedFile.CreateFromFile(stream, null, 2 * slotBytes, MemoryMappedFileAccess.Read, HandleInheritability.None, false);
            imageView = imageFile.CreateViewAccessor(0, 2 * slotBytes, MemoryMappedFileAccess.Read);
            byte* pointer = null;
            imageView.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            imagePointer = pointer + imageView.PointerOffset;
            stream.Dispose();
        }

        private int Read(int offset)
        {
            return Volatile.Read(ref *(int*)(headerPointer + offset));
        }

        private void Write(int offset, int value)
        {
            Volatile.Write(ref *(int*)(headerPointer + offset), value);
        }

        private double ReadDouble(int offset)
        {
            return Volatile.Read(ref *(double*)(headerPointer + offset));
        }

        private void WriteDouble(int offset, double value)
        {
            Volatile.Write(ref *(double*)(headerPointer + offset), value);
        }

        private void WriteText(int offset, int size, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            int length = Math.Min(bytes.Length, size - 1);
            for (int i = 0; i < length; ++i)
            {
                headerPointer[offset + i] = bytes[i];
            }
            headerPointer[offset + length] = 0;
        }

        private string ReadText(int offset, int size)
        {
            int length = 0;
            while (length < size && headerPointer[offset + length] != 0)
            {
                ++length;
            }
            return Encoding.UTF8.GetString(headerPointer + offset, length);
        }

        private void WriteLayerSettings(int at, LightLayer layer)
        {
            Write(at + OffLayerEnabled, layer.enabled ? 1 : 0);
            float* floats = (float*)(headerPointer + at + OffLayerScale);
            floats[0] = layer.scale;
            floats[1] = layer.tint.r;
            floats[2] = layer.tint.g;
            floats[3] = layer.tint.b;
            floats[4] = layer.temperature;
        }

        private void ReadLayerSettings(int at, LightLayer layer)
        {
            layer.enabled = Read(at + OffLayerEnabled) != 0;
            float* floats = (float*)(headerPointer + at + OffLayerScale);
            layer.scale = floats[0];
            layer.tint = new RGB(floats[1], floats[2], floats[3]);
            layer.temperature = floats[4];
        }

        // SharedRender Private Members
        private const int Magic = 0x4D414749;
        private const int HeaderSize = 32768;
        private const string ImageSuffix = ".img";
        private const string MaskSuffix = ".mask";
        private const int OffMaskGeneration = 24576;
        private const int OffMaskBlend = 24584;
        private const int OffFireflyBoost = 24592;
        private const int OffFireflyGrow = 24600;
        private const int OffNoiseGeneration = 24604;
        private const int OffMixture = 24608;
        private const int OffNoiseAware = 24640;
        private const int OffTargetWanted = 24648;
        private const int OffTargetOfRender = 24656;
        private const int OffPathOutliersWanted = 24664;
        private const int OffMagic = 0;
        private const int OffState = 8;
        private const int OffWorkerPid = 12;
        private const int OffGeneration = 16;
        private const int OffWidth = 24;
        private const int OffHeight = 28;
        private const int OffChannels = 32;
        private const int OffPasses = 36;
        private const int OffThreads = 40;
        private const int OffLayerCount = 44;
        private const int OffElapsed = 48;
        private const int OffImageSpp = 56;
        private const int OffQuit = 64;
        private const int OffPause = 68;
        private const int OffStop = 72;
        private const int OffThreadsWanted = 76;
        private const int OffHaltSpp = 80;
        private const int OffDevelopRequests = 84;
        private const int OffHaltTime = 88;
        private const int OffDevelopInterval = 96;
        private const int OffLayerSettings = 104;
        private const int OffViewerPid = 108;
        private const int OffImageReady = 112;
        private const int OffPhaseFraction = 120;
        private const int OffPhase = 128;
        private const int PhaseSize = 128;
        private const int OffMessage = 256;
        private const int MessageSize = 1024;
        private const int OffChannelNames = 1280;
        private const int ChannelNamesSize = 16384;
        private const int OffLayers = 18432;
        private const int LayerSize = 96;
        private const int LayerNameSize = 64;
        private const int OffLayerLights = 64;
        private const int OffLayerEnabled = 68;
        private const int OffLayerScale = 72;
        private readonly string path;
        private MemoryMappedFile headerFile, imageFile, maskFile;
        private MemoryMappedViewAccessor headerView, imageView, maskView;
        private byte* headerPointer, imagePointer, maskPointer;
        private long maskBytes;
        private int maskWidth;
        private long slotBytes;
        private float[] staging;
        private bool disposed;
    }
}

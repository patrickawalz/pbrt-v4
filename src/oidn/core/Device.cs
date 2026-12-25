// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/engine.h, engine.cpp, device.h, device.cpp, subdevice.h,
// subdevice.cpp, verbose.h)

using System;
using System.Collections.Generic;
using System.Threading;

namespace Oidn
{
    public class Verbose
    {
        protected int verbose = 0;

        public bool isVerbose(int minVerbose = 1)
        {
            return verbose >= minVerbose;
        }

        public void printWarning(string message)
        {
            if (isVerbose())
            {
                Console.Error.WriteLine("Warning: " + message);
            }
        }

        public void printError(string message)
        {
            if (isVerbose())
            {
                Console.Error.WriteLine("Error: " + message);
            }
        }

        protected static bool getEnvVar(string name, ref int value)
        {
            string text = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            int parsed;
            if (!int.TryParse(text, out parsed))
            {
                return false;
            }

            value = parsed;
            return true;
        }

        protected static bool isEnvVar(string name)
        {
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name));
        }
    }

    // Execution engine of a subdevice
    public abstract unsafe class Engine
    {
        private Subdevice subdevice = null; // each engine belongs to a subdevice

        public abstract Device getDevice();

        public Subdevice getSubdevice()
        {
            return subdevice;
        }

        // set once by Subdevice
        public void setSubdevice(Subdevice subdevice)
        {
            if (this.subdevice != null)
            {
                throw new InvalidOperationException("subdevice already set");
            }
            this.subdevice = subdevice;
        }

        // Heap
        public virtual Heap newHeap(ulong byteSize, Storage storage)
        {
            return new USMHeap(this, byteSize, storage);
        }

        // Buffer

        // Returns the actual size and required alignment of a buffer allocated from a heap/arena
        public virtual SizeAndAlignment getBufferByteSizeAndAlignment(ulong byteSize, Storage storage)
        {
            return new SizeAndAlignment(byteSize, Platform.memoryAlignment);
        }

        public virtual Buffer newBuffer(ulong byteSize, Storage storage)
        {
            return new USMBuffer(this, byteSize, storage);
        }

        public virtual Buffer newBuffer(void* ptr, ulong byteSize)
        {
            return new USMBuffer(this, ptr, byteSize);
        }

        public virtual Buffer newBuffer(Arena arena, ulong byteSize, ulong byteOffset)
        {
            return new USMBuffer(arena, byteSize, byteOffset);
        }

        // Tensor
        public virtual bool isSupported(TensorDesc desc)
        {
            // We store tensor byte offsets in 32-bit unsigned integers
            return desc.getByteSize() <= uint.MaxValue;
        }

        public virtual Tensor newTensor(TensorDesc desc, Storage storage = Storage.Device)
        {
            if (!isSupported(desc))
            {
                throw new ArgumentException("unsupported tensor descriptor");
            }
            return new DeviceTensor(this, desc, storage);
        }

        public virtual Tensor newTensor(Buffer buffer, TensorDesc desc, ulong byteOffset = 0)
        {
            if (!isSupported(desc))
            {
                throw new ArgumentException("unsupported tensor descriptor");
            }
            if (buffer.getEngine() != this)
            {
                throw new ArgumentException("buffer was created by a different engine");
            }
            return new DeviceTensor(buffer, desc, byteOffset);
        }

        // Ops
        public virtual bool isConvSupported(Fusion fusion)
        {
            return fusion == Fusion.None;
        }

        public virtual bool isConcatConvSupported(Fusion fusion)
        {
            return false;
        }

        public abstract Conv newConv(ConvDesc desc);

        public virtual ConcatConv newConcatConv(ConcatConvDesc desc)
        {
            throw new InvalidOperationException("concat+conv operation is not implemented");
        }

        public abstract Pool newPool(PoolDesc desc);
        public abstract Upsample newUpsample(UpsampleDesc desc);
        public abstract Autoexposure newAutoexposure(ImageDesc srcDesc);
        public abstract InputProcess newInputProcess(InputProcessDesc desc);
        public abstract OutputProcess newOutputProcess(OutputProcessDesc desc);
        public abstract ImageCopy newImageCopy();

        // Unified shared memory (USM)
        public virtual void* usmAlloc(ulong byteSize, Storage storage)
        {
            throw new InvalidOperationException("USM is not supported by the device");
        }

        public virtual void usmFree(void* ptr, Storage storage)
        {
            throw new InvalidOperationException("USM is not supported by the device");
        }

        public virtual void usmCopy(void* dstPtr, void* srcPtr, ulong byteSize)
        {
            throw new InvalidOperationException("USM is not supported by the device");
        }

        public virtual void submitUSMCopy(void* dstPtr, void* srcPtr, ulong byteSize)
        {
            throw new InvalidOperationException("USM is not supported by the device");
        }

        // Enqueues a host function
        public abstract void submitHostFunc(Action f, CancellationToken ct = null);

        // Issues all previously submitted commands (does not block)
        public virtual void flush()
        {
        }

        // Waits for all previously submitted commands to complete (blocks)
        public abstract void wait();

        // Calls wait() or flush() depending on the sync mode
        public void sync(SyncMode syncMode)
        {
            if (syncMode == SyncMode.Blocking)
            {
                wait();
            }
            else
            {
                flush();
            }
        }
    }

    // Subdevice consisting of an engine and some shared resources
    public sealed class Subdevice
    {
        private Engine engine; // must be declared first / destroyed last

        // Resources
        private ScratchArenaManager scratchArenaManager;
        private Dictionary<IntPtr, Dictionary<string, Tensor>> cachedTensors = new Dictionary<IntPtr, Dictionary<string, Tensor>>(); // cached weights

        public Subdevice(Engine engine)
        {
            this.engine = engine;
            engine.setSubdevice(this);
            scratchArenaManager = new ScratchArenaManager(engine);
        }

        public Engine getEngine()
        {
            return engine;
        }

        // Scratch
        public Arena newScratchArena(ulong byteSize, string name = "")
        {
            return new ScratchArena(scratchArenaManager, byteSize, name);
        }

        public void trimScratch()
        {
            scratchArenaManager.trim();
        }

        // Tensor cache
        public unsafe Dictionary<string, Tensor> getCachedTensors(void* key)
        {
            Dictionary<string, Tensor> tensors;
            if (!cachedTensors.TryGetValue((IntPtr)key, out tensors))
            {
                tensors = new Dictionary<string, Tensor>();
                cachedTensors[(IntPtr)key] = tensors;
            }
            return tensors;
        }
    }

    public abstract unsafe class Device : Verbose
    {
        protected List<Subdevice> subdevices = new List<Subdevice>();

        // Native tensor layout
        protected DataType tensorDataType = DataType.Float32;
        protected DataType weightDataType = DataType.Float32;
        protected TensorLayout tensorLayout = TensorLayout.chw;
        protected TensorLayout weightLayout = TensorLayout.oihw;
        protected int tensorBlockC = 1;
        protected int minTileAlignment = 1; // minimum spatial tile alignment in pixels

        protected bool systemMemorySupported = false;
        protected bool managedMemorySupported = false;

        // State
        protected bool dirty = true;
        protected bool committed = false;

        // Thread-safety
        private object mutex = new object();

        // Error handling
        private OidnException asyncError = null;
        private object asyncErrorMutex = new object();

        protected Device()
        {
            // Get default values from environment variables
            getEnvVar("OIDN_VERBOSE", ref verbose);
        }

        public object getMutex()
        {
            return mutex;
        }

        public void setAsyncError(Error code, string message)
        {
            // Update the stored async error only if the previous error was thrown
            lock (asyncErrorMutex)
            {
                if (asyncError == null)
                {
                    asyncError = new OidnException(code, message);
                }
            }
        }

        public abstract DeviceType getType();

        public virtual int getInt(string name)
        {
            if (name == "type")
            {
                return (int)getType();
            }
            else if (name == "verbose")
            {
                return verbose;
            }
            else if (name == "systemMemorySupported")
            {
                return systemMemorySupported ? 1 : 0;
            }
            else if (name == "managedMemorySupported")
            {
                return managedMemorySupported ? 1 : 0;
            }
            else
            {
                throw new OidnException(Error.InvalidArgument, "unknown device parameter or type mismatch: '" + name + "'");
            }
        }

        public virtual void setInt(string name, int value)
        {
            if (name == "verbose")
            {
                if (!isEnvVar("OIDN_VERBOSE"))
                {
                    verbose = value;
                }
                else if (verbose != value)
                {
                    printWarning("OIDN_VERBOSE environment variable overrides device parameter");
                }
            }
            else
            {
                printWarning("unknown device parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public bool isCommitted()
        {
            return committed;
        }

        public void checkCommitted()
        {
            if (dirty)
            {
                throw new OidnException(Error.InvalidOperation, "changes to the device are not committed");
            }
        }

        public void commit()
        {
            if (isCommitted())
            {
                throw new OidnException(Error.InvalidOperation, "device can be committed only once");
            }

            if (isVerbose())
            {
                Console.WriteLine();
                Console.WriteLine("Open Image Denoise (C# port of Intel(R) Open Image Denoise 2.5.1)");
                Console.WriteLine("  Compiler  : .NET " + Environment.Version);
                Console.WriteLine("  OS        : " + System.Runtime.InteropServices.RuntimeInformation.OSDescription);
            }

            init();

            if (isVerbose())
            {
                Console.WriteLine();
            }

            dirty = false;
            committed = true;
        }

        // User-owned buffer
        public Buffer newUserBuffer(ulong byteSize, Storage storage)
        {
            return getEngine().newBuffer(byteSize, storage).toUser();
        }

        public Buffer newUserBuffer(void* ptr, ulong byteSize)
        {
            return getEngine().newBuffer(ptr, byteSize).toUser();
        }

        // Filter
        public Filter newFilter(string type)
        {
            if (isVerbose(2))
            {
                Console.WriteLine("Filter: " + type);
            }

            Filter filter;
            if (type == "RT")
            {
                filter = new RTFilter(this);
            }
            else if (type == "RTLightmap")
            {
                filter = new RTLightmapFilter(this);
            }
            else
            {
                throw new OidnException(Error.InvalidArgument, "unknown filter type: '" + type + "'");
            }
            return filter;
        }

        // Subdevices
        public Subdevice getSubdevice(int i = 0)
        {
            return subdevices[i];
        }

        public int getNumSubdevices()
        {
            return subdevices.Count;
        }

        public Engine getEngine(int i = 0)
        {
            return getSubdevice(i).getEngine();
        }

        // Native tensor layout
        public DataType getTensorDataType()
        {
            return tensorDataType;
        }

        public DataType getWeightDataType()
        {
            return weightDataType;
        }

        public TensorLayout getTensorLayout()
        {
            return tensorLayout;
        }

        public TensorLayout getWeightLayout()
        {
            return weightLayout;
        }

        public int getTensorBlockC()
        {
            return tensorBlockC;
        }

        public int getMinTileAlignment()
        {
            return minTileAlignment;
        }

        public virtual bool needWeightAndBiasOnDevice()
        {
            return true;
        }

        // Memory
        public virtual Storage getPtrStorage(void* ptr)
        {
            return Storage.Undefined;
        }

        public bool isSystemMemorySupported()
        {
            return systemMemorySupported;
        }

        public bool isManagedMemorySupported()
        {
            return managedMemorySupported;
        }

        public void trimScratch()
        {
            foreach (Subdevice subdevice in subdevices)
            {
                subdevice.trimScratch();
            }
        }

        // Executes operations on the device, making sure to wait/flush and release temporary
        // allocations at the end, even if an exception is thrown
        public virtual void execute(Action f, SyncMode sync = SyncMode.Blocking)
        {
            try
            {
                f();
            }
            catch (Exception)
            {
                // Make sure to synchronize even if an exception has been thrown
                syncAndThrow(sync);
                throw;
            }

            syncAndThrow(sync);
        }

        // Synchronizes all subdevices (does not block)
        public virtual void submitBarrier()
        {
        }

        // Issues all previously submitted commands (does not block)
        public virtual void flush()
        {
        }

        // Waits for all previously submitted commands to complete (blocks)
        public abstract void wait();

        // Waits for all previously submitted commands to complete, and throws the first asynchronous
        // error that occured since the previous invocation of this function (blocks)
        public void waitAndThrow()
        {
            wait();

            // If an asynchronous error was stored, throw it now
            lock (asyncErrorMutex)
            {
                if (asyncError != null)
                {
                    OidnException error = asyncError;
                    asyncError = null; // clear the error
                    throw error;
                }
            }
        }

        // Calls waitAndThrow() or flush() depending on the sync mode
        public void syncAndThrow(SyncMode sync)
        {
            if (sync == SyncMode.Blocking)
            {
                waitAndThrow();
            }
            else
            {
                flush();
            }
        }

        protected abstract void init();
    }
}

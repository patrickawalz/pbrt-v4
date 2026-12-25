// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/buffer.h, buffer.cpp, heap.h, heap.cpp, arena.h, arena.cpp)

using System;
using System.Collections.Generic;

namespace Oidn
{
    // -----------------------------------------------------------------------------------------------
    // Buffer
    // -----------------------------------------------------------------------------------------------

    // Generic buffer object
    public abstract unsafe class Buffer
    {
        private Device userBufferDevice; // user buffers must keep a reference to the device

        protected Arena arena;      // arena where the buffer is allocated (optional)
        protected ulong byteOffset = 0; // offset of the buffer in the arena

        private HashSet<Memory> mems = new HashSet<Memory>();

        protected Buffer()
        {
        }

        protected Buffer(Arena arena, ulong byteOffset)
        {
            this.arena = arena;
            this.byteOffset = byteOffset;
            arena.getHeap().attach(this);
        }

        // Called by the derived class destructors
        protected void detachFromArena()
        {
            if (arena != null)
            {
                arena.getHeap().detach(this);
                arena = null;
            }
        }

        public abstract Engine getEngine();

        public Device getDevice()
        {
            return getEngine().getDevice();
        }

        public abstract void* getPtr();     // pointer in device address space
        public abstract void* getHostPtr(); // pointer in host address space if available, null otherwise
        public abstract ulong getByteSize();
        public abstract bool isShared();
        public abstract Storage getStorage();

        public Arena getArena()
        {
            return arena;
        }

        public virtual void read(ulong byteOffset, ulong byteSize, void* dstHostPtr,
                                 SyncMode sync = SyncMode.Blocking)
        {
            throw new OidnException(Error.InvalidOperation, "reading the buffer is not supported");
        }

        public virtual void write(ulong byteOffset, ulong byteSize, void* srcHostPtr,
                                  SyncMode sync = SyncMode.Blocking)
        {
            throw new OidnException(Error.InvalidOperation, "writing the buffer is not supported");
        }

        public Buffer newBuffer(ulong byteSize, ulong byteOffset = 0)
        {
            if (arena == null)
            {
                throw new OidnException(Error.InvalidOperation, "cannot suballocate a buffer without an arena");
            }
            if (!Platform.isRangeValid(byteOffset, byteSize, getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }
            return arena.newBuffer(byteSize, this.byteOffset + byteOffset);
        }

        public Tensor newTensor(TensorDesc desc, ulong byteOffset = 0)
        {
            return getEngine().newTensor(this, desc, byteOffset);
        }

        public Image newImage(ImageDesc desc, ulong byteOffset = 0)
        {
            return new Image(this, desc, byteOffset);
        }

        // Before returning a buffer to the user, it must be converted to a user buffer
        public Buffer toUser()
        {
            // User-owned buffers must hold a reference to the device to keep it alive
            userBufferDevice = getDevice();
            return this;
        }

        // Memory objects backed by the buffer must attach themselves
        internal void attach(Memory mem)
        {
            mems.Add(mem);
        }

        internal void detach(Memory mem)
        {
            mems.Remove(mem);
        }

        internal virtual void preRealloc()
        {
            foreach (Memory mem in mems)
            {
                mem.preRealloc();
            }
        }

        internal virtual void postRealloc()
        {
            foreach (Memory mem in mems)
            {
                mem.postRealloc();
            }
        }
    }

    // -----------------------------------------------------------------------------------------------
    // USMBuffer
    // -----------------------------------------------------------------------------------------------

    // Unified shared memory (USM) based buffer object
    public sealed unsafe class USMBuffer : Buffer, IDisposable
    {
        private Engine engine;
        private byte* ptr;
        private ulong byteSize;
        private bool shared;
        private Storage storage;
        private bool disposed;

        public USMBuffer(Engine engine, ulong byteSize, Storage storage)
        {
            this.engine = engine;
            this.ptr = null;
            this.byteSize = byteSize;
            this.shared = false;
            this.storage = storage;

            if (storage == Storage.Undefined)
            {
                this.storage = getDevice().isManagedMemorySupported() ? Storage.Managed : Storage.Host;
            }

            ptr = (byte*)engine.usmAlloc(byteSize, this.storage);
        }

        public USMBuffer(Engine engine, void* data, ulong byteSize, Storage storage = Storage.Undefined)
        {
            this.engine = engine;
            this.ptr = (byte*)data;
            this.byteSize = byteSize;
            this.shared = true;
            this.storage = storage;

            if (ptr == null)
            {
                throw new OidnException(Error.InvalidArgument, "buffer pointer is null");
            }

            if (storage == Storage.Undefined)
            {
                this.storage = engine.getDevice().getPtrStorage(ptr);
            }
        }

        public USMBuffer(Arena arena, ulong byteSize, ulong byteOffset)
            : base(arena, byteOffset)
        {
            this.engine = arena.getHeap().getEngine();
            this.ptr = null;
            this.byteSize = byteSize;
            this.shared = true;
            this.storage = arena.getHeap().getStorage();

            if (!Platform.isRangeValid(byteOffset, byteSize, arena.getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "arena range is out of bounds");
            }

            USMHeap heap = arena.getHeap() as USMHeap;
            if (heap == null)
            {
                throw new OidnException(Error.InvalidArgument, "buffer is incompatible with arena");
            }

            ptr = heap.ptr + byteOffset;
        }

        ~USMBuffer()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;

            if (disposing)
            {
                detachFromArena();
            }

            if (!shared && ptr != null)
            {
                try
                {
                    engine.usmFree(ptr, storage);
                }
                catch (Exception)
                {
                }
                ptr = null;
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public override void* getPtr()
        {
            return ptr;
        }

        public override void* getHostPtr()
        {
            return ptr;
        }

        public override ulong getByteSize()
        {
            return byteSize;
        }

        public override bool isShared()
        {
            return shared;
        }

        public override Storage getStorage()
        {
            return storage;
        }

        public override void read(ulong byteOffset, ulong byteSize, void* dstHostPtr, SyncMode sync = SyncMode.Blocking)
        {
            if (!Platform.isRangeValid(byteOffset, byteSize, this.byteSize))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }
            if (dstHostPtr == null && byteSize > 0)
            {
                throw new OidnException(Error.InvalidArgument, "destination host pointer is null");
            }

            if (sync == SyncMode.Blocking)
            {
                engine.usmCopy(dstHostPtr, ptr + byteOffset, byteSize);
            }
            else
            {
                engine.submitUSMCopy(dstHostPtr, ptr + byteOffset, byteSize);
            }
        }

        public override void write(ulong byteOffset, ulong byteSize, void* srcHostPtr, SyncMode sync = SyncMode.Blocking)
        {
            if (!Platform.isRangeValid(byteOffset, byteSize, this.byteSize))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }
            if (srcHostPtr == null && byteSize > 0)
            {
                throw new OidnException(Error.InvalidArgument, "source host pointer is null");
            }

            if (sync == SyncMode.Blocking)
            {
                engine.usmCopy(ptr + byteOffset, srcHostPtr, byteSize);
            }
            else
            {
                engine.submitUSMCopy(ptr + byteOffset, srcHostPtr, byteSize);
            }
        }

        internal override void postRealloc()
        {
            if (arena != null)
            {
                // The heap is empty if reallocating it has failed, in which case the buffer must become
                // null as well instead of pointing to a bogus address
                USMHeap heap = (USMHeap)arena.getHeap();
                ptr = (heap.ptr != null) ? heap.ptr + byteOffset : null;
            }
            base.postRealloc();
        }
    }

    // -----------------------------------------------------------------------------------------------
    // Memory
    // -----------------------------------------------------------------------------------------------

    // Memory object optionally backed by a buffer
    public abstract class Memory
    {
        protected Buffer buffer;    // buffer containing the data (optional)
        protected ulong byteOffset; // offset of the data in the buffer

        protected Memory()
        {
            byteOffset = 0;
        }

        protected Memory(Buffer buffer, ulong byteOffset = 0)
        {
            this.buffer = buffer;
            this.byteOffset = byteOffset;
            buffer.attach(this);
        }

        // Replaces the destructor of the C++ class
        protected void detachFromBuffer()
        {
            if (buffer != null)
            {
                buffer.detach(this);
            }
        }

        public Buffer getBuffer()
        {
            return buffer;
        }

        public ulong getByteOffset()
        {
            return byteOffset;
        }

        // If the buffer gets reallocated, these must be called to free/re-init internal resources
        internal virtual void preRealloc()
        {
        }

        internal virtual void postRealloc()
        {
        }
    }

    // -----------------------------------------------------------------------------------------------
    // Heap
    // -----------------------------------------------------------------------------------------------

    public abstract class Heap
    {
        private HashSet<Buffer> buffers = new HashSet<Buffer>();

        public abstract Engine getEngine();
        public abstract ulong getByteSize();
        public abstract Storage getStorage();
        public abstract void realloc(ulong newByteSize);

        protected void preRealloc()
        {
            foreach (Buffer buffer in buffers)
            {
                buffer.preRealloc();
            }
        }

        protected void postRealloc()
        {
            foreach (Buffer buffer in buffers)
            {
                buffer.postRealloc();
            }
        }

        internal void attach(Buffer buffer)
        {
            buffers.Add(buffer);
        }

        internal void detach(Buffer buffer)
        {
            buffers.Remove(buffer);
        }
    }

    // Unified shared memory (USM) based heap
    public sealed unsafe class USMHeap : Heap, IDisposable
    {
        private Engine engine;
        internal byte* ptr;
        private ulong byteSize;
        private Storage storage;
        private bool disposed;

        public USMHeap(Engine engine, ulong byteSize, Storage storage)
        {
            this.engine = engine;
            this.ptr = null;
            this.byteSize = byteSize;
            this.storage = storage;

            if (storage == Storage.Undefined)
            {
                this.storage = Storage.Device;
            }

            ptr = (byte*)engine.usmAlloc(byteSize, this.storage);
        }

        ~USMHeap()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;

            try
            {
                engine.usmFree(ptr, storage);
            }
            catch (Exception)
            {
            }
            ptr = null;
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public override ulong getByteSize()
        {
            return byteSize;
        }

        public override Storage getStorage()
        {
            return storage;
        }

        public override void realloc(ulong newByteSize)
        {
            if (newByteSize == byteSize)
            {
                return;
            }

            preRealloc();

            // The old memory is freed before allocating the new one to avoid having to hold both at the
            // same time, which would increase the peak memory usage
            engine.usmFree(ptr, storage);
            ptr = null;
            byteSize = 0;

            try
            {
                ptr = (byte*)engine.usmAlloc(newByteSize, storage);
                byteSize = newByteSize;
            }
            catch (Exception)
            {
                // No attempt is made to allocate the old size again: running out of memory is usually not
                // recoverable, and it could fail as well. The heap is simply left empty, but the buffers
                // attached to it must be still updated, otherwise they would keep pointing to the memory
                // which has just been freed.
                postRealloc();
                throw;
            }

            postRealloc();
        }
    }

    // -----------------------------------------------------------------------------------------------
    // Arena
    // -----------------------------------------------------------------------------------------------

    public abstract class Arena
    {
        public abstract Engine getEngine();
        public abstract Heap getHeap();
        public abstract ulong getByteSize();
        public abstract Storage getStorage();
        public abstract Buffer newBuffer(ulong byteSize, ulong byteOffset = 0);
    }

    // Manages scratch arenas sharing the same memory
    public sealed class ScratchArenaManager
    {
        // Allocation consisting of a heap and a set of scratch arenas sharing this heap
        private sealed class Alloc
        {
            public Heap heap;
            public HashSet<ScratchArena> arenas = new HashSet<ScratchArena>();
        }

        internal Engine engine;
        private Dictionary<string, Alloc> allocs = new Dictionary<string, Alloc>();

        public ScratchArenaManager(Engine engine)
        {
            this.engine = engine;
        }

        // Trim the heap(s) to the minimum size required by the attached arenas
        public void trim()
        {
            foreach (KeyValuePair<string, Alloc> item in allocs)
            {
                Alloc alloc = item.Value;

                if (alloc.arenas.Count == 0)
                {
                    // Free the heap because no more arenas are attached
                    IDisposable disposable = alloc.heap as IDisposable;
                    if (disposable != null)
                    {
                        disposable.Dispose();
                    }
                    alloc.heap = null;
                }
                else
                {
                    // Decrease the size of the heap if possible
                    ulong newHeapByteSize = 0;
                    foreach (ScratchArena arena in alloc.arenas)
                    {
                        newHeapByteSize = Math.Max(newHeapByteSize, arena.byteSize);
                    }

                    if (newHeapByteSize < alloc.heap.getByteSize())
                    {
                        alloc.heap.realloc(newHeapByteSize);
                    }
                }
            }
        }

        // Attaches a scratch arena and returns the heap that backs its memory
        internal Heap attach(ScratchArena arena)
        {
            Alloc alloc;
            if (!allocs.TryGetValue(arena.name, out alloc))
            {
                alloc = new Alloc();
                allocs[arena.name] = alloc;
            }

            if (alloc.heap != null)
            {
                // Increase the size of the heap if necessary
                if (arena.byteSize > alloc.heap.getByteSize())
                {
                    alloc.heap.realloc(arena.byteSize);
                }
            }
            else
            {
                // Allocate a new heap
                alloc.heap = engine.newHeap(arena.byteSize, Storage.Device);
            }

            alloc.arenas.Add(arena);
            return alloc.heap;
        }

        // Detaches the scratch arena
        internal void detach(ScratchArena arena)
        {
            // We don't free/trim the heap yet because it's expensive. It can be done by calling trim().
            Alloc alloc;
            if (!allocs.TryGetValue(arena.name, out alloc))
            {
                alloc = new Alloc();
                allocs[arena.name] = alloc;
            }
            alloc.arenas.Remove(arena);
        }
    }

    // Scratch arena that shares memory with other scratch arenas having the same name
    public sealed class ScratchArena : Arena, IDisposable
    {
        private ScratchArenaManager manager;
        private Heap heap;       // heap that backs the memory of this arena
        internal ulong byteSize; // size of this arena
        internal string name;
        private bool disposed;

        public ScratchArena(ScratchArenaManager manager, ulong byteSize, string name)
        {
            this.manager = manager;
            this.heap = null;
            this.byteSize = byteSize;
            this.name = name;
            heap = manager.attach(this);
        }

        ~ScratchArena()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;

            try
            {
                manager.detach(this);
            }
            catch (Exception)
            {
            }
        }

        public override Engine getEngine()
        {
            return manager.engine;
        }

        public override Heap getHeap()
        {
            return heap;
        }

        public override ulong getByteSize()
        {
            return byteSize;
        }

        public override Storage getStorage()
        {
            return heap.getStorage();
        }

        public override Buffer newBuffer(ulong byteSize, ulong byteOffset = 0)
        {
            return manager.engine.newBuffer(this, byteSize, byteOffset);
        }
    }
}

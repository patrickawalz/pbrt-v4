// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/op.h, op.cpp, progress.h, progress.cpp, record.h, tile.h)

using System;
using System.Threading;

namespace Oidn
{
    // Progress monitor callback function: returns false to cancel the operation
    public delegate bool ProgressMonitorFunction(object userPtr, double n);

    // Cancellation request state for asynchronous operations
    public class CancellationToken
    {
        private volatile bool cancelled;

        public CancellationToken()
        {
            cancelled = false;
        }

        public bool isCancelled()
        {
            return cancelled;
        }

        public void cancel()
        {
            cancelled = true;
        }
    }

    // Progress monitoring for asynchronous operations
    public sealed class Progress : CancellationToken
    {
        private ProgressMonitorFunction func;
        private object userPtr;
        private ulong total;    // maximum progress value
        private ulong current;  // current progress value
        internal bool started;  // whether any progress updates have been submitted yet
        private object mutex = new object();

        public Progress(ProgressMonitorFunction func, object userPtr, ulong total)
        {
            this.func = func;
            this.userPtr = userPtr;
            this.total = total;
            this.current = 0;
            this.started = false;

            if (func == null)
            {
                throw new ArgumentException("progress monitor function is null");
            }
        }

        private void update(ulong delta)
        {
            lock (mutex)
            {
                current = Math.Min(current + delta, total);
                if (!func(userPtr, (double)current / (double)total))
                {
                    cancel();
                }
            }
        }

        // Enqueues a progress update, advancing the progress with the specified amount, and calling
        // the progress monitor function
        public static void submitUpdate(Engine engine, Progress progress, ulong delta = 0)
        {
            if (progress.isCancelled())
            {
                throw new OidnException(Error.Cancelled, "execution was cancelled");
            }

            if (!progress.started || delta != 0) // always submit the first update
            {
                engine.submitHostFunc(delegate ()
                {
                    progress.update(delta);
                }, progress);
                progress.started = true;
            }
        }
    }

    // Abstract operation class
    public abstract class Op
    {
        private string name;

        public abstract Engine getEngine();

        // Support must be checked before getting the scratch size or submission
        public virtual bool isSupported()
        {
            return true;
        }

        // Scratch memory
        public virtual ulong getScratchByteSize()
        {
            return 0;
        }

        public virtual void setScratch(Buffer scratch)
        {
        }

        // Finalization is required before submission
        public virtual void finalize()
        {
        }

        // Enqueues the operation to the engine, optionally updating the progress as well
        public abstract void submit(Progress progress = null);

        // Returns the estimated amount of work for progress monitoring
        public virtual ulong getWorkAmount()
        {
            return 1;
        }

        // Name for debugging purposes
        public string getName()
        {
            return name;
        }

        public void setName(string name)
        {
            this.name = name;
        }
    }

    // Base class for most operations (except compound operations, e.g. Graph)
    public abstract class BaseOp : Op
    {
        public sealed override void submit(Progress progress = null)
        {
            Engine engine = null;
            if (progress != null)
            {
                engine = getEngine();
                Progress.submitUpdate(engine, progress);
            }

            submitKernels(progress);

            if (progress != null)
            {
                Progress.submitUpdate(engine, progress, getWorkAmount());
            }
        }

        // Enqueues the kernel(s) of the operation to the engine, which may be cancelled if supported
        public abstract void submitKernels(CancellationToken ct = null);
    }

    // Plain value or structure stored in a buffer
    public sealed unsafe class Record<T> : Memory where T : unmanaged
    {
        public Record(Buffer buffer, ulong byteOffset = 0)
            : base(buffer, byteOffset)
        {
            if (!Platform.isRangeValid(byteOffset, (ulong)sizeof(T), buffer.getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }
        }

        public T* getPtr()
        {
            return (T*)((byte*)buffer.getPtr() + byteOffset);
        }
    }

    public struct Tile
    {
        public int hSrcBegin;
        public int wSrcBegin;
        public int hDstBegin;
        public int wDstBegin;
        public int H;
        public int W;
    }
}

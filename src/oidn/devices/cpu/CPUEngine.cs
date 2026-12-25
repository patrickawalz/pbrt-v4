// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (devices/cpu/cpu_engine.h, cpu_engine.cpp, tasking.h)
//
// TBB's task_arena is replaced by Parallel.For with MaxDegreeOfParallelism set to the number of
// threads of the arena, and std::thread by System.Threading.Thread.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Oidn
{
    public unsafe class CPUEngine : Engine, IDisposable
    {
        private struct Task
        {
            public Action func;
            public CancellationToken ct;
        }

        private CPUDevice device;
        private int numThreads;

        // Queue for executing functions asynchronously
        private Queue<Task> queue = new Queue<Task>();     // queue of tasks to execute
        private bool queueShutdown = false;                // flag to signal the queue thread to shutdown
        private Thread queueThread;                        // thread that processes the queue
        private object queueMutex = new object();          // mutex and condition variable for the queue
        private ParallelOptions parallelOptions;           // the "arena"
        private bool disposed = false;

        public CPUEngine(CPUDevice device, int numThreads)
        {
            this.device = device;

            // Create the task arena
            int maxNumThreads = Environment.ProcessorCount;
            this.numThreads = (numThreads > 0) ? Math.Min(numThreads, maxNumThreads) : maxNumThreads;
            parallelOptions = new ParallelOptions();
            parallelOptions.MaxDegreeOfParallelism = this.numThreads;

            // Start the queue processing thread
            queueThread = new Thread(processQueue);
            queueThread.IsBackground = true;
            queueThread.Name = "OIDN queue";
            queueThread.Start();
        }

        public override Device getDevice()
        {
            return device;
        }

        public int getNumThreads()
        {
            return numThreads;
        }

        // Ops
        public override bool isConvSupported(Fusion fusion)
        {
            return fusion == Fusion.None;
        }

        public override bool isConcatConvSupported(Fusion fusion)
        {
            return fusion == Fusion.None;
        }

        public override Conv newConv(ConvDesc desc)
        {
            return new CPUConv(this, desc);
        }

        public override ConcatConv newConcatConv(ConcatConvDesc desc)
        {
            return new PreConcatConvCHW(this, desc);
        }

        public override Pool newPool(PoolDesc desc)
        {
            return new CPUPool(this, desc);
        }

        public override Upsample newUpsample(UpsampleDesc desc)
        {
            return new CPUUpsample(this, desc);
        }

        public override Autoexposure newAutoexposure(ImageDesc srcDesc)
        {
            return new CPUAutoexposure(this, srcDesc);
        }

        public override InputProcess newInputProcess(InputProcessDesc desc)
        {
            return new CPUInputProcess(this, desc);
        }

        public override OutputProcess newOutputProcess(OutputProcessDesc desc)
        {
            return new CPUOutputProcess(this, desc);
        }

        public override ImageCopy newImageCopy()
        {
            return new CPUImageCopy(this);
        }

        // Unified shared memory (USM)
        public override void* usmAlloc(ulong byteSize, Storage storage)
        {
            if (storage != Storage.Host && storage != Storage.Device && storage != Storage.Managed)
            {
                throw new OidnException(Error.InvalidArgument, "invalid storage mode");
            }

            if (byteSize == 0)
            {
                return null;
            }
            return Platform.alignedMalloc(byteSize);
        }

        public override void usmFree(void* ptr, Storage storage)
        {
            if (ptr != null)
            {
                Platform.alignedFree(ptr);
            }
        }

        public override void usmCopy(void* dstPtr, void* srcPtr, ulong byteSize)
        {
            submitUSMCopy(dstPtr, srcPtr, byteSize);
            wait();
        }

        public override void submitUSMCopy(void* dstPtr, void* srcPtr, ulong byteSize)
        {
            IntPtr dst = (IntPtr)dstPtr;
            IntPtr src = (IntPtr)srcPtr;
            submitFunc(delegate ()
            {
                System.Buffer.MemoryCopy((void*)src, (void*)dst, byteSize, byteSize);
            });
        }

        // Enqueues a function
        public void submitFunc(Action f, CancellationToken ct = null)
        {
            lock (queueMutex)
            {
                Task task;
                task.func = f;
                task.ct = ct;
                queue.Enqueue(task);
                Monitor.PulseAll(queueMutex);
            }
        }

        // Enqueues a host function
        public override void submitHostFunc(Action f, CancellationToken ct = null)
        {
            submitFunc(f, ct);
        }

        public override void wait()
        {
            lock (queueMutex)
            {
                while (queue.Count != 0)
                {
                    Monitor.Wait(queueMutex);
                }
            }
        }

        // parallel_for (tasking.h)
        public void parallel_for(int D0, Action<int> f)
        {
            Parallel.For(0, D0, parallelOptions, f);
        }

        public void parallel_for(long D0, Action<long> f)
        {
            Parallel.For(0, D0, parallelOptions, f);
        }

        public void parallel_for(int D0, int D1, Action<int, int> f)
        {
            long total = (long)D0 * D1;
            Parallel.For(0, total, parallelOptions, delegate (long k)
            {
                f((int)(k / D1), (int)(k % D1));
            });
        }

        private void processQueue()
        {
            for (; ; )
            {
                Task task;

                // Wait until a task is available in the queue
                lock (queueMutex)
                {
                    while (queue.Count == 0 && !queueShutdown)
                    {
                        Monitor.Wait(queueMutex);
                    }
                    if (queue.Count == 0 && queueShutdown)
                    {
                        return;
                    }
                    task = queue.Peek();
                }

                // Execute queued tasks until the queue gets empty
                for (; ; )
                {
                    try
                    {
                        if (task.ct != null && task.ct.isCancelled())
                        {
                            device.setAsyncError(Error.Cancelled, "execution was cancelled");
                        }
                        else
                        {
                            task.func();
                        }
                    }
                    catch (Exception e)
                    {
                        // (the C++ code lets the exception terminate the process: here it is
                        // stored and thrown by the next wait of the device, as any async error)
                        device.setAsyncError(Error.Unknown, e.Message);
                    }

                    task = default(Task);

                    lock (queueMutex)
                    {
                        queue.Dequeue();
                        if (queue.Count == 0)
                        {
                            break;
                        }
                        task = queue.Peek();
                    }
                }

                lock (queueMutex)
                {
                    Monitor.PulseAll(queueMutex);
                }
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposed)
            {
                lock (queueMutex)
                {
                    queueShutdown = true;
                    Monitor.PulseAll(queueMutex);
                }
                if (disposing && queueThread != Thread.CurrentThread)
                {
                    queueThread.Join();
                }
                disposed = true;
            }
        }

        ~CPUEngine()
        {
            Dispose(false);
        }
    }
}

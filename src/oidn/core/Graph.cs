// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/graph.h, graph.cpp)

using System;
using System.Collections.Generic;

namespace Oidn
{
    public sealed class Graph : Op
    {
        // Temporary tensor allocation
        private sealed class TensorAlloc
        {
            public TensorDesc desc; // tensor descriptor
            public int id;          // allocation ID used by the scratch planner

            // Set only when planning allocations
            public Tensor tensor;

            public TensorAlloc(TensorDesc desc, int id)
            {
                this.desc = desc;
                this.id = id;
            }
        }

        private Engine engine;
        private List<Op> ops = new List<Op>();
        private Buffer scratch;               // scratch buffer
        private ulong scratchByteSize = 0;    // total size of scratch data
        private ulong privateByteSize = 0;    // total size of private data (e.g. constant tensors)
        private ulong workAmount = 0;         // total estimated amount of work for progress monitoring
        private bool dirty = false;
        private bool finalized = false;

        // Used only while building the graph
        private ArenaPlanner tensorScratchPlanner = new ArenaPlanner(); // tensor scratch allocation planner
        private ulong tensorScratchByteOffset = 0;                      // offset of tensor data in the scratch buffer
        private Dictionary<Op, TensorAlloc> tensorAllocs = new Dictionary<Op, TensorAlloc>();
        private List<Action> lazyInits = new List<Action>();            // lazy initialization for ops
        private Dictionary<string, Tensor> constTensors;                // original weights
        private Dictionary<string, Tensor> cachedConstTensors;          // cached final weights shared with other graphs
        private bool fastMath = false;

        public Graph(Engine engine,
                     Dictionary<string, Tensor> constTensors,
                     Dictionary<string, Tensor> cachedConstTensors,
                     bool fastMath = false)
        {
            this.engine = engine;
            this.constTensors = constTensors;
            this.cachedConstTensors = cachedConstTensors;
            this.fastMath = fastMath;
        }

        // Looks up a constant tensor by name. Using the indexer would throw an unclear error for
        // a name missing from a user-provided weights blob.
        private static Tensor getConstTensor(Dictionary<string, Tensor> constTensors, string name)
        {
            Tensor tensor;
            if (!constTensors.TryGetValue(name, out tensor) || tensor == null)
            {
                throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
            }
            return tensor;
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public InputProcess addInputProcess(string name,
                                            int[] srcDims,
                                            TransferFunction transferFunc,
                                            bool hdr,
                                            bool snorm)
        {
            InputProcessDesc desc = new InputProcessDesc();
            desc.srcDims = srcDims;
            desc.transferFunc = transferFunc;
            desc.hdr = hdr;
            desc.snorm = snorm;

            InputProcess op = engine.newInputProcess(desc);
            op.setName(name);

            TensorAlloc dstAlloc = addOp(op, new List<Op>(), op.getDstDesc());

            lazyInits.Add(delegate ()
            {
                op.setDst(dstAlloc.tensor);
            });

            return op;
        }

        public OutputProcess addOutputProcess(string name,
                                              Op srcOp,
                                              TransferFunction transferFunc,
                                              bool hdr,
                                              bool snorm)
        {
            TensorAlloc srcAlloc = tensorAllocs[srcOp];

            OutputProcessDesc desc = new OutputProcessDesc();
            desc.srcDesc = srcAlloc.desc;
            desc.transferFunc = transferFunc;
            desc.hdr = hdr;
            desc.snorm = snorm;

            OutputProcess op = engine.newOutputProcess(desc);
            op.setName(name);

            addOp(op, new List<Op> { srcOp });

            lazyInits.Add(delegate ()
            {
                op.setSrc(srcAlloc.tensor);
            });

            return op;
        }

        public Op addConv(string name,
                          Op srcOp,
                          Activation activation,
                          Fusion fusion = Fusion.None)
        {
            if (fusion != Fusion.None && !engine.isConvSupported(fusion))
            {
                // If the engine does not support the specified fused convolution, split it into two ops
                switch (fusion)
                {
                case Fusion.UpsampleSrc0:
                    {
                        Op srcUpsample = addUpsample(name + "_upsample", srcOp);
                        return addConv(name, srcUpsample, activation);
                    }

                case Fusion.PoolDst:
                    {
                        Op convOp = addConv(name, srcOp, activation);
                        return addPool(name + "_pool", convOp);
                    }

                default:
                    throw new ArgumentException("unsupported convolution fusion");
                }
            }

            string weightName = name + ".weight";
            string biasName = name + ".bias";
            Tensor weight = getConstTensor(constTensors, weightName);
            Tensor bias = getConstTensor(constTensors, biasName);

            if (weight.getRank() != 4 || bias.getRank() != 1)
            {
                throw new ArgumentException("invalid convolution weight/bias");
            }

            Device device = engine.getDevice();
            int blockC = device.getTensorBlockC();

            int[] finalWeightDims = new int[]
            {
                Platform.round_up(weight.getO(), blockC),
                Platform.round_up(weight.getI(), blockC),
                weight.getH(),
                weight.getW()
            };

            TensorDesc finalWeightDesc = new TensorDesc(weight.getDims(),
                                                        finalWeightDims,
                                                        device.getWeightLayout(),
                                                        device.getWeightDataType());

            TensorDesc finalBiasDesc = new TensorDesc(bias.getDims(),
                                                      new int[] { Platform.round_up(bias.getX(), blockC) },
                                                      TensorLayout.x,
                                                      device.getTensorDataType());

            TensorAlloc srcAlloc = tensorAllocs[srcOp];

            ConvDesc convDesc = new ConvDesc();
            convDesc.srcDesc = srcAlloc.desc;
            convDesc.weightDesc = finalWeightDesc;
            convDesc.biasDesc = finalBiasDesc;
            convDesc.activation = activation;
            convDesc.fusion = fusion;
            convDesc.fastMath = fastMath;

            Conv conv = engine.newConv(convDesc);
            conv.setName(name);

            TensorAlloc dstAlloc = addOp(conv, new List<Op> { srcOp }, conv.getDstDesc());

            lazyInits.Add(delegate ()
            {
                conv.setSrc(srcAlloc.tensor);
                conv.setDst(dstAlloc.tensor);

                Tensor finalWeight = getCachedConstTensor(weightName, finalWeightDesc);
                if (finalWeight == null)
                {
                    finalWeight = new HostTensor(finalWeightDesc);
                    TensorReorder.reorderWeight(weight, finalWeight);
                    if (device.needWeightAndBiasOnDevice())
                    {
                        finalWeight = finalWeight.toDevice(engine);
                    }
                    setCachedConstTensor(weightName, finalWeight);
                }

                Tensor finalBias = getCachedConstTensor(biasName, finalBiasDesc);
                if (finalBias == null)
                {
                    finalBias = new HostTensor(finalBiasDesc);
                    TensorReorder.reorderBias(bias, finalBias);
                    if (device.needWeightAndBiasOnDevice())
                    {
                        finalBias = finalBias.toDevice(engine);
                    }
                    setCachedConstTensor(biasName, finalBias);
                }

                conv.setWeight(finalWeight);
                conv.setBias(finalBias);
            });

            privateByteSize += finalWeightDesc.getByteSize() + finalBiasDesc.getByteSize();

            return conv;
        }

        public Op addConvPool(string name,
                              Op srcOp,
                              Activation activation)
        {
            return addConv(name, srcOp, activation, Fusion.PoolDst);
        }

        public Op addConcatConv(string name,
                                Op src0Op,
                                Op src1Op,
                                Activation activation,
                                Fusion fusion = Fusion.None)
        {
            Device device = engine.getDevice();

            if (!engine.isConcatConvSupported(fusion))
            {
                // Need to split into separate upsample and concat+conv
                Op src0Upsample = addUpsample(name + "_upsample0", src0Op);
                return addConcatConv(name, src0Upsample, src1Op, activation);
            }

            string weightName = name + ".weight";
            string biasName = name + ".bias";
            Tensor weight = getConstTensor(constTensors, weightName);
            Tensor bias = getConstTensor(constTensors, biasName);

            if (weight.getRank() != 4 || bias.getRank() != 1)
            {
                throw new ArgumentException("invalid convolution weight/bias");
            }

            int blockC = device.getTensorBlockC();

            TensorAlloc src0Alloc = tensorAllocs[src0Op];
            TensorAlloc src1Alloc = tensorAllocs[src1Op];
            TensorDesc src0Desc = src0Alloc.desc;
            TensorDesc src1Desc = src1Alloc.desc;

            int[] finalWeightDims = new int[]
            {
                Platform.round_up(weight.getO(), blockC),
                src0Desc.getPaddedC() + src1Desc.getPaddedC(),
                weight.getH(),
                weight.getW()
            };

            TensorDesc finalWeightDesc = new TensorDesc(weight.getDims(),
                                                        finalWeightDims,
                                                        device.getWeightLayout(),
                                                        device.getWeightDataType());

            TensorDesc finalBiasDesc = new TensorDesc(bias.getDims(),
                                                      new int[] { Platform.round_up(bias.getX(), blockC) },
                                                      TensorLayout.x,
                                                      device.getTensorDataType());

            ConcatConvDesc concatConvDesc = new ConcatConvDesc();
            concatConvDesc.src0Desc = src0Desc;
            concatConvDesc.src1Desc = src1Desc;
            concatConvDesc.weightDesc = finalWeightDesc;
            concatConvDesc.biasDesc = finalBiasDesc;
            concatConvDesc.activation = activation;
            concatConvDesc.fusion = fusion;
            concatConvDesc.fastMath = fastMath;

            // (The ConcatConv2 variant, used only by the GPU engines, is not ported.)
            ConcatConv concatConv = engine.newConcatConv(concatConvDesc);
            concatConv.setName(name);

            TensorAlloc dstAlloc = addOp(concatConv, new List<Op> { src0Op, src1Op }, concatConv.getDstDesc(),
                                         concatConv.isPreConcatConv());

            lazyInits.Add(delegate ()
            {
                concatConv.setSrc(src0Alloc.tensor, src1Alloc.tensor);
                concatConv.setDst(dstAlloc.tensor);

                Tensor finalWeight = getCachedConstTensor(weightName, finalWeightDesc);
                if (finalWeight == null)
                {
                    finalWeight = new HostTensor(finalWeightDesc);
                    TensorReorder.reorderWeight(weight, 0, src0Desc.getC(),
                                                finalWeight, 0, src0Desc.getPaddedC());
                    TensorReorder.reorderWeight(weight, src0Desc.getC(), src1Desc.getC(),
                                                finalWeight, src0Desc.getPaddedC(), src1Desc.getPaddedC());
                    if (device.needWeightAndBiasOnDevice())
                    {
                        finalWeight = finalWeight.toDevice(engine);
                    }
                    setCachedConstTensor(weightName, finalWeight);
                }

                Tensor finalBias = getCachedConstTensor(biasName, finalBiasDesc);
                if (finalBias == null)
                {
                    finalBias = new HostTensor(finalBiasDesc);
                    TensorReorder.reorderBias(bias, finalBias);
                    if (device.needWeightAndBiasOnDevice())
                    {
                        finalBias = finalBias.toDevice(engine);
                    }
                    setCachedConstTensor(biasName, finalBias);
                }

                concatConv.setWeight(finalWeight);
                concatConv.setBias(finalBias);
            });

            privateByteSize += finalWeightDesc.getByteSize() + finalBiasDesc.getByteSize();

            return concatConv;
        }

        public Op addUpsampleConcatConv(string name,
                                        Op src0Op,
                                        Op src1Op,
                                        Activation activation)
        {
            return addConcatConv(name, src0Op, src1Op, activation, Fusion.UpsampleSrc0);
        }

        public Op addPool(string name,
                          Op srcOp)
        {
            TensorAlloc srcAlloc = tensorAllocs[srcOp];

            PoolDesc desc = new PoolDesc();
            desc.srcDesc = srcAlloc.desc;

            Pool op = engine.newPool(desc);
            op.setName(name);

            TensorAlloc dstAlloc = addOp(op, new List<Op> { srcOp }, op.getDstDesc());

            lazyInits.Add(delegate ()
            {
                op.setSrc(srcAlloc.tensor);
                op.setDst(dstAlloc.tensor);
            });

            return op;
        }

        public Op addUpsample(string name,
                              Op srcOp)
        {
            TensorAlloc srcAlloc = tensorAllocs[srcOp];

            UpsampleDesc desc = new UpsampleDesc();
            desc.srcDesc = srcAlloc.desc;

            Upsample op = engine.newUpsample(desc);
            op.setName(name);

            TensorAlloc dstAlloc = addOp(op, new List<Op> { srcOp }, op.getDstDesc());

            lazyInits.Add(delegate ()
            {
                op.setSrc(srcAlloc.tensor);
                op.setDst(dstAlloc.tensor);
            });

            return op;
        }

        public override bool isSupported()
        {
            foreach (KeyValuePair<Op, TensorAlloc> opTensorAllocPair in tensorAllocs)
            {
                if (!engine.isSupported(opTensorAllocPair.Value.desc))
                {
                    return false;
                }
            }

            foreach (Op op in ops)
            {
                if (!op.isSupported())
                {
                    return false;
                }
            }

            return true;
        }

        public override ulong getScratchByteSize()
        {
            if (dirty)
            {
                planAllocs();
            }
            return scratchByteSize;
        }

        public override void setScratch(Buffer scratch)
        {
            if (scratch.getByteSize() < getScratchByteSize())
            {
                throw new ArgumentException("graph scratch buffer is too small");
            }
            this.scratch = scratch;
        }

        public ulong getPrivateByteSize()
        {
            return privateByteSize;
        }

        // Returns whether the scratch memory of the graph has been lost, which happens if
        // reallocating the scratch heap fails, e.g. when running out of memory. A buffer which does
        // not need any memory legitimately has a null pointer, so it is not considered lost.
        public unsafe bool isScratchLost()
        {
            return scratch != null && scratch.getByteSize() > 0 && scratch.getPtr() == null;
        }

        public override ulong getWorkAmount()
        {
            return workAmount;
        }

        public void clear()
        {
            if (finalized)
            {
                throw new InvalidOperationException("graph cannot be cleared after finalization");
            }

            cleanup();
            ops.Clear();
            scratch = null;
            scratchByteSize = 0;
            privateByteSize = 0;
            workAmount = 0;
            tensorScratchByteOffset = 0;
            dirty = false;
        }

        public override void finalize()
        {
            if (dirty)
            {
                planAllocs();
            }

            foreach (KeyValuePair<Op, TensorAlloc> opTensorAllocPair in tensorAllocs)
            {
                TensorAlloc alloc = opTensorAllocPair.Value;
                ulong byteOffset = tensorScratchPlanner.getAllocByteOffset(alloc.id);
                alloc.tensor = scratch.newTensor(alloc.desc, tensorScratchByteOffset + byteOffset);
            }

            foreach (Action lazyInit in lazyInits)
            {
                lazyInit();
            }

            foreach (Op op in ops)
            {
                op.setScratch(scratch);
                op.finalize();
            }

            cleanup();
            constTensors = null;
            cachedConstTensors = null;

            finalized = true;
        }

        public override void submit(Progress progress = null)
        {
            if (!finalized)
            {
                throw new InvalidOperationException("graph not finalized");
            }

            for (int i = 0; i < ops.Count; ++i)
            {
                ops[i].submit(progress);
            }
        }

        private void addOp(Op op, List<Op> srcOps, bool concatSrcs = false)
        {
            if (finalized)
            {
                throw new InvalidOperationException("graph cannot be changed after finalization");
            }

            int opID = ops.Count;

            // Add the source tensor allocations as dependencies for the operation
            List<int> srcAllocIDs = new List<int>();
            foreach (Op srcOp in srcOps)
            {
                srcAllocIDs.Add(tensorAllocs[srcOp].id);
            }
            tensorScratchPlanner.addDepAllocs(opID, srcAllocIDs, concatSrcs);

            ops.Add(op);
            workAmount += op.getWorkAmount();
            dirty = true;
        }

        private TensorAlloc addOp(Op op, List<Op> srcOps, TensorDesc dstDesc, bool concatSrcs = false)
        {
            int opID = ops.Count;

            // Create a tensor allocation record for the destination of the operation
            SizeAndAlignment dstByteSizeAndAlignment =
                engine.getBufferByteSizeAndAlignment(dstDesc.getByteSize(), Storage.Device);
            int dstAllocID = tensorScratchPlanner.newAlloc(opID, dstByteSizeAndAlignment);
            TensorAlloc dstAlloc = new TensorAlloc(dstDesc, dstAllocID);
            tensorAllocs[op] = dstAlloc;

            addOp(op, srcOps, concatSrcs);
            return dstAlloc;
        }

        private void planAllocs()
        {
            tensorScratchPlanner.commit();

            // Compute the size of the operation scratch
            ulong opScratchByteSize = 0;
            foreach (Op op in ops)
            {
                opScratchByteSize = Math.Max(opScratchByteSize, op.getScratchByteSize());
            }
            opScratchByteSize = Platform.round_up(opScratchByteSize, tensorScratchPlanner.getByteAlignment());

            // Compute the size of the tensor scratch
            tensorScratchByteOffset = opScratchByteSize;
            ulong tensorScratchByteSize = Platform.round_up(tensorScratchPlanner.getByteSize(), Platform.memoryAlignment);

            // Compute the total scratch size
            scratchByteSize = opScratchByteSize + tensorScratchByteSize;

            dirty = false;
        }

        private void cleanup()
        {
            lazyInits.Clear();
            tensorAllocs.Clear();
            tensorScratchPlanner.clear();
        }

        private Tensor getCachedConstTensor(string name, TensorDesc desc)
        {
            if (cachedConstTensors != null)
            {
                Tensor tensor;
                if (cachedConstTensors.TryGetValue(name, out tensor) && tensor.getDesc() == desc)
                {
                    return tensor;
                }
            }
            return null;
        }

        private void setCachedConstTensor(string name, Tensor tensor)
        {
            if (cachedConstTensors != null)
            {
                cachedConstTensors[name] = tensor;
            }
        }
    }
}

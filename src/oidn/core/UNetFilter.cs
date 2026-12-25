// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/unet_filter.h, unet_filter.cpp)

using System;
using System.Collections.Generic;

namespace Oidn
{
    // U-Net based denoising filter
    public abstract unsafe class UNetFilter : Filter
    {
        // Network constants
        // TODO: autodetect these values from the model
        protected const int receptiveFieldBase = 174;  // receptive field in pixels for UNet
        protected const int receptiveFieldLarge = 202; // receptive field in pixels for UNetLarge
        protected const int minTileAlignment = 16;     // required spatial alignment in pixels (padding may be necessary)
        protected const int defaultMaxTileSize = 2160 * 2160; // default maximum number of pixels per tile

        // Images
        protected Image color;
        protected Image albedo;
        protected Image normal;
        protected Image output;

        // Options
        protected const Quality defaultQuality = Quality.High;
        protected Quality quality = defaultQuality;
        protected bool hdr = false;
        protected bool srgb = false;
        protected bool directional = false;
        protected float inputScale = float.NaN;
        protected bool cleanAux = false;
        protected int maxMemoryMB = -1;     // maximum memory usage limit in MBs, disabled if < 0
        protected int prevMaxMemoryMB = -1; // maximum memory usage limit in MBs from the previous commit

        // Built-in weights blobs: the names of the .tza files (see WeightsStore)
        protected sealed class Model
        {
            public string baseName;
            public string smallName;
            public string largeName;

            public Model()
            {
            }

            public Model(string baseName, string smallName = null, string largeName = null)
            {
                this.baseName = baseName;
                this.smallName = smallName;
                this.largeName = largeName;
            }
        }

        protected sealed class Models
        {
            public Model hdr = new Model();
            public Model hdr_alb = new Model();
            public Model hdr_alb_nrm = new Model();
            public Model hdr_calb_cnrm = new Model();
            public Model ldr = new Model();
            public Model ldr_alb = new Model();
            public Model ldr_alb_nrm = new Model();
            public Model ldr_calb_cnrm = new Model();
            public Model dir = new Model();
            public Model alb = new Model();
            public Model nrm = new Model();
        }

        protected Models models = new Models(); // built-in weights blobs
        protected Data userWeightsBlob;

        // Image dimensions
        private int H = 0;             // image height
        private int W = 0;             // image width
        private int tileH = 0;         // tile height
        private int tileW = 0;         // tile width
        private int tilePadH = 0;      // tile padding in H dimension (may be required for alignment)
        private int tilePadW = 0;      // tile padding in W dimension (may be required for alignment)
        private int tileCountH = 1;    // number of tiles in H dimension
        private int tileCountW = 1;    // number of tiles in W dimension
        private int tileOverlap = 0;   // device-dependent spatial overlap between tiles in pixels
        private int tileAlignment = 1; // device-dependent spatial tile offset alignment in pixels
        private bool inplace = false;  // indicates whether input and output buffers overlap

        // Per-engine model instance
        private sealed class Instance
        {
            public Graph graph;
            public InputProcess inputProcess;
            public OutputProcess outputProcess;
        }

        // Model
        private List<Instance> instances = new List<Instance>();
        private TransferFunction transferFunc;
        private Autoexposure autoexposure;

        // In-place tiled filtering
        private ImageCopy imageCopy;
        private Image outputTemp;

        private bool largeModel = false; // is UNetLarge?

        protected UNetFilter(Device device)
            : base(device)
        {
        }

        protected abstract TransferFunction newTransferFunc();

        public override void setData(string name, Data data)
        {
            if (name == "weights")
            {
                setParam(ref userWeightsBlob, data);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void updateData(string name)
        {
            if (name == "weights")
            {
                dirtyParam |= (bool)userWeightsBlob;
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void unsetData(string name)
        {
            if (name == "weights")
            {
                removeParam(ref userWeightsBlob);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void setInt(string name, int value)
        {
            if (name == "quality")
            {
                Quality qualityValue = (Quality)value;

                if (qualityValue == Quality.Default)
                {
                    qualityValue = defaultQuality;
                }
                else if (qualityValue != Quality.High && qualityValue != Quality.Balanced &&
                         qualityValue != Quality.Fast)
                {
                    throw new OidnException(Error.InvalidArgument, "unknown filter quality mode");
                }

                setParam(ref quality, qualityValue);
            }
            else if (name == "maxMemoryMB")
            {
                setParam(ref maxMemoryMB, value);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override int getInt(string name)
        {
            if (name == "quality")
            {
                return (int)quality;
            }
            else if (name == "maxMemoryMB")
            {
                return maxMemoryMB;
            }
            else if (name == "tileAlignment")
            {
                return tileAlignment;
            }
            else if (name == "alignment")
            {
                device.printWarning("filter parameter 'alignment' is deprecated, use 'tileAlignment' instead");
                return tileAlignment;
            }
            else if (name == "tileOverlap")
            {
                return tileOverlap;
            }
            else if (name == "overlap")
            {
                device.printWarning("filter parameter 'overlap' is deprecated, use 'tileOverlap' instead");
                return tileOverlap;
            }
            else
            {
                throw new OidnException(Error.InvalidArgument, "unknown filter parameter or type mismatch: '" + name + "'");
            }
        }

        public override void setFloat(string name, float value)
        {
            if (name == "inputScale")
            {
                inputScale = value;
            }
            else if (name == "hdrScale")
            {
                device.printWarning("filter parameter 'hdrScale' is deprecated, use 'inputScale' instead");
                inputScale = value;
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override float getFloat(string name)
        {
            if (name == "inputScale")
            {
                return inputScale;
            }
            else if (name == "hdrScale")
            {
                device.printWarning("filter parameter 'hdrScale' is deprecated, use 'inputScale' instead");
                return inputScale;
            }
            else
            {
                throw new OidnException(Error.InvalidArgument, "unknown filter parameter or type mismatch: '" + name + "'");
            }
        }

        // Returns whether the filter has lost the scratch memory it was initialized with, which happens
        // if reallocating the scratch heap fails, e.g. when another filter runs out of memory.
        public bool isScratchLost()
        {
            foreach (Instance instance in instances)
            {
                if (instance.graph.isScratchLost())
                {
                    return true;
                }
            }
            return false;
        }

        public override void commit()
        {
            // The filter must be re-initialized if its scratch memory has been lost, otherwise it would
            // be left referring to memory which no longer exists
            if (isScratchLost())
            {
                dirtyParam = true;
            }

            if (!dirty && !dirtyParam)
            {
                return;
            }

            // Determine whether in-place filtering is required
            bool inplaceNew = output != null &&
                              ((color != null && output.overlaps(color)) ||
                               (albedo != null && output.overlaps(albedo)) ||
                               (normal != null && output.overlaps(normal)));
            setParam(ref inplace, inplaceNew ? 1 : 0);

            if (dirtyParam)
            {
                // Make sure that all asynchronous operations have completed
                device.waitAndThrow();

                // (Re-)Initialize the filter
                device.execute(delegate ()
                {
                    init();
                });

                // Clean up the device memory if the memory usage limit has been reduced
                if (maxMemoryMB >= 0 && (maxMemoryMB < prevMaxMemoryMB || prevMaxMemoryMB < 0))
                {
                    device.trimScratch();
                }

                prevMaxMemoryMB = maxMemoryMB;
            }

            dirty = false;
            dirtyParam = false;
        }

        public override void execute(SyncMode sync = SyncMode.Blocking)
        {
            if (dirty)
            {
                throw new OidnException(Error.InvalidOperation, "changes to the filter are not committed");
            }

            if (isScratchLost())
            {
                throw new OidnException(Error.InvalidOperation,
                                        "the memory of the filter has been lost, it must be committed again");
            }

            if (H <= 0 || W <= 0)
            {
                return;
            }

            device.execute(delegate ()
            {
                // Initialize the progress state
                Progress progress = null;
                if (progressFunc != null)
                {
                    ulong workAmount = 0;
                    for (int i = 0; i < device.getNumSubdevices(); ++i)
                    {
                        workAmount += instances[i].graph.getWorkAmount();
                    }
                    workAmount *= (ulong)((tileCountH * tileCountW) / device.getNumSubdevices());
                    if (hdr && float.IsNaN(inputScale))
                    {
                        workAmount += autoexposure.getWorkAmount();
                    }
                    if (outputTemp != null)
                    {
                        workAmount += imageCopy.getWorkAmount();
                    }
                    progress = new Progress(progressFunc, progressUserPtr, workAmount);
                }

                // Set the input scale
                if (float.IsNaN(inputScale))
                {
                    if (hdr)
                    {
                        autoexposure.setSrc(color);
                        autoexposure.submit(progress);
                        device.submitBarrier();
                        transferFunc.setInputScale(autoexposure.getDstPtr());
                    }
                    else
                    {
                        transferFunc.setInputScale(1.0f);
                    }
                }
                else
                {
                    transferFunc.setInputScale(inputScale);
                }

                // Set the input and output
                foreach (Instance instance in instances)
                {
                    instance.inputProcess.setSrc(color, albedo, normal);
                    instance.outputProcess.setDst(outputTemp != null ? outputTemp : output);
                }

                // Iterate over the tiles
                int tileIndex = 0;

                for (int i = 0; i < tileCountH; ++i)
                {
                    int h = i * (tileH - (2 * tileOverlap + tilePadH)); // input tile position (including overlaps)
                    int overlapBeginH = i > 0 ? tileOverlap : 0; // overlap on the top
                    int overlapEndH = i < tileCountH - 1 ? tileOverlap + tilePadH : 0; // overlap on the bottom
                    int tileH1 = Math.Min(H - h, tileH); // input tile size (including overlaps)
                    int tileH2 = tileH1 - overlapBeginH - overlapEndH; // output tile size
                    int alignOffsetH = tileH - Platform.round_up(tileH1, minTileAlignment); // align to the bottom in the tile buffer

                    for (int j = 0; j < tileCountW; ++j)
                    {
                        int w = j * (tileW - (2 * tileOverlap + tilePadW)); // input tile position (including overlaps)
                        int overlapBeginW = j > 0 ? tileOverlap : 0; // overlap on the left
                        int overlapEndW = j < tileCountW - 1 ? tileOverlap + tilePadW : 0; // overlap on the right
                        int tileW1 = Math.Min(W - w, tileW); // input tile size (including overlaps)
                        int tileW2 = tileW1 - overlapBeginW - overlapEndW; // output tile size
                        int alignOffsetW = tileW - Platform.round_up(tileW1, minTileAlignment); // align to the right in the tile buffer

                        Instance instance = instances[tileIndex % device.getNumSubdevices()];

                        // Set the input tile
                        instance.inputProcess.setTile(
                            h, w,
                            alignOffsetH, alignOffsetW,
                            tileH1, tileW1);

                        // Set the output tile
                        instance.outputProcess.setTile(
                            alignOffsetH + overlapBeginH, alignOffsetW + overlapBeginW, // tile offset
                            h + overlapBeginH, w + overlapBeginW,                       // image offset
                            tileH2, tileW2);                                            // size

                        // Denoise the tile
                        instance.graph.submit(progress);

                        // Next tile
                        tileIndex++;
                    }
                }

                device.submitBarrier();

                // Copy the output image to the final buffer if filtering in-place
                if (outputTemp != null)
                {
                    imageCopy.setDst(output);
                    imageCopy.submit(progress);
                }
            }, sync);
        }

        private void init()
        {
            cleanup();
            checkParams();

            // Select the model
            Data weightsBlob = getWeights();
            Dictionary<string, Tensor> constTensors = Tza.parseTZA(weightsBlob.ptr, weightsBlob.size);
            bool fastMath = quality != Quality.High;
            largeModel = constTensors.ContainsKey("enc_conv1b.weight");

            // Compute final device-dependent tile alignment and overlap
            int receptiveField = largeModel ? receptiveFieldLarge : receptiveFieldBase;
            tileAlignment = Platform.lcm(minTileAlignment, device.getMinTileAlignment());
            tileOverlap = Platform.round_up(receptiveField / 2, tileAlignment);

            // Build the model
            for (int i = 0; i < device.getNumSubdevices(); ++i)
            {
                Engine engine = device.getEngine(i);

                // We can use cached weights only for built-in weights because user weights may change!
                Dictionary<string, Tensor> cachedConstTensors =
                    userWeightsBlob ? null : engine.getSubdevice().getCachedTensors(weightsBlob.ptr);

                Instance instance = new Instance();
                instance.graph = new Graph(engine, constTensors, cachedConstTensors, fastMath);
                instances.Add(instance);
            }

            transferFunc = newTransferFunc();

            // Try to divide the image into tiles until the memory usage gets below the specified threshold
            // and the number of tiles is a multiple of the number of subdevices
            H = output.getH();
            W = output.getW();

            tileH = Platform.round_up(H, minTileAlignment); // add minimum device-independent padding
            tileW = Platform.round_up(W, minTileAlignment);
            tilePadH = tileH % tileAlignment; // increase the overlap on the bottom to align offsets
            tilePadW = tileW % tileAlignment; // increase the overlap on the right to align offsets
            tileCountH = 1;
            tileCountW = 1;

            int minTileDim = Math.Max(4 * tileOverlap, 768); // MPS has slightly different output using smaller tiles
            int minTileH = Platform.round_up(minTileDim, tileAlignment, tilePadH);
            int minTileW = Platform.round_up(minTileDim, tileAlignment, tilePadW);

            int maxTileSize = (maxMemoryMB < 0) ? defaultMaxTileSize : int.MaxValue;
            ulong maxMemoryByteSize = (maxMemoryMB >= 0) ? (ulong)maxMemoryMB * 1024 * 1024 : ulong.MaxValue;

            // The tile size is computed in 64 bits because the product of the dimensions of a large image
            // would overflow an int
            while ((tileCountH * tileCountW) % device.getNumSubdevices() != 0 ||
                   ((ulong)tileH * (ulong)tileW) > (ulong)maxTileSize ||
                   !buildModel(maxMemoryByteSize))
            {
                if (tileH > minTileH && tileH > tileW)
                {
                    int newTileH = Platform.ceil_div(H + (2 * tileOverlap + tilePadH) * tileCountH, tileCountH + 1);
                    tileH = Platform.clamp(Platform.round_up(newTileH, tileAlignment, tilePadH), minTileH, tileH - tileAlignment);
                    tileCountH = Math.Max(Platform.ceil_div(H - (2 * tileOverlap + tilePadH), tileH - (2 * tileOverlap + tilePadH)), 1);
                }
                else if (tileW > minTileW)
                {
                    int newTileW = Platform.ceil_div(W + (2 * tileOverlap + tilePadW) * tileCountW, tileCountW + 1);
                    tileW = Platform.clamp(Platform.round_up(newTileW, tileAlignment, tilePadW), minTileW, tileW - tileAlignment);
                    tileCountW = Math.Max(Platform.ceil_div(W - (2 * tileOverlap + tilePadW), tileW - (2 * tileOverlap + tilePadW)), 1);
                }
                else
                {
                    // Cannot divide further
                    if (!buildModel(ulong.MaxValue))
                    {
                        throw new InvalidOperationException("could not build filter model");
                    }
                    break;
                }
            }

            if (device.isVerbose(2))
            {
                Console.WriteLine("Image size: " + W + "x" + H);
                Console.WriteLine("Tile size : " + tileW + "x" + tileH);
                Console.WriteLine("Tile count: " + tileCountW + "x" + tileCountH);
                Console.WriteLine("In-place  : " + (inplace ? "true" : "false"));
            }
        }

        private void cleanup()
        {
            instances.Clear();
            transferFunc = null;
            autoexposure = null;
            imageCopy = null;
            outputTemp = null;
        }

        private void checkParams()
        {
            if (color == null && albedo == null && normal == null)
            {
                throw new OidnException(Error.InvalidOperation, "input image not specified");
            }

            if (output == null)
            {
                throw new OidnException(Error.InvalidOperation, "output image not specified");
            }

            if ((color != null && !isSupportedFormat(color.getFormat())) ||
                (albedo != null && !isSupportedFormat(albedo.getFormat())) ||
                (normal != null && !isSupportedFormat(normal.getFormat())))
            {
                throw new OidnException(Error.InvalidOperation, "unsupported input image format");
            }

            if (!isSupportedFormat(output.getFormat()))
            {
                throw new OidnException(Error.InvalidOperation, "unsupported output image format");
            }

            Image input = (color != null) ? color : ((albedo != null) ? albedo : normal);
            if (input.getC() != output.getC())
            {
                throw new OidnException(Error.InvalidOperation, "input/output image channel count mismatch");
            }

            // Check the image sizes
            if ((color != null && (color.getW() != output.getW() || color.getH() != output.getH())) ||
                (albedo != null && (albedo.getW() != output.getW() || albedo.getH() != output.getH())) ||
                (normal != null && (normal.getW() != output.getW() || normal.getH() != output.getH())))
            {
                throw new OidnException(Error.InvalidOperation, "image size mismatch");
            }

            // Check the combination of the filter modes
            if (directional && (hdr || srgb))
            {
                throw new OidnException(Error.InvalidOperation, "directional and hdr/srgb modes cannot be enabled at the same time");
            }

            if (hdr && srgb)
            {
                throw new OidnException(Error.InvalidOperation, "hdr and srgb modes cannot be enabled at the same time");
            }

            if (device.isVerbose(2))
            {
                Console.WriteLine("Quality: " + Common.qualityToString(quality));

                Console.Write("Inputs:");
                if (color != null)
                {
                    Console.Write(" " + (directional ? "dir" : (hdr ? "hdr" : "ldr")) + ":" + Common.formatToString(color.getFormat()));
                }
                if (albedo != null)
                {
                    Console.Write(" alb:" + Common.formatToString(albedo.getFormat()));
                }
                if (normal != null)
                {
                    Console.Write(" nrm:" + Common.formatToString(normal.getFormat()));
                }
                Console.WriteLine();

                Console.WriteLine("Output: " + Common.formatToString(output.getFormat()));
            }
        }

        private static bool isSupportedFormat(Format format)
        {
            return format == Format.Float3 || format == Format.Half3 ||
                   format == Format.Float2 || format == Format.Half2 ||
                   format == Format.Float || format == Format.Half;
        }

        private Data getWeights()
        {
            // Select the model to use
            Model model = null;

            if (color != null)
            {
                if (albedo == null && normal == null)
                {
                    model = directional ? models.dir : (hdr ? models.hdr : models.ldr);
                }
                else if (albedo != null && normal == null)
                {
                    model = hdr ? models.hdr_alb : models.ldr_alb;
                }
                else if (albedo != null && normal != null)
                {
                    if (cleanAux)
                    {
                        model = hdr ? models.hdr_calb_cnrm : models.ldr_calb_cnrm;
                    }
                    else
                    {
                        model = hdr ? models.hdr_alb_nrm : models.ldr_alb_nrm;
                    }
                }
            }
            else
            {
                // Auxiliary feature filtering
                if (albedo != null && normal == null)
                {
                    if (hdr)
                    {
                        throw new OidnException(Error.InvalidOperation, "hdr mode is not supported for albedo filtering");
                    }
                    model = models.alb;
                }
                else if (albedo == null && normal != null)
                {
                    if (hdr || srgb)
                    {
                        throw new OidnException(Error.InvalidOperation, "hdr and srgb modes are not supported for normal filtering");
                    }
                    model = models.nrm;
                }
                else
                {
                    throw new OidnException(Error.InvalidOperation, "invalid combination of input features");
                }
            }

            // Select the weights to use
            string weightsName = null;

            if (userWeightsBlob)
            {
                return userWeightsBlob;
            }
            else if (model != null && model.baseName != null)
            {
                switch (quality)
                {
                case Quality.Default:
                case Quality.High:
                    weightsName = (model.largeName != null) ? model.largeName : model.baseName;
                    break;
                case Quality.Balanced:
                    weightsName = model.baseName;
                    break;
                case Quality.Fast:
                    weightsName = (model.smallName != null) ? model.smallName : model.baseName;
                    break;
                }
            }

            if (weightsName == null)
            {
                throw new OidnException(Error.InvalidOperation, "unsupported combination of input features");
            }

            return WeightsStore.get(weightsName);
        }

        private Op addUNet(Graph graph, Op inputProcess)
        {
            Op x = graph.addConv("enc_conv0", inputProcess, Activation.ReLU);

            Op pool1 = x = graph.addConvPool("enc_conv1", x, Activation.ReLU);
            Op pool2 = x = graph.addConvPool("enc_conv2", x, Activation.ReLU);
            Op pool3 = x = graph.addConvPool("enc_conv3", x, Activation.ReLU);
            Op pool4 = x = graph.addConvPool("enc_conv4", x, Activation.ReLU);

            x = graph.addConv("enc_conv5a", pool4, Activation.ReLU);
            x = graph.addConv("enc_conv5b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv4a", x, pool3, Activation.ReLU);
            x = graph.addConv("dec_conv4b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv3a", x, pool2, Activation.ReLU);
            x = graph.addConv("dec_conv3b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv2a", x, pool1, Activation.ReLU);
            x = graph.addConv("dec_conv2b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv1a", x, inputProcess, Activation.ReLU);
            x = graph.addConv("dec_conv1b", x, Activation.ReLU);

            x = graph.addConv("dec_conv0", x, Activation.ReLU);

            return x;
        }

        private Op addUNetLarge(Graph graph, Op inputProcess)
        {
            Op x = graph.addConv("enc_conv1a", inputProcess, Activation.ReLU);
            Op pool1 = x = graph.addConvPool("enc_conv1b", x, Activation.ReLU);

            x = graph.addConv("enc_conv2a", x, Activation.ReLU);
            Op pool2 = x = graph.addConvPool("enc_conv2b", x, Activation.ReLU);

            x = graph.addConv("enc_conv3a", x, Activation.ReLU);
            Op pool3 = x = graph.addConvPool("enc_conv3b", x, Activation.ReLU);

            x = graph.addConv("enc_conv4a", x, Activation.ReLU);
            Op pool4 = x = graph.addConvPool("enc_conv4b", x, Activation.ReLU);

            x = graph.addConv("enc_conv5a", pool4, Activation.ReLU);
            x = graph.addConv("enc_conv5b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv4a", x, pool3, Activation.ReLU);
            x = graph.addConv("dec_conv4b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv3a", x, pool2, Activation.ReLU);
            x = graph.addConv("dec_conv3b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv2a", x, pool1, Activation.ReLU);
            x = graph.addConv("dec_conv2b", x, Activation.ReLU);

            x = graph.addUpsampleConcatConv("dec_conv1a", x, inputProcess, Activation.ReLU);
            x = graph.addConv("dec_conv1b", x, Activation.ReLU);
            x = graph.addConv("dec_conv1c", x, Activation.ReLU);

            return x;
        }

        // Tries to build the model without exceeding the specified amount of memory
        private bool buildModel(ulong maxMemoryByteSize)
        {
            // If the image size is zero, there is nothing else to do
            if (H <= 0 || W <= 0)
            {
                return true;
            }

            // Get the number of input channels
            int inputC = 0;
            if (color != null)
            {
                inputC += 3; // always broadcast to 3 channels
            }
            if (albedo != null)
            {
                inputC += 3;
            }
            if (normal != null)
            {
                inputC += 3;
            }

            // Create global operations (not part of any model instance or graph)
            Autoexposure autoexposure = null;
            if (hdr)
            {
                autoexposure = device.getEngine().newAutoexposure(color.getDesc());
            }

            bool snorm = directional || (color == null && normal != null);
            int[] inputDims = new int[] { inputC, tileH, tileW };

            ulong totalMemoryByteSize = 0;

            // Create model instances for each subdevice
            for (int instanceID = 0; instanceID < device.getNumSubdevices(); ++instanceID)
            {
                Instance instance = instances[instanceID];
                Graph graph = instance.graph;

                // Create the model graph
                InputProcess inputProcess = graph.addInputProcess("input", inputDims, transferFunc, hdr, snorm);
                Op x = largeModel ? addUNetLarge(graph, inputProcess) : addUNet(graph, inputProcess);
                OutputProcess outputProcess = graph.addOutputProcess("output", x, transferFunc, hdr, snorm);

                // Check whether all operations in the graph are supported
                if (!graph.isSupported())
                {
                    resetModel();
                    return false;
                }

                // Get the scratch size of the graph
                ulong graphScratchByteSize = Platform.round_up(graph.getScratchByteSize(), Platform.memoryAlignment);
                ulong scratchByteSize = graphScratchByteSize;

                // Allocate scratch for global operations
                if (instanceID == 0 && hdr)
                {
                    scratchByteSize = Math.Max(scratchByteSize, autoexposure.getScratchByteSize());
                }
                scratchByteSize = Platform.round_up(scratchByteSize, Platform.memoryAlignment);

                // If doing in-place _tiled_ filtering, allocate a temporary output image
                ImageDesc outputTempDesc = new ImageDesc(output.getFormat(), (ulong)W, (ulong)H);
                ulong outputTempByteOffset = ulong.MaxValue;
                if (instanceID == 0 && inplace && (tileCountH * tileCountW) > 1)
                {
                    outputTempByteOffset = scratchByteSize;
                    scratchByteSize += Platform.round_up(outputTempDesc.getByteSize(), Platform.memoryAlignment);
                }

                // If denoising in HDR mode, allocate a tensor for the autoexposure result
                ulong autoexposureDstOffset = ulong.MaxValue;
                if (instanceID == 0 && hdr)
                {
                    autoexposureDstOffset = scratchByteSize;
                    scratchByteSize += Platform.round_up(sizeof(float), Platform.memoryAlignment);
                }

                // Check the total memory usage
                if (instanceID == 0)
                {
                    totalMemoryByteSize = (scratchByteSize + graph.getPrivateByteSize()) +
                                          (graphScratchByteSize + graph.getPrivateByteSize()) * (ulong)(device.getNumSubdevices() - 1);
                    if (totalMemoryByteSize > maxMemoryByteSize)
                    {
                        resetModel();
                        return false;
                    }
                }

                // Allocate the scratch buffer
                Arena scratchArena = device.getSubdevice(instanceID).newScratchArena(scratchByteSize);
                Buffer scratch = scratchArena.newBuffer(scratchByteSize);

                // Set the scratch buffer for the graph and the global operations
                graph.setScratch(scratch);
                if (instanceID == 0 && hdr)
                {
                    autoexposure.setScratch(scratch);
                    autoexposure.setDst(new Record<float>(scratch, autoexposureDstOffset));
                }

                // Finalize the network
                graph.finalize();

                // Create the temporary output image
                if (instanceID == 0 && outputTempByteOffset < ulong.MaxValue)
                {
                    outputTemp = scratch.newImage(outputTempDesc, outputTempByteOffset);
                }

                instance.inputProcess = inputProcess;
                instance.outputProcess = outputProcess;
            }

            // Finalize the global operations
            if (hdr)
            {
                autoexposure.finalize();
            }
            this.autoexposure = autoexposure;

            if (outputTemp != null)
            {
                imageCopy = device.getEngine().newImageCopy();
                imageCopy.setSrc(outputTemp);
                imageCopy.finalize();
            }

            // Print statistics
            if (device.isVerbose(2))
            {
                Console.WriteLine("Memory usage: " + totalMemoryByteSize);
            }

            return true;
        }

        private void resetModel()
        {
            foreach (Instance instance in instances)
            {
                instance.graph.clear();
                instance.inputProcess = null;
                instance.outputProcess = null;
            }

            autoexposure = null;
            imageCopy = null;
            outputTemp = null;
        }
    }

    // RT: Generic ray tracing denoiser
    public sealed class RTFilter : UNetFilter
    {
        public RTFilter(Device device)
            : base(device)
        {
            models.hdr = new Model("rt_hdr",
                                   "rt_hdr_small");
            models.hdr_alb = new Model("rt_hdr_alb",
                                       "rt_hdr_alb_small");
            models.hdr_alb_nrm = new Model("rt_hdr_alb_nrm",
                                           "rt_hdr_alb_nrm_small");
            models.hdr_calb_cnrm = new Model("rt_hdr_calb_cnrm",
                                             "rt_hdr_calb_cnrm_small",
                                             "rt_hdr_calb_cnrm_large");
            models.ldr = new Model("rt_ldr",
                                   "rt_ldr_small");
            models.ldr_alb = new Model("rt_ldr_alb",
                                       "rt_ldr_alb_small");
            models.ldr_alb_nrm = new Model("rt_ldr_alb_nrm",
                                           "rt_ldr_alb_nrm_small");
            models.ldr_calb_cnrm = new Model("rt_ldr_calb_cnrm",
                                             "rt_ldr_calb_cnrm_small");
            models.alb = new Model("rt_alb",
                                   null,
                                   "rt_alb_large");
            models.nrm = new Model("rt_nrm",
                                   null,
                                   "rt_nrm_large");
        }

        protected override TransferFunction newTransferFunc()
        {
            if (srgb || (color == null && normal != null))
            {
                return new TransferFunction(TransferFunction.Type.Linear);
            }
            else if (hdr)
            {
                return new TransferFunction(TransferFunction.Type.PU);
            }
            else
            {
                return new TransferFunction(TransferFunction.Type.SRGB);
            }
        }

        public override void setImage(string name, Image image)
        {
            if (name == "color")
            {
                setParam(ref color, image);
            }
            else if (name == "albedo")
            {
                setParam(ref albedo, image);
            }
            else if (name == "normal")
            {
                setParam(ref normal, image);
            }
            else if (name == "output")
            {
                setParam(ref output, image);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void unsetImage(string name)
        {
            if (name == "color")
            {
                removeParam(ref color);
            }
            else if (name == "albedo")
            {
                removeParam(ref albedo);
            }
            else if (name == "normal")
            {
                removeParam(ref normal);
            }
            else if (name == "output")
            {
                removeParam(ref output);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void setInt(string name, int value)
        {
            if (name == "hdr")
            {
                setParam(ref hdr, value);
            }
            else if (name == "srgb")
            {
                setParam(ref srgb, value);
            }
            else if (name == "cleanAux")
            {
                setParam(ref cleanAux, value);
            }
            else
            {
                base.setInt(name, value);
            }

            dirty = true;
        }

        public override int getInt(string name)
        {
            if (name == "hdr")
            {
                return hdr ? 1 : 0;
            }
            else if (name == "srgb")
            {
                return srgb ? 1 : 0;
            }
            else if (name == "cleanAux")
            {
                return cleanAux ? 1 : 0;
            }
            else
            {
                return base.getInt(name);
            }
        }
    }

    // RTLightmap: Ray traced lightmap denoiser
    public sealed class RTLightmapFilter : UNetFilter
    {
        public RTLightmapFilter(Device device)
            : base(device)
        {
            hdr = true;

            models.hdr = new Model("rtlightmap_hdr");
            models.dir = new Model("rtlightmap_dir");
        }

        protected override TransferFunction newTransferFunc()
        {
            if (hdr)
            {
                return new TransferFunction(TransferFunction.Type.Log);
            }
            else
            {
                return new TransferFunction(TransferFunction.Type.Linear);
            }
        }

        public override void setImage(string name, Image image)
        {
            if (name == "color")
            {
                setParam(ref color, image);
            }
            else if (name == "output")
            {
                setParam(ref output, image);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void unsetImage(string name)
        {
            if (name == "color")
            {
                removeParam(ref color);
            }
            else if (name == "output")
            {
                removeParam(ref output);
            }
            else
            {
                device.printWarning("unknown filter parameter or type mismatch: '" + name + "'");
            }

            dirty = true;
        }

        public override void setInt(string name, int value)
        {
            if (name == "directional")
            {
                setParam(ref directional, value);
                hdr = !directional;
            }
            else
            {
                base.setInt(name, value);
            }

            dirty = true;
        }

        public override int getInt(string name)
        {
            if (name == "directional")
            {
                return directional ? 1 : 0;
            }
            else
            {
                return base.getInt(name);
            }
        }
    }
}

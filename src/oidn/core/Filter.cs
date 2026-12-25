// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/filter.h, filter.cpp)

using System;

namespace Oidn
{
    public abstract unsafe class Filter
    {
        protected Device device;
        protected ProgressMonitorFunction progressFunc = null;
        protected object progressUserPtr = null;
        protected bool dirty = true;
        protected bool dirtyParam = true;

        protected Filter(Device device)
        {
            this.device = device;
        }

        ~Filter()
        {
            // We trim the scratch heaps only here to make filter resolution changes more efficient
            try
            {
                device.trimScratch();
            }
            catch (Exception)
            {
            }
        }

        public Device getDevice()
        {
            return device;
        }

        public abstract void setImage(string name, Image image);
        public abstract void unsetImage(string name);
        public abstract void setData(string name, Data data);
        public abstract void updateData(string name);
        public abstract void unsetData(string name);
        public abstract void setInt(string name, int value);
        public abstract int getInt(string name);
        public abstract void setFloat(string name, float value);
        public abstract float getFloat(string name);

        public void setProgressMonitorFunction(ProgressMonitorFunction func, object userPtr)
        {
            progressFunc = func;
            progressUserPtr = userPtr;
        }

        public abstract void commit();
        public abstract void execute(SyncMode sync = SyncMode.Blocking);

        protected void setParam(ref int dst, int src)
        {
            dirtyParam |= dst != src;
            dst = src;
        }

        protected void setParam(ref bool dst, int src)
        {
            dirtyParam |= dst != (src != 0);
            dst = src != 0;
        }

        protected void setParam(ref Quality dst, Quality src)
        {
            dirtyParam |= dst != src;
            dst = src;
        }

        protected void setParam(ref Image dst, Image src)
        {
            // Check whether the image is accessible by the device
            if (src != null && src.isSet() && !device.isSystemMemorySupported())
            {
                Storage storage = (src.getBuffer() != null) ? src.getBuffer().getStorage()
                                                            : device.getPtrStorage(src.getPtr());
                if (storage == Storage.Undefined)
                {
                    throw new OidnException(Error.InvalidArgument, "image data not accessible by the device, please use OIDNBuffer or device allocator for storage");
                }
            }

            // The image parameter is *not* dirty if only the pointer and/or strides change (except to/from nullptr)
            dirtyParam |= (dst == null && src != null && src.isSet()) || (dst != null && (src == null || !src.isSet())) ||
                          (dst != null && src != null && src.isSet() &&
                           ((dst.getW() != src.getW()) || (dst.getH() != src.getH()) ||
                            (dst.getFormat() != src.getFormat())));

            if (src != null && src.isSet())
            {
                dst = src;
            }
            else
            {
                dst = null;
            }
        }

        protected void removeParam(ref Image dst)
        {
            dirtyParam |= dst != null;
            dst = null;
        }

        protected void setParam(ref Data dst, Data src)
        {
            // Check whether the data is accessible to the host
            if (src && device.getPtrStorage(src.ptr) == Storage.Device)
            {
                throw new OidnException(Error.InvalidArgument, "the specified data is not accessible to the host, please use host malloc");
            }

            dirtyParam |= (bool)dst || (bool)src;
            dst = src;
        }

        protected void removeParam(ref Data dst)
        {
            dirtyParam |= (bool)dst;
            dst = new Data();
        }
    }
}

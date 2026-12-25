// (not in pbrt-v4) tm25file.cs
//
// The reader of IES TM-25 ray files (.TM25RAY), the near-field description of a light source as single rays: a start point in millimeters,
// a unit direction and a flux for each ray, with the +z axis the axis of emission of the source.
//
// The layout is that of TM-25-13 (version 2013, little endian), as it is written by the vendors' tools:
//
//   offset      content
//   0           "TM25", i32 version (2013), i32 creation method
//   12          f32 luminous flux (lm), f32 radiant flux (W), u64 number of rays
//   28          28 bytes of ASCII, the date and time
//   56          i32 flag of the position of the start of the rays
//   60          i32 identifier of the spectral data: 0 none, 1 one wavelength, 2 a wavelength for each ray, 3 one table for all the rays,
//               4 a table for each ray (by an index)
//   64          f32 the one wavelength, f32 smallest wavelength, f32 largest wavelength
//   76          i32 number of spectral tables, i32 number of additional columns, i32 size in bytes of the additional text
//   256         8 x i32 flags of the columns that the rays have: position, direction, radiant flux, wavelength, luminous flux, Stokes
//               parameters, tristimulus values, index of the spectrum
//   288         9 descriptions of 1000 characters in UTF-32
//   36288       the spectral tables (i32 N, then N pairs of f32 wavelength and value), padded with zeros to a multiple of 32 bytes
//   then        512 bytes (UTF-32) for the name of each additional column, then the additional text
//   then        the rays: x y z kx ky kz, then the columns that are flagged, in the order of the flags (all f32, the index of the spectrum
//               is an i32)
//
// What is not certain (the standard itself is not public, the layout is that of files of several vendors and of two other readers): the number of
// columns of the Stokes parameters (read as 6: S1, S2, S3 and the three of the polarisation ellipse) and of the tristimulus values (2: X and Z; Y is the
// luminous flux). The size of the file tells: the reader checks that the start of the rays plus the number of rays times the size of a ray is exactly the
// size of the file, and says what it found when it is not. The Stokes columns are read past and not used (the source is emitted as unpolarised light).

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace pbrt
{
    public sealed class Tm25FormatException : Exception
    {
        public Tm25FormatException(string message) : base(message) { }
    }

    public enum Tm25SpectralKind
    {
        None = 0,
        SingleWavelength = 1,
        WavelengthPerRay = 2,
        SharedTable = 3,
        TablePerRay = 4
    }

    public struct Tm25Ray
    {
        // The start point in millimeters and the unit direction
        public float x, y, z, kx, ky, kz;
        // NaN where the file has no such column
        public float radiantFlux;
        public float luminousFlux;
        public float wavelength;
        // 0 where the file has no such column
        public int spectrumIndex;
    }

    public sealed class Tm25SpectralTable
    {
        public float[] wavelengths;
        public float[] values;
    }

    public sealed class Tm25Header
    {
        public int version;
        public int creationMethod;
        public float luminousFluxLumens;
        public float radiantFluxWatts;
        public long rayCount;
        public string dateTime = "";
        public int startPositionFlag;
        public Tm25SpectralKind spectralKind;
        public float singleWavelength;
        public float minimumWavelength;
        public float maximumWavelength;
        public int additionalColumnCount;
        public int additionalTextSize;
        public bool hasRadiantFlux;
        public bool hasWavelength;
        public bool hasLuminousFlux;
        public bool hasStokes;
        public bool hasTristimulus;
        public bool hasSpectrumIndex;
        public string[] text = new string[9];
        public List<Tm25SpectralTable> tables = new List<Tm25SpectralTable>();
        public string[] additionalColumnNames = new string[0];
        public long rayStart;
        public int recordSize;

        // The offsets in bytes of the columns inside a ray
        public int radiantFluxOffset = -1;
        public int wavelengthOffset = -1;
        public int luminousFluxOffset = -1;
        public int spectrumIndexOffset = -1;

        public string SourceName { get { return text[0]; } }
    }

    public sealed class Tm25RayReader : IDisposable
    {
        private readonly Stream stream;
        private readonly Tm25Header header;
        private readonly byte[] buffer;
        private int bufferCount;
        private int bufferPosition;
        private long delivered;

        public Tm25RayReader(string filename, Tm25Header header)
        {
            this.header = header;
            stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            stream.Seek(header.rayStart, SeekOrigin.Begin);
            int records = Math.Max(1, (1 << 22) / header.recordSize);
            buffer = new byte[records * header.recordSize];
        }

        public bool Next(out Tm25Ray ray)
        {
            ray = default;
            if (delivered >= header.rayCount)
                return false;
            if (bufferPosition >= bufferCount)
            {
                long remaining = (header.rayCount - delivered) * header.recordSize;
                int want = (int)Math.Min(buffer.Length, remaining);
                int got = 0;
                while (got < want)
                {
                    int n = stream.Read(buffer, got, want - got);
                    if (n <= 0)
                        throw new Tm25FormatException("The file ends after " + delivered + " rays, the header says " + header.rayCount + ".");
                    got += n;
                }
                bufferCount = want;
                bufferPosition = 0;
            }
            ReadOnlySpan<byte> record = new ReadOnlySpan<byte>(buffer, bufferPosition, header.recordSize);
            ray.x = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(0, 4));
            ray.y = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(4, 4));
            ray.z = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(8, 4));
            ray.kx = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(12, 4));
            ray.ky = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(16, 4));
            ray.kz = BinaryPrimitives.ReadSingleLittleEndian(record.Slice(20, 4));
            ray.radiantFlux = header.radiantFluxOffset >= 0
                ? BinaryPrimitives.ReadSingleLittleEndian(record.Slice(header.radiantFluxOffset, 4)) : float.NaN;
            ray.wavelength = header.wavelengthOffset >= 0
                ? BinaryPrimitives.ReadSingleLittleEndian(record.Slice(header.wavelengthOffset, 4)) : float.NaN;
            ray.luminousFlux = header.luminousFluxOffset >= 0
                ? BinaryPrimitives.ReadSingleLittleEndian(record.Slice(header.luminousFluxOffset, 4)) : float.NaN;
            ray.spectrumIndex = header.spectrumIndexOffset >= 0
                ? BinaryPrimitives.ReadInt32LittleEndian(record.Slice(header.spectrumIndexOffset, 4)) : 0;
            bufferPosition += header.recordSize;
            ++delivered;
            return true;
        }

        public void Dispose()
        {
            stream.Dispose();
        }
    }

    public static class Tm25File
    {
        public const int FixedHeaderSize = 36288;
        public const int Version2013 = 2013;

        private static string Utf32Text(byte[] data, int offset, int length, string what)
        {
            int count = length / 4;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < count; ++i)
            {
                uint code = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(data, offset + 4 * i, 4));
                if (code == 0)
                    break;
                if (code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF))
                    throw new Tm25FormatException("The " + what + " holds a character that is not Unicode (" + code + ").");
                sb.Append(char.ConvertFromUtf32((int)code));
            }
            return sb.ToString();
        }

        public static Tm25Header ReadHeader(string filename)
        {
            long length;
            byte[] head;
            try
            {
                using (FileStream stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    length = stream.Length;
                    if (length < FixedHeaderSize)
                        throw new Tm25FormatException("The file has " + length + " bytes, the header of a TM-25 file has " + FixedHeaderSize + " at least.");
                    head = new byte[FixedHeaderSize];
                    ReadExactly(stream, head, 0, head.Length);
                    return ParseHeader(head, stream, length);
                }
            }
            catch (IOException e)
            {
                throw new Tm25FormatException("The file " + filename + " cannot be read: " + e.Message);
            }
        }

        private static void ReadExactly(Stream stream, byte[] data, int offset, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = stream.Read(data, offset + got, count - got);
                if (n <= 0)
                    throw new Tm25FormatException("The file ends inside its header.");
                got += n;
            }
        }

        private static int Int(byte[] data, int offset)
        {
            return BinaryPrimitives.ReadInt32LittleEndian(new ReadOnlySpan<byte>(data, offset, 4));
        }

        private static float Single(byte[] data, int offset)
        {
            return BinaryPrimitives.ReadSingleLittleEndian(new ReadOnlySpan<byte>(data, offset, 4));
        }

        private static Tm25Header ParseHeader(byte[] head, Stream stream, long length)
        {
            Tm25Header h = new Tm25Header();
            if (head[0] != (byte)'T' || head[1] != (byte)'M' || head[2] != (byte)'2' || head[3] != (byte)'5')
                throw new Tm25FormatException("This is not a TM-25 ray file (it does not begin with \"TM25\").");
            h.version = Int(head, 4);
            if (h.version != Version2013)
                throw new Tm25FormatException("The version of the file is " + h.version + ", only " + Version2013 +
                                              " (TM-25-13) is read. Files of other versions have a layout that is not public.");
            h.creationMethod = Int(head, 8);
            h.luminousFluxLumens = Single(head, 12);
            h.radiantFluxWatts = Single(head, 16);
            ulong rayCount = BinaryPrimitives.ReadUInt64LittleEndian(new ReadOnlySpan<byte>(head, 20, 8));
            if (rayCount > (ulong)long.MaxValue / 64)
                throw new Tm25FormatException("The number of rays in the header (" + rayCount + ") is not possible.");
            h.rayCount = (long)rayCount;
            int dateEnd = 28;
            while (dateEnd < 56 && head[dateEnd] != 0)
                ++dateEnd;
            h.dateTime = Encoding.ASCII.GetString(head, 28, dateEnd - 28);
            h.startPositionFlag = Int(head, 56);
            int spectralId = Int(head, 60);
            if (spectralId < 0 || spectralId > 4)
                throw new Tm25FormatException("The identifier of the spectral data is " + spectralId + ", it is 0 to 4.");
            h.spectralKind = (Tm25SpectralKind)spectralId;
            h.singleWavelength = Single(head, 64);
            h.minimumWavelength = Single(head, 68);
            h.maximumWavelength = Single(head, 72);
            int tableCount = Int(head, 76);
            h.additionalColumnCount = Int(head, 80);
            h.additionalTextSize = Int(head, 84);
            if (tableCount < 0 || tableCount > 100000)
                throw new Tm25FormatException("The number of spectral tables is " + tableCount + ".");
            if (h.additionalColumnCount < 0 || h.additionalColumnCount > 10000)
                throw new Tm25FormatException("The number of additional columns is " + h.additionalColumnCount + ".");
            if (h.additionalTextSize < 0 || h.additionalTextSize > (1 << 28))
                throw new Tm25FormatException("The size of the additional text is " + h.additionalTextSize + " bytes.");

            // The flags of the columns of a ray
            int[] flags = new int[8];
            for (int i = 0; i < 8; ++i)
            {
                flags[i] = Int(head, 256 + 4 * i);
                if (flags[i] != 0 && flags[i] != 1)
                    throw new Tm25FormatException("A flag of the known data (number " + (i + 1) + ") is " + flags[i] + ", it is 0 or 1.");
            }
            if (flags[0] != 1 || flags[1] != 1)
                throw new Tm25FormatException("The rays of the file have no " + (flags[0] != 1 ? "position" : "direction") + ", a ray file needs both.");
            h.hasRadiantFlux = flags[2] == 1;
            h.hasWavelength = flags[3] == 1;
            h.hasLuminousFlux = flags[4] == 1;
            h.hasStokes = flags[5] == 1;
            h.hasTristimulus = flags[6] == 1;
            h.hasSpectrumIndex = flags[7] == 1;
            if (!h.hasRadiantFlux && !h.hasLuminousFlux)
                throw new Tm25FormatException("The rays of the file have neither a radiant nor a luminous flux.");

            for (int i = 0; i < 9; ++i)
                h.text[i] = Utf32Text(head, 288 + 4000 * i, 4000, "description " + (i + 1));

            // The spectral tables
            long position = FixedHeaderSize;
            bool tablesPresent = h.spectralKind == Tm25SpectralKind.SharedTable || h.spectralKind == Tm25SpectralKind.TablePerRay;
            if (tablesPresent && tableCount == 0)
                throw new Tm25FormatException("The spectral data are a table (identifier " + spectralId + "), the number of tables is 0.");
            if (!tablesPresent && tableCount != 0)
                throw new Tm25FormatException("The number of spectral tables is " + tableCount + " and the identifier of the spectral data is " +
                                              spectralId + ", which has none.");
            if (h.spectralKind == Tm25SpectralKind.SharedTable && tableCount != 1)
                throw new Tm25FormatException("One table is shared by all the rays (identifier 3), the file has " + tableCount + ".");
            if (h.spectralKind == Tm25SpectralKind.TablePerRay && !h.hasSpectrumIndex)
                throw new Tm25FormatException("A table for each ray (identifier 4) needs the column of the index of the spectrum, the file has none.");
            if (h.spectralKind == Tm25SpectralKind.WavelengthPerRay && !h.hasWavelength)
                throw new Tm25FormatException("A wavelength for each ray (identifier 2) needs the column of the wavelength, the file has none.");
            byte[] four = new byte[4];
            for (int t = 0; t < tableCount; ++t)
            {
                if (position + 4 > length)
                    throw new Tm25FormatException("The file ends inside the spectral tables.");
                stream.Seek(position, SeekOrigin.Begin);
                ReadExactly(stream, four, 0, 4);
                int count = Int(four, 0);
                if (count < 1 || count > (1 << 22) || position + 4 + 8L * count > length)
                    throw new Tm25FormatException("Spectral table " + (t + 1) + " has " + count + " points, which the file cannot hold.");
                byte[] data = new byte[8 * count];
                ReadExactly(stream, data, 0, data.Length);
                Tm25SpectralTable table = new Tm25SpectralTable();
                table.wavelengths = new float[count];
                table.values = new float[count];
                for (int i = 0; i < count; ++i)
                {
                    table.wavelengths[i] = Single(data, 8 * i);
                    table.values[i] = Single(data, 8 * i + 4);
                    if (!(table.wavelengths[i] > 0) || float.IsInfinity(table.wavelengths[i]))
                        throw new Tm25FormatException("Spectral table " + (t + 1) + " has the wavelength " + table.wavelengths[i] + " nm at point " + (i + 1) + ".");
                    if (!(table.values[i] >= 0) || float.IsInfinity(table.values[i]))
                        throw new Tm25FormatException("Spectral table " + (t + 1) + " has the value " + table.values[i] + " at point " + (i + 1) + ".");
                    if (i > 0 && !(table.wavelengths[i] > table.wavelengths[i - 1]))
                        throw new Tm25FormatException("The wavelengths of spectral table " + (t + 1) + " do not increase at point " + (i + 1) + ".");
                }
                h.tables.Add(table);
                position += 4 + 8L * count;
            }
            // (the block of the tables ends on a multiple of 32 bytes)
            if (tableCount > 0)
            {
                long block = position - FixedHeaderSize;
                position = FixedHeaderSize + (block + 31) / 32 * 32;
            }

            // The names of the additional columns, then the additional text
            h.additionalColumnNames = new string[h.additionalColumnCount];
            for (int c = 0; c < h.additionalColumnCount; ++c)
            {
                if (position + 512 > length)
                    throw new Tm25FormatException("The file ends inside the names of the additional columns.");
                stream.Seek(position, SeekOrigin.Begin);
                byte[] name = new byte[512];
                ReadExactly(stream, name, 0, 512);
                h.additionalColumnNames[c] = Utf32Text(name, 0, 512, "name of additional column " + (c + 1));
                position += 512;
            }
            position += h.additionalTextSize;
            h.rayStart = position;

            // The size of a ray
            int offset = 24;
            if (h.hasRadiantFlux)
            {
                h.radiantFluxOffset = offset;
                offset += 4;
            }
            if (h.hasWavelength)
            {
                h.wavelengthOffset = offset;
                offset += 4;
            }
            if (h.hasLuminousFlux)
            {
                h.luminousFluxOffset = offset;
                offset += 4;
            }
            if (h.hasStokes)
                offset += 24;
            if (h.hasTristimulus)
                offset += 8;
            if (h.hasSpectrumIndex)
            {
                h.spectrumIndexOffset = offset;
                offset += 4;
            }
            offset += 4 * h.additionalColumnCount;
            h.recordSize = offset;

            long expected = h.rayStart + h.rayCount * h.recordSize;
            if (expected != length)
                throw new Tm25FormatException("The file has " + length + " bytes, and the header (" + h.rayCount + " rays of " + h.recordSize +
                                              " bytes from byte " + h.rayStart + ") says " + expected + ".");
            return h;
        }
    }
}

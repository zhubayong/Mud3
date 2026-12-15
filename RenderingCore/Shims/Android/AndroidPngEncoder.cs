// Android-only companions for the System.Drawing shim: pure-managed PNG writer (no GDI+),
// and StringFormat stubs used by DrawString overloads. Compiled ONLY for net10.0-android.
#if NET10_0_OR_GREATER
using System.IO;
using System.IO.Compression;

namespace System.Drawing
{
    internal static class PngEncoder
    {
        // Encodes a BGRA32 buffer (with the given stride) as an 8-bit RGBA PNG (color type 6).
        public static byte[] Encode(int width, int height, int stride, byte[] bgra)
        {
            if (width <= 0 || height <= 0 || bgra == null)
                throw new InvalidOperationException("Cannot encode an empty bitmap.");

            using var outStream = new MemoryStream();
            outStream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

            using (var ihdr = new MemoryStream())
            {
                WriteBigEndian(ihdr, width);
                WriteBigEndian(ihdr, height);
                ihdr.WriteByte(8);   // bit depth
                ihdr.WriteByte(6);   // color type: truecolor+alpha
                ihdr.WriteByte(0);   // compression
                ihdr.WriteByte(0);   // filter
                ihdr.WriteByte(0);   // interlace
                WriteChunk(outStream, "IHDR", ihdr.ToArray());
            }

            WriteChunk(outStream, "IDAT", ZlibCompress(width, height, stride, bgra));
            WriteChunk(outStream, "IEND", Array.Empty<byte>());
            return outStream.ToArray();
        }

        private static byte[] ZlibCompress(int width, int height, int stride, byte[] bgra)
        {
            // Filtered image data: every scanline prefixed with filter type 0 (None), BGRA -> RGBA.
            using var raw = new MemoryStream();
            byte[] row = new byte[width * 4];
            for (int y = 0; y < height; y++)
            {
                raw.WriteByte(0);
                int src = y * stride;
                int i = 0;
                for (int x = 0; x < width; x++, src += 4, i += 4)
                {
                    row[i] = bgra[src + 2];     // R
                    row[i + 1] = bgra[src + 1]; // G
                    row[i + 2] = bgra[src];     // B
                    row[i + 3] = bgra[src + 3]; // A
                }
                raw.Write(row, 0, row.Length);
            }

            byte[] deflated;
            using (var deflatedStream = new MemoryStream())
            {
                using (var deflate = new DeflateStream(deflatedStream, CompressionLevel.Optimal, leaveOpen: true))
                    raw.WriteTo(deflate);
                deflated = deflatedStream.ToArray();
            }

            // zlib wrapper: CMF/FLG (deflate, no preset dict) + raw deflate + Adler-32 of input.
            using var zlib = new MemoryStream();
            zlib.WriteByte(0x78);
            zlib.WriteByte(0x01);
            zlib.Write(deflated, 0, deflated.Length);
            WriteBigEndian(zlib, Adler32(raw.ToArray()));
            return zlib.ToArray();
        }

        private static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (byte t in data)
            {
                a = (a + t) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static void WriteChunk(Stream outStream, string type, byte[] data)
        {
            WriteBigEndian(outStream, data.Length);
            byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            outStream.Write(typeBytes, 0, 4);
            outStream.Write(data, 0, data.Length);
            WriteBigEndian(outStream, Crc32(typeBytes, data));
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static uint Crc32(byte[] type, byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte t in type)
                c = CrcTable[(c ^ t) & 0xFF] ^ (c >> 8);
            foreach (byte t in data)
                c = CrcTable[(c ^ t) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        private static void WriteBigEndian(Stream s, int value)
        {
            s.WriteByte((byte)(value >> 24));
            s.WriteByte((byte)(value >> 16));
            s.WriteByte((byte)(value >> 8));
            s.WriteByte((byte)value);
        }

        private static void WriteBigEndian(Stream s, uint value)
        {
            s.WriteByte((byte)(value >> 24));
            s.WriteByte((byte)(value >> 16));
            s.WriteByte((byte)(value >> 8));
            s.WriteByte((byte)value);
        }
    }
}

namespace System.Drawing.Text
{
    public sealed class StringFormat : IDisposable
    {
        public StringFormat() { }
        public StringFormat(StringFormatFlags options) { }
        public StringFormatFlags FormatFlags { get; set; }
        public void Dispose() { }
    }

    [Flags]
    public enum StringFormatFlags
    {
        DirectionRightToLeft = 1,
        DirectionVertical = 2,
        NoFitBlackBox = 4,
        DisplayFormatControl = 32,
        NoFontFallback = 16,
        MeasureTrailingSpaces = 8,
        NoWrap = 256,
        LineLimit = 512,
        NoClip = 1024,
    }
}
#endif

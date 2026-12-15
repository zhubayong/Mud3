// Android-only PNG decoding for the System.Drawing shim Bitmap(Stream/string) constructors.
// Uses the platform decoder (android.graphics.BitmapFactory); returns straight-alpha BGRA
// matching the PixelFormat.Format32bppArgb byte order the GDI+ callers expect.
#if ANDROID
using Android.Graphics;

namespace System.Drawing
{
    internal static class AndroidPngSupport
    {
        public static (int Width, int Height, byte[] Bgra) Decode(byte[] encoded)
        {
            BitmapFactory.Options options = new BitmapFactory.Options
            {
                InPremultiplied = false,
            };

            using Android.Graphics.Bitmap bitmap = BitmapFactory.DecodeByteArray(encoded, 0, encoded.Length, options)
                ?? throw new ArgumentException("The platform decoder could not decode the image.");

            int width = bitmap.Width;
            int height = bitmap.Height;
            int[] argb = new int[width * height];
            bitmap.GetPixels(argb, 0, width, 0, 0, width, height);

            byte[] bgra = new byte[width * height * 4];
            for (int i = 0; i < argb.Length; i++)
            {
                int v = argb[i];
                int o = i * 4;
                bgra[o] = (byte)(v & 0xFF);           // B
                bgra[o + 1] = (byte)((v >> 8) & 0xFF); // G
                bgra[o + 2] = (byte)((v >> 16) & 0xFF);// R
                bgra[o + 3] = (byte)((v >> 24) & 0xFF);// A
            }

            return (width, height, bgra);
        }
    }
}
#endif

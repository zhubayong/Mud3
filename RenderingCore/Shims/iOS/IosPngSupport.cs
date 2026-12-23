// iOS PNG decoding for the System.Drawing shim Bitmap(Stream/string) constructors.
// Decodes with UIKit/ImageIO and converts the CoreGraphics bitmap to straight-alpha BGRA,
// matching the PixelFormat.Format32bppArgb byte order used by the shared renderer.
#if IOS
using CoreGraphics;
using Foundation;
using System.Runtime.InteropServices;
using UIKit;

namespace System.Drawing
{
    internal static class IosPngSupport
    {
        public static (int Width, int Height, byte[] Bgra) Decode(byte[] encoded)
        {
            if (encoded == null || encoded.Length == 0)
                throw new ArgumentException("The image payload is empty.", nameof(encoded));

            using NSData data = NSData.FromArray(encoded);
            using UIImage image = UIImage.LoadFromData(data)
                ?? throw new ArgumentException("The platform decoder could not decode the image.");
            CGImage cgImage = image.CGImage
                ?? throw new ArgumentException("The decoded image has no bitmap representation.");

            int width = (int)cgImage.Width;
            int height = (int)cgImage.Height;
            if (width <= 0 || height <= 0)
                throw new ArgumentException("The decoded image has an empty size.");

            byte[] rgba = new byte[checked(width * height * 4)];
            GCHandle handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            try
            {
                using CGColorSpace colorSpace = CGColorSpace.CreateDeviceRGB();
                using CGBitmapContext context = new CGBitmapContext(
                    handle.AddrOfPinnedObject(),
                    (IntPtr)width,
                    (IntPtr)height,
                    (IntPtr)8,
                    (IntPtr)(width * 4),
                    colorSpace,
                    CGImageAlphaInfo.PremultipliedLast);

                context.ClearRect(new CGRect(0, 0, width, height));
                context.DrawImage(new CGRect(0, 0, width, height), cgImage);
                context.Flush();
            }
            finally
            {
                handle.Free();
            }

            // CoreGraphics stores premultiplied RGBA here. Convert to straight-alpha BGRA.
            byte[] bgra = new byte[rgba.Length];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                int a = rgba[i + 3];
                if (a == 0)
                    continue;

                int r = rgba[i];
                int g = rgba[i + 1];
                int b = rgba[i + 2];
                if (a < 255)
                {
                    r = Math.Min(255, r * 255 / a);
                    g = Math.Min(255, g * 255 / a);
                    b = Math.Min(255, b * 255 / a);
                }

                bgra[i] = (byte)b;
                bgra[i + 1] = (byte)g;
                bgra[i + 2] = (byte)r;
                bgra[i + 3] = (byte)a;
            }

            return (width, height, bgra);
        }
    }
}
#endif

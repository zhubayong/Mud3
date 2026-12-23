// iOS-only System.Drawing shim for the GDI+ types that RenderingCore (and Client) reference.
// Compiled ONLY for net10.0-ios. Color/Point/Size/Rectangle come from System.Drawing.Primitives.
// Bitmap keeps a real BGRA byte buffer so LockBits/Scan0 paths (LightGenerator, palette, ZL PNG) work.
// Glyph metrics come from TextMeasurement.Hook (wired by the iOS host to CoreText).
#if NET10_0_OR_GREATER
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace System.Drawing
{
    public enum FontStyle
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        Strikeout = 8,
    }

    public enum GraphicsUnit
    {
        World = 0,
        Display = 1,
        Pixel = 2,
        Point = 3,
        Inch = 4,
        Document = 5,
        Millimeter = 6,
    }

    public struct CharacterRange
    {
        public CharacterRange(int first, int length)
        {
            First = first;
            Length = length;
        }

        public int First { get; set; }
        public int Length { get; set; }
    }

    public sealed class FontFamily : IDisposable
    {
        public FontFamily(string name)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        public string Name { get; }
        public void Dispose() { }
    }

    public sealed class Font : IDisposable
    {
        public Font(string familyName, float emSize, FontStyle style = FontStyle.Regular, GraphicsUnit unit = GraphicsUnit.Point)
            : this(new FontFamily(familyName), emSize, style, unit, (byte)1, false)
        {
        }

        public Font(FontFamily family, float emSize, FontStyle style = FontStyle.Regular, GraphicsUnit unit = GraphicsUnit.Point)
            : this(family, emSize, style, unit, (byte)1, false)
        {
        }

        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont)
        {
            FontFamily = family ?? throw new ArgumentNullException(nameof(family));
            Size = emSize;
            Style = style;
            Unit = unit;
            GdiCharSet = gdiCharSet;
            GdiVerticalFont = gdiVerticalFont;
        }

        public Font(Font existing, FontStyle style)
            : this(existing.FontFamily, existing.Size, style, existing.Unit, existing.GdiCharSet, existing.GdiVerticalFont)
        {
        }

        public Font(string familyName, float emSize, GraphicsUnit unit)
            : this(new FontFamily(familyName), emSize, FontStyle.Regular, unit, (byte)1, false)
        {
        }

        public FontFamily FontFamily { get; }
        public string Name => FontFamily.Name;
        public float Size { get; }
        public float SizeInPoints => Unit == GraphicsUnit.Point
            ? Size
            : Size * 72F / (Unit == GraphicsUnit.Pixel ? 96F : 72F);
        public FontStyle Style { get; }
        public GraphicsUnit Unit { get; }
        public byte GdiCharSet { get; }
        public bool GdiVerticalFont { get; }
        public bool Bold => (Style & FontStyle.Bold) != 0;
        public bool Italic => (Style & FontStyle.Italic) != 0;
        public bool Underline => (Style & FontStyle.Underline) != 0;
        public bool Strikeout => (Style & FontStyle.Strikeout) != 0;
        public Font Clone() => new Font(FontFamily, Size, Style, Unit, GdiCharSet, GdiVerticalFont);
        public void Dispose() { }
    }
    public class Image : IDisposable
    {
        public Image(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public int Width { get; protected set; }
        public int Height { get; protected set; }
        public Size Size => new Size(Width, Height);
        public float HorizontalResolution { get; protected set; } = 96F;
        public float VerticalResolution { get; protected set; } = 96F;
        public void SetResolution(float dpiX, float dpiY)
        {
            HorizontalResolution = dpiX;
            VerticalResolution = dpiY;
        }
        public static Bitmap FromHbitmap(IntPtr hbitmap) => new Bitmap(1, 1);
        public static Bitmap FromHbitmap(IntPtr hbitmap, IntPtr hpalette) => new Bitmap(1, 1);
        public IntPtr GetHbitmap() => IntPtr.Zero;

        // 必须 virtual/override：Bitmap 覆盖里要把 staging 像素刷回纹理指针，
        // 而 using(Bitmap b = ...) 走的是 IDisposable.Dispose()，用 new 隐藏的话永远调不到。
        public virtual void Dispose() { }
    }

    public sealed class Bitmap : Image
    {
        internal byte[] Pixels;
        internal int Stride;
        private GCHandle _pin;
        private IntPtr _wrappedScan0 = IntPtr.Zero;
        private int _wrappedStride;
        private ImageLockMode _lastLockMode = ImageLockMode.ReadWrite;

        public Bitmap(int width, int height)
            : this(width, height, PixelFormat.Format32bppArgb)
        {
        }

        public Bitmap(int width, int height, PixelFormat format) : base(width, height)
        {
            Stride = width * 4;
            Pixels = new byte[Stride * height];
        }

        // Wrapped external scan0 (DXLabel/DXTextBox render-target path): Pixels is staging,
        // flushed back to scan0 on Dispose.
        public Bitmap(int width, int height, int stride, PixelFormat format, IntPtr scan0) : base(width, height)
        {
            if (scan0 == IntPtr.Zero)
                throw new ArgumentNullException(nameof(scan0));
            _wrappedScan0 = scan0;
            _wrappedStride = stride;
            Stride = stride;
            Pixels = new byte[stride * height];
            Marshal.Copy(scan0, Pixels, 0, Pixels.Length);
        }

        public Bitmap(string path) : this(File.ReadAllBytes(path)) { }

        public Bitmap(Stream stream) : base(0, 0)
        {
            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            InitializeFromPng(copy.ToArray());
        }

        private Bitmap(byte[] pngBytes) : base(0, 0)
        {
            InitializeFromPng(pngBytes);
        }

        private void InitializeFromPng(byte[] encoded)
        {
#if IOS
            (int w, int h, byte[] bgra) = IosPngSupport.Decode(encoded);
            Width = w;
            Height = h;
            Stride = w * 4;
            Pixels = bgra;
#else
            throw new PlatformNotSupportedException("Use the Windows target for image decoding.");
#endif
        }

        public BitmapData LockBits(Rectangle rect, ImageLockMode lockMode, PixelFormat format)
        {
            if (Pixels == null)
                throw new InvalidOperationException("Bitmap has no pixel buffer.");
            if (_pin.IsAllocated)
                throw new InvalidOperationException("Bitmap is already locked. Call UnlockBits first.");

            _lastLockMode = lockMode;
            _pin = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
            return new BitmapData
            {
                Width = Width,
                Height = Height,
                Stride = Stride,
                PixelFormat = format,
                Scan0 = _pin.AddrOfPinnedObject(),
            };
        }

        public void UnlockBits(BitmapData data)
        {
            if (!_pin.IsAllocated)
                return;

            _pin.Free();
            if (_lastLockMode != ImageLockMode.ReadOnly)
                FlushToWrappedScan0();
        }

        private void FlushToWrappedScan0()
        {
            if (_wrappedScan0 == IntPtr.Zero || Pixels == null)
                return;

            int length = Math.Min(Pixels.Length, Math.Max(0, _wrappedStride * Height));
            if (length > 0)
                Marshal.Copy(Pixels, 0, _wrappedScan0, length);
        }

        public void Save(string path) => Save(path, ImageFormat.Png);
        public void Save(string path, ImageFormat format)
        {
            byte[] encoded = PngEncoder.Encode(Width, Height, Stride, Pixels);
            File.WriteAllBytes(path, encoded);
        }
        public void Save(Stream stream, ImageFormat format)
        {
            byte[] encoded = PngEncoder.Encode(Width, Height, Stride, Pixels);
            stream.Write(encoded, 0, encoded.Length);
        }

        public override void Dispose()
        {
            if (_pin.IsAllocated)
                _pin.Free();
            if (_lastLockMode != ImageLockMode.ReadOnly)
                FlushToWrappedScan0();
        }
    }

    public sealed class Graphics : IDisposable
    {
        private readonly Bitmap _target;

        private Graphics(Bitmap target, float dpi)
        {
            _target = target;
            DpiX = dpi;
            DpiY = dpi;
        }

        public static Graphics FromHwnd(IntPtr hwnd) => new Graphics(null, 96F);
        public static Graphics FromImage(Image image) => new Graphics(image as Bitmap, image == null ? 96F : image.HorizontalResolution);

        public float DpiX { get; }
        public float DpiY { get; }

        // 文字光栅化需要直接写目标像素缓冲
        internal Bitmap Target => _target;

        public SmoothingMode SmoothingMode { get; set; }
        public TextRenderingHint TextRenderingHint { get; set; }
        public CompositingQuality CompositingQuality { get; set; }
        public InterpolationMode InterpolationMode { get; set; }
        public PixelOffsetMode PixelOffsetMode { get; set; }
        public int TextContrast { get; set; }
        public Color ClearColor { get; set; }

        public GraphicsState Save() => new GraphicsState();
        public void Restore(GraphicsState state) { }

        public void Clear(Color color)
        {
            if (_target?.Pixels == null)
                return;

            byte[] px = _target.Pixels;
            int stride = _target.Stride;
            for (int y = 0; y < _target.Height; y++)
            {
                int row = y * stride;
                for (int x = 0, i = row; x < _target.Width; x++, i += 4)
                {
                    px[i] = color.B;
                    px[i + 1] = color.G;
                    px[i + 2] = color.R;
                    px[i + 3] = color.A;
                }
            }
        }

        public void FillPath(Brush brush, GraphicsPath path)
        {
            if (_target?.Pixels == null || path?.Ellipse == null || brush == null)
                return;

            Color center, surround;
            if (brush is PathGradientBrush pgb)
            {
                center = pgb.CenterColor;
                surround = pgb.SurroundColors != null && pgb.SurroundColors.Length > 0 ? pgb.SurroundColors[0] : center;
            }
            else
            {
                center = surround = brush.Color;
            }

            RectangleF e = path.Ellipse.Value;
            float cx = e.X + e.Width / 2F, cy = e.Y + e.Height / 2F;
            float rx = MathF.Max(e.Width / 2F, 1e-3F), ry = MathF.Max(e.Height / 2F, 1e-3F);

            byte[] px = _target.Pixels;
            int stride = _target.Stride;
            int x0 = Math.Max(0, (int)MathF.Floor(e.X)), y0 = Math.Max(0, (int)MathF.Floor(e.Y));
            int x1 = Math.Min(_target.Width, (int)MathF.Ceiling(e.X + e.Width)), y1 = Math.Min(_target.Height, (int)MathF.Ceiling(e.Y + e.Height));

            for (int y = y0; y < y1; y++)
            {
                float dy = (y + 0.5F - cy) / ry;
                int row = y * stride;
                for (int x = x0; x < x1; x++)
                {
                    float dx = (x + 0.5F - cx) / rx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 > 1F)
                        continue;

                    // Smooth falloff approximating the GDI+ path-gradient blend:
                    // center color at d=0, surround color at d=1.
                    float s = 1F - d2;
                    s = s * s * (3F - 2F * s);
                    int i = row + x * 4;
                    px[i] = (byte)(surround.B + (center.B - surround.B) * s);
                    px[i + 1] = (byte)(surround.G + (center.G - surround.G) * s);
                    px[i + 2] = (byte)(surround.R + (center.R - surround.R) * s);
                    px[i + 3] = (byte)(surround.A + (center.A - surround.A) * s);
                }
            }
        }

        // GDI+ 在 iOS 上不存在，改用 CoreText 真光栅化（IosTextRaster）。
        public void DrawString(string s, Font font, Brush brush, PointF point) =>
            IosTextRaster.Draw(this, s, font, TextBounds(s, font, point.X, point.Y), BrushColor(brush));
        public void DrawString(string s, Font font, Brush brush, float x, float y) =>
            IosTextRaster.Draw(this, s, font, TextBounds(s, font, x, y), BrushColor(brush));
        public void DrawString(string s, Font font, Brush brush, Point point) =>
            IosTextRaster.Draw(this, s, font, TextBounds(s, font, point.X, point.Y), BrushColor(brush));
        public void DrawString(string s, Font font, Brush brush, RectangleF rect) =>
            IosTextRaster.Draw(this, s, font,
                new Rectangle((int)rect.X, (int)rect.Y, Math.Max(1, (int)MathF.Ceiling(rect.Width)), Math.Max(1, (int)MathF.Ceiling(rect.Height))),
                BrushColor(brush));
        public void DrawString(string s, Font font, Brush brush, RectangleF rect, StringFormat stringFormat) =>
            DrawString(s, font, brush, rect);

        private static Color BrushColor(Brush brush) => brush?.Color ?? Color.White;

        private static Rectangle TextBounds(string text, Font font, float x, float y)
        {
            SizeF size = IosTextRaster.Measure(text, font);
            return new Rectangle((int)x, (int)y,
                Math.Max(1, (int)MathF.Ceiling(size.Width)),
                Math.Max(1, (int)MathF.Ceiling(size.Height)));
        }

        public void DrawImageUnscaled(Image image, Point point) => Blit(image, point.X, point.Y);
        public void DrawImageUnscaled(Image image, int x, int y) => Blit(image, x, y);
        public void DrawImageUnscaled(Image image, Rectangle rect) => Blit(image, rect.X, rect.Y);
        public void DrawImage(Image image, int x, int y) => Blit(image, x, y);
        public void DrawImage(Image image, Point point) => Blit(image, point.X, point.Y);
        public void DrawImage(Image image, int x, int y, int width, int height) => BlitScaled(image, x, y, width, height);

        private void Blit(Image image, int x, int y)
        {
            if (_target?.Pixels == null || image is not Bitmap src || src.Pixels == null)
                return;

            byte[] dst = _target.Pixels;
            byte[] sp = src.Pixels;
            int dstStride = _target.Stride, srcStride = src.Stride;
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int x1 = Math.Min(_target.Width, x + src.Width);
            int y1 = Math.Min(_target.Height, y + src.Height);
            if (x0 >= x1 || y0 >= y1)
                return;

            int copyWidth = x1 - x0;
            for (int ty = y0; ty < y1; ty++)
            {
                int dy = ty * dstStride + x0 * 4;
                int sy = (ty - y) * srcStride + (x0 - x) * 4;
                Buffer.BlockCopy(sp, sy, dst, dy, copyWidth * 4);
            }
        }

        // Nearest-neighbour scaling for the DrawImage(image, x, y, width, height)
        // overload. The shared renderer uses this path for stretched UI art; the
        // unscaled overloads keep their byte-for-byte copy semantics.
        private void BlitScaled(Image image, int x, int y, int width, int height)
        {
            if (_target?.Pixels == null || image is not Bitmap src || src.Pixels == null)
                return;
            if (width <= 0 || height <= 0 || src.Width <= 0 || src.Height <= 0)
                return;

            byte[] dst = _target.Pixels;
            byte[] sp = src.Pixels;
            int dstStride = _target.Stride, srcStride = src.Stride;
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int x1 = Math.Min(_target.Width, x + width);
            int y1 = Math.Min(_target.Height, y + height);
            if (x0 >= x1 || y0 >= y1)
                return;

            for (int ty = y0; ty < y1; ty++)
            {
                int sy = (int)(((long)(ty - y) * src.Height) / height);
                sy = Math.Max(0, Math.Min(src.Height - 1, sy));
                int dstRow = ty * dstStride;
                int srcRow = sy * srcStride;

                for (int tx = x0; tx < x1; tx++)
                {
                    int sx = (int)(((long)(tx - x) * src.Width) / width);
                    sx = Math.Max(0, Math.Min(src.Width - 1, sx));

                    int di = dstRow + tx * 4;
                    int si = srcRow + sx * 4;
                    dst[di] = sp[si];
                    dst[di + 1] = sp[si + 1];
                    dst[di + 2] = sp[si + 2];
                    dst[di + 3] = sp[si + 3];
                }
            }
        }

        public void FillRectangle(Brush brush, Rectangle rect) => FillRect(brush, rect.X, rect.Y, rect.Width, rect.Height);
        public void FillRectangle(Brush brush, int x, int y, int width, int height) => FillRect(brush, x, y, width, height);
        public void FillRectangle(Brush brush, float x, float y, float width, float height) =>
            FillRect(brush, (int)x, (int)y, (int)width, (int)height);

        private void FillRect(Brush brush, int x, int y, int width, int height)
        {
            if (_target?.Pixels == null || brush == null)
                return;

            Color c = brush.Color;
            byte[] px = _target.Pixels;
            int stride = _target.Stride;
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int x1 = Math.Min(_target.Width, x + width), y1 = Math.Min(_target.Height, y + height);
            for (int row = y0; row < y1; row++)
            {
                int i = row * stride + x0 * 4;
                for (int col = x0; col < x1; col++, i += 4)
                {
                    px[i] = c.B;
                    px[i + 1] = c.G;
                    px[i + 2] = c.R;
                    px[i + 3] = c.A;
                }
            }
        }

        public void DrawRectangle(Pen pen, Rectangle rect) { DrawLine(pen, rect.X, rect.Y, rect.X + rect.Width, rect.Y); DrawLine(pen, rect.X + rect.Width, rect.Y, rect.X + rect.Width, rect.Y + rect.Height); DrawLine(pen, rect.X + rect.Width, rect.Y + rect.Height, rect.X, rect.Y + rect.Height); DrawLine(pen, rect.X, rect.Y + rect.Height, rect.X, rect.Y); }
        public void DrawRectangle(Pen pen, int x, int y, int width, int height) => DrawRectangle(pen, new Rectangle(x, y, width, height));
        public void DrawLine(Pen pen, int x1, int y1, int x2, int y2) { }
        public void DrawLine(Pen pen, Point a, Point b) { }
        public void DrawPath(Pen pen, GraphicsPath path) { }

        public void TranslateTransform(float dx, float dy) { }
        public void ScaleTransform(float sx, float sy) { }
        public void RotateTransform(float angle) { }
        public void ResetTransform() { }

        public void Dispose() { }
    }

    public class Pen
    {
        public Pen(Color color, float width = 1F) { Color = color; Width = width; }
        public Color Color { get; set; }
        public float Width { get; set; }
    }

    public class Brush
    {
        public Color Color { get; set; }
    }

    public sealed class SolidBrush : Brush
    {
        public SolidBrush(Color color) { Color = color; }
    }

    public static class Brushes
    {
        public static SolidBrush Black { get; } = new SolidBrush(Color.Black);
        public static SolidBrush White { get; } = new SolidBrush(Color.White);
        public static SolidBrush Red { get; } = new SolidBrush(Color.Red);
        public static SolidBrush Transparent { get; } = new SolidBrush(Color.Transparent);
    }

    public sealed class Icon : IDisposable
    {
        public Icon(string path) { }
        public Icon(Stream input) { }
        public IntPtr Handle => IntPtr.Zero;
        public Size Size => new Size(32, 32);
        public Bitmap ToBitmap() => new Bitmap(32, 32);
        public void Dispose() { }
    }

    // Pluggable text metrics. The iOS host assigns a Paint-backed implementation;
    // the fallback keeps layout alive if the host has not wired metrics yet.
    public static class TextMeasurement
    {
        public static Func<string, Font, SizeF> Hook { get; set; }

        public static SizeF Measure(string text, Font font)
        {
            return Measure(text, font, 0F, false);
        }

        public static SizeF Measure(string text, Font font, float maxWidth, bool wordBreak)
        {
            if (Hook != null)
                return Hook(text ?? string.Empty, font);

            // 没有宿主注入度量钩子时，用 CoreText 真实度量。
            // 原来按「中文算 1 个字号、其他算 0.6 个字号」估算，会让自动尺寸的标签裁字或错位。
            return IosTextRaster.Measure(text, font, maxWidth, wordBreak);
        }
    }
}

namespace System.Drawing.Imaging
{
    public enum ImageLockMode { ReadOnly = 1, WriteOnly = 2, ReadWrite = 3, UserBuffer = 0x10000 }

    public sealed class ImageFormat
    {
        private ImageFormat(string name) { Name = name; }
        public string Name { get; }
        public static ImageFormat Png { get; } = new ImageFormat("Png");
        public static ImageFormat Jpeg { get; } = new ImageFormat("Jpeg");
        public static ImageFormat Bmp { get; } = new ImageFormat("Bmp");
        public static ImageFormat Gif { get; } = new ImageFormat("Gif");
        public static ImageFormat Icon { get; } = new ImageFormat("Icon");
        public static ImageFormat Tiff { get; } = new ImageFormat("Tiff");
        public override string ToString() => Name;
    }
    public enum PixelFormat { Indexed = 0x00002, Gdi1bppIndexed = 0x30001, Gdi4bppIndexed = 0x30002, Gdi8bppIndexed = 0x30003, Alpha = 0x10003, PArgb = 0x20006, Canonical = 0x3000, Format1bppIndexed = 0x30001, Format4bppIndexed = 0x30002, Format8bppIndexed = 0x30003, Format16bppGrayScale = 0x10400, Format16bppRgb555 = 0x10000, Format16bppRgb565 = 0x20000, Format16bppArgb1555 = 0x30106, Format24bppRgb = 0x21808, Format32bppRgb = 0x22009, Format32bppArgb = 0x26200A, Format32bppPArgb = 0x26200B, Format48bppRgb = 0x23000C, Format64bppArgb = 0x21000D, Format64bppPArgb = 0x21010D, Max = 0x100000 }

    public sealed class BitmapData
    {
        public IntPtr Scan0 { get; set; }
        public int Stride { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public PixelFormat PixelFormat { get; set; }
    }
}

namespace System.Drawing.Drawing2D
{
    public enum SmoothingMode { Default = 0, HighSpeed = 1, HighQuality = 2, None = 3, AntiAlias = 4, Invalid = -1 }
    public enum CompositingQuality { Default = 0, HighSpeed = 1, HighQuality = 2, GammaCorrected = 3, AssumeLinear = 4, Invalid = -1 }
    public enum InterpolationMode { Default = 0, LowQuality = 1, HighQuality = 2, Bilinear = 3, NearestNeighbor = 4, HighQualityBilinear = 5, HighQualityBicubic = 6, Invalid = -1 }
    public enum PixelOffsetMode { Default = 0, HighSpeed = 1, HighQuality = 2, None = 3, Half = 4, Invalid = -1 }

    public sealed class GraphicsState
    {
        internal GraphicsState() { }
    }

    public sealed class GraphicsPath : IDisposable
    {
        internal RectangleF? Ellipse { get; private set; }

        public void AddEllipse(Rectangle rectangle) => Ellipse = rectangle;
        public void AddEllipse(int x, int y, int width, int height) => Ellipse = new RectangleF(x, y, width, height);
        public void Dispose() { }
    }

    public sealed class PathGradientBrush : Brush, IDisposable
    {
        public PathGradientBrush(GraphicsPath path) { Path = path; }

        public GraphicsPath Path { get; }
        public Color CenterColor { get; set; }
        public Color[] SurroundColors { get; set; } = Array.Empty<Color>();
        public void Dispose() { }
    }
}

namespace System.Drawing.Text
{
    public enum TextRenderingHint { SystemDefault = 0, SingleBitPerPixelGridFit = 1, SingleBitPerPixel = 2, AntiAliasGridFit = 3, AntiAlias = 4, ClearTypeGridFit = 5 }
}
#endif

// iOS text rasterization: GDI+ is not available on iOS, so the System.Drawing shim
// renders glyphs with CoreText into a CoreGraphics bitmap and alpha-blends the result
// into the shared straight-alpha BGRA Bitmap buffer.
#if IOS
using CoreGraphics;
using CoreText;
using Foundation;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace System.Drawing
{
    public enum TextHorizontalAlign
    {
        Left = 0,
        Center = 1,
        Right = 2,
    }

    public enum TextVerticalAlign
    {
        Top = 0,
        Middle = 1,
        Bottom = 2,
    }

    public static class IosTextRaster
    {
        private static readonly object Sync = new object();

        private static float PixelSize(Font font)
        {
            if (font == null)
                return 12F;

            return font.Unit == GraphicsUnit.Pixel ? font.Size : font.SizeInPoints * 96F / 72F;
        }

        private static CTFont CreateFont(Font font)
        {
            string name = font?.Name ?? "Helvetica";
            if (font != null && font.Bold && font.Italic)
                name = "Helvetica-BoldOblique";
            else if (font != null && font.Bold)
                name = "Helvetica-Bold";
            else if (font != null && font.Italic)
                name = "Helvetica-Oblique";

            return new CTFont(name, (NFloat)PixelSize(font));
        }

        private static CGColor ToCGColor(Color color)
        {
            return new CGColor(
                (NFloat)(color.R / 255F),
                (NFloat)(color.G / 255F),
                (NFloat)(color.B / 255F),
                (NFloat)(color.A / 255F));
        }

        private static CTLine CreateLine(string text, CTFont font, Color? color)
        {
            CTStringAttributes attributes = new CTStringAttributes
            {
                Font = font,
                ForegroundColor = ToCGColor(color ?? Color.White),
            };

            NSAttributedString attributed = new NSAttributedString(text ?? string.Empty, attributes);
            try
            {
                return new CTLine(attributed);
            }
            finally
            {
                attributed.Dispose();
            }
        }

        private static float MeasureLineWidth(string text, CTFont font)
        {
            if (string.IsNullOrEmpty(text))
                return 0F;

            using CTLine line = CreateLine(text, font, null);
            return (float)line.GetTypographicBounds();
        }

        private static float LineHeight(CTFont font)
        {
            float ascent = (float)font.AscentMetric;
            float descent = (float)font.DescentMetric;
            float leading = (float)font.LeadingMetric;
            float height = ascent + descent + leading;
            return height > 1F ? height : MathF.Max(1F, PixelSize(null) * 1.2F);
        }

        /// <summary>Measure a string using the same line-break rules as DrawToBitmap.</summary>
        public static SizeF Measure(string text, Font font, float maxWidth = 0F, bool wordBreak = false)
        {
            text = NormalizeNewlines(text);
            if (text.Length == 0)
                return SizeF.Empty;

            lock (Sync)
            {
                using CTFont ctFont = CreateFont(font);
                List<string> lines = LayoutLines(text, maxWidth, wordBreak, ctFont);

                float widest = 0F;
                foreach (string line in lines)
                {
                    float width = MeasureLineWidth(line, ctFont);
                    if (width > widest)
                        widest = width;
                }

                float lineHeight = LineHeight(ctFont);
                return new SizeF(MathF.Ceiling(widest), MathF.Ceiling(lineHeight * Math.Max(1, lines.Count)));
            }
        }

        private static string NormalizeNewlines(string text)
            => string.IsNullOrEmpty(text) || text.IndexOf('\r') < 0
                ? text ?? string.Empty
                : text.Replace("\r\n", "\n").Replace('\r', '\n');

        private static List<string> LayoutLines(string text, float maxWidth, bool wordBreak, CTFont font)
            => wordBreak && maxWidth > 0F ? WrapLines(text, maxWidth, font) : SplitLines(text);

        private static List<string> SplitLines(string text)
        {
            List<string> lines = new List<string>();
            int start = 0;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n')
                    continue;

                lines.Add(text.Substring(start, i - start));
                start = i + 1;
            }

            lines.Add(start >= text.Length ? string.Empty : text.Substring(start));
            return lines;
        }

        private static List<string> WrapLines(string text, float maxWidth, CTFont font)
        {
            List<string> lines = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                lines.Add(string.Empty);
                return lines;
            }

            int start = 0;
            int lastBreak = -1;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\n')
                {
                    lines.Add(text.Substring(start, i - start));
                    start = i + 1;
                    lastBreak = -1;
                    continue;
                }

                if (c == ' ')
                    lastBreak = i;

                float width = MeasureLineWidth(text.Substring(start, i - start + 1), font);
                if (width <= maxWidth || i == start)
                    continue;

                // Prefer a space; CJK text has no spaces and falls back to a character break.
                int breakAt = lastBreak > start ? lastBreak : i;
                lines.Add(text.Substring(start, breakAt - start));
                start = breakAt == i ? breakAt : breakAt + 1;
                lastBreak = -1;
                i = start - 1;
            }

            if (start <= text.Length)
                lines.Add(start >= text.Length ? string.Empty : text.Substring(start));

            if (lines.Count == 0)
                lines.Add(string.Empty);

            return lines;
        }

        /// <summary>Startup diagnostics: render ASCII and CJK samples and report ink coverage.</summary>
        public static string SelfTest()
        {
            System.Text.StringBuilder report = new System.Text.StringBuilder();
            Font font = new Font("Helvetica", 24F, FontStyle.Regular, GraphicsUnit.Pixel);

            Append("ascii", "ABC123");
            Append("cjk", "中文测试");
            Append("mix", "中文Test1");

            return report.ToString();

            void Append(string label, string text)
            {
                SizeF size = Measure(text, font);

                using Bitmap bitmap = new Bitmap(240, 48);
                DrawToBitmap(bitmap, text, font, new Rectangle(0, 0, 240, 48), Color.White);

                int opaque = 0;
                int maxAlpha = 0;
                byte[] pixels = bitmap.Pixels;

                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] > 0)
                        opaque++;
                    if (pixels[i] > maxAlpha)
                        maxAlpha = pixels[i];
                }

                report.Append(label).Append("='").Append(text).Append("' measure=")
                      .Append(size.Width.ToString("F1")).Append('x').Append(size.Height.ToString("F1"))
                      .Append(" pixels=").Append(opaque).Append(" maxA=").Append(maxAlpha).Append(" | ");
            }
        }

        /// <summary>Fill a solid rectangle (the text-box background path).</summary>
        public static void FillRect(Bitmap target, Rectangle bounds, Color color)
        {
            if (target?.Pixels == null || color.A == 0)
                return;

            int x0 = Math.Max(0, bounds.X);
            int y0 = Math.Max(0, bounds.Y);
            int x1 = Math.Min(target.Width, bounds.X + bounds.Width);
            int y1 = Math.Min(target.Height, bounds.Y + bounds.Height);

            byte[] pixels = target.Pixels;
            int stride = target.Stride;

            for (int y = y0; y < y1; y++)
            {
                int row = y * stride;
                for (int x = x0; x < x1; x++)
                {
                    int i = row + x * 4;
                    pixels[i] = color.B;
                    pixels[i + 1] = color.G;
                    pixels[i + 2] = color.R;
                    pixels[i + 3] = color.A;
                }
            }
        }

        /// <summary>Draw text into the target bitmap of a Graphics instance.</summary>
        public static void Draw(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
                                TextHorizontalAlign horizontal = TextHorizontalAlign.Left,
                                TextVerticalAlign vertical = TextVerticalAlign.Top,
                                bool wordBreak = false)
        {
            if (graphics?.Target == null)
                return;

            DrawToBitmap(graphics.Target, text, font, bounds, color, horizontal, vertical, wordBreak);
        }

        /// <summary>Draw text directly into a Bitmap (the TextBox.DrawToBitmap path).</summary>
        public static void DrawToBitmap(Bitmap target, string text, Font font, Rectangle bounds, Color color,
                                        TextHorizontalAlign horizontal = TextHorizontalAlign.Left,
                                        TextVerticalAlign vertical = TextVerticalAlign.Top,
                                        bool wordBreak = false)
        {
            if (target?.Pixels == null || string.IsNullOrEmpty(text) || color.A == 0)
                return;

            text = NormalizeNewlines(text);

            if (target.Width <= 0 || target.Height <= 0)
                return;

            int x0 = Math.Max(0, bounds.X);
            int y0 = Math.Max(0, bounds.Y);
            int x1 = Math.Min(target.Width, bounds.X + Math.Max(1, bounds.Width));
            int y1 = Math.Min(target.Height, bounds.Y + Math.Max(1, bounds.Height));

            int width = x1 - x0;
            int height = y1 - y0;
            if (width <= 0 || height <= 0)
                return;

            lock (Sync)
            {
                using CTFont ctFont = CreateFont(font);
                List<string> lines = LayoutLines(text, width, wordBreak, ctFont);
                float lineHeight = LineHeight(ctFont);
                float blockHeight = lineHeight * lines.Count;
                float top = vertical switch
                {
                    TextVerticalAlign.Middle => MathF.Max(0F, (height - blockHeight) / 2F),
                    TextVerticalAlign.Bottom => MathF.Max(0F, height - blockHeight),
                    _ => 0F,
                };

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

                    // CoreGraphics' user space is bottom-left; place the first baseline from
                    // the top and then move downward one line at a time.
                    float ascent = (float)ctFont.AscentMetric;
                    float baseline = height - top - ascent;

                    foreach (string line in lines)
                    {
                        if (line.Length > 0)
                        {
                            using CTLine ctLine = CreateLine(line, ctFont, color);
                            float lineWidth = (float)ctLine.GetTypographicBounds();
                            float x = horizontal switch
                            {
                                TextHorizontalAlign.Center => MathF.Max(0F, (width - lineWidth) / 2F),
                                TextHorizontalAlign.Right => MathF.Max(0F, width - lineWidth),
                                _ => 0F,
                            };

                            context.TextPosition = new CGPoint((NFloat)x, (NFloat)baseline);
                            ctLine.Draw(context);
                        }

                        baseline -= lineHeight;
                    }

                    context.Flush();
                }
                finally
                {
                    handle.Free();
                }

                BlendInto(target, rgba, width, height, x0, y0);
            }
        }

        // src = CoreGraphics premultiplied RGBA, dst = straight-alpha BGRA
        private static void BlendInto(Bitmap target, byte[] src, int width, int height, int destX, int destY)
        {
            byte[] dst = target.Pixels;
            int stride = target.Stride;

            for (int y = 0; y < height; y++)
            {
                int srcRow = y * width * 4;
                int dstRow = (destY + y) * stride + destX * 4;

                for (int x = 0; x < width; x++)
                {
                    int si = srcRow + x * 4;
                    int sa = src[si + 3];
                    if (sa == 0)
                        continue;

                    int sb = src[si];
                    int sg = src[si + 1];
                    int sr = src[si + 2];
                    if (sa < 255)
                    {
                        sb = Math.Min(255, sb * 255 / sa);
                        sg = Math.Min(255, sg * 255 / sa);
                        sr = Math.Min(255, sr * 255 / sa);
                    }

                    int di = dstRow + x * 4;
                    int da = dst[di + 3];
                    if (da == 0)
                    {
                        dst[di] = (byte)sb;
                        dst[di + 1] = (byte)sg;
                        dst[di + 2] = (byte)sr;
                        dst[di + 3] = (byte)sa;
                        continue;
                    }

                    if (sa == 255)
                    {
                        dst[di] = (byte)sb;
                        dst[di + 1] = (byte)sg;
                        dst[di + 2] = (byte)sr;
                        dst[di + 3] = 255;
                        continue;
                    }

                    int inv = 255 - sa;
                    int outA = sa + da * inv / 255;
                    if (outA <= 0)
                        continue;

                    dst[di] = (byte)((sb * sa + dst[di] * da * inv / 255) / outA);
                    dst[di + 1] = (byte)((sg * sa + dst[di + 1] * da * inv / 255) / outA);
                    dst[di + 2] = (byte)((sr * sa + dst[di + 2] * da * inv / 255) / outA);
                    dst[di + 3] = (byte)outA;
                }
            }
        }
    }
}
#endif

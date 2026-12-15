// Android 文字光栅化：.NET for Android 上没有 GDI+，System.Drawing 的 TextRenderer.DrawText /
// Graphics.DrawString 在 shim 里原本是空实现，导致 DXLabel 生成的文字纹理全透明、界面上一个字都没有。
// 这里用 android.graphics.Canvas + Paint 真正把字形画出来，再按 alpha 混合回目标 BGRA 缓冲。
#if NET10_0_OR_GREATER
using System.Collections.Generic;
using AndroidBitmap = Android.Graphics.Bitmap;
using AndroidCanvas = Android.Graphics.Canvas;
using AndroidColor = Android.Graphics.Color;
using AndroidPaint = Android.Graphics.Paint;
using AndroidTypeface = Android.Graphics.Typeface;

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

    public static class AndroidTextRaster
    {
        private static readonly object Sync = new object();
        private static readonly AndroidPaint SharedPaint = CreatePaint();

        // 启动期前若干次绘制打进 logcat，用来确认「谁在画、画的是什么文本」。
        private static int _traceBudget = 40;

        private static AndroidPaint CreatePaint()
        {
            AndroidPaint paint = new AndroidPaint(Android.Graphics.PaintFlags.AntiAlias);
            paint.SetTypeface(AndroidTypeface.Default);
            paint.SubpixelText = true;
            paint.Dither = true;
            return paint;
        }

        private static float PixelSize(Font font)
        {
            if (font == null)
                return 12F;

            return font.Unit == GraphicsUnit.Pixel ? font.Size : font.SizeInPoints * 96F / 72F;
        }

        private static void ApplyFont(AndroidPaint paint, Font font)
        {
            paint.TextSize = PixelSize(font);
            paint.FakeBoldText = font != null && font.Bold;
            paint.TextSkewX = font != null && font.Italic ? -0.25F : 0F;
        }

        /// <summary>用真实字形度量替代原来的按字符宽度估算，否则自动尺寸标签会裁字或留白。
        /// 给定 maxWidth 且 wordBreak 时，与绘制走同一套折行逻辑，保证「量出来的高度」就是「画出来的高度」。</summary>
        public static SizeF Measure(string text, Font font, float maxWidth = 0F, bool wordBreak = false)
        {
            text = NormalizeNewlines(text);
            if (text.Length == 0)
                return SizeF.Empty;

            lock (Sync)
            {
                ApplyFont(SharedPaint, font);

                float lineHeight = LineHeight();
                List<string> lines = LayoutLines(text, maxWidth, wordBreak);

                float widest = 0F;

                foreach (string line in lines)
                {
                    if (line.Length == 0)
                        continue;

                    float width = SharedPaint.MeasureText(line);
                    if (width > widest)
                        widest = width;
                }

                return new SizeF(MathF.Ceiling(widest), MathF.Ceiling(lineHeight * Math.Max(1, lines.Count)));
            }
        }

        private static float LineHeight()
            => SharedPaint.FontSpacing > 0F ? SharedPaint.FontSpacing : SharedPaint.TextSize * 1.2F;

        /// <summary>折行入口：度量与绘制必须共用，否则测量结果与落笔位置会不一致。</summary>
        private static List<string> LayoutLines(string text, float maxWidth, bool wordBreak)
            => wordBreak && maxWidth > 0F ? WrapLines(text, maxWidth) : SplitLines(text);

        private static string NormalizeNewlines(string text)
            => string.IsNullOrEmpty(text) || text.IndexOf('\r') < 0
                ? text ?? string.Empty
                : text.Replace("\r\n", "\n").Replace('\r', '\n');

        /// <summary>
        /// 启动自检：中英文各画一次并统计落笔像素，用来区分「字形没画出来」和「画了但颜色/位置不对」。
        /// </summary>
        public static string SelfTest()
        {
            System.Text.StringBuilder report = new System.Text.StringBuilder();
            Font font = new Font("sans-serif", 24F, FontStyle.Regular, GraphicsUnit.Pixel);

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

        /// <summary>纯色填充（TextBox 的背景）。</summary>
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

        /// <summary>把文字画进 Graphics 的目标位图，坐标相对目标，超出部分裁剪。</summary>
        public static void Draw(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
                                TextHorizontalAlign horizontal = TextHorizontalAlign.Left,
                                TextVerticalAlign vertical = TextVerticalAlign.Top,
                                bool wordBreak = false)
        {
            if (graphics?.Target == null)
                return;

            DrawToBitmap(graphics.Target, text, font, bounds, color, horizontal, vertical, wordBreak);
        }

        /// <summary>直接画进一张 Bitmap（DXTextBox 走 TextBox.DrawToBitmap 这条路径）。</summary>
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

            if (_traceBudget > 0)
            {
                _traceBudget--;
                global::Android.Util.Log.Info("ZirconText",
                    $"draw '{text}' len={text.Length} bounds={bounds.X},{bounds.Y},{bounds.Width},{bounds.Height} " +
                    $"target={target.Width}x{target.Height} size={PixelSize(font):F1} color=A{color.A}");
            }

            // 裁剪到目标位图范围内（DXLabel 描边会把 bounds 平移出边界）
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
                ApplyFont(SharedPaint, font);
                SharedPaint.Color = AndroidColor.Argb(color.A, color.R, color.G, color.B);

                AndroidPaint.FontMetrics metrics = SharedPaint.GetFontMetrics();
                if (metrics == null)
                    return;

                float lineHeight = LineHeight();

                using AndroidBitmap scratch = AndroidBitmap.CreateBitmap(width, height, AndroidBitmap.Config.Argb8888);
                if (scratch == null)
                    return;

                using AndroidCanvas canvas = new AndroidCanvas(scratch);
                canvas.DrawColor(AndroidColor.Transparent);

                List<string> lines = LayoutLines(text, width, wordBreak);
                float blockHeight = lineHeight * lines.Count;

                // 垂直对齐：DXLabel 默认 Top，只有显式 VerticalCenter 的控件才居中
                float top = vertical switch
                {
                    TextVerticalAlign.Middle => MathF.Max(0F, (height - blockHeight) / 2F),
                    TextVerticalAlign.Bottom => MathF.Max(0F, height - blockHeight),
                    _ => 0F,
                };

                float baseline = top - metrics.Ascent;

                foreach (string line in lines)
                {
                    if (line.Length > 0)
                    {
                        float lineWidth = SharedPaint.MeasureText(line);
                        float x = horizontal switch
                        {
                            TextHorizontalAlign.Center => MathF.Max(0F, (width - lineWidth) / 2F),
                            TextHorizontalAlign.Right => MathF.Max(0F, width - lineWidth),
                            _ => 0F,
                        };

                        canvas.DrawText(line, x, baseline, SharedPaint);
                    }

                    baseline += lineHeight;
                }

                int[] pixels = new int[width * height];
                scratch.GetPixels(pixels, 0, width, 0, 0, width, height);
                BlendInto(target, pixels, width, height, x0, y0);
            }
        }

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

        private static List<string> WrapLines(string text, float maxWidth)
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

                float width = SharedPaint.MeasureText(text, start, i + 1);
                if (width <= maxWidth || i == start)
                    continue;

                // 优先在最近的空格处断，中文没有空格就逐字断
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

        // src(ARGB, 非预乘) over dst(BGRA, 非预乘)
        private static void BlendInto(Bitmap target, int[] src, int width, int height, int destX, int destY)
        {
            byte[] dst = target.Pixels;
            int stride = target.Stride;

            for (int y = 0; y < height; y++)
            {
                int srcRow = y * width;
                int dstRow = (destY + y) * stride + destX * 4;

                for (int x = 0; x < width; x++)
                {
                    int argb = src[srcRow + x];
                    int sa = (argb >> 24) & 0xFF;
                    if (sa == 0)
                        continue;

                    int di = dstRow + x * 4;
                    int sr = (argb >> 16) & 0xFF;
                    int sg = (argb >> 8) & 0xFF;
                    int sb = argb & 0xFF;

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

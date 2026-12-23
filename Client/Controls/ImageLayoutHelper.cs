using System;
using System.Drawing;

namespace Client.Controls
{
    public static class ImageLayoutHelper
    {
        public const int DefaultViewportMargin = 16;
        public const int MinAdaptiveMapWidth = 360;
        public const int MinAdaptiveMapHeight = 280;

        /// <summary>
        /// 将源纹理区域 sourceBounds 完整映射到 displayArea，并按 clipArea（当 intersectParent=true）做等比例裁切。
        /// 保证：
        /// 1) 当 intersectParent=true 时，clippedDestination 严格落在 clipArea 内（永不溢出父面板）；
        /// 2) 当 displayArea 完全位于 clipArea 内时，clippedSource == sourceBounds、clippedDestination == displayArea，
        ///    彻底避免大图（如泰山 1200x800）在缩小时被按 1:1 裁切导致与标点错位；
        /// 3) 当缩放/拖动导致部分超出 clipArea 时，源采样区按 sourceBounds / displayArea 比例同步偏移裁切。
        /// </summary>
        public static bool TryComputeStretchedDrawRects(
            Rectangle sourceBounds,
            Rectangle displayArea,
            Rectangle clipArea,
            bool intersectParent,
            out Rectangle clippedSource,
            out RectangleF clippedDestination)
        {
            clippedSource = Rectangle.Empty;
            clippedDestination = RectangleF.Empty;

            if (sourceBounds.Width <= 0 || sourceBounds.Height <= 0 ||
                displayArea.Width <= 0 || displayArea.Height <= 0)
                return false;

            Rectangle visibleDest = intersectParent
                ? Rectangle.Intersect(clipArea, displayArea)
                : displayArea;

            if (visibleDest.Width <= 0 || visibleDest.Height <= 0)
                return false;

            if (displayArea.Width == sourceBounds.Width && displayArea.Height == sourceBounds.Height)
            {
                int offX = visibleDest.X - displayArea.X;
                int offY = visibleDest.Y - displayArea.Y;
                int w = Math.Min(visibleDest.Width, sourceBounds.Width - offX);
                int h = Math.Min(visibleDest.Height, sourceBounds.Height - offY);
                if (w <= 0 || h <= 0) return false;

                clippedSource = new Rectangle(sourceBounds.X + offX, sourceBounds.Y + offY, w, h);
                clippedDestination = new RectangleF(visibleDest.X, visibleDest.Y, w, h);
                return true;
            }

            float ratioX = sourceBounds.Width / (float)displayArea.Width;
            float ratioY = sourceBounds.Height / (float)displayArea.Height;

            int srcLeft = sourceBounds.X + (int)Math.Round((visibleDest.X - displayArea.X) * ratioX);
            int srcTop = sourceBounds.Y + (int)Math.Round((visibleDest.Y - displayArea.Y) * ratioY);
            int srcRight = sourceBounds.X + (int)Math.Round((visibleDest.Right - displayArea.X) * ratioX);
            int srcBottom = sourceBounds.Y + (int)Math.Round((visibleDest.Bottom - displayArea.Y) * ratioY);

            srcLeft = Math.Max(sourceBounds.X, Math.Min(sourceBounds.Right - 1, srcLeft));
            srcTop = Math.Max(sourceBounds.Y, Math.Min(sourceBounds.Bottom - 1, srcTop));
            srcRight = Math.Max(srcLeft + 1, Math.Min(sourceBounds.Right, srcRight));
            srcBottom = Math.Max(srcTop + 1, Math.Min(sourceBounds.Bottom, srcBottom));

            clippedSource = new Rectangle(srcLeft, srcTop, srcRight - srcLeft, srcBottom - srcTop);
            clippedDestination = new RectangleF(visibleDest.X, visibleDest.Y, visibleDest.Width, visibleDest.Height);
            return true;
        }

        /// <summary>
        /// 按大地图原始尺寸与游戏画布可用空间计算自适应地图面板尺寸（框体随大地图自动调整）：
        /// 1) 可用预算 = uiSize - margin - chrome - (sidePanelWidth + sidePanelGap)，不再人为压死 740x520 或 0.90f；
        /// 2) 若原图在 [MinAdaptive, avail] 内（例如 1920x1080 下的泰山 1200x800，或 450x300/600x400），
        ///    框体直接按 1:1 原图尺寸自适应展开（0 压缩、0 黑边、0 裁切）；
        /// 3) 若原图超出可用预算（例如 1280x720 或手机屏下的泰山 1200x800），
        ///    按 scale = Math.Min(availW/natW, availH/natH) 等比缩小框体与地图，保持原宽高比；
        /// 4) 若原图过小（如 150x100 等待室），按等比放大至不小于 MinAdaptive 且不超过 avail，
        ///    保证右侧 NPC/怪物列表与底栏按钮绝不挤压变形。
        /// </summary>
        public static Size ComputeAdaptiveMapPanelSize(
            Size naturalMapSize,
            Size uiSize,
            int chromeWidth,
            int chromeHeight,
            int sidePanelWidth,
            int sidePanelGap,
            int viewportMargin = DefaultViewportMargin)
        {
            int safeUiW = uiSize.Width > 0 ? uiSize.Width : 1280;
            int safeUiH = uiSize.Height > 0 ? uiSize.Height : 720;
            int safeChromeW = Math.Max(0, chromeWidth);
            int safeChromeH = Math.Max(0, chromeHeight);
            int safeMargin = Math.Max(0, viewportMargin);

            int maxWinW = Math.Max(480, safeUiW - safeMargin);
            int maxWinH = Math.Max(320, safeUiH - safeMargin);

            int availW = Math.Max(220, maxWinW - safeChromeW - sidePanelWidth - sidePanelGap);
            int availH = Math.Max(200, maxWinH - safeChromeH);

            if (naturalMapSize.Width <= 0 || naturalMapSize.Height <= 0)
                return new Size(Math.Min(availW, 600), Math.Min(availH, 400));

            float maxScale = Math.Min(availW / (float)naturalMapSize.Width, availH / (float)naturalMapSize.Height);
            if (maxScale <= 0F) maxScale = 1F;

            float scale;
            if (maxScale < 1F)
            {
                // 地图超过屏幕可用区：按原宽高比完整装入，框体紧贴缩放后的地图
                scale = maxScale;
            }
            else if (naturalMapSize.Width < MinAdaptiveMapWidth || naturalMapSize.Height < MinAdaptiveMapHeight)
            {
                // 极小地图（如 150x100）：等比放大到易读下限，上限不超过 maxScale
                float minScale = Math.Max(
                    MinAdaptiveMapWidth / (float)naturalMapSize.Width,
                    MinAdaptiveMapHeight / (float)naturalMapSize.Height);
                scale = Math.Min(minScale, maxScale);
            }
            else
            {
                // 原图恰好处于合理区且屏幕容得下：框体 1:1 自适应原图尺寸
                scale = 1F;
            }

            int targetW = Math.Max(1, Math.Min(availW, (int)Math.Round(naturalMapSize.Width * scale)));
            int targetH = Math.Max(1, Math.Min(availH, (int)Math.Round(naturalMapSize.Height * scale)));
            return new Size(targetW, targetH);
        }
    }
}

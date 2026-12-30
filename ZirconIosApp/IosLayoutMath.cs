using System;
using System.Drawing;

namespace ZirconIosApp
{
    /// <summary>
    /// Pure layout and coordinate math shared by the UIKit host and the Windows test
    /// project. Do not add UIKit dependencies to this file.
    /// </summary>
    public static class IosLayoutMath
    {
        public const int BaseHeight = 768;
        public const int MinWidth = 1024;
        /// <summary>
        /// Caps the Metal drawable scale on high-DPI iPhones (e.g. 3x -> 1.5x,
        /// cutting 2532x1170 to 1266x585 = 4x fewer pixels per frame) while
        /// keeping Chinese UI text legible.
        /// </summary>
        public const double MaxRenderScale = 1.5D;

        /// <summary>
        /// Default in-game UI scale percent (175% linear ≈ 3.06x area) so secondary
        /// dialogs and text are readable on phone screens without immediately
        /// overflowing the canvas.
        /// </summary>
        public const int DefaultIosUiScalePercent = 175;

        public static readonly int[] IosUiScalePresets = { 100, 150, 175, 200 };

        public const float JoystickDeadZone = 0.18F;
        public const float JoystickRunZone = 0.78F;
        private static readonly int[] JoystickSectorToDirection = { 2, 3, 4, 5, 6, 7, 0, 1 };

        /// <summary>
        /// Ports Android JoystickView's 8-way direction, dead-zone, inner walk-zone,
        /// and outer run-zone math with zero UIKit dependency for unit testing.
        /// </summary>
        public static (int Direction, bool Running, float ClampedDx, float ClampedDy) ComputeJoystickOutput(
            float dx, float dy, float radius)
        {
            if (radius <= 0F || float.IsNaN(dx) || float.IsNaN(dy) || float.IsNaN(radius) ||
                float.IsInfinity(dx) || float.IsInfinity(dy) || float.IsInfinity(radius))
                return (-1, false, 0F, 0F);

            float knobRadius = radius * 0.38F;
            float max = MathF.Max(1F, radius - knobRadius * 0.4F);
            float distance = MathF.Sqrt(dx * dx + dy * dy);

            if (distance > max && distance > 0F)
            {
                dx = dx / distance * max;
                dy = dy / distance * max;
                distance = max;
            }

            int dir = -1;
            if (distance >= radius * JoystickDeadZone)
            {
                double angle = Math.Atan2(dy, dx) * 180D / Math.PI;
                int sector = (int)Math.Round(angle / 45D);
                sector = ((sector % 8) + 8) % 8;
                dir = JoystickSectorToDirection[sector];
            }

            bool run = dir >= 0 && distance >= max * JoystickRunZone;
            return (dir, run, dx, dy);
        }

        public static int NormalizeIosUiScalePercent(int percent)
        {
            if (percent <= 100)
                return DefaultIosUiScalePercent;

            return Math.Clamp(percent, 100, 300);
        }

        public static int NextIosUiScalePercent(int currentPercent)
        {
            for (int i = 0; i < IosUiScalePresets.Length; i++)
            {
                if (IosUiScalePresets[i] > currentPercent)
                    return IosUiScalePresets[i];
            }

            return IosUiScalePresets[0];
        }

        public static string FormatUiScaleLabel(int percent)
        {
            double ratio = percent / 100D;
            return ratio.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
        }

        /// <summary>Returns the effective drawable/touch pixel scale.</summary>
        public static double ComputeRenderScale(double nativeScale)
        {
            if (double.IsNaN(nativeScale) || double.IsInfinity(nativeScale) || nativeScale <= 0D)
                return 1D;

            return Math.Min(MaxRenderScale, nativeScale);
        }

        /// <summary>
        /// Computes the logical canvas from the physical surface size and the bottom
        /// inset (home indicator and/or software keyboard). Widths at or below 1024
        /// stay at 1024x768; wider canvases are aligned down to a multiple of four to
        /// avoid UV seams. An unknown surface keeps the supplied fallback size.
        /// </summary>
        public static Size ComputeGameSize(int surfaceWidth, int surfaceHeight, int bottomInset, Size fallbackSize)
        {
            if (surfaceWidth <= 0 || surfaceHeight <= 0)
                return fallbackSize;

            int inset = Math.Max(0, bottomInset);
            int usableHeight = Math.Max(1, surfaceHeight - inset);

            long width = (long)BaseHeight * surfaceWidth / usableHeight;
            if (width <= MinWidth)
                return new Size(MinWidth, BaseHeight);

            long aligned = (width / 4L) * 4L;
            if (aligned > int.MaxValue)
                aligned = ((long)int.MaxValue / 4L) * 4L;

            return new Size((int)aligned, BaseHeight);
        }

        /// <summary>Converts UIKit points to physical pixels with safe clamping.</summary>
        public static int PointsToPixels(double points, double nativeScale)
        {
            if (double.IsNaN(points) || double.IsInfinity(points) || points <= 0)
                return 0;

            if (double.IsNaN(nativeScale) || double.IsInfinity(nativeScale) || nativeScale <= 0)
                nativeScale = 1D;

            double pixels = Math.Round(points * nativeScale, MidpointRounding.AwayFromZero);
            if (pixels >= int.MaxValue)
                return int.MaxValue;
            if (pixels <= 0)
                return 0;

            return (int)pixels;
        }

        /// <summary>Merges the home-indicator and keyboard bottom strips, never negative.</summary>
        public static int ComputeSafeBottomInset(int safeAreaBottomPx, int keyboardHeightPx)
        {
            return Math.Max(0, Math.Max(safeAreaBottomPx, keyboardHeightPx));
        }

        /// <summary>
        /// Maps a physical-pixel touch location into logical canvas coordinates.
        /// Returns null when the content rect is empty; points in the letterbox
        /// are clamped to the canvas bounds.
        /// </summary>
        public static Point? MapTouchToLogical(
            float touchPxX, float touchPxY,
            Rectangle contentRect, Size logicalSize)
        {
            if (contentRect.Width <= 0 || contentRect.Height <= 0)
                return null;
            if (logicalSize.Width <= 0 || logicalSize.Height <= 0)
                return null;
            if (float.IsNaN(touchPxX) || float.IsNaN(touchPxY) ||
                float.IsInfinity(touchPxX) || float.IsInfinity(touchPxY))
                return null;

            double x = (touchPxX - contentRect.X) * logicalSize.Width / (double)contentRect.Width;
            double y = (touchPxY - contentRect.Y) * logicalSize.Height / (double)contentRect.Height;

            int logicalX = (int)Math.Round(x, MidpointRounding.AwayFromZero);
            int logicalY = (int)Math.Round(y, MidpointRounding.AwayFromZero);

            logicalX = Math.Max(0, Math.Min(logicalSize.Width - 1, logicalX));
            logicalY = Math.Max(0, Math.Min(logicalSize.Height - 1, logicalY));
            return new Point(logicalX, logicalY);
        }
    }
}

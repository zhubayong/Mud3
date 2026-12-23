using System;

namespace Shared.Rendering.SilkVulkan
{
    /// <summary>
    /// Platform window handle injection point. Mobile hosts store their native surface
    /// pointer here before pipeline initialization; Win32 ignores it.
    /// </summary>
    public static class VulkanHost
    {
        public static IntPtr NativeWindow { get; set; }

        // iOS hosts also publish the CAMetalLayer pointer used by VK_EXT_metal_surface.
        // The iOS pipeline prefers NativeLayer and falls back to NativeWindow.
        public static IntPtr NativeLayer { get; set; }

        // Native display scale (UIKit UIScreen.NativeScale on iOS); 1.0 on other hosts.
        public static float DisplayScale { get; set; } = 1F;

        // Safe-area insets in physical pixels. They are separate from BottomInset so the
        // UI can avoid the notch/Dynamic Island and the home indicator as well as the IME.
        public static int SafeTopInset { get; set; }
        public static int SafeLeftInset { get; set; }
        public static int SafeRightInset { get; set; }

        // Surface extent in pixels reported by the mobile host (0 = unknown yet).
        public static int DisplayWidth { get; set; }
        public static int DisplayHeight { get; set; }

        /// <summary>
        /// Bottom strip reserved for the on-screen keyboard, in surface pixels. Mobile hosts set
        /// this while the IME is visible so the letterbox shrinks the client above the keyboard
        /// instead of hiding the bottom of the UI behind it. Zero on desktop.
        /// </summary>
        public static int BottomInset { get; set; }

        // Letterboxed content rectangle in surface pixels, published by the renderer so the host
        // can map touch coordinates onto the logical client area.
        public static int ContentX { get; set; }
        public static int ContentY { get; set; }
        public static int ContentWidth { get; set; }
        public static int ContentHeight { get; set; }

        /// <summary>
        /// Optional diagnostics sink. Mobile hosts point this at their platform/file logger so
        /// swapchain and presentation decisions stay visible on device.
        /// </summary>
        public static Action<string> Log { get; set; }

        public static void WriteLog(string message)
        {
            try { Log?.Invoke(message); } catch { }
        }
    }
}

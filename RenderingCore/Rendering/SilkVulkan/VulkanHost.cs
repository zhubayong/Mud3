using System;

namespace Shared.Rendering.SilkVulkan
{
    /// <summary>
    /// Platform window handle injection point. Android hosts store the ANativeWindow*
    /// pointer here before pipeline initialization; Win32 ignores it.
    /// </summary>
    public static class VulkanHost
    {
        public static IntPtr NativeWindow { get; set; }

        // Surface extent in pixels reported by the Android host (0 = unknown yet).
        public static int DisplayWidth { get; set; }
        public static int DisplayHeight { get; set; }

        /// <summary>
        /// Bottom strip reserved for the on-screen keyboard, in surface pixels. Android hosts set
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
        /// Optional diagnostics sink. Android hosts point this at their logcat/file logger so
        /// swapchain and presentation decisions stay visible on device.
        /// </summary>
        public static Action<string> Log { get; set; }

        public static void WriteLog(string message)
        {
            try { Log?.Invoke(message); } catch { }
        }
    }
}

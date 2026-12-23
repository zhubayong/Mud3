using System;

namespace Client.Envir
{
    /// <summary>
    /// Host bridge shared by the iOS and Android shells. The client code calls these
    /// members without taking a compile-time dependency on either platform project.
    /// Every hook is optional; a missing hook degrades to a safe no-op (or the original
    /// text for Translate) and hook failures never propagate into the game loop.
    /// </summary>
    public static class MobileHostBridge
    {
        public static Action<string> LogSink { get; set; }
        public static Func<string, string> TranslateHook { get; set; }
        public static Action<string> ExitHook { get; set; }
        public static Action<string> ToastHook { get; set; }

        public static void Log(string message)
        {
            try
            {
                LogSink?.Invoke(message);
            }
            catch
            {
                // Diagnostics must never break gameplay.
            }
        }

        public static string Translate(string text)
        {
            try
            {
                return TranslateHook?.Invoke(text) ?? text;
            }
            catch
            {
                return text;
            }
        }

        public static void RequestExit(string reason)
        {
            try
            {
                ExitHook?.Invoke(reason);
            }
            catch
            {
                // The host owns the final teardown; a failing hook must not crash the caller.
            }
        }

        public static void Toast(string message)
        {
            try
            {
                ToastHook?.Invoke(message);
            }
            catch
            {
                // Best-effort user feedback only.
            }
        }
    }
}

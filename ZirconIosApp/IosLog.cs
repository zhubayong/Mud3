using System;
using System.IO;
using System.Linq;
using Foundation;

namespace ZirconIosApp
{
    /// <summary>
    /// iOS diagnostics sink: stdout for the Xcode console plus Library/Caches/
    /// zircon-startup.log so a device log can be exported through the Files app.
    /// High-frequency move diagnostics are opt-in.
    /// </summary>
    internal static class IosLog
    {
        private static readonly object Sync = new object();
        private static string _logPath;

        internal static bool Verbose { get; set; }

        internal static string LogPath
        {
            get
            {
                if (_logPath != null)
                    return _logPath;

                _logPath = ResolveLogPath();
                return _logPath;
            }
        }

        private static string ResolveLogPath()
        {
            try
            {
                NSUrl[] urls = NSFileManager.DefaultManager.GetUrls(
                    NSSearchPathDirectory.CachesDirectory,
                    NSSearchPathDomain.User);
                string directory = urls?.FirstOrDefault()?.Path;
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    return Path.Combine(directory, "zircon-startup.log");
                }
            }
            catch
            {
                // Fall through to the temp directory.
            }

            return Path.Combine(Path.GetTempPath(), "zircon-startup.log");
        }

        internal static void Write(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + (message ?? string.Empty);
            Console.WriteLine("ZirconIOS " + line);

            try
            {
                lock (Sync)
                {
                    string path = LogPath;
                    string directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);
                    File.AppendAllText(path, line + Environment.NewLine);
                }
            }
            catch
            {
                // Logging must never break gameplay.
            }
        }

        internal static void WriteVerbose(string message)
        {
            if (Verbose)
                Write(message);
        }

        internal static void Move(string message)
        {
            if (Verbose)
                Write("[move] " + message);
        }

        internal static void Exception(string context, Exception exception)
        {
            Write((context ?? "exception") + ": " + exception);
        }
    }
}

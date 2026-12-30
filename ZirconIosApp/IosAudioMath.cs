using System;
using System.Collections.Generic;
using System.IO;

namespace ZirconIosApp
{
    /// <summary>
    /// Pure audio math and path-resolution helpers with no UIKit/AVFoundation dependency
    /// so the Windows test runner can compile and verify them directly.
    /// </summary>
    internal static class IosAudioMath
    {
        private static readonly string[] ExtensionFallbacks = { ".wav", ".mp3", ".m4a", ".aac", ".caf" };

        /// <summary>
        /// Converts DirectSound centibel attenuation (-10000..0) into a perceptual iOS gain (0..1).
        /// </summary>
        internal static float CentibelsToIosGain(int volumeCentibels)
        {
            if (volumeCentibels <= -10000)
                return 0F;
            if (volumeCentibels >= 0)
                return 1F;

            float linear = MathF.Pow(10F, volumeCentibels / 2000F);
            return Math.Clamp(MathF.Pow(linear, 0.7F), 0F, 1F);
        }

        /// <summary>
        /// Converts Windows-style relative sound paths (e.g. ".\Sound\M140-1.wav")
        /// into normalized forward-slash relative paths ("Sound/M140-1.wav").
        /// </summary>
        internal static string NormalizeRelativeSoundPath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return null;

            string normalized = rawPath.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal))
                normalized = normalized.Substring(2);
            normalized = normalized.TrimStart('/');

            return string.IsNullOrEmpty(normalized) ? null : normalized;
        }

        internal static string ExtractSoundFileName(string rawPath)
        {
            string normalized = NormalizeRelativeSoundPath(rawPath);
            if (normalized == null)
                return null;

            int slash = normalized.LastIndexOf('/');
            return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
        }

        /// <summary>
        /// Resolves a sound file across case-sensitive APFS paths using an optional
        /// lowercase filename index and common audio extension fallbacks.
        /// </summary>
        internal static string ResolveSoundFile(
            string rawPath,
            string baseDir,
            IReadOnlyDictionary<string, string> soundIndex,
            Func<string, bool> fileExists)
        {
            string normalized = NormalizeRelativeSoundPath(rawPath);
            if (string.IsNullOrEmpty(normalized))
                return null;

            if (!string.IsNullOrEmpty(baseDir) && fileExists != null)
            {
                string direct = Path.Combine(baseDir, normalized.Replace('/', Path.DirectorySeparatorChar));
                if (fileExists(direct))
                    return direct;
            }

            string fileName = ExtractSoundFileName(normalized);
            if (!string.IsNullOrEmpty(fileName) && soundIndex != null && soundIndex.Count > 0)
            {
                if (soundIndex.TryGetValue(fileName.ToLowerInvariant(), out string exactIndexed))
                    return exactIndexed;

                for (int i = 0; i < ExtensionFallbacks.Length; i++)
                {
                    string alt = Path.ChangeExtension(fileName, ExtensionFallbacks[i]);
                    if (!string.IsNullOrEmpty(alt) &&
                        soundIndex.TryGetValue(alt.ToLowerInvariant(), out string altIndexed))
                        return altIndexed;
                }
            }

            return null;
        }

        internal static int ComputeMaxOverlap(int configuredOverlap)
        {
            return Math.Clamp(configuredOverlap, 1, 3);
        }

        internal static bool ShouldThrottleSfx(long lastPlayTickMs, long nowTickMs, int minIntervalMs = 40)
        {
            return lastPlayTickMs > 0 && nowTickMs >= lastPlayTickMs && (nowTickMs - lastPlayTickMs) < minIntervalMs;
        }
    }
}

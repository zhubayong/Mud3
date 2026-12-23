using System;
using System.Collections.Generic;

namespace ZirconIosApp
{
    /// <summary>
    /// Pure URL handling for the iOS asset/update endpoints. This type deliberately
    /// has no UIKit dependency so the Windows test runner can compile and exercise it.
    /// </summary>
    internal static class IosUpdateUrlHelper
    {
        internal const string DefaultPrimaryDataBaseUrl = "https://download.mud3.asia/mir3-roote-cn/mud3ios/patch/data/";
        internal const string DefaultBackupDataBaseUrl = "http://mir3.roote.cn:8009/mud3ios/patch/data/";
        internal const string DefaultPrimaryUpdateBaseUrl = "https://download.mud3.asia/mir3-roote-cn/mud3ios/patch/";
        internal const string DefaultBackupUpdateBaseUrl = "http://mir3.roote.cn:8009/mud3ios/patch/";

        private static readonly char[] BackupSeparators = { ';', ',', '\r', '\n' };

        /// <summary>Normalizes one absolute http/https base URL and ensures a trailing slash.</summary>
        internal static string NormalizeBaseUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            string trimmed = raw.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri))
                return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return null;
            if (string.IsNullOrWhiteSpace(uri.Host))
                return null;

            return trimmed.TrimEnd('/') + "/";
        }

        /// <summary>
        /// Resolves the two backup configuration forms. When both are absent the
        /// default backup list is used; an explicitly passed empty string/array
        /// disables backups.
        /// </summary>
        internal static List<string> ResolveBackupUrls(
            string singleBackup,
            IEnumerable<string> backupList,
            IEnumerable<string> defaultBackups)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool hasExplicit = singleBackup != null || backupList != null;
            if (!hasExplicit)
            {
                AddRange(result, seen, defaultBackups);
                return result;
            }

            if (!string.IsNullOrWhiteSpace(singleBackup))
            {
                string[] parts = singleBackup.Split(BackupSeparators, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string normalized = NormalizeBaseUrl(parts[i]);
                    if (normalized != null && seen.Add(normalized))
                        result.Add(normalized);
                }
            }

            AddRange(result, seen, backupList);
            return result;
        }

        /// <summary>Builds the ordered, de-duplicated candidate list (primary first).</summary>
        internal static List<string> BuildCandidateBaseUrls(string primary, IEnumerable<string> backups)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string normalizedPrimary = NormalizeBaseUrl(primary);
            if (normalizedPrimary != null && seen.Add(normalizedPrimary))
                result.Add(normalizedPrimary);

            AddRange(result, seen, backups);
            return result;
        }

        private static void AddRange(List<string> result, HashSet<string> seen, IEnumerable<string> values)
        {
            if (values == null)
                return;

            foreach (string value in values)
            {
                string normalized = NormalizeBaseUrl(value);
                if (normalized != null && seen.Add(normalized))
                    result.Add(normalized);
            }
        }
    }
}

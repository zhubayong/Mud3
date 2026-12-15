using System;
using System.Collections.Generic;

namespace ZirconDroidApp
{
    /// <summary>
    /// Android 端素材/自更新主备地址归一化、去重、配置合并与 APK 候选链构建（零 Android 依赖，供单测直接引用）。
    /// </summary>
    internal static class UpdateUrlHelper
    {
        internal const string DefaultPrimaryDataBaseUrl = "https://download.mud3.asia/mir3-roote-cn/mud3android/patch/data/";
        internal const string DefaultBackupDataBaseUrl = "http://mir3.roote.cn:8009/mud3android/patch/data/";

        internal const string DefaultPrimaryUpdateBaseUrl = "https://download.mud3.asia/mir3-roote-cn/mud3android/patch/";
        internal const string DefaultBackupUpdateBaseUrl = "http://mir3.roote.cn:8009/mud3android/patch/";

        private static readonly char[] BackupSeparators = { ';', ',', '\r', '\n' };

        /// <summary>规范化单个绝对 http/https 基地址为 "/" 结尾；非法返回 null。</summary>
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
        /// 解析单串（支持分号/逗号分隔）与数组两种备用字段；
        /// 当两者均为 null 时回退 defaultBackups（兼容未含备用字段的旧 download.json）；
        /// 当调用方显式传入空数组或空串时返回空列表（尊重禁用备用配置）。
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
                if (defaultBackups != null)
                {
                    foreach (string item in defaultBackups)
                    {
                        string norm = NormalizeBaseUrl(item);
                        if (norm != null && seen.Add(norm))
                            result.Add(norm);
                    }
                }
                return result;
            }

            if (!string.IsNullOrWhiteSpace(singleBackup))
            {
                string[] parts = singleBackup.Split(BackupSeparators, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string norm = NormalizeBaseUrl(parts[i]);
                    if (norm != null && seen.Add(norm))
                        result.Add(norm);
                }
            }

            if (backupList != null)
            {
                foreach (string item in backupList)
                {
                    string norm = NormalizeBaseUrl(item);
                    if (norm != null && seen.Add(norm))
                        result.Add(norm);
                }
            }

            return result;
        }

        /// <summary>构造「主地址优先 + 备用地址依次兜底」的去重候选列表。</summary>
        internal static List<string> BuildCandidateUrls(string primaryUrl, IEnumerable<string> backupUrls)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string primary = NormalizeBaseUrl(primaryUrl);
            if (primary != null && seen.Add(primary))
                result.Add(primary);

            if (backupUrls != null)
            {
                foreach (string item in backupUrls)
                {
                    string norm = NormalizeBaseUrl(item);
                    if (norm != null && seen.Add(norm))
                        result.Add(norm);
                }
            }

            return result;
        }

        /// <summary>将候选地址按已命中的 activeBaseUrl 置顶，其余候选按原顺序排在后面。</summary>
        internal static List<string> PrioritizeActiveUrl(string activeBaseUrl, IEnumerable<string> allCandidates)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string active = NormalizeBaseUrl(activeBaseUrl);
            if (active != null && seen.Add(active))
                result.Add(active);

            if (allCandidates != null)
            {
                foreach (string item in allCandidates)
                {
                    string norm = NormalizeBaseUrl(item);
                    if (norm != null && seen.Add(norm))
                        result.Add(norm);
                }
            }

            return result;
        }

        /// <summary>解析单个 apk 相对或绝对 URL，仅允许 http/https 且 Host 非空。</summary>
        internal static bool TryResolveApkUrl(string baseUrl, string apkField, out string resolvedUrl)
        {
            resolvedUrl = null;
            string normBase = NormalizeBaseUrl(baseUrl);
            if (normBase == null || string.IsNullOrWhiteSpace(apkField))
                return false;

            try
            {
                Uri baseUri = new Uri(normBase, UriKind.Absolute);
                Uri apkUri;
                if (!Uri.TryCreate(apkField.Trim(), UriKind.Absolute, out apkUri))
                    apkUri = new Uri(baseUri, apkField.Trim());

                if (apkUri == null)
                    return false;

                if (apkUri.Scheme != Uri.UriSchemeHttp && apkUri.Scheme != Uri.UriSchemeHttps)
                    return false;

                if (string.IsNullOrWhiteSpace(apkUri.Host))
                    return false;

                resolvedUrl = apkUri.AbsoluteUri;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 基于命中的 version.json 来源与所有候选 updateBaseUrl，构造去重的 APK 下载候选列表。
        /// 相对路径会依次解析到命中源与各备用源；绝对 URL 自动去重为单条。
        /// </summary>
        internal static List<string> BuildApkCandidateUrls(IReadOnlyList<string> updateBaseUrls, int matchedIndex, string apkField)
        {
            List<string> result = new List<string>();
            if (updateBaseUrls == null || updateBaseUrls.Count == 0 || string.IsNullOrWhiteSpace(apkField))
                return result;

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int start = (matchedIndex >= 0 && matchedIndex < updateBaseUrls.Count) ? matchedIndex : 0;

            for (int offset = 0; offset < updateBaseUrls.Count; offset++)
            {
                string baseUrl = updateBaseUrls[(start + offset) % updateBaseUrls.Count];
                if (TryResolveApkUrl(baseUrl, apkField, out string url) && seen.Add(url))
                    result.Add(url);
            }

            return result;
        }
    }
}

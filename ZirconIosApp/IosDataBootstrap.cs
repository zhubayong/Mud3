using Foundation;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ZirconIosApp
{
    /// <summary>
    /// Downloads the large asset tree into Library/Application Support/Zircon.
    /// Files are resumed with HTTP Range, verified with MD5, and the root is marked
    /// NSURLIsExcludedFromBackupKey so the ~10GB cache never breaks iCloud backups.
    /// </summary>
    internal static class IosDataBootstrap
    {
        private const string SentinelFile = "Data/GameInter2.Zl";
        private const int ManifestTimeoutSeconds = 15;

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        private static string _root;

        internal static string Root
        {
            get
            {
                if (_root == null)
                    _root = ResolveRoot();
                return _root;
            }
        }

        internal static Action<string> StatusChanged;
        internal static Action<long, long, int, int> ProgressChanged;

        internal static string Failure { get; private set; }
        internal static bool Completed { get; private set; }
        internal static bool Skipped { get; private set; }

        internal sealed class IosDownloadConfig
        {
            internal string BaseUrl { get; set; }
            internal string BackupBaseUrl { get; set; }
            internal List<string> BackupBaseUrls { get; set; }
            internal string UpdateBaseUrl { get; set; }
            internal string BackupUpdateBaseUrl { get; set; }
            internal List<string> BackupUpdateBaseUrls { get; set; }
            internal string Manifest { get; set; }
            internal int Parallelism { get; set; }
            internal bool VerifyExisting { get; set; }
        }

        private sealed class IosManifest
        {
            internal string Version { get; set; }
            internal List<IosManifestEntry> Files { get; set; }
        }

        private sealed class IosManifestEntry
        {
            internal string Path { get; set; }
            internal long Size { get; set; }
            internal string Md5 { get; set; }
        }

        private sealed class IosManifestResult
        {
            internal IosManifest Manifest { get; set; }
            internal string ActiveBaseUrl { get; set; }
            internal List<string> CandidateBaseUrls { get; set; }
        }

        private static string ResolveRoot()
        {
            try
            {
                NSUrl[] urls = NSFileManager.DefaultManager.GetUrls(
                    NSSearchPathDirectory.ApplicationSupportDirectory,
                    NSSearchPathDomain.User);
                string support = urls?.FirstOrDefault()?.Path;
                if (!string.IsNullOrEmpty(support))
                    return Path.Combine(support, "Zircon");
            }
            catch (Exception e)
            {
                IosLog.Write("data bootstrap: application support lookup failed: " + e.Message);
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Zircon");
        }

        internal static void ExcludeFromBackup(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return;
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);

                NSUrl url = NSUrl.FromFilename(path);
                url.SetResource(NSUrl.IsExcludedFromBackupKey, new NSNumber(true));
            }
            catch (Exception e)
            {
                IosLog.Write("data bootstrap: backup exclusion failed for " + path + ": " + e.Message);
            }
        }

        internal static IosDownloadConfig LoadConfig()
        {
            IosDownloadConfig config = new IosDownloadConfig
            {
                BaseUrl = IosUpdateUrlHelper.DefaultPrimaryDataBaseUrl,
                BackupBaseUrls = new List<string> { IosUpdateUrlHelper.DefaultBackupDataBaseUrl },
                UpdateBaseUrl = IosUpdateUrlHelper.DefaultPrimaryUpdateBaseUrl,
                BackupUpdateBaseUrls = new List<string> { IosUpdateUrlHelper.DefaultBackupUpdateBaseUrl },
                Manifest = "manifest.json",
                Parallelism = 3,
            };

            foreach (string source in CandidateConfigPaths())
            {
                try
                {
                    if (!File.Exists(source))
                        continue;

                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(source));
                    JsonElement root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                        continue;

                    string primary = IosUpdateUrlHelper.NormalizeBaseUrl(ReadString(root, "baseUrl"));
                    if (primary != null)
                        config.BaseUrl = primary;

                    string primaryUpdate = IosUpdateUrlHelper.NormalizeBaseUrl(ReadString(root, "updateBaseUrl"));
                    if (primaryUpdate != null)
                        config.UpdateBaseUrl = primaryUpdate;

                    string singleBackup = ReadString(root, "backupBaseUrl");
                    List<string> backupList = ReadStringList(root, "backupBaseUrls");
                    config.BackupBaseUrls = IosUpdateUrlHelper.ResolveBackupUrls(
                        singleBackup, backupList,
                        new[] { IosUpdateUrlHelper.DefaultBackupDataBaseUrl });

                    string singleUpdateBackup = ReadString(root, "backupUpdateBaseUrl");
                    List<string> updateBackupList = ReadStringList(root, "backupUpdateBaseUrls");
                    config.BackupUpdateBaseUrls = IosUpdateUrlHelper.ResolveBackupUrls(
                        singleUpdateBackup, updateBackupList,
                        new[] { IosUpdateUrlHelper.DefaultBackupUpdateBaseUrl });

                    string manifest = ReadString(root, "manifest");
                    if (!string.IsNullOrWhiteSpace(manifest))
                        config.Manifest = manifest;

                    int? parallelism = ReadInt(root, "parallelism");
                    if (parallelism.HasValue && parallelism.Value > 0)
                        config.Parallelism = Math.Min(8, parallelism.Value);

                    bool? verify = ReadBool(root, "verifyExisting");
                    if (verify.HasValue)
                        config.VerifyExisting = verify.Value;

                    IosLog.Write("data bootstrap: config from " + source +
                                 " baseUrl=" + config.BaseUrl +
                                 " backupBaseUrls=[" + string.Join(",", config.BackupBaseUrls) + "]");
                    break;
                }
                catch (Exception e)
                {
                    IosLog.Write("data bootstrap: config read failed from " + source + ": " + e.Message);
                }
            }

            config.BaseUrl = IosUpdateUrlHelper.NormalizeBaseUrl(config.BaseUrl)
                ?? IosUpdateUrlHelper.DefaultPrimaryDataBaseUrl;
            config.UpdateBaseUrl = IosUpdateUrlHelper.NormalizeBaseUrl(config.UpdateBaseUrl)
                ?? IosUpdateUrlHelper.DefaultPrimaryUpdateBaseUrl;
            return config;
        }

        private static IEnumerable<string> CandidateConfigPaths()
        {
            yield return Path.Combine(Root, "download.json");

            string bundlePath = BundlePathOrNull();
            if (!string.IsNullOrEmpty(bundlePath))
            {
                yield return Path.Combine(bundlePath, "download.json");
                yield return Path.Combine(bundlePath, "Assets", "download.json");
            }

            yield return Path.Combine(AppContext.BaseDirectory, "download.json");
        }

        private static string BundlePathOrNull()
        {
            try
            {
                return NSBundle.MainBundle.BundlePath;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Blocking entry point; call from a background thread.</summary>
        internal static bool Run()
        {
            return RunAsync().GetAwaiter().GetResult();
        }

        internal static async Task<bool> RunAsync(CancellationToken cancellationToken = default)
        {
            Failure = null;
            Completed = false;
            Skipped = false;

            try
            {
                Directory.CreateDirectory(Root);
                ExcludeFromBackup(Root);

                IosDownloadConfig config = LoadConfig();
                Report("正在检查游戏资源...");

                IosManifestResult result = await FetchManifestAsync(config, cancellationToken).ConfigureAwait(false);
                if (result == null || result.Manifest == null || result.Manifest.Files == null || result.Manifest.Files.Count == 0)
                {
                    Failure = string.IsNullOrEmpty(Failure) ? "资源清单不可用，请检查网络后重试" : Failure;
                    Report(Failure);
                    return false;
                }

                IosManifest manifest = result.Manifest;
                long totalBytes = manifest.Files.Sum(f => Math.Max(0, f.Size));
                IosLog.Write("data bootstrap: manifest v" + manifest.Version + ", " +
                             manifest.Files.Count + " files, " + (totalBytes / 1048576) + "MB");

                string statePath = Path.Combine(Root, ".bootstrap-state.json");
                if (IsUpToDate(statePath, manifest))
                {
                    Skipped = true;
                    Completed = true;
                    Report("游戏资源已就绪");
                    IosLog.Write("data bootstrap: up to date, skipped");
                    return true;
                }

                List<IosManifestEntry> pending = new List<IosManifestEntry>();
                long doneBytes = 0;
                int doneFiles = 0;

                foreach (IosManifestEntry entry in manifest.Files)
                {
                    string target = ResolvePath(entry.Path);
                    bool forceVerify = string.Equals(entry.Path?.Replace('\\', '/'), "Data/System.db", StringComparison.OrdinalIgnoreCase);
                    if (File.Exists(target) &&
                        new FileInfo(target).Length == entry.Size &&
                        ((!config.VerifyExisting && !forceVerify) || MatchesMd5(target, entry.Md5)))
                    {
                        doneBytes += Math.Max(0, entry.Size);
                        doneFiles++;
                        continue;
                    }

                    pending.Add(entry);
                }

                if (pending.Count == 0)
                {
                    WriteState(statePath, manifest);
                    Completed = true;
                    Report("游戏资源已就绪");
                    return true;
                }

                Report("正在下载游戏资源（" + FormatSize(pending.Sum(f => Math.Max(0, f.Size))) + "）...");
                IosLog.Write("data bootstrap: " + doneFiles + "/" + manifest.Files.Count +
                             " local, " + pending.Count + " to download");

                await DownloadAllAsync(
                    result.CandidateBaseUrls,
                    pending,
                    manifest,
                    doneBytes,
                    totalBytes,
                    doneFiles,
                    config.Parallelism,
                    cancellationToken).ConfigureAwait(false);

                WriteState(statePath, manifest);
                ExcludeFromBackup(Root);
                Completed = true;
                Report("游戏资源下载完成");
                return true;
            }
            catch (Exception e)
            {
                Failure = "资源准备失败：" + e.Message;
                IosLog.Write("data bootstrap failed: " + e);
                Report(Failure);
                return false;
            }
        }

        private static async Task<IosManifestResult> FetchManifestAsync(
            IosDownloadConfig config, CancellationToken cancellationToken)
        {
            List<string> candidates = IosUpdateUrlHelper.BuildCandidateBaseUrls(config.BaseUrl, config.BackupBaseUrls);
            if (candidates.Count == 0)
            {
                Failure = "资源地址为空或不是合法 http(s) 地址";
                return null;
            }

            foreach (string baseUrl in candidates)
            {
                try
                {
                    string url = new Uri(new Uri(baseUrl, UriKind.Absolute), config.Manifest).AbsoluteUri;
                    using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(ManifestTimeoutSeconds));

                    string json = await Http.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
                    IosManifest manifest = ParseManifest(json);
                    if (manifest == null || manifest.Files == null || manifest.Files.Count == 0)
                    {
                        IosLog.Write("data bootstrap: empty manifest from " + url);
                        continue;
                    }

                    foreach (IosManifestEntry entry in manifest.Files)
                    {
                        ValidateRelativePath(entry.Path);
                    }

                    IosLog.Write("data bootstrap: manifest from " + baseUrl);
                    return new IosManifestResult
                    {
                        Manifest = manifest,
                        ActiveBaseUrl = baseUrl,
                        CandidateBaseUrls = Prioritize(baseUrl, candidates),
                    };
                }
                catch (Exception e)
                {
                    IosLog.Write("data bootstrap: manifest failed for " + baseUrl + ": " + e.Message);
                }
            }

            Failure = "资源清单不可用（主备地址均失败）";
            return null;
        }

        private static List<string> Prioritize(string active, List<string> candidates)
        {
            List<string> result = new List<string>();
            if (!string.IsNullOrEmpty(active))
                result.Add(active);
            foreach (string candidate in candidates)
            {
                if (!string.Equals(candidate, active, StringComparison.OrdinalIgnoreCase))
                    result.Add(candidate);
            }
            return result;
        }

        private static async Task DownloadAllAsync(
            List<string> baseUrls,
            List<IosManifestEntry> pending,
            IosManifest manifest,
            long doneBytes,
            long totalBytes,
            int doneFiles,
            int parallelism,
            CancellationToken cancellationToken)
        {
            int maxParallel = Math.Max(1, Math.Min(8, parallelism));
            SemaphoreSlim gate = new SemaphoreSlim(maxParallel, maxParallel);
            long sharedDoneBytes = doneBytes;
            int sharedDoneFiles = doneFiles;
            int failures = 0;
            long lastReportTick = 0;
            int totalFiles = manifest.Files.Count;

            // Emit initial progress immediately so resumed downloads show current state right away.
            ReportProgress(sharedDoneBytes, totalBytes, sharedDoneFiles, totalFiles);

            Task[] tasks = pending.Select(async entry =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    bool ok = await DownloadOneAsync(
                        baseUrls,
                        entry,
                        manifest,
                        added =>
                        {
                            long current = Interlocked.Add(ref sharedDoneBytes, added);
                            if (current < 0)
                            {
                                current = 0;
                                Interlocked.Exchange(ref sharedDoneBytes, 0);
                            }

                            long now = Environment.TickCount64;
                            long prev = Volatile.Read(ref lastReportTick);
                            if (now - prev >= 200 && Interlocked.CompareExchange(ref lastReportTick, now, prev) == prev)
                                ReportProgress(current, totalBytes, Volatile.Read(ref sharedDoneFiles), totalFiles);
                        },
                        cancellationToken).ConfigureAwait(false);

                    if (ok)
                    {
                        int files = Interlocked.Increment(ref sharedDoneFiles);
                        ReportProgress(Interlocked.Read(ref sharedDoneBytes), totalBytes, files, totalFiles);
                    }
                    else
                    {
                        Interlocked.Increment(ref failures);
                    }
                }
                finally
                {
                    gate.Release();
                }
            }).ToArray();

            await Task.WhenAll(tasks).ConfigureAwait(false);
            ReportProgress(Interlocked.Read(ref sharedDoneBytes), totalBytes, Volatile.Read(ref sharedDoneFiles), totalFiles);

            if (Volatile.Read(ref failures) > 0)
                throw new IOException("部分资源下载失败，共 " + failures + " 个文件");
        }

        private static async Task<bool> DownloadOneAsync(
            List<string> baseUrls,
            IosManifestEntry entry,
            IosManifest manifest,
            Action<long> onBytes,
            CancellationToken cancellationToken)
        {
            string target = ResolvePath(entry.Path);
            string partPath = target + ".part";
            string directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            foreach (string baseUrl in baseUrls)
            {
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    long attemptBytes = 0;
                    try
                    {
                        await DownloadFromAsync(
                            baseUrl,
                            entry,
                            partPath,
                            delta =>
                            {
                                attemptBytes += delta;
                                onBytes(delta);
                            },
                            cancellationToken).ConfigureAwait(false);

                        if (entry.Size > 0 && new FileInfo(partPath).Length != entry.Size)
                            throw new IOException("下载长度与清单不一致");
                        if (!string.IsNullOrEmpty(entry.Md5) && !MatchesMd5(partPath, entry.Md5))
                            throw new IOException("MD5 校验失败");

                        if (File.Exists(target))
                            File.Delete(target);
                        File.Move(partPath, target);
                        IosLog.Write("data bootstrap: verified " + entry.Path + " from " + baseUrl);
                        return true;
                    }
                    catch (Exception e) when (attempt < 2)
                    {
                        if (attemptBytes > 0)
                            onBytes(-attemptBytes);
                        IosLog.Write("data bootstrap: retry " + entry.Path + " (" + attempt + "/2): " + e.Message);
                    }
                    catch (Exception e)
                    {
                        if (attemptBytes > 0)
                            onBytes(-attemptBytes);
                        IosLog.Write("data bootstrap: failed " + entry.Path + " from " + baseUrl + ": " + e.Message);
                    }
                }
            }

            return false;
        }

        private static async Task DownloadFromAsync(
            string baseUrl,
            IosManifestEntry entry,
            string partPath,
            Action<long> onBytes,
            CancellationToken cancellationToken)
        {
            long existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
            if (entry.Size > 0 && existing > entry.Size)
            {
                File.Delete(partPath);
                existing = 0;
            }

            string relative = entry.Path.Replace('\\', '/').TrimStart('/');
            Uri url = new Uri(new Uri(baseUrl, UriKind.Absolute), relative);
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
            if (existing > 0)
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);

            using HttpResponseMessage response = await Http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            bool append = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
            if (!response.IsSuccessStatusCode)
                throw new IOException("HTTP " + (int)response.StatusCode);

            if (append)
            {
                System.Net.Http.Headers.ContentRangeHeaderValue contentRange = response.Content.Headers.ContentRange;
                if (contentRange == null || !contentRange.From.HasValue || contentRange.From.Value != existing)
                {
                    // A 206 must start exactly where our .part file ends. Discard a
                    // mismatched fragment and let the retry request a clean full copy.
                    if (File.Exists(partPath))
                        File.Delete(partPath);
                    throw new IOException("Content-Range does not match the local resume offset");
                }
            }
            else if (existing > 0)
                existing = 0;

            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using FileStream file = new FileStream(
                partPath,
                append ? FileMode.Append : FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                128 * 1024,
                useAsync: true);

            byte[] buffer = new byte[128 * 1024];
            while (true)
            {
                int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                    break;

                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                onBytes(read);
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        private static string ResolvePath(string relativePath)
        {
            ValidateRelativePath(relativePath);
            string rootFull = Path.GetFullPath(Root);
            string targetFull = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('\\', Path.DirectorySeparatorChar)));
            string prefix = rootFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootFull
                : rootFull + Path.DirectorySeparatorChar;

            if (!targetFull.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("资源路径越界：" + relativePath);

            return targetFull;
        }

        private static void ValidateRelativePath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                throw new InvalidDataException("资源路径为空");
            if (Path.IsPathRooted(relativePath))
                throw new InvalidDataException("资源路径必须是相对路径：" + relativePath);

            string normalized = relativePath.Replace('\\', '/');
            if (normalized.Split('/').Any(part => part == ".."))
                throw new InvalidDataException("资源路径包含上级目录：" + relativePath);
        }

        internal static bool MatchesMd5(string path, string expected)
        {
            if (string.IsNullOrWhiteSpace(expected))
                return true;

            try
            {
                using MD5 md5 = MD5.Create();
                using FileStream stream = File.OpenRead(path);
                byte[] hash = md5.ComputeHash(stream);
                string actual = Convert.ToHexString(hash).ToLowerInvariant();
                return string.Equals(actual, expected.Trim().ToLowerInvariant(), StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsUpToDate(string statePath, IosManifest manifest)
        {
            try
            {
                if (!File.Exists(Path.Combine(Root, SentinelFile)) || !File.Exists(statePath))
                    return false;

                using JsonDocument state = JsonDocument.Parse(File.ReadAllText(statePath));
                string version = ReadString(state.RootElement, "version");
                int? fileCount = ReadInt(state.RootElement, "fileCount");
                return string.Equals(version, manifest.Version, StringComparison.Ordinal) &&
                       fileCount.HasValue && fileCount.Value == manifest.Files.Count;
            }
            catch
            {
                return false;
            }
        }

        private static void WriteState(string statePath, IosManifest manifest)
        {
            string json = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["version"] = manifest.Version ?? string.Empty,
                ["fileCount"] = manifest.Files.Count,
                ["completedAt"] = DateTime.UtcNow.ToString("O"),
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(statePath, json);
        }

        private static IosManifest ParseManifest(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            IosManifest manifest = new IosManifest
            {
                Version = ReadString(root, "version"),
                Files = new List<IosManifestEntry>(),
            };

            if (!TryGetProperty(root, "files", out JsonElement files) || files.ValueKind != JsonValueKind.Array)
                return manifest;

            foreach (JsonElement item in files.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                manifest.Files.Add(new IosManifestEntry
                {
                    Path = ReadString(item, "path"),
                    Size = ReadLong(item, "size") ?? 0,
                    Md5 = ReadString(item, "md5"),
                });
            }

            return manifest;
        }

        private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
        {
            value = default;
            if (obj.ValueKind != JsonValueKind.Object)
                return false;

            if (obj.TryGetProperty(name, out value))
                return true;

            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            return false;
        }

        private static string ReadString(JsonElement obj, string name)
        {
            return TryGetProperty(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }

        private static int? ReadInt(JsonElement obj, string name)
        {
            if (TryGetProperty(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int result))
                return result;
            return null;
        }

        private static long? ReadLong(JsonElement obj, string name)
        {
            if (TryGetProperty(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt64(out long result))
                return result;
            return null;
        }

        private static bool? ReadBool(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return null;
            if (value.ValueKind == JsonValueKind.True)
                return true;
            if (value.ValueKind == JsonValueKind.False)
                return false;
            return null;
        }

        private static List<string> ReadStringList(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return null;
            if (value.ValueKind == JsonValueKind.String)
                return new List<string> { value.GetString() };
            if (value.ValueKind != JsonValueKind.Array)
                return null;

            List<string> result = new List<string>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                    result.Add(item.GetString());
            }
            return result;
        }

        internal static string FormatSize(long bytes)
        {
            if (bytes < 1024)
                return bytes + "B";
            if (bytes < 1024L * 1024L)
                return (bytes / 1024D).ToString("F1") + "KB";
            if (bytes < 1024L * 1024L * 1024L)
                return (bytes / 1048576D).ToString("F1") + "MB";
            return (bytes / 1073741824D).ToString("F2") + "GB";
        }

        private static void ReportProgress(long done, long total, int doneFiles, int totalFiles)
        {
            try
            {
                long clamped = total > 0 ? Math.Max(0, Math.Min(done, total)) : Math.Max(0, done);
                ProgressChanged?.Invoke(clamped, total, doneFiles, totalFiles);
            }
            catch
            {
                // UI progress callbacks are best effort.
            }
        }

        private static void Report(string status)
        {
            IosLog.Write("data bootstrap: " + status);
            try
            {
                StatusChanged?.Invoke(status);
            }
            catch
            {
                // UI status callbacks are best effort.
            }
        }
    }
}

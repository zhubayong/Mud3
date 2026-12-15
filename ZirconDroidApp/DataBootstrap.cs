using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ZirconDroidApp
{
    /// <summary>
    /// 首次启动时把客户端素材（Data / Map / Sound，约 10GB）从资源服务器拉到应用私有目录。
    ///
    /// 为什么不把素材打进 APK：完整素材 10.7GB，Play/侧载都不现实，也不该为每次二进制更新重发一遍。
    /// 为什么按文件而不是一个大 zip：素材本身已是压缩格式（.Zl），再压一遍收益很小；
    /// 按文件可以断点续传、单文件重试、MD5 校验，下载中断后重进游戏只补缺的部分。
    ///
    /// 服务端只需要一个静态目录 + manifest.json：
    ///   { "version": "20261202-1", "files": [ { "path": "Data/GameInter2.Zl", "size": 16000000, "md5": "..." } ] }
    /// 文件按 path 原样放置（Data/... 、Map/... 、Sound/...），与桌面客户端目录结构一致。
    /// </summary>
    internal static class DataBootstrap
    {
        /// <summary>内置主资源服务器地址（HTTPS 镜像）；可用 files/download.json 覆盖而无需重新打包。</summary>
        internal const string DefaultBaseUrl = UpdateUrlHelper.DefaultPrimaryDataBaseUrl;

        /// <summary>内置备用资源服务器地址（主地址不可用时自动切换；即原更新地址）。</summary>
        internal const string DefaultBackupBaseUrl = UpdateUrlHelper.DefaultBackupDataBaseUrl;

        /// <summary>内置 APK 自更新主基地址；与素材 baseUrl 分离，指向 patch 根目录。</summary>
        internal const string DefaultUpdateBaseUrl = UpdateUrlHelper.DefaultPrimaryUpdateBaseUrl;

        /// <summary>内置 APK 自更新备用基地址（主地址不可用时自动切换）。</summary>
        internal const string DefaultBackupUpdateBaseUrl = UpdateUrlHelper.DefaultBackupUpdateBaseUrl;

        /// <summary>用于判断“素材是否已就绪”的哨兵文件。</summary>
        private const string SentinelFile = "Data/GameInter2.Zl";

        private const int MaxAttempts = 3;

        /// <summary>单个更新地址拉取清单的超时（秒）：主备各 15 秒，最坏总耗时不超过 30 秒。</summary>
        private const int ManifestTimeoutSeconds = 15;

        internal static string FilesDir;
        internal static string Root => FilesDir ?? ".";

        /// <summary>阶段文字（检查清单 / 下载中 / 校验中 / 完成）。</summary>
        internal static Action<string> StatusChanged;
        /// <summary>doneBytes, totalBytes, doneFiles, totalFiles。</summary>
        internal static Action<long, long, int, int> ProgressChanged;

        internal static string Failure { get; private set; }
        internal static bool Completed { get; private set; }
        internal static bool Skipped { get; private set; }

        internal static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            SocketsHttpHandler handler = new SocketsHttpHandler
            {
                // 素材是二进制原文件，禁止传输层解压，否则长度/MD5 全部对不上
                AutomaticDecompression = DecompressionMethods.None,
                UseProxy = false,
                AllowAutoRedirect = true,

                // 单个素材文件可能要下几十分钟，整体 Timeout 只能设无限；
                // 但“连接”必须限时，否则服务器挂掉时界面会永远停在「正在检查游戏资源…」。
                ConnectTimeout = TimeSpan.FromSeconds(15),
            };

            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        /// <summary>日志/提示里显示服务器主机，方便用户排查。</summary>
        internal static string HostOf(string baseUrl)
        {
            try { return new Uri(baseUrl).Authority; }
            catch { return baseUrl; }
        }

        // ------------------------------------------------------------------ 配置

        internal sealed class DownloadConfig
        {
            public string baseUrl { get; set; }
            public string backupBaseUrl { get; set; }
            public List<string> backupBaseUrls { get; set; }
            public string updateBaseUrl { get; set; }
            public string backupUpdateBaseUrl { get; set; }
            public List<string> backupUpdateBaseUrls { get; set; }
            public string manifest { get; set; }
            public int parallelism { get; set; }
            public bool verifyExisting { get; set; }
        }

        private sealed class ManifestEntry
        {
            public string path { get; set; }
            public long size { get; set; }
            public string md5 { get; set; }
        }

        private sealed class Manifest
        {
            public string version { get; set; }
            public long totalBytes { get; set; }
            public List<ManifestEntry> files { get; set; }
        }

        private sealed class LocalState
        {
            public string version { get; set; }
            public int fileCount { get; set; }
            public string completedAt { get; set; }
        }

        internal static DownloadConfig LoadConfig()
        {
            DownloadConfig config = new DownloadConfig
            {
                baseUrl = DefaultBaseUrl,
                backupBaseUrls = new List<string> { DefaultBackupBaseUrl },
                updateBaseUrl = DefaultUpdateBaseUrl,
                backupUpdateBaseUrls = new List<string> { DefaultBackupUpdateBaseUrl },
                manifest = "manifest.json",
                parallelism = 3
            };

            // 1) 私有目录里的 download.json 优先（测试/换服时 adb push 即可，不必重新打包 APK）
            // 2) 其次是 APK 自带的 Assets/download.json
            foreach (string source in new[] { Path.Combine(Root, "download.json"), null })
            {
                try
                {
                    string json;
                    if (source != null)
                    {
                        if (!File.Exists(source)) continue;
                        json = File.ReadAllText(source);
                    }
                    else
                    {
                        using Stream stream = Android.App.Application.Context.Assets.Open("download.json");
                        using StreamReader reader = new StreamReader(stream);
                        json = reader.ReadToEnd();
                    }

                    DownloadConfig loaded = JsonConvert.DeserializeObject<DownloadConfig>(json);
                    if (loaded == null) continue;

                    // 主地址：规范化失败（空 / 非 http(s)）时保留内置主地址
                    string primary = UpdateUrlHelper.NormalizeBaseUrl(loaded.baseUrl);
                    if (primary != null) config.baseUrl = primary;

                    // 旧版 download.json 没有 updateBaseUrl 时保留内置默认值，绝不回退到 baseUrl
                    string primaryUpdate = UpdateUrlHelper.NormalizeBaseUrl(loaded.updateBaseUrl);
                    if (primaryUpdate != null) config.updateBaseUrl = primaryUpdate;

                    // 备用地址：字段缺失时沿用内置备用地址；显式空数组/空串表示调用方主动禁用
                    config.backupBaseUrls = UpdateUrlHelper.ResolveBackupUrls(
                        loaded.backupBaseUrl, loaded.backupBaseUrls, new[] { DefaultBackupBaseUrl });
                    config.backupUpdateBaseUrls = UpdateUrlHelper.ResolveBackupUrls(
                        loaded.backupUpdateBaseUrl, loaded.backupUpdateBaseUrls, new[] { DefaultBackupUpdateBaseUrl });

                    if (!string.IsNullOrWhiteSpace(loaded.manifest))
                        config.manifest = loaded.manifest;

                    if (loaded.parallelism > 0)
                        config.parallelism = Math.Min(8, loaded.parallelism);

                    config.verifyExisting = loaded.verifyExisting;

                    AndroidHost.Log($"data bootstrap: config from {(source ?? "assets")} baseUrl={config.baseUrl} " +
                                    $"backupBaseUrls=[{string.Join(",", config.backupBaseUrls)}] " +
                                    $"updateBaseUrl={config.updateBaseUrl} " +
                                    $"backupUpdateBaseUrls=[{string.Join(",", config.backupUpdateBaseUrls)}]");
                    break;
                }
                catch (Exception e)
                {
                    AndroidHost.Log("data bootstrap: config read failed from " + (source ?? "assets") + ": " + e.Message);
                }
            }

            // 兜底规范化：主地址为空或非法时回退内置默认地址（初值本来也是默认地址）
            config.baseUrl = UpdateUrlHelper.NormalizeBaseUrl(config.baseUrl) ?? DefaultBaseUrl;
            config.updateBaseUrl = UpdateUrlHelper.NormalizeBaseUrl(config.updateBaseUrl) ?? DefaultUpdateBaseUrl;

            return config;
        }

        // ------------------------------------------------------------------ 入口

        /// <summary>阻塞执行；在后台线程调用。返回 true 表示素材可用。</summary>
        internal static bool Run()
        {
            Failure = null;
            Completed = false;
            Skipped = false;

            try
            {
                DownloadConfig config = LoadConfig();

                Report("正在检查游戏资源...");

                string activeBaseUrl;
                Manifest manifest = FetchManifest(config, out activeBaseUrl);
                if (manifest == null || manifest.files == null || manifest.files.Count == 0)
                {
                    // 保留 FetchManifest 里更具体的原因（含服务器主机名），否则只说"清单不可用"不好排查
                    Failure = string.IsNullOrEmpty(Failure) ? "资源清单不可用，请检查网络后重试" : Failure;
                    Report(Failure);
                    return false;
                }

                long totalBytes = manifest.files.Sum(f => Math.Max(0, f.size));

                AndroidHost.Log($"data bootstrap: manifest v{manifest.version}, {manifest.files.Count} files, {totalBytes / 1048576}MB, base={config.baseUrl}");

                // 版本一致且哨兵文件在：直接进游戏
                LocalState state = ReadState();
                if (state != null && state.version == manifest.version && state.fileCount == manifest.files.Count &&
                    File.Exists(Path.Combine(Root, SentinelFile)))
                {
                    Skipped = true;
                    Completed = true;
                    Report("游戏资源已就绪");
                    AndroidHost.Log("data bootstrap: up to date, skipped");
                    return true;
                }

                // 计划下载：本地大小一致就认为已就绪（verifyExisting 时额外核对 MD5）
                List<ManifestEntry> pending = new List<ManifestEntry>();
                long doneBytes = 0;
                int doneFiles = 0;

                foreach (ManifestEntry entry in manifest.files)
                {
                    string target = Resolve(entry.path);

                    if (File.Exists(target) && new FileInfo(target).Length == entry.size &&
                        (!config.verifyExisting || MatchesMd5(target, entry.md5)))
                    {
                        doneBytes += Math.Max(0, entry.size);
                        doneFiles++;
                        continue;
                    }

                    pending.Add(entry);
                }

                long pendingBytes = pending.Sum(f => Math.Max(0, f.size));

                AndroidHost.Log($"data bootstrap: {doneFiles}/{manifest.files.Count} local, {pending.Count} to download, {pendingBytes / 1048576}MB");

                if (pending.Count == 0)
                {
                    WriteState(manifest);
                    Completed = true;
                    Report("游戏资源已就绪");
                    return true;
                }

                // 磁盘空间预检：素材 + 10% 余量
                long free = GetFreeSpace();
                if (free > 0 && free < pendingBytes + pendingBytes / 10)
                {
                    Failure = $"存储空间不足：还需要 {SizeText(pendingBytes)}，可用 {SizeText(free)}";
                    Report(Failure);
                    return false;
                }

                Report($"正在下载游戏资源（{SizeText(pendingBytes)}）");

                bool ok = DownloadAll(config, activeBaseUrl, manifest, pending, doneFiles, manifest.files.Count, doneBytes, totalBytes);

                if (!ok)
                {
                    Failure = string.IsNullOrEmpty(Failure) ? "资源下载未完成，请检查网络后重试" : Failure;
                    Report(Failure);
                    return false;
                }

                WriteState(manifest);
                Completed = true;
                Report("游戏资源下载完成");
                return true;
            }
            catch (Exception e)
            {
                Failure = "资源准备失败：" + e.Message;
                AndroidHost.Log("data bootstrap failed: " + e);
                Report(Failure);
                return false;
            }
        }

        // ------------------------------------------------------------------ 清单

        /// <summary>
        /// 按「主地址 → 备用地址列表」顺序拉取资源清单，任一地址失败自动切下一个候选；
        /// 成功时清空 Failure 并通过 activeBaseUrl 返回实际命中的地址，供后续下载优先使用。
        /// </summary>
        private static Manifest FetchManifest(DownloadConfig config, out string activeBaseUrl)
        {
            activeBaseUrl = null;

            List<string> candidates = UpdateUrlHelper.BuildCandidateUrls(config.baseUrl, config.backupBaseUrls);
            if (candidates.Count == 0)
            {
                Failure = "资源地址为空或不是合法 http(s) 地址，请检查 download.json 的 baseUrl / backupBaseUrls";
                return null;
            }

            List<string> tried = new List<string>();
            string lastError = null;

            for (int i = 0; i < candidates.Count; i++)
            {
                string baseUrl = candidates[i];

                if (i > 0)
                {
                    Report("主资源地址不可用，正在切换备用地址...");
                    AndroidHost.Log("data bootstrap: manifest fallback -> " + baseUrl);
                }

                tried.Add(HostOf(baseUrl));

                Manifest manifest = FetchManifestFrom(config, baseUrl);
                if (manifest != null)
                {
                    Failure = null;
                    activeBaseUrl = baseUrl;
                    AndroidHost.Log("data bootstrap: manifest source " + baseUrl);
                    return manifest;
                }

                lastError = Failure;
            }

            Failure = $"所有资源地址均不可用（{string.Join(" / ", tried)}）：{lastError}";
            return null;
        }

        /// <summary>从单个候选地址拉取并解析清单；失败返回 null 并写入 Failure，由上层决定是否切备。</summary>
        private static Manifest FetchManifestFrom(DownloadConfig config, string baseUrl)
        {
            string url = baseUrl + config.manifest + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string host = HostOf(baseUrl);

            try
            {
                // 清单本身很小：单地址 15 秒拿不到就换下一个候选地址（主备合计最坏 30 秒）
                using CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(ManifestTimeoutSeconds));

                using HttpResponseMessage response = Http.GetAsync(url, cts.Token).GetAwaiter().GetResult();
                response.EnsureSuccessStatusCode();

                string json = response.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult();
                Manifest manifest = JsonConvert.DeserializeObject<Manifest>(json);

                if (manifest?.files != null)
                {
                    // 去掉空条目，避免后续空引用
                    manifest.files = manifest.files
                        .Where(f => f != null && !string.IsNullOrWhiteSpace(f.path) && f.size > 0)
                        .ToList();
                }

                if (manifest == null || manifest.files == null || manifest.files.Count == 0)
                {
                    AndroidHost.Log($"data bootstrap: manifest empty or invalid ({host}): {url}");
                    Failure = $"资源清单为空或格式非法（{host}）";
                    return null;
                }

                return manifest;
            }
            catch (OperationCanceledException)
            {
                AndroidHost.Log($"data bootstrap: manifest fetch timeout ({ManifestTimeoutSeconds}s): {url}");
                Failure = $"连接资源服务器超时（{host}），请检查网络后重试";
                return null;
            }
            catch (Exception e)
            {
                AndroidHost.Log($"data bootstrap: manifest fetch failed ({host}): {e.Message}");
                Failure = $"无法获取资源清单（{host}）：{e.Message}";
                return null;
            }
        }

        // ------------------------------------------------------------------ 下载

        private static bool DownloadAll(DownloadConfig config, string activeBaseUrl, Manifest manifest, List<ManifestEntry> pending,
                                        int doneFiles, int totalFiles, long doneBytes, long totalBytes)
        {
            int parallelism = Math.Max(1, Math.Min(8, config.parallelism));

            // 健康节点索引：清单命中的地址排第一，其余候选地址兜底；切备成功后共享给后续并发任务
            List<string> candidateBases = UpdateUrlHelper.PrioritizeActiveUrl(
                activeBaseUrl, UpdateUrlHelper.BuildCandidateUrls(config.baseUrl, config.backupBaseUrls));
            if (candidateBases.Count == 0) candidateBases.Add(config.baseUrl);

            int preferredHostIndex = 0;

            int finished = 0;
            int failed = 0;
            string lastError = null;

            // 每个文件已下载的绝对字节数（含断点续传前已有的部分），用于准确显示总进度
            ConcurrentDictionary<string, long> progressByFile = new ConcurrentDictionary<string, long>();

            long CurrentDone()
            {
                long done = doneBytes;
                foreach (long value in progressByFile.Values)
                    done += value;
                return done;
            }

            using SemaphoreSlim gate = new SemaphoreSlim(parallelism);
            List<Task> tasks = new List<Task>();

            foreach (ManifestEntry entry in pending)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        // 从当前健康节点开始轮转候选地址：单节点重试耗尽后切下一个，成功即记忆健康节点
                        int startHost = Volatile.Read(ref preferredHostIndex);
                        if (startHost < 0 || startHost >= candidateBases.Count) startHost = 0;

                        for (int offset = 0; offset < candidateBases.Count; offset++)
                        {
                            int hostIdx = (startHost + offset) % candidateBases.Count;
                            string baseUrl = candidateBases[hostIdx];
                            bool done = false;

                            if (offset > 0)
                                AndroidHost.Log($"data bootstrap: {entry.path} switching to host {baseUrl}");

                            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
                            {
                                try
                                {
                                    await DownloadOneAsync(baseUrl, entry, written =>
                                    {
                                        progressByFile[entry.path] = written;
                                        ReportProgress(CurrentDone(), totalBytes, doneFiles + Volatile.Read(ref finished), totalFiles);
                                    }).ConfigureAwait(false);

                                    done = true;
                                    break;
                                }
                                catch (Exception e)
                                {
                                    lastError = entry.path + ": " + e.Message;
                                    AndroidHost.Log($"data bootstrap: {entry.path} attempt {attempt} failed on {baseUrl}: {e.Message}");

                                    // 重试前重新读取 .part 长度，进度按实际值重算
                                    progressByFile[entry.path] = PartLength(entry);

                                    if (attempt < MaxAttempts)
                                        await Task.Delay(1000 * attempt).ConfigureAwait(false);
                                }
                            }

                            if (done)
                            {
                                Volatile.Write(ref preferredHostIndex, hostIdx);
                                Interlocked.Increment(ref finished);
                                ReportProgress(CurrentDone(), totalBytes, doneFiles + Volatile.Read(ref finished), totalFiles);
                                return;
                            }
                        }

                        // 所有候选地址都重试耗尽
                        Interlocked.Increment(ref failed);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));
            }

            try
            {
                Task.WaitAll(tasks.ToArray());
            }
            catch (Exception e)
            {
                AndroidHost.Log("data bootstrap: wait failed: " + e.Message);
            }

            AndroidHost.Log($"data bootstrap: download finished, {finished}/{pending.Count} ok, {failed} failed");

            if (failed > 0)
            {
                Failure = $"有 {failed} 个文件下载失败（{lastError}）";
                return false;
            }

            return true;
        }

        private static long PartLength(ManifestEntry entry)
        {
            try
            {
                string part = Resolve(entry.path) + ".part";
                return File.Exists(part) ? new FileInfo(part).Length : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static async Task DownloadOneAsync(string baseUrl, ManifestEntry entry, Action<long> onProgress)
        {
            string target = Resolve(entry.path);
            string part = target + ".part";

            string directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            long already = File.Exists(part) ? new FileInfo(part).Length : 0;

            // 残缺文件比目标还大：不可信，重来
            if (already > entry.size)
            {
                File.Delete(part);
                already = 0;
            }

            onProgress(already);

            if (already < entry.size)
            {
                string url = baseUrl + EncodePath(entry.path);

                using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
                if (already > 0)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(already, null);

                // 停滞看门狗：单文件整体不设上限（大文件要下很久），
                // 但只要连续 45 秒没有新数据就判定断流，交给上层重试/续传。
                const int StallSeconds = 45;
                using CancellationTokenSource stall = new CancellationTokenSource(TimeSpan.FromSeconds(StallSeconds));

                using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                bool append = already > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                if (!append)
                {
                    already = 0;
                    onProgress(0);
                }

                using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (FileStream destination = new FileStream(part, append ? FileMode.Append : FileMode.Create,
                                                               FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                {
                    byte[] buffer = new byte[64 * 1024];
                    long written = already;

                    while (true)
                    {
                        int read;
                        try
                        {
                            read = await source.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw new IOException($"下载停滞超过 {StallSeconds} 秒（网络中断或服务器无响应）");
                        }

                        if (read <= 0)
                            break;

                        await destination.WriteAsync(buffer, 0, read).ConfigureAwait(false);

                        written += read;
                        if (written > entry.size)
                            throw new IOException("下载内容超过清单记录的大小");

                        onProgress(written);

                        // 收到数据就重置看门狗
                        stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                    }
                }
            }

            long length = new FileInfo(part).Length;
            if (length != entry.size)
                throw new IOException($"文件大小不符：{length} != {entry.size}");

            if (!string.IsNullOrWhiteSpace(entry.md5) && !MatchesMd5(part, entry.md5))
            {
                File.Delete(part);
                throw new IOException("MD5 校验失败");
            }

            File.Move(part, target, true);
        }

        // ------------------------------------------------------------------ 工具

        private static string Resolve(string relativePath)
        {
            string normalized = relativePath.Replace('\\', '/').TrimStart('/');
            return Path.Combine(Root, normalized.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string EncodePath(string relativePath)
        {
            string[] segments = relativePath.Replace('\\', '/').Split('/');
            return string.Join("/", segments.Select(Uri.EscapeDataString));
        }

        internal static bool MatchesMd5(string path, string expected)
        {
            try
            {
                using MD5 md5 = MD5.Create();
                using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
                string actual = BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                return string.Equals(actual, expected.Replace("-", "").ToLowerInvariant(), StringComparison.Ordinal);
            }
            catch (Exception e)
            {
                AndroidHost.Log("data bootstrap: md5 failed for " + path + ": " + e.Message);
                return false;
            }
        }

        private static LocalState ReadState()
        {
            try
            {
                string path = Path.Combine(Root, ".data-state.json");
                if (!File.Exists(path)) return null;
                return JsonConvert.DeserializeObject<LocalState>(File.ReadAllText(path));
            }
            catch
            {
                return null;
            }
        }

        private static void WriteState(Manifest manifest)
        {
            try
            {
                LocalState state = new LocalState
                {
                    version = manifest.version,
                    fileCount = manifest.files.Count,
                    completedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                };

                File.WriteAllText(Path.Combine(Root, ".data-state.json"), JsonConvert.SerializeObject(state));
            }
            catch (Exception e)
            {
                AndroidHost.Log("data bootstrap: write state failed: " + e.Message);
            }
        }

        private static long GetFreeSpace()
        {
            try
            {
                Android.OS.StatFs stat = new Android.OS.StatFs(Root);
                return stat.AvailableBytes;
            }
            catch
            {
                return 0;
            }
        }

        internal static string SizeText(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024d / 1024 / 1024).ToString("0.0") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024d / 1024).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024d).ToString("0") + " KB";
            return bytes + " B";
        }

        private static void Report(string status)
        {
            try { StatusChanged?.Invoke(status); } catch { }
        }

        private static DateTime _lastProgress;

        private static void ReportProgress(long done, long total, int doneFiles, int totalFiles)
        {
            if (total <= 0) return;

            DateTime now = DateTime.UtcNow;
            bool finished = done >= total;

            if (!finished && (now - _lastProgress).TotalMilliseconds < 200)
                return;

            _lastProgress = now;

            try { ProgressChanged?.Invoke(done, total, doneFiles, totalFiles); } catch { }
        }
    }
}

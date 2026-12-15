using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OperationCanceledException = System.OperationCanceledException;

namespace ZirconDroidApp
{
    internal enum UpdateCheckStatus
    {
        NoUpdate = 0,
        Available = 1,
        FailedSkipped = 2
    }

    internal enum InstallTriggerResult
    {
        Committed = 0,
        PermissionRequired = 1,
        Failed = 2
    }

    /// <summary>
    /// 服务端 version.json 的强类型映射。字段名与服务端 JSON 保持一致。
    /// </summary>
    internal sealed class UpdateInfo
    {
        public long versionCode { get; set; }
        public string versionName { get; set; }
        public string apk { get; set; }
        public long size { get; set; }
        public string md5 { get; set; }
        public long minVersionCode { get; set; }
        public bool force { get; set; }
        public string notes { get; set; }
        public string publishedAt { get; set; }

        /// <summary>由 Updater 解析并校验后的完整 http(s) 下载地址（非 JSON 字段）。</summary>
        [JsonIgnore]
        public string ResolvedApkUrl { get; set; }

        /// <summary>按「命中源优先 + 备用源兜底」构造的 APK 候选下载地址（非 JSON 字段）。</summary>
        [JsonIgnore]
        public List<string> ResolvedApkUrls { get; set; }

        /// <summary>是否强制更新（force == true || localVersionCode &lt; minVersionCode）。</summary>
        [JsonIgnore]
        public bool IsMandatory { get; set; }
    }

    internal sealed class UpdateCheckResult
    {
        public UpdateCheckStatus Status { get; init; } = UpdateCheckStatus.FailedSkipped;
        public UpdateInfo Info { get; init; }
        public string Error { get; init; }
    }

    /// <summary>
    /// 启动期整包自更新：检查 version.json → 断点续传下载 → size/MD5 校验 → PackageInstaller 安装。
    ///
    /// 设计约束（对应大纲第 4 节）：
    ///   * 检查阶段任何异常/超时都只返回 FailedSkipped，调用方直接进入素材检查，不阻断启动；
    ///   * 下载用 .part + .meta，服务端换版本后不会把旧包的半截数据续到新包上；
    ///   * 45 秒停滞看门狗 + 最多 3 次重试；校验失败删包重下；
    ///   * 安装只提交一次系统确认，未知来源权限由 MainActivity 引导并在 OnResume 续接。
    /// </summary>
    internal static class Updater
    {
        internal const string VersionFileName = "version.json";
        internal const string ApkFileName = "update.apk";
        internal const string MetaFileName = "update.apk.meta";

        // 单地址检查超时：主备各 15 秒，双地址最坏 30 秒（与原单地址 30 秒上限保持一致）
        private const int CheckTimeoutSeconds = 15;
        private const int DownloadAttempts = 3;
        private const int StallSeconds = 45;
        private const int BufferSize = 64 * 1024;

        /// <summary>安装结果回调：(status, statusMessage, apkPath)。在任意线程触发，调用方需切回 UI 线程。</summary>
        internal static event Action<int, string, string> InstallResultReceived;

        /// <summary>
        /// 检查远程 version.json：按「主地址 → 备用地址」顺序尝试，任一地址校验通过即返回；
        /// 全部失败、超时或字段非法都只返回 FailedSkipped（绝不阻塞启动）。
        /// </summary>
        internal static async Task<UpdateCheckResult> CheckAsync(long localVersionCode, CancellationToken ct = default)
        {
            List<string> candidates;
            try
            {
                DataBootstrap.DownloadConfig config = DataBootstrap.LoadConfig();
                candidates = ResolveUpdateBaseUrls(config);
            }
            catch (Exception e)
            {
                AndroidHost.Log("updater: load config failed: " + e.Message);
                return Skipped("读取更新配置失败：" + e.Message);
            }

            if (candidates.Count == 0)
                return Skipped("更新配置缺失（updateBaseUrl 为空或非法）");

            string lastError = null;

            for (int i = 0; i < candidates.Count; i++)
            {
                if (ct.IsCancellationRequested)
                    return Skipped("已取消检查更新");

                string updateBaseUrl = candidates[i];

                try
                {
                    UpdateInfo info = await FetchVersionInfoAsync(updateBaseUrl, ct).ConfigureAwait(false);

                    if (!TryValidate(info, updateBaseUrl, localVersionCode, out string error))
                    {
                        AndroidHost.Log($"updater: invalid version.json from {updateBaseUrl}: {error}");
                        lastError = error;
                    }
                    else
                    {
                        // 命中源优先 + 其余候选源兜底；apk 本身是绝对 URL 时自动去重为单条
                        info.ResolvedApkUrls = UpdateUrlHelper.BuildApkCandidateUrls(candidates, i, info.apk);
                        if (info.ResolvedApkUrls.Count > 0) info.ResolvedApkUrl = info.ResolvedApkUrls[0];

                        AndroidHost.Log($"updater: remote={info.versionCode} ({info.versionName}) local={localVersionCode} " +
                                        $"mandatory={info.IsMandatory} host={updateBaseUrl}");

                        if (info.versionCode <= localVersionCode)
                            return new UpdateCheckResult { Status = UpdateCheckStatus.NoUpdate, Info = info };

                        return new UpdateCheckResult { Status = UpdateCheckStatus.Available, Info = info };
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested)
                        return Skipped("已取消检查更新");

                    lastError = $"连接更新服务器超时（{CheckTimeoutSeconds} 秒）：{updateBaseUrl}";
                    AndroidHost.Log($"updater: version.json check timeout ({CheckTimeoutSeconds}s): {updateBaseUrl}");
                }
                catch (Exception e)
                {
                    lastError = "检查更新失败：" + e.Message;
                    AndroidHost.Log($"updater: version.json check failed ({updateBaseUrl}): {e.Message}");
                }

                if (i + 1 < candidates.Count)
                    AndroidHost.Log("updater: version.json fallback -> " + candidates[i + 1]);
            }

            return Skipped("所有更新地址均不可用：" + (lastError ?? "未知错误"));
        }

        /// <summary>从单个候选地址拉取并反序列化 version.json（单地址 CheckTimeoutSeconds 超时）。</summary>
        private static async Task<UpdateInfo> FetchVersionInfoAsync(string updateBaseUrl, CancellationToken ct)
        {
            string url = updateBaseUrl + VersionFileName + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string json;

            // 清单很小：单地址 15 秒拿不到就换下一个候选地址（主备合计最坏 30 秒）
            using (CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(CheckTimeoutSeconds)))
            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token))
            using (HttpResponseMessage response = await DataBootstrap.Http.GetAsync(url, linked.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                json = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            }

            return JsonConvert.DeserializeObject<UpdateInfo>(json);
        }

        private static bool TryValidate(UpdateInfo info, string baseUrl, long localVersionCode, out string error)
        {
            error = null;

            if (info == null)
            {
                error = "version.json 解析为空";
                return false;
            }

            if (info.versionCode <= 0)
            {
                error = "versionCode 非法";
                return false;
            }

            if (info.size <= 0)
            {
                error = "size 非法";
                return false;
            }

            if (!IsMd5(info.md5))
            {
                error = "md5 不是 32 位十六进制";
                return false;
            }

            if (string.IsNullOrWhiteSpace(info.apk))
            {
                error = "apk 字段为空";
                return false;
            }

            string resolvedUrl;
            if (!TryResolveApkUrl(baseUrl, info.apk, out resolvedUrl))
            {
                error = "apk 下载地址不是 http/https";
                return false;
            }

            // 服务端没写版本名时用 versionCode 兜底，UI 只负责截断
            if (string.IsNullOrWhiteSpace(info.versionName))
                info.versionName = "v" + info.versionCode;

            info.ResolvedApkUrl = resolvedUrl;
            info.IsMandatory = info.force || localVersionCode < info.minVersionCode;
            return true;
        }

        /// <summary>解析并规范化全部候选 APK 自更新基地址（主地址在前，备用地址依次兜底）。</summary>
        internal static List<string> ResolveUpdateBaseUrls(DataBootstrap.DownloadConfig config)
        {
            if (config == null) return new List<string>();

            return UpdateUrlHelper.BuildCandidateUrls(config.updateBaseUrl, config.backupUpdateBaseUrls);
        }

        /// <summary>
        /// 从 DownloadConfig 解析并规范化 APK 自更新主基地址；
        /// 仅接受绝对 http / https URL（非空 Host），返回以 "/" 结尾的规范地址；不合法返回 null。
        /// </summary>
        internal static string ResolveUpdateBaseUrl(DataBootstrap.DownloadConfig config)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.updateBaseUrl))
                return null;

            try
            {
                string value = config.updateBaseUrl.Trim();
                Uri uri;

                if (!Uri.TryCreate(value, UriKind.Absolute, out uri))
                    return null;

                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                    return null;

                if (string.IsNullOrWhiteSpace(uri.Host))
                    return null;

                // 基地址必须以 "/" 结尾，否则 new Uri(base, "apk/x.apk") 会把最后一段路径吞掉
                return value.TrimEnd('/') + "/";
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 解析 apk 相对或绝对 URL，并校验 scheme 仅允许 http / https
        /// （规则集中在 UpdateUrlHelper，PC/Android/单测共用同一套实现）。
        /// </summary>
        internal static bool TryResolveApkUrl(string baseUrl, string apkField, out string resolvedUrl)
        {
            return UpdateUrlHelper.TryResolveApkUrl(baseUrl, apkField, out resolvedUrl);
        }

        /// <summary>校验本地 CacheDir 下 update.apk 是否已存在且 size 与 md5 完全匹配。</summary>
        internal static bool HasVerifiedCachedApk(Context context, UpdateInfo info, out string apkPath)
        {
            apkPath = null;

            try
            {
                if (info == null || context?.CacheDir == null)
                    return false;

                string path = Path.Combine(context.CacheDir.AbsolutePath, ApkFileName);
                if (!File.Exists(path))
                    return false;

                if (new FileInfo(path).Length != info.size)
                    return false;

                if (!string.IsNullOrWhiteSpace(info.md5) && !DataBootstrap.MatchesMd5(path, info.md5))
                    return false;

                apkPath = path;
                return true;
            }
            catch (Exception e)
            {
                AndroidHost.Log("updater: cached apk check failed: " + e.Message);
                return false;
            }
        }

        /// <summary>检查 CacheDir 剩余空间是否满足需求（&gt;= 1.5x APK 体积），返回是否充足及可用字节数。</summary>
        internal static bool HasEnoughSpace(Context context, long apkSize, long alreadyBytes, out long availableBytes, out long requiredBytes)
        {
            availableBytes = 0;
            requiredBytes = (long)(Math.Max(0L, apkSize) * 1.5);

            try
            {
                if (context?.CacheDir == null)
                    return true;

                StatFs stat = new StatFs(context.CacheDir.AbsolutePath);
                availableBytes = stat.AvailableBytes;

                // 续传时 alreadyBytes 已经占在磁盘上，可以抵扣需求量
                return availableBytes + Math.Max(0L, alreadyBytes) >= requiredBytes;
            }
            catch (Exception e)
            {
                // 拿不到磁盘信息时不拦用户，真正写盘失败会由下载重试报错
                AndroidHost.Log("updater: free space check failed: " + e.Message);
                return true;
            }
        }

        /// <summary>
        /// 支持断点续传下载 update.apk：按「命中源 → 备用源」顺序尝试，单地址最多重试 DownloadAttempts 次，
        /// 校验 size + md5；成功后把 info.ResolvedApkUrl 更新为真正可用的地址，全地址耗尽抛明确中文异常。
        /// 用户主动取消（ct.IsCancellationRequested）立即透传，绝不切换备用地址。
        /// </summary>
        internal static async Task<string> DownloadApkAsync(
            Context context,
            UpdateInfo info,
            Action<long, long> onProgress,
            Action<string> onStatus,
            CancellationToken ct = default)
        {
            if (context?.CacheDir == null)
                throw new InvalidOperationException("缓存目录不可用，无法下载更新包");

            if (info == null || info.size <= 0 || string.IsNullOrWhiteSpace(info.md5))
                throw new ArgumentException("更新信息不完整，无法下载", nameof(info));

            List<string> urls = (info.ResolvedApkUrls != null && info.ResolvedApkUrls.Count > 0)
                ? info.ResolvedApkUrls
                : new List<string> { info.ResolvedApkUrl };

            if (urls.Count == 0 || string.IsNullOrWhiteSpace(urls[0]))
                throw new InvalidOperationException("更新包下载地址为空");

            string apkPath = Path.Combine(context.CacheDir.AbsolutePath, ApkFileName);
            string partPath = apkPath + ".part";
            string metaPath = apkPath + ".meta";

            long already = PrepareResume(metaPath, partPath, apkPath, info);
            List<string> attempted = new List<string>();
            string lastFailure = null;

            AndroidHost.Log($"updater: download {urls[0]} candidates={urls.Count} size={info.size} resume={already}");

            for (int urlIndex = 0; urlIndex < urls.Count; urlIndex++)
            {
                string currentUrl = urls[urlIndex];

                if (urlIndex > 0)
                {
                    AndroidHost.Log("updater: apk fallback -> " + currentUrl);
                    onStatus?.Invoke($"主地址下载失败，正在切换备用地址（{urlIndex + 1}/{urls.Count}）...");
                }

                for (int attempt = 1; attempt <= DownloadAttempts; attempt++)
                {
                    ct.ThrowIfCancellationRequested();

                    try
                    {
                        if (attempt == 1 && already > 0)
                            onStatus?.Invoke($"正在断点续传更新包（已有 {DataBootstrap.SizeText(already)}）...");
                        else
                            onStatus?.Invoke(attempt == 1 ? "正在下载更新包..." : $"下载中断，正在重试（{attempt}/{DownloadAttempts}）...");

                        await DownloadOnceAsync(currentUrl, partPath, info, onProgress, ct).ConfigureAwait(false);

                        long length = new FileInfo(partPath).Length;
                        if (length != info.size)
                            throw new IOException($"文件大小不符：{length} != {info.size}");

                        if (!DataBootstrap.MatchesMd5(partPath, info.md5))
                        {
                            DeleteQuietly(partPath);
                            throw new IOException("MD5 校验失败，已删除损坏的更新包");
                        }

                        if (File.Exists(apkPath))
                            File.Delete(apkPath);

                        File.Move(partPath, apkPath);

                        // 记录真正可用的地址，安装完成后的日志/重试都以它为基准
                        info.ResolvedApkUrl = currentUrl;

                        onStatus?.Invoke("更新包校验通过，准备安装...");
                        AndroidHost.Log("updater: download verified, apk=" + apkPath + " src=" + currentUrl);
                        return apkPath;
                    }
                    catch (OperationCanceledException e)
                    {
                        if (ct.IsCancellationRequested)
                            throw;

                        // 45 秒看门狗在「等响应头」阶段触发时也是 OperationCanceledException；
                        // 这属于可重试的网络失败，不能当成用户取消。
                        AndroidHost.Log($"updater: download attempt {attempt}/{DownloadAttempts} stalled on {currentUrl}: {e.Message}");
                        lastFailure = $"更新包下载超时：{e.Message}";
                    }
                    catch (Exception e)
                    {
                        AndroidHost.Log($"updater: download attempt {attempt}/{DownloadAttempts} failed on {currentUrl}: {e.Message}");
                        lastFailure = $"更新包下载失败：{e.Message}";
                    }

                    if (attempt < DownloadAttempts)
                        await Task.Delay(1000 * attempt, CancellationToken.None).ConfigureAwait(false);
                }

                attempted.Add($"{currentUrl} -> {lastFailure}");

                if (urlIndex + 1 < urls.Count)
                    onStatus?.Invoke("当前地址下载失败，正在切换备用地址...");
            }

            throw new IOException("更新包下载失败（已尝试所有地址）：" + string.Join("; ", attempted));
        }

        /// <summary>检查未知来源权限并提交 PackageInstaller.Session 安装；未授权返回 PermissionRequired。</summary>
        internal static InstallTriggerResult TryInstallApk(Context context, string apkPath)
        {
            PackageInstaller installer = null;
            PackageInstaller.Session session = null;
            int sessionId = -1;
            bool committed = false;

            try
            {
                if (context == null || string.IsNullOrWhiteSpace(apkPath) || !File.Exists(apkPath))
                {
                    AndroidHost.Log("updater: install aborted, apk missing: " + apkPath);
                    return InstallTriggerResult.Failed;
                }

                PackageManager packageManager = context.PackageManager;
                if (packageManager == null || !packageManager.CanRequestPackageInstalls())
                {
                    AndroidHost.Log("updater: REQUEST_INSTALL_PACKAGES not granted");
                    return InstallTriggerResult.PermissionRequired;
                }

                long size = new FileInfo(apkPath).Length;

                installer = packageManager.PackageInstaller;
                PackageInstaller.SessionParams sessionParams = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
                sessionParams.SetAppPackageName(context.PackageName);
                sessionParams.SetSize(size);

                sessionId = installer.CreateSession(sessionParams);
                session = installer.OpenSession(sessionId);

                using (FileStream input = new FileStream(apkPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                using (Stream output = session.OpenWrite("base.apk", 0, size))
                {
                    input.CopyTo(output);
                    session.Fsync(output);
                }

                Intent resultIntent = new Intent(context, typeof(InstallResultReceiver));
                resultIntent.PutExtra(InstallResultReceiver.ExtraApkPath, apkPath);

                // Android 12+ 必须显式声明 PendingIntent 可变性，否则系统无法回填安装状态
                PendingIntentFlags flags = PendingIntentFlags.UpdateCurrent;
                if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
                    flags |= PendingIntentFlags.Mutable;

                PendingIntent pendingIntent = PendingIntent.GetBroadcast(context, sessionId, resultIntent, flags);
                session.Commit(pendingIntent.IntentSender);

                committed = true;
                AndroidHost.Log("updater: install session committed, id=" + sessionId);
                return InstallTriggerResult.Committed;
            }
            catch (Exception e)
            {
                AndroidHost.Log("updater: install failed: " + e);
                return InstallTriggerResult.Failed;
            }
            finally
            {
                try { session?.Close(); } catch { }
                try { session?.Dispose(); } catch { }

                if (!committed && sessionId >= 0 && installer != null)
                {
                    try { installer.AbandonSession(sessionId); } catch (Exception e) { AndroidHost.Log("updater: abandon session failed: " + e.Message); }
                }
            }
        }

        /// <summary>若当前已安装 versionCode &gt;= 缓存 meta 版本或无待安装状态，清理 update.apk / .part / .meta。</summary>
        internal static void CleanupStaleCache(Context context, long currentVersionCode)
        {
            try
            {
                if (context?.CacheDir == null)
                    return;

                string apkPath = Path.Combine(context.CacheDir.AbsolutePath, ApkFileName);
                string partPath = apkPath + ".part";
                string metaPath = apkPath + ".meta";

                long metaVersion = -1;
                if (File.Exists(metaPath))
                {
                    string[] lines = File.ReadAllLines(metaPath);
                    long parsed;
                    if (lines.Length > 0 && long.TryParse(lines[0].Trim(), out parsed))
                        metaVersion = parsed;
                }

                if (metaVersion < 0 || currentVersionCode >= metaVersion)
                {
                    DeleteQuietly(apkPath);
                    DeleteQuietly(partPath);
                    DeleteQuietly(metaPath);
                    AndroidHost.Log($"updater: cleanup cache (current={currentVersionCode}, meta={metaVersion})");
                }
            }
            catch (Exception e)
            {
                AndroidHost.Log("updater: cleanup cache failed: " + e.Message);
            }
        }

        /// <summary>供 InstallResultReceiver 转发安装结果。</summary>
        internal static void NotifyInstallResult(int status, string message, string apkPath)
        {
            try { InstallResultReceived?.Invoke(status, message, apkPath); }
            catch (Exception e) { AndroidHost.Log("updater: install result callback failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ 下载实现

        private static long PrepareResume(string metaPath, string partPath, string apkPath, UpdateInfo info)
        {
            try
            {
                bool metaMatches = false;

                if (File.Exists(metaPath))
                {
                    string[] lines = File.ReadAllLines(metaPath);
                    if (lines.Length >= 3)
                    {
                        long metaCode;
                        long metaSize;
                        metaMatches =
                            long.TryParse(lines[0].Trim(), out metaCode) &&
                            long.TryParse(lines[1].Trim(), out metaSize) &&
                            metaCode == info.versionCode &&
                            metaSize == info.size &&
                            string.Equals(lines[2].Trim(), info.md5.Trim(), StringComparison.OrdinalIgnoreCase);
                    }
                }

                if (!metaMatches)
                {
                    // 服务端换版本（versionCode/size/md5 任一变化）时，旧的半截包不可续
                    DeleteQuietly(partPath);
                    DeleteQuietly(apkPath);
                    WriteMeta(metaPath, info);
                    return 0;
                }

                long already = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                if (already > info.size)
                {
                    DeleteQuietly(partPath);
                    already = 0;
                }

                return already;
            }
            catch (Exception e)
            {
                AndroidHost.Log("updater: prepare resume failed: " + e.Message);
                DeleteQuietly(partPath);
                DeleteQuietly(apkPath);
                return 0;
            }
        }

        private static async Task DownloadOnceAsync(
            string url,
            string partPath,
            UpdateInfo info,
            Action<long, long> onProgress,
            CancellationToken ct)
        {
            long already = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
            if (already > info.size)
            {
                DeleteQuietly(partPath);
                already = 0;
            }

            // R1-01：上次进程可能在「.part 已写满、正在 MD5 校验 / File.Move」的窗口被杀。
            // 此时 already == size，再发 Range: bytes=<size>- 会被 nginx 按 RFC 返回 416，
            // 三次重试必然全失败且没有路径清理全尺寸 .part。直接返回交给上层做 size+MD5 校验：
            // 匹配则 Move 安装；不匹配则上层删 .part 并从 0 重下。
            if (already == info.size)
            {
                AndroidHost.Log("updater: part already complete, skip range request");
                return;
            }

            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (already > 0)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(already, null);

                using (CancellationTokenSource stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));

                    using (HttpResponseMessage response = await DataBootstrap.Http
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token)
                        .ConfigureAwait(false))
                    {
                        // R1-01：服务端拒绝续传范围（416）时先删坏 .part，再抛可重试异常；
                        // 下一次尝试 already=0，会走完整下载，不会一直在 416 上打转。
                        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                        {
                            DeleteQuietly(partPath);
                            throw new IOException("服务器拒绝了续传范围，将从头重新下载");
                        }

                        response.EnsureSuccessStatusCode();

                        // 服务器不支持 Range 时返回 200，必须从头写，否则文件里会混入旧数据
                        bool append = already > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                        if (!append)
                        {
                            already = 0;
                            onProgress?.Invoke(0, info.size);
                        }

                        using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (FileStream destination = new FileStream(partPath,
                            append ? FileMode.Append : FileMode.Create,
                            FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
                        {
                            byte[] buffer = new byte[BufferSize];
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
                                    if (ct.IsCancellationRequested)
                                        throw;

                                    throw new IOException($"下载停滞超过 {StallSeconds} 秒（网络中断或服务器无响应）");
                                }

                                if (read <= 0)
                                    break;

                                await destination.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);

                                written += read;
                                if (written > info.size)
                                {
                                    // R1-03：先释放句柄再删，保证最后一次尝试也不会把超长坏包留在 CacheDir
                                    destination.Dispose();
                                    DeleteQuietly(partPath);
                                    throw new IOException("下载内容超过 version.json 记录的大小");
                                }

                                onProgress?.Invoke(written, info.size);

                                // 收到数据就重置看门狗
                                stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                            }
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------------ 工具

        private static void WriteMeta(string metaPath, UpdateInfo info)
        {
            string text =
                info.versionCode.ToString() + "\n" +
                info.size.ToString() + "\n" +
                info.md5.Trim().ToLowerInvariant() + "\n";

            File.WriteAllText(metaPath, text);
        }

        private static void DeleteQuietly(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) { AndroidHost.Log("updater: delete failed " + path + ": " + e.Message); }
        }

        private static bool IsMd5(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 32)
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                    return false;
            }

            return true;
        }

        private static UpdateCheckResult Skipped(string error)
        {
            return new UpdateCheckResult { Status = UpdateCheckStatus.FailedSkipped, Error = error };
        }
    }
}

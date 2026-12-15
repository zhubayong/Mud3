using Client;
using Client.Controls;
using Client.Envir;
using Client.Envir.Translations;
using Client.Models;
using Client.Scenes;
using Client.Scenes.Views;
using Library;
using Library.SystemModels;
using Shared.Rendering;
using Shared.Rendering.SilkVulkan;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using C = Library.Network.ClientPackets;

namespace ZirconDroidApp
{
    internal static class AndroidHost
    {
        public static int SurfaceWidth;
        public static int SurfaceHeight;

        private static Android.Content.Res.AssetManager _assets;
        private static string _filesDir;
        internal static Action<Exception> FatalReporter;

        /// <summary>
        /// 宿主（MainActivity）在这里挂"结束 Activity"：客户端决定退出后由它把界面收掉。
        /// 没挂的话（单元测试/桌面宿主）就只退消息循环，保持老行为。
        /// </summary>
        internal static Action ExitHandler;

        private static string _exitReason;
        private static int _exitDispatched;
        private static int _processExitScheduled;

        public static void Log(string message)
        {
            Android.Util.Log.Info("ZirconDroid", message);

            try
            {
                if (!string.IsNullOrEmpty(_filesDir))
                    File.AppendAllText(Path.Combine(_filesDir, "zircon-startup.log"),
                        DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch { }

            AppendExternalLog(message);
        }

        /// <summary>
        /// 同时写一份到 /sdcard/Android/data/com.strata.mud3/files/zircon-startup.log。
        /// 私有目录里的日志没有 adb 取不出来，现场排查时这个路径用手机文件管理器就能看/发出来。
        /// </summary>
        private static void AppendExternalLog(string message)
        {
            try
            {
                string dir = Android.App.Application.Context.GetExternalFilesDir(null)?.AbsolutePath;
                if (string.IsNullOrEmpty(dir)) return;

                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "zircon-startup.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>
        /// 高频移动诊断日志开关。默认关闭：游戏线程/UI 线程每步同步写 /sdcard 的 FUSE 日志
        /// 会带来 5-30ms 阻塞。需要现场排查时，在私有目录放一个空的 move_diag.txt 即恢复。
        /// </summary>
        private static bool _verboseMoveLog;

        private static void LogMoveDiag(string message)
        {
            if (_verboseMoveLog)
                Log(message);
        }

        internal static void CaptureContext(Android.Content.Res.AssetManager assets, string filesDir)
        {
            _assets = assets;
            _filesDir = filesDir;
            Log("context captured filesDir=" + filesDir);
        }

        internal static void ReportFatal(Exception e, string stage)
        {
            Log("FATAL " + stage + ": " + e);

            try { DiagnosticLog.Exception("fatal " + stage, e); }
            catch { }

            try { FatalReporter?.Invoke(e); }
            catch (Exception ex) { Log("FatalReporter failed: " + ex); }
        }

        /// <summary>当前是否在游戏场景（登录 / 选角 / 加载都不算）。UI 线程只读，用于返回键分流。</summary>
        internal static bool IsInGame
        {
            get
            {
                try { return Client.Controls.DXControl.ActiveScene is Client.Scenes.GameScene; }
                catch { return false; }
            }
        }

        /// <summary>
        /// 客户端要求退出（ESC 菜单「退出游戏」、场景关闭等）。消息循环停掉之后必须把 Activity 一起收掉，
        /// 否则 SurfaceView 还挂在屏幕上，最后画出来的一帧会永远定在那儿 —— 看起来就是"退出游戏卡死"。
        /// </summary>
        internal static void RequestExit(string reason)
        {
            _exitReason = reason;
            Log("exit dispatch: " + reason);

            if (Interlocked.Exchange(ref _exitDispatched, 1) != 0) return;

            // 兜底：万一 unload 卡在 Vulkan 销毁上，5 秒后也要让进程消失（否则留个空转的后台进程）
            if (Interlocked.Exchange(ref _processExitScheduled, 1) == 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(5000);
                    ExitProcessNow("watchdog after exit");
                });
            }

            try
            {
                ExitHandler?.Invoke();
            }
            catch (Exception e)
            {
                Log("ExitHandler failed: " + e);
            }
        }

        /// <summary>直接结束进程。只在收尾（或退出兜底）时调用，日志先落盘再动手。</summary>
        internal static void ExitProcessNow(string reason)
        {
            try
            {
                Log("process exit: " + reason);
            }
            catch { }

            try
            {
                Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
            }
            catch (Exception e)
            {
                Log("KillProcess failed: " + e);
            }

            try
            {
                Java.Lang.JavaSystem.Exit(0);
            }
            catch { }
        }

        public static void PrepareFiles(Android.Content.Res.AssetManager assets, string filesDir)

        {
            Log("PrepareFiles begin");
            Directory.SetCurrentDirectory(filesDir);

            // 素材库（Data/Map/Sound，约 10GB）不再打进 APK，由 DataBootstrap 首次启动时下载到私有目录。
            // 这里只铺 APK 自带的小文件：翻译、着色器、版本校验用的 Zircon.dll、自动登录测试钩子。
            // 四个目录一律「无条件覆盖」：覆盖安装 APK 会保留私有目录，只铺一次会让旧文件赖着不走
            // （典型症状：Version/Zircon.dll 还是上一版，登录时 client hash 与服务端不一致被踢线）。
            // 体积约 22MB（Data 20MB + Version 2MB + 翻译/着色器 0.3MB），每次启动重写一次可接受。
            foreach (string root in new[] { "Data", "Translations", "Rendering", "Version" })
                StageAssetTree(assets, root, root);

            // Optional test hook: lets the client log in before the Android text-input layer exists.
            // 只在缺失时铺一次，否则每次启动都会被 APK 内置的旧凭据覆盖，现场改不了账号。
            try
            {
                string autoLoginPath = Path.Combine(filesDir, "autologin.txt");
                if (!File.Exists(autoLoginPath))
                {
                    using Stream autoLogin = assets.Open("autologin.txt");
                    using Stream target = new FileStream(autoLoginPath, FileMode.Create, FileAccess.Write);
                    autoLogin.CopyTo(target);
                }
            }
            catch { }

            // 路径归一化交给 Library.Paths（Windows 反斜杠 -> Android 的 /），
            // 不再像早期那样为每个文件复制一份带反斜杠文件名的镜像（10GB 素材会翻倍占用）。
            Log("PrepareFiles end, data present=" + File.Exists(Path.Combine(filesDir, "Data", "GameInter2.Zl")));
        }

        private static void StageAssetTree(Android.Content.Res.AssetManager assets, string assetPath, string localPath)
        {
            string[] children = assets.List(assetPath);
            if (children == null || children.Length == 0)
                return;

            foreach (string child in children)
            {
                string childAsset = assetPath + "/" + child;
                string childLocal = Path.Combine(localPath, child);

                string[] grandChildren = assets.List(childAsset);
                if (grandChildren != null && grandChildren.Length > 0)
                {
                    StageAssetTree(assets, childAsset, childLocal);
                    continue;
                }

                string target = Path.Combine(Directory.GetCurrentDirectory(), childLocal);
                string directory = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                // Data/System.db 由 DataBootstrap 增量清单托管热更新：
                // 仅当私有目录尚无有效 System.db（首次安装，或文件损坏成 0 字节）时才从 APK 释放兜底，
                // 绝不无条件冲掉热更目录里已经更新的 System.db，否则热更任务表会被旧 APK 回滚。
                if (string.Equals(childAsset, "Data/System.db", StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(target) && new FileInfo(target).Length > 0)
                    {
                        long hotPatchedBytes = new FileInfo(target).Length;
                        Log("PrepareFiles: preserve hot-patched Data/System.db (" + hotPatchedBytes + " bytes)");
                        continue;
                    }
                }

                // 其余文件仍然无条件覆盖：以 APK 内的版本为准，私有目录里的同名旧文件一律冲掉。
                using Stream source = assets.Open(childAsset);
                using Stream copy = new FileStream(target, FileMode.Create, FileAccess.Write);
                source.CopyTo(copy);
            }
        }

        /// <summary>
        /// 读配置 + 注册语言包。
        /// ConfigReader.Load 依赖反射扫描程序集，Android 真机上出现过"扫描成功但语言包没注册"的情况，
        /// 结果 CEnvir 静态构造直接 KeyNotFound 崩溃（模拟器同包正常）。这里做三层保护：
        /// 1) 先把语言包实例显式注册好，Load 失败也不影响启动；
        /// 2) Load 单独 try/catch，异常只记日志不致命；
        /// 3) Load 之后复查注册结果，缺了就补，并把诊断信息写进日志。
        /// </summary>
        private static void LoadConfigs()
        {
            Assembly configAssembly = Assembly.GetAssembly(typeof(Config));

            try
            {
                ConfigReader.ConfigObjects[typeof(ChineseMessages)] = new ChineseMessages();
                ConfigReader.ConfigObjects[typeof(EnglishMessages)] = new EnglishMessages();
            }
            catch (Exception e)
            {
                Log("language pack pre-register failed: " + e);
            }

            try
            {
                ConfigReader.Load(configAssembly);
                Log("ConfigReader.Load ok: " + DescribeAssembly(configAssembly));
            }
            catch (Exception e)
            {
                Log("ConfigReader.Load failed (continuing with defaults): " + e);
            }

            // 复查：Load 可能整体失败、也可能因某个类型异常提前中断
            bool hasChinese = ConfigReader.ConfigObjects.ContainsKey(typeof(ChineseMessages));
            if (!hasChinese)
            {
                ConfigReader.ConfigObjects[typeof(ChineseMessages)] = new ChineseMessages();
                Log("ChineseMessages missing after Load, registered fallback instance");
            }

            Log($"config objects={ConfigReader.ConfigObjects.Count} chinese={hasChinese} " +
                $"language={Config.Language} network={(Config.UseNetworkConfig ? Config.IPAddress : Config.DefaultIPAddress)}");
        }

        private static string DescribeAssembly(Assembly assembly)
        {
            if (assembly == null) return "<null>";

            try
            {
                int total;
                try { total = assembly.GetTypes().Length; }
                catch (Exception e) { total = -1; Log("GetTypes probe failed: " + e.GetType().Name); }

                return $"{assembly.GetName().Name} types={total} location={assembly.Location}";
            }
            catch (Exception e)
            {
                return assembly.GetName().Name + " (probe failed: " + e.Message + ")";
            }
        }

        /// <summary>
        /// 让客户端画布按手机屏幕的宽高比变宽，从而铺满整屏。
        ///
        /// 客户端画布原本固定 4:3（1024×768）。手机是 20:9，视口按高度缩放后左右必然留黑边
        /// （2400 宽的屏上每边 480px 的黑条），游戏画面被挤在中间，NPC 对话看着就小。
        /// 这里把画布改成 "高固定 768、宽按屏幕比例算"，视口按高度缩放后正好盖满整块屏幕，
        /// 边条消失，同时 NPC 对话框、主面板这些 UI 的位置代码本来就是按 Size 算的，跟着一起适配。
        /// </summary>
        private static void ApplyGameSizeForScreen()
        {
            const int BaseHeight = 768;

            int surfaceWidth = Math.Max(SurfaceWidth, 1);
            // 导航条/手势条占掉的那一条不算进可用高度，否则铺满之后底部会被它吃掉一截
            int surfaceHeight = Math.Max(SurfaceHeight - Math.Max(VulkanHost.BottomInset, 0), 1);

            if (SurfaceWidth <= 0 || SurfaceHeight <= 0)
            {
                Log("game size: surface unknown, keep default");
                return;
            }

            int width = (int)Math.Floor(BaseHeight * (double)surfaceWidth / surfaceHeight);

            // 4:3 或更窄的屏（平板竖屏等）保持原样
            if (width <= 1024)
            {
                Config.GameSize = new Size(1024, BaseHeight);
                Log($"game size {Config.GameSize.Width}x{Config.GameSize.Height} (surface {SurfaceWidth}x{SurfaceHeight}, 4:3 keep)");
                return;
            }

            // 对齐到 4 的倍数，避免出现半像素的 UV 采样缝
            width = Math.Max(1024, (width / 4) * 4);
            Config.GameSize = new Size(width, BaseHeight);
            Log($"game size {Config.GameSize.Width}x{Config.GameSize.Height} (surface {SurfaceWidth}x{SurfaceHeight} inset={VulkanHost.BottomInset})");
        }

        public static void RunGame()
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (o, e) =>
                    ReportFatal(e.ExceptionObject as Exception, "AppDomain.UnhandledException");

                Log("game thread start");

                if (_assets != null && !string.IsNullOrEmpty(_filesDir))
                    PrepareFiles(_assets, _filesDir);
                else
                    Log("PrepareFiles skipped: no captured context");

                LoadAutoLogin();
                LoadNewAccount();
                LoadAutoFlow();

                Log("stage: config");
                LoadConfigs();

                try
                {
                    _hudPreview = File.Exists(Path.Combine(_filesDir ?? ".", "hud_preview.txt"));
                    if (_hudPreview) Log("hud preview mode enabled (hud_preview.txt present)");
                }
                catch { }

                Config.RenderingPipeline = RenderingPipelineIds.SilkVulkan;
                Config.FullScreen = false;
                Config.Borderless = true;

                ApplyGameSizeForScreen();

                // 登录 / 选角场景的尺寸取自 ExtendedLogin ? GameSize : IntroSceneSize，
                // 默认 IntroSceneSize 是 4:3 的 1024x768，在 20:9 手机上按高度缩放后
                // 左右各留约 480px 纯黑边（游戏内画布已改成 GameSize，所以只有这两屏有黑边）。
                // 打开 ExtendedLogin 后这两屏直接用 GameSize，并换上 Interface1c-Extended 宽屏背景。
                Config.ExtendedLogin = true;

                // ---- 移动端资源占用控制 ----
                // VSync 打开后 ChoosePresentMode 才会选 FIFO，否则会挑 Immediate：
                // 呈现模式 Immediate 完全不限速，手机 GPU 会一直跑满，几分钟后热降频，
                // 表现就是"运行一会儿开始卡、最后卡死"。FIFO 跟着屏幕刷新走，是稳定的下限保障。
                Config.VSync = true;
                // 60 帧硬上限：120Hz 屏上 FIFO 仍有 120 帧，对 2D 场景是纯浪费。
                Config.LimitFPS = true;
                // 安卓宿主默认开启平滑移动：默认的 10Hz 离散 MoveFrame 会把每一步拆成
                // "跳一格 + 停 100ms"，叠加服务端 600ms 步长后就是用户说的碰撞/卡顿感。
                Config.SmoothMove = true;

                // 高频移动日志默认不落盘（见 _verboseMoveLog）：存在 move_diag.txt 才开启
                try
                {
                    _verboseMoveLog = File.Exists(Path.Combine(_filesDir ?? ".", "move_diag.txt"));
                    if (_verboseMoveLog) Log("verbose move diagnostics enabled (move_diag.txt present)");
                }
                catch { }
                // UI 文字/贴图缓存原本 30 分钟才允许回收，挂机一小时会一路涨上去；
                // 5 分钟既不影响手感，也让缓存能及时回落。
                Config.CacheDuration = TimeSpan.FromMinutes(5);

                // 登录服务器地址来自 Config（Android 下编译常量 mir3.roote.cn:9540），打进日志便于现场核对
                Log($"login server: {(Config.UseNetworkConfig ? Config.IPAddress : Config.DefaultIPAddress)}:" +
                    $"{(Config.UseNetworkConfig ? Config.Port : Config.DefaultPort)} (UseNetworkConfig={Config.UseNetworkConfig})");

                ApplyServerOverride();

                MirLibrary.GetNow = () => CEnvir.Now;
                MirLibrary.GetCacheDuration = () => Config.CacheDuration;
                MirLibrary.GetUseZlAtlasPages = () => Config.UseZlAtlasPages;
                MirLibrary.DrawCounted = () => CEnvir.DPSCounter++;

                Log("stage: libraries");

                try { Log("text selftest: " + System.Drawing.AndroidTextRaster.SelfTest()); }
                catch (Exception selfTestError) { Log("text selftest failed: " + selfTestError.Message); }

                try
                {
                    string titleText = CEnvir.Language?.LoginDialogTitle ?? "<null>";
                    string okText = CEnvir.Language?.CommonControlOk ?? "<null>";
                    float titleWidth = System.Drawing.TextMeasurement.Measure(titleText,
                        new System.Drawing.Font("sans-serif", 16F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel)).Width;
                    Log($"lang probe: title='{titleText}' len={titleText.Length} measureW={titleWidth:F1} | ok='{okText}' len={okText.Length}");
                }
                catch (Exception languageError) { Log("lang probe failed: " + languageError.Message); }

                foreach (KeyValuePair<LibraryFile, string> pair in Libraries.LibraryList)
                {
                    // LibraryList 里是 "Data\Interface.Zl" 这类 Windows 路径，先转成 Android 可用的形式
                    string libraryPath = Paths.ToLocal(pair.Value);

                    if (!File.Exists(libraryPath)) continue;

                    CEnvir.LibraryList[pair.Key] = new MirLibrary(libraryPath);
                }

                Log("stage: CEnvir.Init");
                // Client 侧诊断日志接到宿主日志上（渲染层排查用）
                Client.Envir.CEnvir.DebugLog = Log;
                CEnvir.Init(new string[0]);

                Log("stage: TargetForm");
                CEnvir.Target = new TargetForm();

                Log("stage: pipeline init");
                string requestedPipelineId = RenderingPipelineManager.NormalizePipelineId(Config.RenderingPipeline);
                RenderingPipelineManager.InitializeWithFallback(
                    requestedPipelineId,
                    new RenderingPipelineContext(CEnvir.Target, CreateRenderingHostSettings()));

                try
                {
                    DXSoundManager.Create();
                }
                catch (Exception e)
                {
                    Log("sound unavailable: " + e.Message);
                }

                Log("stage: login scene");
                DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

                Log("stage: message loop");

                // 摇杆输入挂进 GameScene.Process()：与 PC 鼠标移动处于同一帧内槽位，
                // 不再依赖 HudTick 的额外一帧，避免每步插入一个 Standing 停顿帧。
                GameScene.ExternalInputHook = ProcessJoystickInput;
                try
                {
                    RenderingPipelineManager.RunMessageLoop(CEnvir.Target, () =>
                    {
                        // 单帧异常不允许打死游戏线程。
                        // 之前没有任何护栏：任何一帧抛异常（典型是控件集合被改写）都会跳出 RunGame 的
                        // 大 try，游戏线程直接结束，画面定格成"卡死"，只能强退重进。
                        // 现在按帧兜住：记一条日志、丢掉这一帧、下一帧照常跑。
                        try
                        {
                            CEnvir.GameLoop();
                            TryNewAccount();
                            TryAutoLogin();
                            TryAutoFlow();
                            InputTick();
                            HudTick();
                            _frameErrors = 0;
                        }
                        catch (Exception e)
                        {
                            _frameErrors++;

                            if (_frameErrors <= 5 || _frameErrors % 600 == 0)
                            {
                                Log($"frame error #{_frameErrors}: {e.GetType().Name}: {e.Message}" +
                                    Environment.NewLine + e.StackTrace);
                            }

                            // 连续失败到一定次数说明不是偶发，别再硬撑
                            if (_frameErrors >= 1800) throw;
                        }
                    });
                }
                finally
                {
                    // 消息循环退出后解绑，防止场景销毁后静态钩子还回调到旧宿主
                    GameScene.ExternalInputHook = null;
                }

                Log("stage: message loop exited: " + global::System.Windows.Forms.Application.ExitReason);

                // 先把会话落盘（小文件，几十毫秒），再收界面。
                try
                {
                    CEnvir.Session?.Save(true);
                }
                catch (Exception e)
                {
                    Log("session save failed: " + e.Message);
                }

                // 消息循环一停，就再没人画画了：Android 的 SurfaceView 还挂在那儿，
                // 屏幕上会定格在最后一帧（用户看到的"退出游戏后卡死"）。
                // PC 端 TargetForm.Close() 会连窗口一起关掉，安卓这边必须显式结束 Activity。
                RequestExit(global::System.Windows.Forms.Application.ExitReason);

                // 给 Finish 一点时间真正跑到 UI 线程，然后直接结束进程。
                // 不再走 CEnvir.Unload()/Shutdown()：那两步要 4 秒左右，而进程马上就要没了，
                // 这段时间里进程还活着 —— 用户立刻重开的话，新 Activity 会落到这个"半拆"的进程里，
                // 静态状态全是旧的，必崩。宁可不等，也别留窗口。
                Thread.Sleep(500);

                Log("game thread finished");
                ExitProcessNow("exit game");
            }
            catch (Exception e)
            {
                ReportFatal(e, "game thread");
            }
        }

        // ------------------------------------------------------------------
        // Test hooks: credentials come from <filesDir>/autologin.txt (two lines:
        // account, password). Written adb-side via `run-as`, so the APK never
        // carries test credentials.
        // ------------------------------------------------------------------
        private static string _autoLoginEmail;
        private static string _autoLoginPassword;
        private static int _autoLoginSent;

        // ------------------------------------------------------------------
        // 服务器地址覆盖（可选）：files/server.txt 里写 "host:port"，
        // 用于现场临时指向其他服务器（例如内网测试服），不必重新出包。
        // ------------------------------------------------------------------
        private static void ApplyServerOverride()
        {
            try
            {
                string path = Path.Combine(_filesDir ?? ".", "server.txt");
                if (!File.Exists(path))
                    return;

                string text = File.ReadAllText(path).Trim();
                if (text.Length == 0)
                    return;

                string host = text;
                int port = 9540;

                int colon = text.LastIndexOf(':');
                if (colon > 0)
                {
                    host = text.Substring(0, colon).Trim();
                    if (!int.TryParse(text.Substring(colon + 1).Trim(), out port))
                        port = 9540;
                }

                if (host.Length == 0)
                    return;

                Config.UseNetworkConfig = true;
                Config.IPAddress = host;
                Config.Port = port;

                Log($"login server override: {host}:{port}");
            }
            catch (Exception e)
            {
                Log("login server override failed: " + e.Message);
            }
        }

        private static void LoadAutoLogin()
        {
            try
            {
                string path = Path.Combine(_filesDir ?? ".", "autologin.txt");
                if (!File.Exists(path))
                    return;

                string[] lines = File.ReadAllLines(path);
                if (lines.Length < 2)
                    return;

                _autoLoginEmail = lines[0].Trim();
                _autoLoginPassword = lines[1].Trim();
                Log("auto login armed for " + _autoLoginEmail);
            }
            catch (Exception e)
            {
                Log("auto login config failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // Test hook: <filesDir>/newaccount.txt（账号、密码、真实姓名三行）
        // 存在时先发 NewAccount 建号，用于绕开被锁的正式账号做功能验证。
        // ------------------------------------------------------------------
        private static string _newAccountEmail;
        private static string _newAccountPassword = string.Empty;
        private static string _newAccountRealName = "TestUser";
        private static int _newAccountSent;

        private static void LoadNewAccount()
        {
            try
            {
                string path = Path.Combine(_filesDir ?? ".", "newaccount.txt");
                if (!File.Exists(path))
                    return;

                string[] lines = File.ReadAllLines(path);
                if (lines.Length < 2)
                    return;

                _newAccountEmail = lines[0].Trim();
                _newAccountPassword = lines[1].Trim();
                if (lines.Length > 2 && lines[2].Trim().Length > 0)
                    _newAccountRealName = lines[2].Trim();

                Log("new account armed for " + _newAccountEmail + " realname=" + _newAccountRealName);
            }
            catch (Exception e)
            {
                Log("new account config failed: " + e.Message);
            }
        }

        private static void TryNewAccount()
        {
            if (string.IsNullOrEmpty(_newAccountEmail) || _newAccountSent != 0)
                return;

            try
            {
                if (CEnvir.Connection == null || !CEnvir.Connection.ServerConnected)
                    return;
                if (!CEnvir.Loaded)
                    return;

                if (Interlocked.Exchange(ref _newAccountSent, 1) != 0)
                    return;

                Log("new account: creating " + _newAccountEmail);
                CEnvir.Enqueue(new Library.Network.ClientPackets.NewAccount
                {
                    EMailAddress = _newAccountEmail,
                    Password = _newAccountPassword,
                    RealName = _newAccountRealName,
                    BirthDate = new DateTime(1990, 1, 1),
                    Referral = string.Empty,
                    CheckSum = CEnvir.C,
                });
            }
            catch (Exception e)
            {
                Log("new account failed: " + e);
            }
        }

        // ------------------------------------------------------------------
        // Test hooks: 建角色 / 直接进游戏
        //   newchar.txt 第 1 行 = 角色名（角色列表为空时自动创建战士男号）
        //   enter.txt   第 1 行 = 角色序号（有角色后自动进图）
        // 两个文件都只在测试包使用，正式包不放置即可自然失效。
        // ------------------------------------------------------------------
        private static string _newCharName;
        private static int _newCharSent;
        private static int _autoEnterIndex = -1;
        private static int _autoEnterSent;

        private static void LoadAutoFlow()
        {
            try
            {
                string baseDir = _filesDir ?? ".";

                string charPath = Path.Combine(baseDir, "newchar.txt");
                if (File.Exists(charPath))
                {
                    string[] lines = File.ReadAllLines(charPath);
                    if (lines.Length > 0 && lines[0].Trim().Length > 0)
                    {
                        _newCharName = lines[0].Trim();
                        Log("auto flow: new character armed name=" + _newCharName);
                    }
                }

                string enterPath = Path.Combine(baseDir, "enter.txt");
                if (File.Exists(enterPath))
                {
                    string[] lines = File.ReadAllLines(enterPath);
                    if (lines.Length > 0 && int.TryParse(lines[0].Trim(), out int idx) && idx >= 0)
                    {
                        _autoEnterIndex = idx;
                        Log("auto flow: auto enter armed index=" + idx);
                    }
                }
            }
            catch (Exception e)
            {
                Log("auto flow config failed: " + e.Message);
            }
        }

        private static void TryAutoFlow()
        {
            if (_newCharName == null && _autoEnterIndex < 0)
                return;

            SelectScene scene = DXControl.ActiveScene as SelectScene;
            if (scene == null) return;
            if (!CEnvir.Loaded) return;

            int count;
            try
            {
                count = scene.SelectBox?.CharacterList?.Count ?? 0;
            }
            catch
            {
                return;
            }

            if (_newCharName != null && _newCharSent == 0 && count == 0)
            {
                if (Interlocked.Exchange(ref _newCharSent, 1) != 0) return;

                // 职业/性别/发型/配色一律取对话框当前值：空颜色会被服务端判成“发色/衣服颜色无效”。
                var box = scene.CharacterBox;
                int hairType = (int)box.HairNumberBox.Value;
                Color hairColour = box.HairColour.Enabled ? box.HairColour.BackColour : Color.Empty;
                Color armourColour = box.ArmourColour.Enabled ? box.ArmourColour.BackColour : Color.Empty;

                Log($"auto flow: create character {_newCharName} class={box.SelectedClass} gender={box.SelectedGender} hair={hairType} hairColour={hairColour} armourColour={armourColour}");

                CEnvir.Enqueue(new Library.Network.ClientPackets.NewCharacter
                {
                    CharacterName = _newCharName,
                    Class = box.SelectedClass,
                    Gender = box.SelectedGender,
                    HairType = hairType,
                    HairColour = hairColour,
                    ArmourColour = armourColour,
                    CheckSum = CEnvir.C,
                });
                return;
            }

            if (_autoEnterIndex >= 0 && _autoEnterSent == 0 && count > _autoEnterIndex)
            {
                if (Interlocked.Exchange(ref _autoEnterSent, 1) != 0) return;

                int idx = scene.SelectBox.CharacterList[_autoEnterIndex].CharacterIndex;
                Log("auto flow: start game index=" + idx);
                CEnvir.Enqueue(new Library.Network.ClientPackets.StartGame
                {
                    CharacterIndex = idx,
                });
            }
        }

        private static void TryAutoLogin()
        {
            if (string.IsNullOrEmpty(_autoLoginEmail) || _autoLoginSent != 0)
                return;

            try            {
                if (CEnvir.Connection == null || !CEnvir.Connection.ServerConnected)
                {
                    LogAutoLoginWait("no server connection");
                    return;
                }
                if (!CEnvir.Loaded)
                {
                    LogAutoLoginWait($"database not ready (attempted={CEnvir.DatabaseLoadAttempted} loading={CEnvir.Loading})");
                    return;
                }

                if (Interlocked.Exchange(ref _autoLoginSent, 1) != 0)
                    return;

                Log("auto login: sending credentials for " + _autoLoginEmail);
                CEnvir.Enqueue(new Library.Network.ClientPackets.Login
                {
                    EMailAddress = _autoLoginEmail,
                    Password = _autoLoginPassword,
                    CheckSum = CEnvir.C,
                });
            }
            catch (Exception e)
            {
                Log("auto login failed: " + e);
            }
        }

        private static DateTime _lastAutoLoginWaitLog;        private static string _lastAutoLoginWaitReason;

        // ------------------------------------------------------------------
        // 移动端 HUD 桥接
        //
        // 分工：UI 线程（Android View）只写状态，真正的游戏调用全部放到游戏线程的 HudTick 里做。
        // DXControl / 网络队列 / MapObject 都不是线程安全的，跨线程直接调用会随机崩或者卡死。
        // ------------------------------------------------------------------

        /// <summary>-1 = 松手停止；0..7 对应 MirDirection 的 8 个方向。</summary>
        private static volatile int _hudMoveDirection = -1;
        private static volatile bool _hudMoveRun;
        private static bool _touchFocusSink;

        /// <summary>
        /// 用户是否主动点过输入框。登录场景构建时客户端会自动给账号框焦点，
        /// 但那不该立刻弹出键盘（否则一进登录页就有半个屏幕被键盘占掉），
        /// 只有用户真的点了输入框才弹。
        /// </summary>
        private static bool _userWantsKeyboard;
        private static readonly ConcurrentQueue<int> _hudSpellQueue = new ConcurrentQueue<int>();
        private static volatile int _hudOpenRequest;      // 1=背包 2=角色 3=菜单
        private static volatile bool _hudInGame;
        private static bool _hudPreview;
        private static int _hudTickErrors;
        private static int _frameErrors;      // 连续帧异常计数（成功一帧就清零）

        internal static Action<bool> HudVisibilityChanged;
        internal static Action<string, int, int, int, int, int> HudStatusChanged;
        /// <summary>性能读数：fps、Java 堆已用 MB、Java 堆上限 MB。每秒一次。</summary>
        internal static Action<int, int, int> HudPerfChanged;
        /// <summary>客户端对话框贴在左上角时，让头顶统计块让位（true=藏起来）。</summary>
        internal static Action<bool> HudStatsHidden;
        private static bool _hudStatsHidden;
        private static DateTime _lastHudStatusAt;
        private static DateTime _lastPerfAt;
        private static DateTime _lastPerfLogAt;

        /// <summary>摇杆方向，UI 线程调用。传 -1 表示松手。</summary>
        public static void SetMoveDirection(int direction)
        {
            int next = direction < 0 || direction > 7 ? -1 : direction;

            if (next != _hudMoveDirection)
                LogMoveDiag("hud move dir " + _hudMoveDirection + " -> " + next);

            _hudMoveDirection = next;
        }

        /// <summary>摇杆推外圈 = 跑。UI 线程调用。</summary>
        public static void SetMoveRunning(bool running)
        {
            if (running == _hudMoveRun) return;

            _hudMoveRun = running;
            LogMoveDiag("hud move run " + running);
        }

        /// <summary>技能槽 1..8，对应 SpellKey.Spell01..Spell08（与 PC 的 Key 1~8 一致）。</summary>
        public static void RequestSpell(int slot)
        {
            if (slot >= 1 && slot <= 8)
                _hudSpellQueue.Enqueue(slot);
        }

        /// <summary>
        /// 长按技能键：把该槽位切换到"已学技能"里的下一个。
        /// PC 端配技能键要选中技能再按键盘 F1~F4，手机没有键盘，所以改成循环切换。
        /// </summary>
        public static void RequestCycleSpell(int slot)
        {
            if (slot >= 1 && slot <= 4)
                _hudSpellQueue.Enqueue(-slot);   // 负数 = 绑定请求，正数 = 施法，复用同一条队列保序
        }

        /// <summary>1=背包 2=角色 3=菜单 4=辅助功能（= PC 端 A 键）5=大地图 6=商铺（游戏商店）7=退出确认 8=聊天/命令。</summary>
        public static void RequestOpen(int which)
        {
            _hudOpenRequest = which;
        }

        // ------------------------------------------------------------------
        // 自动打怪：手机上"点怪→走位→贴脸攻击"这套操作手感很差，
        // 这里给一个开关式按钮：开启后每帧找最近的活怪，贴身就砍、远了就走过去。
        // 切换按钮必须在游戏线程改状态，UI 线程只读返回值做显示。
        // ------------------------------------------------------------------
        // ------------------------------------------------------------------
        // 走一步（摇杆 / 自动打怪共用）
        //
        // AttemptAction 本身不校验目标格：朝着栅栏/石头推摇杆，它会每帧照发 Move 包，
        // 服务器每个都打回（表现为角色"走一步弹回来"），连发几十个还可能被当成非法移动。
        // PC 端点地走是先过 MapControl.CanMove 再发，这里补上同一道校验；
        // 万一客户端地图与服务器不一致仍被打回，再按方向做 800ms 熔断，不再硬闯。
        // ------------------------------------------------------------------
        private static DateTime _bounceLockUntil = DateTime.MinValue;
        private static MirDirection _bounceLockDir = unchecked((MirDirection)(-1));
        private static bool _hasTrackedLocation;
        private static Point _lastTrackedLocation;
        private static Point _lastStepOrigin;
        private static DateTime _lastStepAt;
        private static int _bounceCount;
        private static int _runProbe;

        // 被服务器打回后的"先走一格"窗口：跑动两格更容易整包被否，打回一次就降级成走一阵，
        // 不直接钉住——钉住的手感就是用户说的"一直碰撞"。
        private static DateTime _forceWalkUntil = DateTime.MinValue;
        private static DateTime _lastBounceAt;
        private static int _recentBounces;

        /// <summary>上一次成功沿墙滑行的方向（+1 顺时针 / -1 逆时针），用于避免墙角左右抖。</summary>
        private static int _slideSide;
        private static MirDirection _lastStepDir = unchecked((MirDirection)(-1));

        /// <summary>游戏线程：检测"user location A->B 后 300ms 内又 B->A"的弹回。</summary>
        private static void NoteUserLocation(UserObject user, Point previousLoc, Point currentLoc)
        {
            if (MovementMath.IsBounceBack(_lastStepOrigin, currentLoc, _lastStepAt, CEnvir.Now, 300.0))
            {
                // 打回了：先降级成走一格，尽量别再发同样的大步移动；
                // 只有在短时间内连续被打回 3 次（说明这个方向真的过不去）才短暂锁方向。
                _forceWalkUntil = CEnvir.Now.AddMilliseconds(700);

                if ((CEnvir.Now - _lastBounceAt).TotalMilliseconds < 1200) _recentBounces++;
                else _recentBounces = 1;
                _lastBounceAt = CEnvir.Now;

                if (_recentBounces >= 3)
                {
                    _bounceLockDir = _lastStepDir;
                    _bounceLockUntil = CEnvir.Now.AddMilliseconds(400);
                }

                if (_bounceCount++ < 8)
                    Log($"step bounced back to {currentLoc.X},{currentLoc.Y} dir={_lastStepDir} forceWalk 700ms bounce#{_recentBounces}");

                _lastStepAt = DateTime.MinValue;
                return;
            }

            // 正常迈步（previousLoc -> currentLoc）：记住起点 previousLoc，
            // 下一次若 300ms 内又回到 previousLoc，即命中"服务端打回"。
            _lastStepOrigin = previousLoc;
            _lastStepAt = CEnvir.Now;
        }

        /// <summary>
        /// 帧内摇杆移动（挂载于 GameScene.ExternalInputHook）：在 GameScene.Process() 中
        /// MapControl.ProcessInput() / MapObject.Process() 之前执行，与 PC 鼠标移动处于同一帧内槽位。
        /// </summary>
        private static void ProcessJoystickInput(GameScene game)
        {
            if (game == null || game.Observer) return;

            UserObject user = MapObject.User;
            if (user == null)
            {
                _hasTrackedLocation = false;
                return;
            }

            Point cur = user.CurrentLocation;
            if (!_hasTrackedLocation)
            {
                _hasTrackedLocation = true;
                _lastTrackedLocation = cur;
                _lastStepOrigin = cur;
                _lastStepAt = DateTime.MinValue;
            }
            else if (cur != _lastTrackedLocation)
            {
                Point prev = _lastTrackedLocation;
                _lastTrackedLocation = cur;
                LogMoveDiag($"user location {prev.X},{prev.Y} -> {cur.X},{cur.Y}");
                NoteUserLocation(user, prev, cur);
            }

            int direction = _hudMoveDirection;
            if (direction < 0) return;

            if (MovementMath.IsMovementBlockedByStatus(
                    user.Dead,
                    user.Poison,
                    user.Buffs.Any(x => x.Type == BuffType.DragonRepulse),
                    user.VisibleBuffs.ContainsKey(BuffType.ElementalHurricane)))
                return;

            // 手动推摇杆优先于一切自动寻路：同时取消本地寻路与服务端跨图寻路
            if (game.MapControl != null && game.MapControl.AutoWalkActive)
            {
                game.MapControl.CancelWalk();
                Log("auto walk cancelled by joystick");
            }

            if (game.AutoPathRoute != null)
            {
                game.CancelAutoPath();
                Log("server auto path cancelled by joystick");
            }

            if (!game.MoveFrame) return;

            if (_hudMoveRun) game.CanRun = true;

            TryStep(game, user, (MirDirection)direction);
        }

        private static void TryStep(GameScene game, UserObject user, MirDirection dir)
        {
            TryStep(game, user, dir, _hudMoveRun);
        }

        /// <summary>
        /// 走/跑一格（或两格）。run=true 时按客户端 Run() 的同一套条件判断能否跑：
        /// CanRun（地图/状态允许）、NextRunTime（跑动冷却）、负重不超限，马上有马则三格。
        /// 跑不动的时候退化成走一步，而不是整次输入丢弃 —— 后者在手感上就是"撞了一下不动"。
        /// </summary>
        private static void TryStep(GameScene game, UserObject user, MirDirection dir, bool run)
        {
            if (CEnvir.Now < _bounceLockUntil && dir == _bounceLockDir) return;

            MapControl map = game?.MapControl;
            if (map == null) return;

            // 刚被服务器打回过：这一阵只走不跑，别再用大步移动去撞同一处
            if (run && CEnvir.Now < _forceWalkUntil) run = false;

            int steps = 1;

            string runWhy = null;

            if (run)
            {
                if (!game.CanRun) runWhy = "map";
                else if (CEnvir.Now < user.NextRunTime) runWhy = "cooldown";
                else if (user.BagWeight > user.Stats[Stat.BagWeight]) runWhy = "bagweight";
                else if (user.WearWeight > user.Stats[Stat.WearWeight]) runWhy = "wearweight";
            }

            if (run && runWhy == null)
            {
                steps = user.Horse != HorseType.None ? 3 : 2;
            }

            if (!map.CanStep(dir, steps))
            {
                if (steps > 1 && map.CanStep(dir, 1))
                {
                    // 前方两格被挡、一格能走：降级走一格（PC 的 Run() 也是这么退的）
                    runWhy = "blocked2";
                    steps = 1;
                }
                else
                {
                    // 正前方一格都过不去。PC 端靠"鼠标角度"换方向绕过去，摇杆没有这个信息，
                    // 以前这里是直接 return —— 推着摇杆撞墙时人物就原地钉住不动，
                    // 也就是用户反馈的"跑动一直碰撞"。这里按 ±1 / ±2 找一个能滑过去的方向。
                    MirDirection slide = FindSlideDirection(map, dir);

                    if (slide == dir)
                    {
                        LogBlockedCell(map, user, dir);
                        _lastStepAt = DateTime.MinValue;
                        return;
                    }

                    runWhy = "slide";
                    dir = slide;
                    steps = 1;   // 贴墙滑行只走不跑，否则两格又撞回去
                }
            }

            if (run && _runProbe++ % 40 == 0)
                LogMoveDiag($"run probe: steps={steps} why={runWhy ?? "ok"} nextRun={user.NextRunTime:HH:mm:ss.fff} now={CEnvir.Now:HH:mm:ss.fff}");

            _lastStepDir = dir;
            user.AttemptAction(new ObjectAction(MirAction.Moving, dir,
                Functions.Move(user.CurrentLocation, dir, steps), steps, MagicType.None));
        }

        /// <summary>
        /// 正前方被挡时找一个可走的相邻方向：先按上次滑行的同一侧找，避免在墙角左右反复抖，
        /// 再试另一侧。斜前方优先（偏 1），不行再试更偏（偏 2）。
        /// </summary>
        private static MirDirection FindSlideDirection(MapControl map, MirDirection dir)
        {
            int first = _slideSide >= 0 ? 1 : -1;
            int second = -first;

            MirDirection candidate = Functions.ShiftDirection(dir, first);
            if (map.CanStep(candidate, 1))
            {
                _slideSide = first;
                return candidate;
            }

            candidate = Functions.ShiftDirection(dir, second);
            if (map.CanStep(candidate, 1))
            {
                _slideSide = second;
                return candidate;
            }

            candidate = Functions.ShiftDirection(dir, first * 2);
            if (map.CanStep(candidate, 1))
            {
                _slideSide = first;
                return candidate;
            }

            candidate = Functions.ShiftDirection(dir, second * 2);
            if (map.CanStep(candidate, 1))
            {
                _slideSide = second;
                return candidate;
            }

            return dir;
        }

        private static DateTime _lastBlockedLog;

        /// <summary>
        /// 完全走不动时，每 1.2 秒记一次"到底是谁挡的"：格子 Flag（地图阻挡）+ 站在格子上的对象。
        /// 真机上再遇到"撞墙撞不动"时，看这一行就能分清是地形、NPC 还是别的玩家。
        /// </summary>
        private static void LogBlockedCell(MapControl map, UserObject user, MirDirection dir)
        {
            if ((CEnvir.Now - _lastBlockedLog).TotalMilliseconds < 1200) return;
            _lastBlockedLog = CEnvir.Now;

            try
            {
                Point loc = Functions.Move(user.CurrentLocation, dir, 1);
                if (loc.X < 0 || loc.Y < 0 || loc.X >= map.Width || loc.Y >= map.Height)
                {
                    Log($"blocked dir={dir} cell=({loc.X},{loc.Y}) outOfMap size={map.Width}x{map.Height}");
                    return;
                }

                Cell cell = map.Cells[loc.X, loc.Y];
                int objects = cell?.Objects?.Count ?? 0;
                Log($"blocked dir={dir} from=({user.CurrentLocation.X},{user.CurrentLocation.Y}) to=({loc.X},{loc.Y}) flag={cell?.Flag} objects={objects}");
            }
            catch (Exception e)
            {
                Log("blocked log failed: " + e.Message);
            }
        }

        private static volatile bool _autoAttack;

        /// <summary>
        /// UI 线程调用，返回切换后的状态（true = 正在挂机打怪）。
        /// 直接开关客户端自带的挂机引擎（与 PC 端 A 键面板里的「开始挂机」是同一个开关 Config.开始挂机），
        /// 寻路、追怪、放技能、捡物全由 Helper.Process() 负责，不另造一套。
        /// </summary>
        public static bool ToggleAutoAttack()
        {
            bool on = !Client.Envir.Config.开始挂机;

            ToggleAutoHunt(on);
            return on;
        }

        /// <summary>游戏线程：同步开关挂机与拾取，并记一条日志。</summary>
        public static void ToggleAutoHunt(bool on)
        {
            try
            {
                Client.Envir.Config.开始挂机 = on;

                // 开挂机时顺手把拾取打开：PC 端要分别勾两个框，手机上没必要分那么细
                if (on)
                    Client.Envir.Config.快速自动拾取 = true;

                _autoAttack = on;
                Log("auto hunt (Helper.Process) " + (on ? "on" : "off") + " pickup=" + Client.Envir.Config.快速自动拾取);
            }
            catch (Exception e)
            {
                Log("auto hunt toggle failed: " + e.Message);
            }
        }

        private const int AutoPotionHpPercent = 55;    // 血低于 55% 喝红药
        private const int AutoPotionMpPercent = 40;    // 蓝低于 40% 喝蓝药
        private static DateTime _nextPotionTry;

        /// <summary>
        /// 游戏线程：血/蓝低于阈值时，先在腰带、再在背包里找对应的药喝掉。
        /// PC 端是右键腰带格子；这里直接调 DXItemCell.UseItem，与右键完全同一条路
        /// （CanUseItem、职业/性别限制、使用间隔都由它自己校验），不是绕过规则的私货。
        /// </summary>
        private static void TryAutoPotion(UserObject user)
        {
            if (CEnvir.Now < _nextPotionTry) return;

            int hpMax = Math.Max(1, user.Stats[Stat.Health]);
            int mpMax = Math.Max(1, user.Stats[Stat.Mana]);
            bool needHp = user.CurrentHP * 100 < hpMax * AutoPotionHpPercent;
            bool needMp = user.CurrentMP * 100 < mpMax * AutoPotionMpPercent;
            if (!needHp && !needMp) return;

            // 服务器对喝药有间隔；失败后 1.5 秒内不再尝试，免得每帧刷日志
            _nextPotionTry = CEnvir.Now.AddMilliseconds(1500);

            GameScene game = GameScene.Game;

            // 先腰带再背包：腰带上的通常是玩家自己挑好要用的
            foreach (DXItemCell[] cells in new[] { game.BeltBox?.Grid?.Grid, game.InventoryBox?.Grid?.Grid })
            {
                if (cells == null) continue;

                foreach (DXItemCell cell in cells)
                {
                    ClientUserItem item = cell?.Item;
                    if (item == null) continue;

                    bool isHp = item.Info.Stats[Stat.Health] > 0;
                    bool isMp = item.Info.Stats[Stat.Mana] > 0;
                    if ((needHp && !isHp) || (!needHp && !isMp)) continue;

                    bool used = cell.UseItem();
                    Log($"auto potion: {item.Info.ItemName} x{item.Count} hp={user.CurrentHP}/{hpMax} mp={user.CurrentMP}/{mpMax} used={used}");
                    return;
                }
            }
        }

        /// <summary>
        /// HUD 技能键 → 实际施法。
        /// 优先复用玩家在游戏内绑到 Key1~4 的技能（PC 端完全一致的行为）；
        /// 没绑键时退化为"按已学顺序取第 slot 个技能"，否则手机上点了技能键会毫无反应。
        /// </summary>
        private static bool TryCastHudSlot(GameScene game, int slot)
        {
            UserObject user = MapObject.User;
            if (user == null) return false;

            SpellKey key = (SpellKey)slot;

            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
            {
                ClientUserMagic magic = pair.Value;

                if (magic.Set1Key == key || magic.Set2Key == key || magic.Set3Key == key || magic.Set4Key == key)
                {
                    game.UseMagic(key);
                    return true;
                }
            }

            int index = 0;
            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
            {
                index++;
                if (index != slot) continue;

                Log($"hud cast slot {slot}: key unbound, fallback to {pair.Key.Magic}");
                game.UseMagicByType(pair.Key.Magic);
                return true;
            }

            // 走到这里说明既没绑定也取不到第 slot 个技能：给一句提示，
            // 否则手机上点了技能键毫无反馈，看起来就像按键坏了。
            game.ReceiveChat($"技{slot}：还没有可用技能（长按技能键可切换绑定）", MessageType.System);
            Toast($"技{slot}：暂无可用技能，长按可配置");

            return false;
        }

        /// <summary>游戏线程排队一条 HUD 浮动提示（聊天栏常被窗口挡住，手机上必须给肉眼可见的反馈）。</summary>
        internal static Action<string> ToastRequested;

        private static void Toast(string message)
        {
            if (message == null) return;

            Log("toast: " + message);

            try { ToastRequested?.Invoke(message); }
            catch (Exception e) { Log("toast failed: " + e.Message); }
        }

        /// <summary>
        /// 长按技能键：在"已学技能"里循环切换该槽位的绑定。
        /// PC 端是"选中技能 → 按 F1~F4"，手机上没键盘，改成点一次换下一个，
        /// 并通过 C.MagicKey 同步给服务器（与 CharacterDialog 里保存快捷键同一个包）。
        /// </summary>
        private static void CycleSpellBinding(GameScene game, int slot)
        {
            UserObject user = MapObject.User;
            if (user == null) return;

            if (user.Magics.Count == 0)
            {
                game.ReceiveChat($"技{slot}：还没有学会任何技能，先去学技能再配置", MessageType.System);
                Toast($"技{slot}：还没有学会任何技能");
                Log($"bind slot {slot}: no magics learned");
                return;
            }

            List<ClientUserMagic> magics = new List<ClientUserMagic>(user.Magics.Values);
            SpellKey key = (SpellKey)slot;

            int current = -1;
            for (int i = 0; i < magics.Count; i++)
            {
                if (GetSetKey(magics[i], slot) == key)
                {
                    current = i;
                    break;
                }
            }

            int next = (current + 1) % magics.Count;

            // 同一个键只能挂一个技能：先把该键从所有技能上摘掉
            for (int i = 0; i < magics.Count; i++)
            {
                if (GetSetKey(magics[i], slot) != key) continue;

                SetSetKey(magics[i], slot, SpellKey.None);
                SyncMagicKey(magics[i]);
            }

            SetSetKey(magics[next], slot, key);
            SyncMagicKey(magics[next]);

            string name = magics[next].Info.Name;
            if (string.IsNullOrEmpty(name)) name = magics[next].Info.Magic.ToString();

            game.ReceiveChat($"技{slot} → {name}（长按技能键可切换）", MessageType.System);
            Toast($"技{slot} → {name}");
            Log($"bind slot {slot}: {name} ({next + 1}/{magics.Count})");
        }

        private static SpellKey GetSetKey(ClientUserMagic magic, int slot)
        {
            switch (slot)
            {
                case 1: return magic.Set1Key;
                case 2: return magic.Set2Key;
                case 3: return magic.Set3Key;
                default: return magic.Set4Key;
            }
        }

        private static void SetSetKey(ClientUserMagic magic, int slot, SpellKey key)
        {
            switch (slot)
            {
                case 1: magic.Set1Key = key; break;
                case 2: magic.Set2Key = key; break;
                case 3: magic.Set3Key = key; break;
                default: magic.Set4Key = key; break;
            }
        }

        private static void SyncMagicKey(ClientUserMagic magic)
        {
            CEnvir.Enqueue(new C.MagicKey
            {
                Magic = magic.Info.Magic,
                Set1Key = magic.Set1Key,
                Set2Key = magic.Set2Key,
                Set3Key = magic.Set3Key,
                Set4Key = magic.Set4Key,
            });
        }

        // ------------------------------------------------------------------
        // 软键盘 / 文本框输入桥接
        //
        // Android 上没有 WinForms 的真实 TextBox：shim 里的 TextBox 只是内存对象，
        // 既没有输入法通路也不接收按键，所以登录框点进去也打不出字。
        // 做法：由原生 EditText 承载输入法，游戏线程每帧比对文本并写回活动 DXTextBox。
        // 登录框在 LoginScene 构造时就 SetFocus，因此这一步不能挂在 HudTick（它非游戏场景直接 return）。
        // ------------------------------------------------------------------

        private static DXTextBox _inputActive;
        private static DXTextBox _lastInput;
        private static readonly ConcurrentQueue<string> _inputBuffer = new ConcurrentQueue<string>();

        // 登录场景构建时焦点会在 输入框 → 按钮 → 输入框 之间反复切换，
        // 若每次立刻响应，键盘刚弹出就被下一帧的 show=False 收掉。
        // 这里把显隐请求延迟 700ms，期间只要有新变化就重置，抖动被子吸收。
        private static bool _keyboardPendingShow;
        private static string _keyboardPendingText;
        private static DateTime _keyboardPendingAt;

        /// <summary>(是否显示, 初始文本)。游戏线程调用，UI 线程负责真正操作输入法。</summary>
        internal static Action<bool, string> KeyboardRequested;

        /// <summary>UI 线程：EditText 文本变化时调用。</summary>
        public static void OnSoftKeyboardText(string text)
        {
            _inputBuffer.Enqueue(text ?? string.Empty);
        }

        /// <summary>
        /// 用户点了输入框：立刻排队一次"弹键盘"请求。不能只依赖 InputTick 里比较
        /// ActiveTextBox 有没有变化 —— 登录场景一进来客户端就自动给账号框焦点，
        /// 用户再点同一个框时引用没变，光靠比较永远不会弹键盘。
        /// </summary>
        private static void RequestKeyboard(DXTextBox box)
        {
            _inputActive = box;
            _userWantsKeyboard = true;
            _keyboardPendingShow = true;
            _keyboardPendingText = box?.TextBox?.Text ?? string.Empty;
            _keyboardPendingAt = CEnvir.Now;
        }

        private static void InputTick()
        {
            try
            {
                DXTextBox active = DXTextBox.ActiveTextBox;

                // 登录场景构建期焦点会短暂丢失（ActiveTextBox 变 null），
                // 此时键盘输入仍应落到最近的输入框上，否则登录读到的是空账号。
                // 只在登录场景兜底，避免游戏内把文本写到早已离开的输入框。
                if (active != null)
                    _lastInput = active;
                else if (DXControl.ActiveScene is LoginScene)
                    active = _lastInput;

                if (!ReferenceEquals(active, _inputActive))
                {
                    _inputActive = active;
                    while (_inputBuffer.TryDequeue(out _)) { }

                    // 只有用户点过输入框才弹键盘；自动获得焦点不弹（登录页一进来就占半屏很难用）。
                    if (active == null)
                        _userWantsKeyboard = false;

                    _keyboardPendingShow = active != null && _userWantsKeyboard;
                    _keyboardPendingText = active?.TextBox?.Text ?? string.Empty;
                    _keyboardPendingAt = CEnvir.Now;

                    Log($"input focus: show={_keyboardPendingShow} text=\"{_keyboardPendingText}\" (pending)");
                }
                else if (_keyboardPendingAt != DateTime.MinValue)
                {
                    // 弹出要快；收起也比以前快（原先 3 秒是为了避开登录页构建期的焦点抖动，
                    // 现在只在用户主动点过输入框后才弹，不会再有那种抖动）。
                    double waitMs = _keyboardPendingShow ? 250 : 600;

                    if (CEnvir.Now - _keyboardPendingAt > TimeSpan.FromMilliseconds(waitMs))
                    {
                        _keyboardPendingAt = DateTime.MinValue;

                        Log($"input keyboard apply: show={_keyboardPendingShow} text=\"{_keyboardPendingText}\"");

                        try { KeyboardRequested?.Invoke(_keyboardPendingShow, _keyboardPendingText); } catch { }
                    }
                }

                // 只取最后一条：输入法一次可能推多次变化，中间态没有意义
                string latest = null;
                while (_inputBuffer.TryDequeue(out string text))
                    latest = text;

                if (latest == null)
                    return;

                if (active?.TextBox == null)
                {
                    Log($"input drop: no active textbox, len={latest.Length}");
                    return;
                }

                if (active.TextBox.Text == latest)
                    return;

                Log($"input apply len={latest.Length} par={active.Parent?.GetType().Name} vis={active.Visible} text=\"{latest}\"");
                active.TextBox.Text = latest;      // Control.Text 已改为触发 TextChanged
                active.TextBox.SelectionStart = latest.Length;
                active.TextBox.SelectionLength = 0;
            }
            catch (Exception e)
            {
                Log("input tick failed: " + e.Message);
            }
        }

        /// <summary>
        /// 每秒采一次性能读数：帧率 + Java 堆。目的是把"运行一会儿就卡死"变成可观测曲线——
        /// 帧率缓降说明是热降频，堆内存单调上涨说明是泄漏，两者处置方式完全不同。
        /// </summary>
        private static void PerfTick()
        {
            if (CEnvir.Now - _lastPerfAt < TimeSpan.FromSeconds(1)) return;
            _lastPerfAt = CEnvir.Now;

            int fps = CEnvir.FPS;
            int usedMb = 0, maxMb = 0;

            try
            {
                Java.Lang.Runtime runtime = Java.Lang.Runtime.GetRuntime();
                usedMb = (int)((runtime.TotalMemory() - runtime.FreeMemory()) / (1024L * 1024L));
                maxMb = (int)(runtime.MaxMemory() / (1024L * 1024L));
            }
            catch { }

            try { HudPerfChanged?.Invoke(fps, usedMb, maxMb); } catch { }

            // 每 5 秒落一行日志，方便 adb 拉出来看趋势
            if (CEnvir.Now - _lastPerfLogAt >= TimeSpan.FromSeconds(5))
            {
                _lastPerfLogAt = CEnvir.Now;
                Log($"perf fps={fps} heap={usedMb}/{maxMb}MB managed={GC.GetTotalMemory(false) / (1024 * 1024)}MB");
            }
        }

        private static void HudTick()
        {
            try
            {
                // hud_preview.txt 存在时，HUD 在登录/选角界面也显示。
                // 纯粹为了不登录也能核对 HUD 布局与触摸，正式环境不需要这个文件。
                bool inGame = DXControl.ActiveScene is GameScene || _hudPreview;

                if (inGame != _hudInGame)
                {
                    _hudInGame = inGame;
                    Log("hud scene changed: inGame=" + inGame);
                    try { HudVisibilityChanged?.Invoke(inGame); } catch { }
                }

                if (!inGame)
                {
                    _hudMoveDirection = -1;
                    _hudSpellQueue.Clear();
                    _hudOpenRequest = 0;
                    _hasTrackedLocation = false;
                    return;
                }

                GameScene game = GameScene.Game;
                if (game == null)
                {
                    if (_hudPreview) return;   // 预览模式下没有 GameScene，什么都不做
                    return;
                }

                // 长按判定必须在游戏线程做：按下之后不会再有触摸事件，只能靠每帧轮询超时。
                ProcessLongPress();

                // 客户端的 NPC 对话/商店/修理窗都贴在画布左上角 (0,0)，正好是头顶统计块的位置。
                // 画面铺满整屏后没有黑边可躲，只能让统计块在这些窗口打开时整块隐藏，关掉再回来。
                // 背包/角色/商铺/大地图/菜单都居中或占满，同样让位，免得血蓝条压在面板底边上。
                bool dialogAtTopLeft = (game.NPCBox != null && game.NPCBox.Visible)
                                    || (game.NPCGoodsBox != null && game.NPCGoodsBox.Visible)
                                    || (game.NPCRepairBox != null && game.NPCRepairBox.Visible)
                                    || (game.NPCRefineBox != null && game.NPCRefineBox.Visible)
                                    || (game.NPCQuestBox != null && game.NPCQuestBox.Visible)
                                    || (game.InventoryBox != null && game.InventoryBox.Visible)
                                    || (game.CharacterBox != null && game.CharacterBox.Visible)
                                    || (game.GameStoreBox != null && game.GameStoreBox.Visible)
                                    || (game.BigMapBox != null && game.BigMapBox.Visible)
                                    || (game.MenuBox != null && game.MenuBox.Visible)
                                    // 聊天栏贴在底部正中，正好压住名字/血蓝，说话时让它让开
                                    || (game.ChatTextBox != null && game.ChatTextBox.Visible);

                if (dialogAtTopLeft != _hudStatsHidden)
                {
                    _hudStatsHidden = dialogAtTopLeft;
                    try { HudStatsHidden?.Invoke(dialogAtTopLeft); } catch { }
                }

                PerfTick();

                // 状态推送：0.4 秒一次就够，UI 线程按值比较后再重绘，避免每帧刷 View
                if (CEnvir.Now - _lastHudStatusAt > TimeSpan.FromMilliseconds(400))
                {
                    _lastHudStatusAt = CEnvir.Now;

                    LogNearby(game, MapObject.User);

                    UserObject me = MapObject.User;
                    if (me != null)
                    {
                        try
                        {
                            HudStatusChanged?.Invoke(me.Name ?? "", me.Level,
                                me.CurrentHP, me.Stats[Stat.Health],
                                me.CurrentMP, me.Stats[Stat.Mana]);
                        }
                        catch (Exception e)
                        {
                            if (_hudTickErrors++ < 5) Log("hud status push failed: " + e.Message);
                        }
                    }
                }

                int open = _hudOpenRequest;
                if (open != 0)
                {
                    _hudOpenRequest = 0;

                    if (open == 1 && game.InventoryBox != null)
                    {
                        game.InventoryBox.Visible = !game.InventoryBox.Visible;
                        // 安卓画面铺满整屏后，背包默认贴在右下角，正好被「人/≡/图/技3/技4」压住。
                        // 统一挪到正中（和商铺同一个做法），四个角留给 HUD。
                        if (game.InventoryBox.Visible) game.CenterWindow(game.InventoryBox);
                        Log("inventory " + (game.InventoryBox.Visible ? "open" : "closed"));
                    }
                    else if (open == 2 && game.CharacterBox != null)
                    {
                        game.CharacterBox.Visible = !game.CharacterBox.Visible;
                        // 同上：角色面板默认贴左上角，会被「聊/辅/攻」压住。
                        if (game.CharacterBox.Visible) game.CenterWindow(game.CharacterBox);
                        Log("character " + (game.CharacterBox.Visible ? "open" : "closed"));
                    }
                    else if (open == 3 && game.MenuBox != null) game.MenuBox.Visible = !game.MenuBox.Visible;
                    else if (open == 4 && game.BigPatchBox != null)
                    {
                        // 与 GameScene 里 KeyBindAction.HelperWindow（A 键）完全一致
                        game.BigPatchBox.Visible = !game.BigPatchBox.Visible;
                        if (game.BigPatchBox.Visible)
                        {
                            game.BigPatchBox.OpenForUser();
                            game.BigPatchBox.BringToFront();
                        }
                        Log("assist panel (A key) " + (game.BigPatchBox.Visible ? "open" : "closed"));
                    }
                    else if (open == 5 && game.BigMapBox != null)
                    {
                        // 大地图：打开后在图上点一下目标格，MapControl.WalkTo 会绕障碍走过去
                        game.BigMapBox.Visible = !game.BigMapBox.Visible;
                        if (game.BigMapBox.Visible)
                        {
                            game.BigMapBox.BringToFront();
                            game.CenterWindow(game.BigMapBox);
                        }
                        Log("big map " + (game.BigMapBox.Visible ? "open" : "closed"));
                    }
                    else if (open == 6 && game.GameStoreBox != null)
                    {
                        // 商铺（游戏商店）：PC 端入口在 MainPanel 右上角，安卓把 MainPanel 藏了，
                        // 现在由 HUD 的「商」按钮打开，与 PC 点同一个按钮完全等价。
                        game.GameStoreBox.Visible = !game.GameStoreBox.Visible;
                        if (game.GameStoreBox.Visible)
                        {
                            game.GameStoreBox.BringToFront();
                            game.CenterWindow(game.GameStoreBox);
                        }
                        Log("game store " + (game.GameStoreBox.Visible ? "open" : "closed"));
                    }
                    else if (open == 7 && game.ExitBox != null)
                    {
                        // 系统返回键：弹"退出游戏"确认框（和 ESC 菜单里的完全同一个窗口），
                        // 一按就掉线太容易误触。
                        game.ExitBox.Visible = true;
                        game.ExitBox.BringToFront();
                        game.CenterWindow(game.ExitBox);
                        Log("exit dialog from back key");
                    }
                    else if (open == 8 && game.ChatTextBox != null)
                    {
                        // 聊天 / GM 命令：PC 端只能靠回车键把聊天框调出来，安卓没有实体键也没有
                        // 按键通路（MainActivity 不转发 KeyEvent），所以手机上过去**完全没法说话**，
                        // 更没法敲 @ 命令。这里给原生入口：
                        //   第一次点：显示聊天框 + 弹输入法（文本由 IME 桥写进 DXTextBox）
                        //   有内容时再点：发送（等价 PC 按 Enter，走 ChatTextBox.SubmitText）
                        DXTextBox chatInput = game.ChatTextBox.TextBox;
                        string pending = chatInput?.TextBox?.Text ?? string.Empty;

                        if (game.ChatTextBox.Visible && pending.Trim().Length > 0)
                        {
                            Log("chat submit: " + pending);
                            game.ChatTextBox.SubmitText();
                        }
                        else
                        {
                            game.ChatTextBox.Visible = true;
                            game.ChatTextBox.BringToFront();
                            game.ChatTextBox.OpenChat();
                            if (chatInput != null) RequestKeyboard(chatInput);
                            Log("chat open");
                        }
                    }
                }

                while (_hudSpellQueue.TryDequeue(out int slot))
                {
                    if (slot < 0)
                    {
                        CycleSpellBinding(game, -slot);
                        continue;
                    }

                    bool cast = TryCastHudSlot(game, slot);
                    Log($"hud cast slot {slot}: ok={cast}");
                }

                UserObject user = MapObject.User;

                if (_autoAttack && user != null && !user.Dead)
                {
                    // 挂机开着时顺带自动喝药：手机上边打边去点腰带上的药根本来不及。
                    // （PC 端靠"自动喝药"面板里配的规则，那是服务器侧的，手机上没配也能顶一阵）
                    TryAutoPotion(user);

                    // 护栏：血量低于 25% 就直接收手。不然药没进腰带时，挂机会把角色打到死。
                    int maxHp = user.Stats[Stat.Health];
                    if (maxHp > 0 && user.CurrentHP * 100 <= maxHp * 25)
                    {
                        ToggleAutoHunt(false);
                        Toast($"血量 {user.CurrentHP}/{maxHp}，挂机已自动关闭");
                    }
                }
                else if (_autoAttack && user != null && user.Dead)
                {
                    ToggleAutoHunt(false);
                    Toast("角色已死亡，挂机已自动关闭");
                }
            }
            catch (Exception e)
            {
                if (_hudTickErrors++ < 5)
                    Log("hud tick failed: " + e);
            }
        }

        private static DateTime _lastNearbyLog;
        private static string _lastNearbyKey;

        /// <summary>
        /// 诊断：每 2 秒把视野内的 NPC / 怪物 / 掉落物按相对坐标列一行。
        /// 手机上没有"鼠标悬停看名字"，排障时全靠它知道旁边到底站着谁。
        /// </summary>
        private static void LogNearby(GameScene game, UserObject me)
        {
            if (me == null) return;

            System.Text.StringBuilder npcs = new System.Text.StringBuilder();
            System.Text.StringBuilder mobs = new System.Text.StringBuilder();
            int drops = 0;

            foreach (MapObject ob in game.MapControl.Objects)
            {
                if (ob == null || ob == me) continue;

                int dx = ob.CurrentLocation.X - me.CurrentLocation.X;
                int dy = ob.CurrentLocation.Y - me.CurrentLocation.Y;

                switch (ob.Race)
                {
                    case ObjectType.NPC:
                        if (npcs.Length < 400)
                            npcs.Append('[').Append(ob.Name).Append('|').Append(dx).Append(',').Append(dy).Append("]@").Append(MapObjectScreen(ob)).Append(' ');
                        break;
                    case ObjectType.Monster:
                        if (mobs.Length < 600)
                            mobs.Append(ob.Name).Append(ob.Dead ? "(dead," : "(").Append(dx).Append(',').Append(dy).Append(")@").Append(MapObjectScreen(ob)).Append(' ');
                        break;
                    case ObjectType.Item:
                        drops++;
                        break;
                }
            }

            string key = npcs + "|" + mobs + "|" + drops + "|" + me.CurrentLocation;
            if (key == _lastNearbyKey || CEnvir.Now - _lastNearbyLog < TimeSpan.FromSeconds(2)) return;

            _lastNearbyKey = key;
            _lastNearbyLog = CEnvir.Now;

            MapInfo map = game.MapControl.MapInfo;
            Log($"nearby map={map?.FileName}/{map?.Description} at={me.CurrentLocation.X},{me.CurrentLocation.Y} hp={me.CurrentHP}/{me.Stats[Stat.Health]} gold={me.Gold?.Amount} " +
                $"npcs=[{npcs}] mobs=[{mobs}] drops={drops}");
        }

        /// <summary>地图对象所在格子的中心换算成屏幕像素（"点哪里能点到它"）。仅供诊断/自动化测试用。</summary>
        public static string MapObjectScreen(MapObject ob)
        {
            if (ob == null) return "?";
            int cw = Math.Max(1, VulkanHost.ContentWidth), ch = Math.Max(1, VulkanHost.ContentHeight);
            int sceneWidth = Math.Max(1, DXControl.ActiveScene?.Size.Width ?? 1024);
            int sceneHeight = Math.Max(1, DXControl.ActiveScene?.Size.Height ?? 768);
            int lx = ob.DrawX + MapControl.CellWidth / 2, ly = ob.DrawY + MapControl.CellHeight / 2;
            int sx = VulkanHost.ContentX + lx * cw / sceneWidth;
            int sy = VulkanHost.ContentY + ly * ch / sceneHeight;
            return sx + "," + sy;
        }

        private static void LogAutoLoginWait(string reason)
        {
            if (reason == _lastAutoLoginWaitReason && (DateTime.UtcNow - _lastAutoLoginWaitLog).TotalSeconds < 5)
                return;

            _lastAutoLoginWaitReason = reason;
            _lastAutoLoginWaitLog = DateTime.UtcNow;
            Log("auto login waiting: " + reason);
        }

        /// <summary>
        /// Converts a surface touch into the logical client area and replays it as WinForms
        /// mouse messages. The renderer publishes the letterboxed content rect each frame.
        /// </summary>
        /// <summary>地图对象诊断：类型/名字/格子坐标/是否死亡，用来核对"点到的到底是谁"。</summary>
        private static string DescribeMapObject(Client.Models.MapObject ob)
        {
            if (ob == null) return "none";
            return $"{ob.GetType().Name}(name='{ob.Name}' id={ob.ObjectID} loc={ob.CurrentLocation.X},{ob.CurrentLocation.Y} draw={ob.DrawX},{ob.DrawY} dead={ob.Dead})";
        }

        /// <summary>命中链诊断：把 MouseControl 及其祖先的类型/可视区拼成一行，定位"点了没反应"用。</summary>
        private static string DescribeChain(DXControl control)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            DXControl current = control;

            for (int i = 0; i < 5 && current != null; i++)
            {
                if (i > 0) builder.Append(" <- ");
                builder.Append(current.GetType().Name).Append('(').Append(current.DisplayArea).Append(')');
                current = current.Parent;
            }

            return builder.ToString();
        }

        public static void OnTouch(int action, float x, float y)
        {
            // UI 线程（Activity 派发）与游戏线程（HudTick 里的长按判定）都会碰按下状态，串行化。
            lock (_touchLock)
            {
                OnTouchCore(action, x, y);
            }
        }

        private static void OnTouchCore(int action, float x, float y)
        {
            try
            {
                if (CEnvir.Target is not System.Windows.Forms.Control form)
                    return;

                int contentX = VulkanHost.ContentX;
                int contentY = VulkanHost.ContentY;
                int contentWidth = VulkanHost.ContentWidth;
                int contentHeight = VulkanHost.ContentHeight;

                if (contentWidth <= 0 || contentHeight <= 0)
                {
                    contentX = 0;
                    contentY = 0;
                    contentWidth = Math.Max(SurfaceWidth, 1);
                    contentHeight = Math.Max(SurfaceHeight, 1);
                }

                int sceneWidth = DXControl.ActiveScene?.Size.Width ?? 1024;
                int sceneHeight = DXControl.ActiveScene?.Size.Height ?? 768;

                int logicalX = (int)Math.Round((x - contentX) * sceneWidth / (float)contentWidth);
                int logicalY = (int)Math.Round((y - contentY) * sceneHeight / (float)contentHeight);

                switch (action)
                {
                    case 0: // ACTION_DOWN
                        form.SimulateMouseMove(logicalX, logicalY);
                        DXControl hover = DXControl.MouseControl;

                        // 手点地图 = 取消自动寻路（否则点和寻路会互相抢方向）
                        if (hover is Client.Scenes.Views.MapControl mapHover && mapHover.AutoWalkActive)
                        {
                            mapHover.CancelWalk();
                            Log("auto walk cancelled by map tap");
                        }

                        Log($"touch down ({logicalX},{logicalY}) control={hover?.GetType().Name ?? "none"} chain={DescribeChain(hover)}" +
                            (hover is Client.Scenes.Views.MapControl
                                ? $" cell={GameScene.Game?.MapControl?.MapLocation} mapMouse={DescribeMapObject(Client.Models.MapObject.MouseObject)} me={DescribeMapObject(Client.Models.MapObject.User)}"
                                : ""));

                        // 客户端自己已经命中输入框：直接抢焦点。
                        // 不能用 SimulateMouseDown 走 SetFocus —— 那条路要过 CanFocus()，
                        // 而 IsVisible 是缓存值，登录框常被判成不可见，焦点根本设不上。
                        if (hover is DXTextBox hoverBox)
                        {
                            Log($"touch focus textbox ({logicalX},{logicalY}) par={hoverBox.Parent?.GetType().Name}");
                            hoverBox.ForceFocus();
                            _touchFocusSink = true;
                            RequestKeyboard(hoverBox);
                            break;
                        }

                        // 装饰动画控件会截走命中（PC 端靠原生 HWND 才没暴露），
                        // 这里做一次纯几何判定兜底：命中输入框就只给焦点，不再把点击塞给场景。
                        // 只在"点在了纯装饰控件上"时才兜底——点到按钮/标签等可交互控件说明
                        // 客户端的命中是对的，不能抢（否则弹窗的确认按钮会被输入框判定吞掉）。
                        bool decoration = hover == null
                            || hover.GetType() == typeof(DXControl)
                            || hover is DXAnimatedControl;

                        DXTextBox focusBox = decoration
                            ? DXTextBox.HitTestAt(new Point(logicalX, logicalY))
                            : null;

                        if (focusBox != null)
                        {
                            Log($"touch focus textbox ({logicalX},{logicalY}) par={focusBox.Parent?.GetType().Name}");
                            focusBox.ForceFocus();
                            _touchFocusSink = true;
                            RequestKeyboard(focusBox);
                            break;
                        }

                        // 点到按钮说明输入结束：收起键盘把整屏还给画面。
                        // 键盘占着的时候客户区是"贴着键盘上沿、裁掉顶部"的，居中的提示框会被裁掉，
                        // 登录失败之类的结果必须让用户看到。
                        if (hover is DXButton)
                        {
                            _userWantsKeyboard = false;
                            _keyboardPendingShow = false;
                            _keyboardPendingText = string.Empty;
                            _keyboardPendingAt = CEnvir.Now;
                        }

                        // 地图：按下立刻发左键 Down（按住不放 = 朝指针走位，不能被长按抢走）。
                        // 其它控件：先压住 Down，等抬起（= 单击）或长按超时（= 右键）再决定按键。
                        if (hover is Client.Scenes.Views.MapControl mapDown)
                        {
                            // 鼠标悬停对象（MouseObject / 鼠标所在格）是每帧按 MouseLocation 重算的，
                            // 手指按下的瞬间还没算，点 NPC/怪物会"第一次点不中、第二次才中"。
                            // 这里按下、抬起各强制重算一次。
                            mapDown.UpdateMapLocation();
                            mapDown.CheckCursor();
                            form.SimulateMouseDown(logicalX, logicalY);
                        }
                        else
                        {
                            _pressPending = true;
                            _pressX = logicalX;
                            _pressY = logicalY;
                            _pressScreenX = x;
                            _pressScreenY = y;
                            _pressAt = CEnvir.Now;
                        }
                        break;
                    case 2: // ACTION_MOVE
                        if (_touchFocusSink) break;

                        if (_pressPending)
                        {
                            // 还没出"长按"窗口：手指稍微抖一下不算拖动
                            if (Math.Abs(x - _pressScreenX) < PressSlop && Math.Abs(y - _pressScreenY) < PressSlop) break;

                            // 真的在拖（拖窗口标题栏之类）：补发左键 Down，按左键流程走
                            FlushLeftDown(form);
                        }

                        form.SimulateMouseMove(logicalX, logicalY);
                        break;
                    case 1: // ACTION_UP
                    case 3: // ACTION_CANCEL
                        if (_touchFocusSink)
                        {
                            _touchFocusSink = false;
                            break;
                        }

                        if (_pressLong)
                        {
                            // 长按已经当右键点过了，这次抬起不再产生左键点击
                            _pressLong = false;
                            break;
                        }

                        if (action == 3)
                        {
                            _pressPending = false;
                            break;
                        }

                        FlushLeftDown(form);

                        if (DXControl.MouseControl is Client.Scenes.Views.MapControl mapUp)
                        {
                            mapUp.UpdateMapLocation();
                            mapUp.CheckCursor();
                        }

                        // 顺序不能反：DXScene.OnMouseClick 只在 MouseControl == FocusControl 时
                        // 才把点击转发给控件，而 DXControl.OnMouseUp 会把 FocusControl 置 null。
                        // 先 Click 再 MouseUp，才与 WinForms 桌面端的 Click→MouseUp 次序一致，
                        // 否则按钮全部点不动（消息框关不掉、登录按钮无反应都是这个原因）。
                        form.SimulateMouseClick(logicalX, logicalY);
                        form.SimulateMouseUp(logicalX, logicalY);
                        break;
                }
            }
            catch (Exception e)
            {
                Log("touch failed: " + e);
            }
        }

        // ------------------------------------------------------------------
        // 长按 = 右键
        // PC 端"喝药 / 把装备放进修理框 / 拆分物品"等大量操作绑在鼠标右键上，手机没有右键。
        // 约定：按在 UI 控件上不动 LongPressMs 毫秒即视为一次右键单击；
        // 按在地图上不做长按（地图按住不放是"朝指针走"，改成右键会破坏走位）。
        // ------------------------------------------------------------------
        private static readonly object _touchLock = new object();
        private static bool _pressPending;      // 左键 Down 被压住，等抬起/长按裁决
        private static bool _pressLong;         // 本次按下已经当右键点过了
        private static int _pressX, _pressY;    // 逻辑坐标
        private static float _pressScreenX, _pressScreenY;
        private static DateTime _pressAt;
        private const int LongPressMs = 450;
        private const float PressSlop = 14F;

        /// <summary>把压住的左键 Down 补发出去（单击抬起、或确认是拖动时调用）。</summary>
        private static void FlushLeftDown(System.Windows.Forms.Control form)
        {
            if (!_pressPending) return;
            _pressPending = false;
            form.SimulateMouseMove(_pressX, _pressY);
            form.SimulateMouseDown(_pressX, _pressY);
        }

        /// <summary>游戏线程（HudTick）调用：按下超过 LongPressMs 还没抬起也没拖动 → 发一次右键点击。</summary>
        private static void ProcessLongPress()
        {
            if (!_pressPending) return;
            if (CEnvir.Target is not System.Windows.Forms.Control form) return;
            if ((CEnvir.Now - _pressAt).TotalMilliseconds < LongPressMs) return;

            lock (_touchLock)
            {
                if (!_pressPending || (CEnvir.Now - _pressAt).TotalMilliseconds < LongPressMs) return;

                _pressPending = false;
                _pressLong = true;

                form.SimulateMouseMove(_pressX, _pressY);
                form.SimulateMouseDown(_pressX, _pressY, System.Windows.Forms.MouseButtons.Right);
                form.SimulateMouseClick(_pressX, _pressY, System.Windows.Forms.MouseButtons.Right);
                form.SimulateMouseUp(_pressX, _pressY, System.Windows.Forms.MouseButtons.Right);

                Log($"long press -> right click ({_pressX},{_pressY}) control={DXControl.MouseControl?.GetType().Name ?? "none"}");
            }
        }

        private static RenderingHostSettings CreateRenderingHostSettings()
        {
            return new RenderingHostSettings
            {
                Now = () => CEnvir.Now,
                SaveException = CEnvir.SaveException,
                InvalidateRenderCaches = InvalidateRenderCaches,
                RecreateRenderTarget = CEnvir.Target.RecreateRenderTarget,
                FullScreenChanged = _ => { },
                GetActiveSceneSize = () => DXControl.ActiveScene?.Size ?? Config.GameSize,
                GetWindowScale = () => CEnvir.Target?.WindowScale ?? 1F,
                GetUIScale = () => CEnvir.Target?.UIScale ?? 1F,
                GetTextRasterScale = () => CEnvir.Target?.TextRasterScale ?? 1F,
                GetMonitorScale = (System.Windows.Forms.Screen monitor) => 1F,
                GetDefaultMonitor = () => Config.DefaultMonitor,
                SetDefaultMonitor = value => Config.DefaultMonitor = value,
                GetRenderingPipeline = () => Config.RenderingPipeline,
                SetRenderingPipeline = value => Config.RenderingPipeline = value,
                GetGameSize = () => Config.GameSize,
                SetGameSize = value => Config.GameSize = value,
                GetFullScreen = () => Config.FullScreen,
                SetFullScreen = value => Config.FullScreen = value,
                GetBorderless = () => Config.Borderless,
                SetBorderless = value => Config.Borderless = value,
                GetVSync = () => Config.VSync,
                SetVSync = value => Config.VSync = value,
                GetUseD3D11SpriteBatch = () => Config.UseD3D11SpriteBatch,
                SetUseD3D11SpriteBatch = value => Config.UseD3D11SpriteBatch = value,
            };
        }

        internal static void InvalidateRenderCaches()
        {
            InvalidateControlCaches(false);

            foreach (MirLibrary library in CEnvir.LibraryList.Values)
                library?.DisposeTextures();
        }

        internal static void InvalidateUiRenderCaches()
        {
            InvalidateControlCaches(true);
        }

        private static void InvalidateControlCaches(bool skipWorld)
        {
            HashSet<DXControl> visited = new();
            InvalidateControlTree(DXControl.ActiveScene, visited, skipWorld);

            foreach (DXControl messageBox in DXControl.MessageBoxList.ToArray())
                InvalidateControlTree(messageBox, visited, skipWorld);

            InvalidateControlTree(DXControl.MouseControl, visited, skipWorld);
            InvalidateControlTree(DXControl.FocusControl, visited, skipWorld);
            InvalidateControlTree(DXControl.DebugLabel, visited, skipWorld);
            InvalidateControlTree(DXControl.HintLabel, visited, skipWorld);
            InvalidateControlTree(DXControl.PingLabel, visited, skipWorld);
        }

        private static void InvalidateControlTree(DXControl control, HashSet<DXControl> visited, bool skipWorld)
        {
            if (control == null || !visited.Add(control))
                return;

            if (skipWorld && control is MapControl)
                return;

            control.DisposeTexture();

            foreach (DXControl child in control.Controls.ToArray())
                InvalidateControlTree(child, visited, skipWorld);
        }
    }
}

// Client\Program.cs is excluded from the APK project (static Main conflicts with the
// Activity entry point), but TargetForm still calls Program.InvalidateUiRenderCaches.
namespace Client
{
    internal static class Program
    {
        internal static void InvalidateUiRenderCaches()
            => global::ZirconDroidApp.AndroidHost.InvalidateUiRenderCaches();
    }
}

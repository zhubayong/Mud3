using Client;
using Client.Controls;
using Client.Envir;
using Client.Envir.Translations;
using Client.Models;
using Client.Scenes;
using Client.Scenes.Views;
using Foundation;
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

namespace ZirconIosApp
{
    /// <summary>
    /// iOS game host. It mirrors the Android shell's responsibilities while keeping
    /// the game loop on a worker thread and all UIKit work on the main thread.
    /// </summary>
    internal static class IosHost
    {
        public static int SurfaceWidth;
        public static int SurfaceHeight;

        private static string _filesDir;
        private static bool _configLoaded;
        private static int _started;
        private static int _exitDispatched;
        private static string _exitReason;
        private static string _lastStage = "init";
        private static volatile bool _paused;
        private static int _trimPending;
        private static int _frameErrors;
        private static Thread _gameThread;
        private static int _sizeDirty;
        private static Size _pendingSize;
        private static readonly object _sessionSaveLock = new object();
        private static int _savePending;
        private static string _savePendingReason;

        private static readonly ConcurrentQueue<string> _inputBuffer = new ConcurrentQueue<string>();
        private static readonly ConcurrentQueue<int> _spellQueue = new ConcurrentQueue<int>();
        private static readonly ConcurrentQueue<TouchInput> _touchQueue = new ConcurrentQueue<TouchInput>();
        private static readonly object _touchLock = new object();

        private static DXTextBox _inputActive;
        private static DXTextBox _lastInput;
        private static DXScene _lastKeyboardScene;
        private static bool _keyboardIsPassword;
        private static string _keyboardHint = "输入";
        private static bool _userWantsKeyboard;
        private static bool _keyboardPendingShow;
        private static string _keyboardPendingText = string.Empty;
        private static DateTime _keyboardPendingAt;

        private static bool _pressPending;
        private static bool _pressLong;
        private static bool _pressAllowLongRightClick;
        private static bool _touchFocusSink;
        private static int _pressX;
        private static int _pressY;
        private static DateTime _pressAt;
        private const int LongPressMs = 450;
        private const float PressSlop = 14F;

        private static int _diagTouchCount;
        private static int _diagClickCount;
        private static int _diagLastAction = -1;
        private static float _diagLastPxX;
        private static float _diagLastPxY;
        private static double _diagLastScale = 1D;
        private static Rectangle _diagLastContent;
        private static Size _diagLastLogical;
        private static Point? _diagLastMapped;
        private static string _diagLastHit = "-";
        private static string _diagLastFocus = "-";
        private static string _diagLastEvent = "-";
        private static volatile bool _diagDirty;
        private static long _diagLastPushTick;

        private static int _hudMoveDirection = -1;
        private static bool _hudMoveRun;
        private static int _activeMoveSource;
        private static int _hudOpenRequest;
        private static int _mountToggleRequested;
        private static int _pickUpRequested;
        private static int _cycleTargetRequested;
        private static int _basicAttackRequested;
        private static DateTime _lastPickUpAt = DateTime.MinValue;
        private static bool _hudInGame;
        private static int _slideSide;
        private static DateTime _lastHudStatusAt = DateTime.MinValue;
        private static int _lastLoggedMagicCount = -1;
        private static int _pendingSkillPickerSlot;
        private static int _uiScaleCycleRequested;
        private static (int Slot, int MagicIndex)? _pendingSkillBind;
        private static DateTime _dKeyCooldown = DateTime.MinValue;
        private static volatile bool _autoAttack;

        private struct TouchInput
        {
            public int Action;
            public int X;
            public int Y;
        }

        internal static Action<bool, string, bool, string> KeyboardRequested;

        internal static event Action<string> StatusChanged;
        internal static event Action<long, long, int, int, double> ProgressChanged;
        internal static event Action GameStarted;
        internal static event Action<bool> HudVisibilityChanged;
        internal static event Action<string, int, int, int, int, int> HudStatusChanged;
        internal static event Action<string[]> HudSkillLabelsChanged;
        internal static event Action<string> HudScaleLabelChanged;
        internal static event Action<bool> HudAutoAttackChanged;
        internal static event Action<int, (int Index, string Name)[]> SkillPickerRequested;
        internal static event Action<string> DiagUpdated;
        internal static event Action<string> RuntimeErrorUpdated;
        internal static event Action<string> ExitRequestedUi;

        internal static bool IsPaused => _paused;
        internal static bool IsExiting => Volatile.Read(ref _exitDispatched) != 0;
        internal static string ExitReason => _exitReason;

        internal static void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0)
                return;

            _filesDir = IosDataBootstrap.Root;
            _gameThread = new Thread(RunGame)
            {
                IsBackground = true,
                Name = "ZirconGame",
            };
            _gameThread.Start();
        }

        internal static void UpdateSurfaceMetrics(
            int width, int height, float scale,
            int safeTop, int safeLeft, int safeRight, int safeBottom,
            Size logicalSize)
        {
            SurfaceWidth = width;
            SurfaceHeight = height;

            VulkanHost.DisplayWidth = width;
            VulkanHost.DisplayHeight = height;
            VulkanHost.DisplayScale = scale > 0F ? scale : 1F;
            VulkanHost.SafeTopInset = Math.Max(0, safeTop);
            VulkanHost.SafeLeftInset = Math.Max(0, safeLeft);
            VulkanHost.SafeRightInset = Math.Max(0, safeRight);
            VulkanHost.BottomInset = Math.Max(0, safeBottom);

            if (logicalSize.Width > 0 && logicalSize.Height > 0)
            {
                _pendingSize = logicalSize;
                if (Config.GameSize != logicalSize)
                    Config.GameSize = logicalSize;
                Interlocked.Exchange(ref _sizeDirty, 1);
            }
        }

        internal static void SetRenderingPaused(bool paused)
        {
            if (_paused == paused)
                return;

            _paused = paused;
            IosAudioSession.SetPaused(paused);
            IosLog.Write("lifecycle: render paused=" + paused);
            VulkanHost.WriteLog("render paused=" + paused);
        }

        internal static void PersistSession(string reason)
        {
            lock (_sessionSaveLock)
            {
                _savePendingReason = reason ?? "unspecified";
                Interlocked.Exchange(ref _savePending, 1);
            }

            // Only the game thread reads or writes the mutable client session. UI-thread
            // callers (background, terminate, exit dialog) queue the request; the next
            // frame or the loop-exit cleanup performs the actual write.
            if (ReferenceEquals(Thread.CurrentThread, _gameThread))
                FlushPendingSessionSave();
        }

        private static void FlushPendingSessionSave()
        {
            if (Interlocked.Exchange(ref _savePending, 0) == 0)
                return;

            string reason;
            lock (_sessionSaveLock)
                reason = _savePendingReason ?? "unspecified";

            try
            {
                CEnvir.Session?.Save(true);
                IosLog.Write("session saved (" + reason + ")");
            }
            catch (Exception e)
            {
                IosLog.Exception("session save failed", e);
            }
        }

        internal static void TrimMemory()
        {
            IosLog.Write("memory pressure: scheduling cache trim");
            Interlocked.Exchange(ref _trimPending, 1);
            GC.Collect(2, GCCollectionMode.Optimized, false, true);
        }

        internal static void RequestExit(string reason)
        {
            if (Interlocked.Exchange(ref _exitDispatched, 1) != 0)
                return;

            _exitReason = reason ?? "unspecified";
            IosLog.Write("exit requested: " + _exitReason);
            PersistSession("exit: " + _exitReason);

            // Never kill the process: stop the frame loop and let UIKit keep the
            // application alive in a re-entrant stopped state.
            try
            {
                global::System.Windows.Forms.Application.Exit("iOS: " + _exitReason);
            }
            catch (Exception e)
            {
                IosLog.Exception("application exit failed", e);
            }

            try
            {
                ExitRequestedUi?.Invoke(_exitReason);
            }
            catch (Exception e)
            {
                IosLog.Exception("exit UI callback failed", e);
            }
        }

        private static void RunGame()
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (o, e) =>
                    ReportFatal(e.ExceptionObject as Exception, "AppDomain.UnhandledException");

                MobileHostBridge.LogSink = message =>
                {
                    IosLog.Write(message);
                    if (!string.IsNullOrEmpty(message) &&
                        (message.StartsWith("region", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("connect", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("version", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("good version", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("disconnect", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("db ", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("SAVE_ERR", StringComparison.OrdinalIgnoreCase)))
                    {
                        RecordDiagEvent(message);
                        if (_hudInGame && message.StartsWith("SAVE_ERR", StringComparison.OrdinalIgnoreCase))
                            EmitRuntimeError(message);
                    }
                };
                MobileHostBridge.TranslateHook = T;
                MobileHostBridge.ExitHook = RequestExit;
                MobileHostBridge.ToastHook = message => IosLog.Write("toast: " + message);

                _filesDir = _filesDir ?? IosDataBootstrap.Root;
                Directory.CreateDirectory(_filesDir);
                Directory.SetCurrentDirectory(_filesDir);
                MirDB.Session.DefaultBaseDirectory = _filesDir;
                ConfigReader.DefaultBaseDirectory = _filesDir;

                IosLog.Verbose = File.Exists(Path.Combine(_filesDir, "move_diag.txt"));
                IosLog.Write("game thread start, files=" + _filesDir + " " + Program.InitialNoFileSummary);

                _lastStage = "PrepareFiles";
                ReportStatus("准备游戏资源...");
                PrepareFiles();
                IosDataBootstrap.StatusChanged = ReportStatus;

                // Prevent screen auto-lock while downloading ~10.5 GB of game assets.
                try
                {
                    global::UIKit.UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                        global::UIKit.UIApplication.SharedApplication.IdleTimerDisabled = true);
                }
                catch { }

                long speedSampleTick = Environment.TickCount64;
                long speedSampleBytes = -1;
                double smoothedBps = 0;
                IosDataBootstrap.ProgressChanged = (done, total, files, totalFiles) =>
                {
                    long now = Environment.TickCount64;
                    if (speedSampleBytes < 0)
                    {
                        speedSampleBytes = done;
                        speedSampleTick = now;
                    }
                    else
                    {
                        long elapsedMs = now - speedSampleTick;
                        if (elapsedMs >= 500)
                        {
                            double instBps = Math.Max(0, (done - speedSampleBytes) * 1000D / elapsedMs);
                            smoothedBps = smoothedBps <= 0 ? instBps : (smoothedBps * 0.6 + instBps * 0.4);
                            speedSampleBytes = done;
                            speedSampleTick = now;
                        }
                    }

                    try { ProgressChanged?.Invoke(done, total, files, totalFiles, smoothedBps); }
                    catch { }
                };

                _lastStage = "DataBootstrap";
                if (!IosDataBootstrap.Run())
                {
                    string fallback = Path.Combine(_filesDir, "Data", "GameInter2.Zl");
                    if (!File.Exists(fallback))
                    {
                        ReportStatus(IosDataBootstrap.Failure ?? "资源准备失败");
                        return;
                    }

                    IosLog.Write("data bootstrap unavailable; continuing with bundled assets");
                }

                _lastStage = "LoadConfigs";
                ReportStatus("加载配置...");
                LoadConfigs();

                Config.RenderingPipeline = RenderingPipelineIds.SilkVulkan;
                Config.FullScreen = false;
                Config.Borderless = true;
                Config.ExtendedLogin = true;
                Config.VSync = true;
                Config.LimitFPS = true;
                // Low-resource, high-smoothness iOS profile: drop expensive shaders,
                // weather/particles, outlines, smooth-move interpolation, and keep VRAM tight.
                Config.SmoothMove = false;
                Config.ColourGrading = false;
                Config.DrawWeather = false;
                Config.DrawParticles = false;
                Config.ShowTargetOutline = false;
                Config.ShowMagicBarFrames = false;
                Config.ShadowOpacity = 0.2F;
                Config.CacheDuration = TimeSpan.FromSeconds(30);
                Config.UIScalePercent = IosLayoutMath.NormalizeIosUiScalePercent(Config.UIScalePercent);

                if (Config.GameSize.Width <= 0 || Config.GameSize.Height <= 0)
                    Config.GameSize = IosLayoutMath.ComputeGameSize(SurfaceWidth, SurfaceHeight, VulkanHost.BottomInset,
                        new Size(IosLayoutMath.MinWidth, IosLayoutMath.BaseHeight));

                Log($"login server: {(Config.UseNetworkConfig ? Config.IPAddress : Config.DefaultIPAddress)}:" +
                    $"{(Config.UseNetworkConfig ? Config.Port : Config.DefaultPort)}");

                MirLibrary.GetNow = () => CEnvir.Now;
                MirLibrary.GetCacheDuration = () => Config.CacheDuration;
                MirLibrary.GetUseZlAtlasPages = () => Config.UseZlAtlasPages;
                MirLibrary.DrawCounted = () => CEnvir.DPSCounter++;

                _lastStage = "LoadLibraries";
                ReportStatus("加载资源库...");
                LoadLibraries();

                try
                {
                    _lastStage = "TextSelfTest";
                    IosLog.Write("text selftest: " + System.Drawing.IosTextRaster.SelfTest());
                }
                catch (Exception e)
                {
                    IosLog.Write("text selftest failed: " + e.Message);
                }

                _lastStage = "CEnvir.Init";
                ReportStatus("初始化客户端...");
                CEnvir.DebugLog = Log;
                CEnvir.Init(new string[0]);
                _lastStage = "TargetForm";
                CEnvir.Target = new TargetForm();

                _lastStage = "SilkVulkan.Init";
                ReportStatus("初始化渲染管线...");
                RenderingPipelineManager.InitializeWithFallback(
                    RenderingPipelineManager.NormalizePipelineId(Config.RenderingPipeline),
                    new RenderingPipelineContext(CEnvir.Target, CreateRenderingHostSettings()));

                try
                {
                    _lastStage = "DXSound";
                    DXSoundManager.Create();
                }
                catch (Exception e)
                {
                    IosLog.Write("sound unavailable: " + e.Message);
                }

                _lastStage = "LoginScene";
                DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

                try
                {
                    _ = IosUpdater.CheckAndPromptAsync(new[]
                    {
                        IosUpdateUrlHelper.DefaultPrimaryUpdateBaseUrl,
                        IosUpdateUrlHelper.DefaultBackupUpdateBaseUrl,
                    });
                }
                catch (Exception e)
                {
                    IosLog.Exception("update check scheduling failed", e);
                }

                GameScene.ExternalInputHook = ProcessJoystickInput;

                ReportStatus("进入游戏");
                try
                {
                    GameStarted?.Invoke();
                }
                catch (Exception e)
                {
                    IosLog.Exception("game started callback failed", e);
                }

                _lastStage = "MessageLoop";
                RenderingPipelineManager.RunMessageLoop(CEnvir.Target, FrameAction);

                try { DXSoundManager.Unload(); } catch { }

                PersistSession("game loop exited");
                RequestExit(global::System.Windows.Forms.Application.ExitReason);
            }
            catch (Exception e)
            {
                ReportFatal(e, "game thread");
            }
            finally
            {
                try
                {
                    GameScene.ExternalInputHook = null;
                }
                catch
                {
                    // Static hook cleanup is best effort.
                }
            }
        }

        private static void FrameAction()
        {
            // Even while rendering is paused the WinForms shim keeps pumping Idle, so
            // background/exit save requests are still serviced on the game thread.
            FlushPendingSessionSave();

            if (_paused)
            {
                Thread.Sleep(50);
                return;
            }

            if (Interlocked.Exchange(ref _trimPending, 0) != 0)
            {
                try
                {
                    DXSoundManager.TrimIosSoundCache();
                    RenderingPipelineManager.MemoryClear();
                    GC.Collect(2, GCCollectionMode.Optimized, false, true);
                    IosLog.Write("memory pressure: cleared texture cache");
                }
                catch (Exception e)
                {
                    IosLog.Write("memory trim failed: " + e.Message);
                }
            }

            try
            {
                if (Interlocked.Exchange(ref _sizeDirty, 0) != 0)
                {
                    try
                    {
                        RenderingPipelineManager.ResetDevice();
                    }
                    catch (Exception e)
                    {
                        IosLog.Write("surface resize failed: " + e.Message);
                    }
                }

                CEnvir.GameLoop();
                InputTick();
                HudTick();
                PushDiagIfDue(false);
                _frameErrors = 0;
            }
            catch (Exception e)
            {
                _frameErrors++;

                if (_frameErrors <= 5 || _frameErrors % 600 == 0)
                {
                    string summary = $"frame#{_frameErrors}: {e.GetType().Name}: {e.Message}";
                    IosLog.Write(summary + Environment.NewLine + e.StackTrace);
                    if (_hudInGame)
                        EmitRuntimeError(summary);
                }

                if (_frameErrors >= 1800)
                    throw;
            }
        }

        private static void PrepareFiles()
        {
            try
            {
                string bundle = NSBundle.MainBundle.BundlePath;
                foreach (string root in new[] { "Data", "Translations", "Rendering", "Version" })
                    StageBundleTree(Path.Combine(bundle, root), root);

                // The csproj links Assets/* to the bundle root. Also support the
                // raw Assets/ layout used by local Xcode builds.
                foreach (string root in new[] { "Data", "Translations", "Rendering", "Version" })
                    StageBundleTree(Path.Combine(bundle, "Assets", root), root);

                IosLog.Write("PrepareFiles end, data present=" +
                             File.Exists(Path.Combine(_filesDir, "Data", "GameInter2.Zl")) +
                             ", version present=" +
                             File.Exists(Path.Combine(_filesDir, "Version", "Zircon.dll")));
            }
            catch (Exception e)
            {
                IosLog.Exception("PrepareFiles failed", e);
            }
        }

        private static void StageBundleTree(string sourceRoot, string relativeDest)
        {
            try
            {
                if (!Directory.Exists(sourceRoot))
                    return;

                string fullSourceRoot = Path.GetFullPath(sourceRoot);
                foreach (string source in Directory.EnumerateFiles(fullSourceRoot, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(fullSourceRoot, source);
                    string target = Path.Combine(_filesDir, relativeDest, relative);
                    string targetDirectory = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDirectory))
                        Directory.CreateDirectory(targetDirectory);

                    // Preserve a hot-updated System.db; only unpack the bundle copy
                    // when no usable file exists yet.
                    if (string.Equals(Path.Combine(relativeDest, relative), "Data/System.db", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.Combine(relativeDest, relative).Replace('\\', '/'), "Data/System.db", StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(target) && new FileInfo(target).Length > 0)
                            continue;
                    }

                    File.Copy(source, target, true);
                }
            }
            catch (Exception e)
            {
                IosLog.Write("StageBundleTree failed for " + relativeDest + ": " + e.Message);
            }
        }

        private static void LoadConfigs()
        {
            Assembly configAssembly = Assembly.GetAssembly(typeof(Config));

            try
            {
                ConfigReader.ConfigObjects[typeof(ChineseMessages)] = new ChineseMessages();
                ConfigReader.ConfigObjects[typeof(EnglishMessages)] = new EnglishMessages();
                ConfigReader.ConfigObjects[typeof(TraditionalChineseMessages)] = new TraditionalChineseMessages();
            }
            catch (Exception e)
            {
                IosLog.Write("language pack pre-register failed: " + e.Message);
            }

            try
            {
                ConfigReader.Load(configAssembly);
                IosLog.Write("ConfigReader.Load ok: " + configAssembly.GetName().Name);
            }
            catch (Exception e)
            {
                IosLog.Write("ConfigReader.Load failed (continuing with defaults): " + e);
            }

            _configLoaded = true;

            if (!ConfigReader.ConfigObjects.ContainsKey(typeof(ChineseMessages)))
                ConfigReader.ConfigObjects[typeof(ChineseMessages)] = new ChineseMessages();
            if (!ConfigReader.ConfigObjects.ContainsKey(typeof(TraditionalChineseMessages)))
                ConfigReader.ConfigObjects[typeof(TraditionalChineseMessages)] = new TraditionalChineseMessages();

            IosLog.Write("config objects=" + ConfigReader.ConfigObjects.Count +
                         " language=" + Config.Language);
        }

        private static void LoadLibraries()
        {
            int loaded = 0;
            int missing = 0;
            int failed = 0;
            List<string> failSamples = new List<string>();

            foreach (KeyValuePair<LibraryFile, string> pair in Libraries.LibraryList)
            {
                string libraryPath = Paths.ToLocal(pair.Value);
                if (!File.Exists(libraryPath))
                {
                    missing++;
                    continue;
                }

                try
                {
                    CEnvir.LibraryList[pair.Key] = new MirLibrary(libraryPath);
                    loaded++;
                }
                catch (Exception e)
                {
                    failed++;
                    if (failSamples.Count < 6)
                        failSamples.Add($"{pair.Key}:{e.GetType().Name}:{e.Message}");
                }
            }

            bool hasMIcon = CEnvir.LibraryList.ContainsKey(LibraryFile.MagicIcon);
            bool hasMagic = CEnvir.LibraryList.ContainsKey(LibraryFile.Magic);
            bool hasMagicEx = CEnvir.LibraryList.ContainsKey(LibraryFile.MagicEx);
            IosLog.Write($"LoadLibraries: loaded={loaded} missing={missing} failed={failed} MIcon={hasMIcon} Magic={hasMagic} MagicEx={hasMagicEx}");
            if (failSamples.Count > 0)
            {
                string sample = "SAVE_ERR: LoadLib failed(" + failed + "): " + string.Join("; ", failSamples);
                IosLog.Write(sample);
                RecordDiagEvent(sample);
            }
        }

        private static void EmitRuntimeError(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            string trimmed = message.Length > 160 ? message.Substring(0, 160) : message;
            try
            {
                RuntimeErrorUpdated?.Invoke(trimmed);
            }
            catch { }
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
                GetMonitorScale = (global::System.Windows.Forms.Screen monitor) => 1F,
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

        private static void InvalidateRenderCaches()
        {
            try
            {
                CEnvir.Target?.RecreateRenderTarget();
            }
            catch (Exception e)
            {
                IosLog.Exception("render cache invalidation failed", e);
            }
        }

        private static void ReportFatal(Exception exception, string stage)
        {
            IosLog.Write("FATAL " + stage + " (at " + _lastStage + "): " + exception);
            try
            {
                Client.Envir.CEnvir.SaveException(exception);
            }
            catch
            {
                // Diagnostics only.
            }

            string detail = FormatFatalDetail(exception, stage);
            ReportStatus("发生致命错误，已停止运行");
            RequestExit(detail);
        }

        private static string FormatFatalDetail(Exception exception, string stage)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("fatal: ").Append(stage ?? "unknown")
              .Append(" (at ").Append(_lastStage ?? "unknown").AppendLine(")");

            if (exception != null)
            {
                sb.Append("type: ").AppendLine(exception.GetType().FullName);
                sb.Append("msg: ").AppendLine(exception.Message ?? string.Empty);

                if (exception.InnerException != null)
                {
                    sb.Append("inner: ")
                      .Append(exception.InnerException.GetType().Name)
                      .Append(": ")
                      .AppendLine(exception.InnerException.Message ?? string.Empty);
                }

                if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                {
                    sb.AppendLine("---");
                    string[] lines = exception.StackTrace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    int count = Math.Min(lines.Length, 12);
                    for (int i = 0; i < count; i++)
                        sb.AppendLine(lines[i].Trim());
                }
            }

            sb.Append("---\nlog: ").Append(IosLog.LogPath);
            return sb.ToString();
        }

        private static void ReportStatus(string status)
        {
            if (status == null)
                return;

            IosLog.Write("status: " + status);
            try
            {
                StatusChanged?.Invoke(status);
            }
            catch (Exception e)
            {
                IosLog.Exception("status callback failed", e);
            }
        }

        internal static string T(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return ShouldUseTraditional()
                ? Library.Localization.ChineseTextConverter.ToTraditional(text)
                : text;
        }

        internal static bool ShouldUseTraditional()
        {
            if (!_configLoaded)
                return false;

            string normalized = CEnvir.NormalizeLanguageCode(Config.Language);
            return string.Equals(normalized, "TraditionalChinese", StringComparison.Ordinal);
        }

        private static void Log(string message)
        {
            IosLog.Write(message ?? string.Empty);
        }

        // ------------------------------------------------------------------ input

        internal static void OnSoftKeyboardText(string text)
        {
            _inputBuffer.Enqueue(text ?? string.Empty);
        }

        internal static void OnSoftKeyboardReturn()
        {
            IosLog.Write("soft keyboard return -> dismiss");
            DismissKeyboard();
        }

        internal static void DismissKeyboard()
        {
            _userWantsKeyboard = false;
            _keyboardPendingShow = false;
            _keyboardPendingAt = DateTime.MinValue;
            try
            {
                KeyboardRequested?.Invoke(false, string.Empty, false, string.Empty);
            }
            catch (Exception e)
            {
                IosLog.Exception("keyboard dismiss failed", e);
            }
        }

        internal static void EnqueueTouch(int action, int x, int y)
        {
            _touchQueue.Enqueue(new TouchInput { Action = action, X = x, Y = y });
        }

        public static void SetMoveDirection(int direction)
        {
            SetMoveInput(0, direction, _hudMoveRun);
        }

        public static void SetMoveRunning(bool running)
        {
            _hudMoveRun = running;
        }

        public static void SetMoveInput(int sourceId, int direction, bool running)
        {
            int normalized = direction < 0 || direction > 7 ? -1 : direction;
            if (normalized < 0)
            {
                if (_activeMoveSource == sourceId)
                {
                    _activeMoveSource = 0;
                    _hudMoveDirection = -1;
                    _hudMoveRun = false;
                }
                return;
            }

            _activeMoveSource = sourceId;
            _hudMoveDirection = normalized;
            _hudMoveRun = running;
        }

        public static void RequestSpell(int slot)
        {
            if (slot >= 1 && slot <= 8)
                _spellQueue.Enqueue(slot);
        }

        public static void RequestSkillPicker(int slot)
        {
            if (slot >= 1 && slot <= 8)
                Interlocked.Exchange(ref _pendingSkillPickerSlot, slot);
        }

        public static void BindHudSkill(int slot, int magicInfoIndex)
        {
            if (slot < 1 || slot > 8)
                return;

            _pendingSkillBind = (slot, magicInfoIndex);
        }

        public static void RequestMountToggle()
        {
            Interlocked.Increment(ref _mountToggleRequested);
        }

        public static void RequestPickUp()
        {
            Interlocked.Increment(ref _pickUpRequested);
        }

        public static void RequestCycleTarget()
        {
            Interlocked.Increment(ref _cycleTargetRequested);
        }

        public static void RequestBasicAttack()
        {
            Interlocked.Increment(ref _basicAttackRequested);
        }

        public static void RequestOpen(int which)
        {
            _hudOpenRequest = which;
        }

        public static void RequestCycleUiScale()
        {
            Interlocked.Increment(ref _uiScaleCycleRequested);
        }

        public static bool ToggleAutoAttack()
        {
            bool on = !Config.开始挂机;
            ToggleAutoHunt(on);
            return on;
        }

        public static void ToggleAutoHunt(bool on)
        {
            try
            {
                Config.开始挂机 = on;
                if (on)
                    Config.快速自动拾取 = true;

                _autoAttack = on;
                Log("auto hunt " + (on ? "on" : "off"));
                try
                {
                    HudAutoAttackChanged?.Invoke(on);
                }
                catch (Exception ex)
                {
                    IosLog.Write("hud auto-attack push failed: " + ex.Message);
                }
            }
            catch (Exception e)
            {
                Log("auto hunt toggle failed: " + e.Message);
            }
        }

        private static void RequestKeyboard(DXTextBox box)
        {
            _inputActive = box;
            _lastInput = box;
            _lastKeyboardScene = DXControl.ActiveScene;
            _keyboardIsPassword = box?.Password ?? false;
            _keyboardHint = _keyboardIsPassword
                ? "密码"
                : (DXControl.ActiveScene is LoginScene ? "账号" : (DXControl.ActiveScene is GameScene ? "聊天" : "输入"));
            _userWantsKeyboard = true;
            _keyboardPendingShow = true;
            _keyboardPendingText = box?.TextBox?.Text ?? string.Empty;
            _keyboardPendingAt = DateTime.UtcNow;
        }

        private static void InputTick()
        {
            try
            {
                ProcessLongPress();
                ProcessTouchQueue();

                if (_userWantsKeyboard && !ReferenceEquals(_lastKeyboardScene, DXControl.ActiveScene))
                {
                    _lastInput = null;
                    _inputActive = null;
                    _lastKeyboardScene = DXControl.ActiveScene;
                    DismissKeyboard();
                }

                DXTextBox active = DXTextBox.ActiveTextBox;

                if (active != null)
                    _lastInput = active;
                else if (_userWantsKeyboard && DXControl.ActiveScene is LoginScene)
                    active = _lastInput;

                if (!ReferenceEquals(active, _inputActive))
                {
                    _inputActive = active;
                    while (_inputBuffer.TryDequeue(out _)) { }

                    if (active == null)
                        _userWantsKeyboard = false;

                    _keyboardIsPassword = active?.Password ?? false;
                    _keyboardHint = _keyboardIsPassword
                        ? "密码"
                        : (DXControl.ActiveScene is LoginScene ? "账号" : (DXControl.ActiveScene is GameScene ? "聊天" : "输入"));
                    _keyboardPendingShow = active != null && _userWantsKeyboard;
                    _keyboardPendingText = active?.TextBox?.Text ?? string.Empty;
                    _keyboardPendingAt = DateTime.UtcNow;
                }
                else if (_keyboardPendingAt != DateTime.MinValue)
                {
                    double waitMs = _keyboardPendingShow ? 250 : 600;
                    if ((DateTime.UtcNow - _keyboardPendingAt).TotalMilliseconds > waitMs)
                    {
                        _keyboardPendingAt = DateTime.MinValue;
                        try
                        {
                            KeyboardRequested?.Invoke(_keyboardPendingShow, _keyboardPendingText, _keyboardIsPassword, _keyboardHint);
                        }
                        catch (Exception e)
                        {
                            IosLog.Exception("keyboard request failed", e);
                        }
                    }
                }

                string latest = null;
                while (_inputBuffer.TryDequeue(out string text))
                    latest = text;

                if (latest == null)
                    return;

                if (active?.TextBox == null)
                    return;

                if (active.TextBox.Text == latest)
                    return;

                active.TextBox.Text = latest;
                active.TextBox.SelectionStart = latest.Length;
                active.TextBox.SelectionLength = 0;
            }
            catch (Exception e)
            {
                IosLog.Write("input tick failed: " + e.Message);
            }
        }

        private static void ProcessTouchQueue()
        {
            while (_touchQueue.TryDequeue(out TouchInput input))
                HandleTouch(input.Action, input.X, input.Y);
        }

        internal static void RecordRawTouch(int action, float pxX, float pxY, Rectangle contentRect, Size logicalSize, Point? mapped, double scale)
        {
            _diagTouchCount++;
            _diagLastAction = action;
            _diagLastPxX = pxX;
            _diagLastPxY = pxY;
            _diagLastContent = contentRect;
            _diagLastLogical = logicalSize;
            _diagLastMapped = mapped;
            _diagLastScale = scale;
            _diagDirty = true;
        }

        internal static void RecordDiagEvent(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            _diagLastEvent = message.Length > 96 ? message.Substring(0, 96) : message;
            _diagDirty = true;
        }

        private static void PushDiagIfDue(bool force)
        {
            if (_hudInGame)
                return;

            long now = Environment.TickCount64;
            if (!force && !_diagDirty && now - _diagLastPushTick < 400)
                return;

            _diagDirty = false;
            _diagLastPushTick = now;
            try
            {
                Size sceneSize = DXControl.ActiveScene?.Size ?? Size.Empty;
                Size clientSize = CEnvir.Target?.ClientSize ?? Size.Empty;
                string wbInfo = "wb=null";
                if (DXControl.ActiveScene is LoginScene login && login.WangluoBox != null && !login.WangluoBox.IsDisposed)
                {
                    DXWangluoWindow wb = login.WangluoBox;
                    Rectangle b0 = wb.GetRegionButtonDisplayArea(0);
                    wbInfo = $"wb vis={(wb.IsVisible ? 1 : 0)} sc={wb.PanelScale:F1} area=({wb.DisplayArea.X},{wb.DisplayArea.Y},{wb.DisplayArea.Width}x{wb.DisplayArea.Height}) b0=({b0.X},{b0.Y},{b0.Width}x{b0.Height}) sel={(login._wangluoSelected ? 1 : 0)} att={login.ConnectionAttempt}";
                }

                string mappedStr = _diagLastMapped.HasValue ? $"({_diagLastMapped.Value.X},{_diagLastMapped.Value.Y})" : "null";
                string text =
                    $"[v-snd1] scene={sceneSize.Width}x{sceneSize.Height} cli={clientSize.Width}x{clientSize.Height} bb={SurfaceWidth}x{SurfaceHeight} cr=({_diagLastContent.X},{_diagLastContent.Y},{_diagLastContent.Width}x{_diagLastContent.Height}) ns={_diagLastScale:F2}\n" +
                    $"{wbInfo}\n" +
                    $"T#{_diagTouchCount} a={_diagLastAction} px=({_diagLastPxX:F0},{_diagLastPxY:F0})->log={mappedStr} hit={_diagLastHit} foc={_diagLastFocus} clk=#{_diagClickCount}\n" +
                    $"ev={_diagLastEvent}";
                DiagUpdated?.Invoke(text);
            }
            catch { }
        }

        private static void HandleTouch(int action, int x, int y)
        {
            try
            {
                if (CEnvir.Target is not global::System.Windows.Forms.Control form)
                    return;

                switch (action)
                {
                    case 0:
                        form.SimulateMouseMove(x, y);
                        DXControl hover = DXControl.MouseControl;
                        _diagLastHit = hover == null ? "null" : $"{hover.GetType().Name}/{hover.Parent?.GetType().Name ?? "-"}";
                        _diagLastFocus = DXControl.FocusControl?.GetType().Name ?? "null";

                        if (hover is DXTextBox hoverBox)
                        {
                            hoverBox.ForceFocus();
                            _touchFocusSink = true;
                            RequestKeyboard(hoverBox);
                            break;
                        }

                        bool decoration = hover == null
                            || hover.GetType() == typeof(DXControl)
                            || hover is DXAnimatedControl;

                        Point hitPoint = new Point(x, y);
                        if (DXControl.ActiveScene is GameScene hitGame && hitGame.UIScale > 1F)
                            hitPoint = new Point((int)Math.Floor(x / hitGame.UIScale), (int)Math.Floor(y / hitGame.UIScale));

                        DXTextBox focusBox = decoration ? DXTextBox.HitTestAt(hitPoint) : null;
                        if (focusBox != null)
                        {
                            focusBox.ForceFocus();
                            _touchFocusSink = true;
                            RequestKeyboard(focusBox);
                            break;
                        }

                        if (_userWantsKeyboard)
                            DismissKeyboard();

                        if (hover is MapControl map)
                        {
                            map.UpdateMapLocation();
                            map.CheckCursor();
                            form.SimulateMouseDown(x, y);
                        }
                        else
                        {
                            _pressPending = true;
                            _pressLong = false;
                            // Buttons only react to left click; never turn a slow tap on a button into a right click.
                            _pressAllowLongRightClick = hover is not DXButton;
                            _pressX = x;
                            _pressY = y;
                            _pressAt = DateTime.UtcNow;
                        }
                        PushDiagIfDue(true);
                        break;

                    case 2:
                        if (_touchFocusSink)
                            break;

                        if (_pressPending)
                        {
                            float dx = x - _pressX;
                            float dy = y - _pressY;
                            if (Math.Abs(dx) < PressSlop && Math.Abs(dy) < PressSlop)
                                break;
                            FlushLeftDown(form);
                        }

                        form.SimulateMouseMove(x, y);
                        break;

                    case 1:
                    case 3:
                        if (_touchFocusSink)
                        {
                            _touchFocusSink = false;
                            break;
                        }

                        if (_pressLong)
                        {
                            _pressLong = false;
                            break;
                        }

                        if (action == 3)
                        {
                            _pressPending = false;
                            break;
                        }

                        FlushLeftDown(form);
                        _diagLastHit = DXControl.MouseControl == null ? "null" : $"{DXControl.MouseControl.GetType().Name}/{DXControl.MouseControl.Parent?.GetType().Name ?? "-"}";
                        _diagLastFocus = DXControl.FocusControl?.GetType().Name ?? "null";
                        _diagClickCount++;
                        form.SimulateMouseClick(x, y);
                        form.SimulateMouseUp(x, y);
                        PushDiagIfDue(true);
                        break;
                }
            }
            catch (Exception e)
            {
                RecordDiagEvent("touchEx: " + e.GetType().Name + ": " + e.Message);
                IosLog.Write("touch failed: " + e);
            }
        }

        private static void FlushLeftDown(global::System.Windows.Forms.Control form)
        {
            if (!_pressPending)
                return;

            _pressPending = false;
            form.SimulateMouseMove(_pressX, _pressY);
            form.SimulateMouseDown(_pressX, _pressY);
        }

        private static void ProcessLongPress()
        {
            if (!_pressPending || _pressLong || !_pressAllowLongRightClick)
                return;
            if (CEnvir.Target is not global::System.Windows.Forms.Control form)
                return;
            if ((DateTime.UtcNow - _pressAt).TotalMilliseconds < LongPressMs)
                return;

            lock (_touchLock)
            {
                if (!_pressPending || !_pressAllowLongRightClick || (DateTime.UtcNow - _pressAt).TotalMilliseconds < LongPressMs)
                    return;

                _pressPending = false;
                _pressLong = true;
                RecordDiagEvent("longPress->RClick at " + _pressX + "," + _pressY);

                form.SimulateMouseMove(_pressX, _pressY);
                form.SimulateMouseDown(_pressX, _pressY, global::System.Windows.Forms.MouseButtons.Right);
                form.SimulateMouseClick(_pressX, _pressY, global::System.Windows.Forms.MouseButtons.Right);
                form.SimulateMouseUp(_pressX, _pressY, global::System.Windows.Forms.MouseButtons.Right);
            }
        }

        // ------------------------------------------------------------------ HUD

        private static void HudTick()
        {
            try
            {
                bool inGame = DXControl.ActiveScene is GameScene;
                if (inGame != _hudInGame)
                {
                    _hudInGame = inGame;
                    try
                    {
                        HudVisibilityChanged?.Invoke(inGame);
                        if (inGame)
                            HudScaleLabelChanged?.Invoke(IosLayoutMath.FormatUiScaleLabel(Config.UIScalePercent));
                    }
                    catch (Exception e)
                    {
                        IosLog.Exception("hud visibility callback failed", e);
                    }
                }

                if (!inGame)
                {
                    _hudMoveDirection = -1;
                    _hudMoveRun = false;
                    _activeMoveSource = 0;
                    _pendingSkillPickerSlot = 0;
                    _pendingSkillBind = null;
                    _mountToggleRequested = 0;
                    _pickUpRequested = 0;
                    _cycleTargetRequested = 0;
                    _basicAttackRequested = 0;
                    DisplaySpellQueue();
                    _hudOpenRequest = 0;
                    return;
                }

                GameScene game = GameScene.Game;
                if (game == null)
                    return;

                if ((CEnvir.Now - _lastHudStatusAt).TotalMilliseconds > 400)
                {
                    _lastHudStatusAt = CEnvir.Now;
                    UserObject me = MapObject.User;
                    if (me != null)
                    {
                        int magicCount = me.Magics?.Count ?? 0;
                        if (magicCount != _lastLoggedMagicCount)
                        {
                            _lastLoggedMagicCount = magicCount;
                            bool hasMIcon = CEnvir.LibraryList.ContainsKey(LibraryFile.MagicIcon);
                            bool hasMagic = CEnvir.LibraryList.ContainsKey(LibraryFile.Magic);
                            int cellCount = game.MagicBox?.Magics?.Count ?? -1;
                            IosLog.Write($"magics={magicCount} boxCells={cellCount} MIcon={hasMIcon} Magic={hasMagic}");
                            if (magicCount > 0 && game.MagicBox != null && cellCount == 0)
                            {
                                try
                                {
                                    game.MagicBox.CreateTabs();
                                    game.MagicBarBox?.UpdateIcons();
                                    IosLog.Write($"magicBox refreshed -> {game.MagicBox.Magics?.Count ?? -1}");
                                }
                                catch (Exception ex)
                                {
                                    string err = "SAVE_ERR: MagicBox.CreateTabs: " + ex.Message;
                                    IosLog.Write(err);
                                    EmitRuntimeError(err);
                                }
                            }
                            PushHudSkillLabels(me);
                        }

                        try
                        {
                            HudStatusChanged?.Invoke(me.Name ?? string.Empty, me.Level,
                                me.CurrentHP, me.Stats[Stat.Health],
                                me.CurrentMP, me.Stats[Stat.Mana]);
                        }
                        catch (Exception e)
                        {
                            IosLog.Write("hud status push failed: " + e.Message);
                        }
                    }
                }

                if (Interlocked.Exchange(ref _uiScaleCycleRequested, 0) > 0)
                {
                    float previousScale = Math.Clamp(Config.UIScalePercent / 100F, 1F, 3F);
                    Config.UIScalePercent = IosLayoutMath.NextIosUiScalePercent(Config.UIScalePercent);
                    CEnvir.Target?.ApplyUIScale(previousScale);
                    string label = IosLayoutMath.FormatUiScaleLabel(Config.UIScalePercent);
                    Log($"ui scale -> {Config.UIScalePercent}% ({label})");
                    try
                    {
                        HudScaleLabelChanged?.Invoke(label);
                    }
                    catch (Exception e)
                    {
                        IosLog.Write("hud scale push failed: " + e.Message);
                    }
                }

                int open = _hudOpenRequest;
                if (open != 0)
                {
                    _hudOpenRequest = 0;
                    HandleOpenRequest(game, open);
                }

                ProcessHudCombatRequests(game);
                ProcessPendingSkillConfig(game);
                DisplaySpellQueue();

                UserObject user = MapObject.User;
                if (_autoAttack && user != null && user.Dead)
                {
                    ToggleAutoHunt(false);
                }
            }
            catch (Exception e)
            {
                IosLog.Write("hud tick failed: " + e.Message);
            }
        }

        private static void HandleOpenRequest(GameScene game, int open)
        {
            switch (open)
            {
                case 1 when game.InventoryBox != null:
                    game.InventoryBox.Visible = !game.InventoryBox.Visible;
                    if (game.InventoryBox.Visible) game.CenterWindow(game.InventoryBox);
                    break;
                case 2 when game.CharacterBox != null:
                    game.CharacterBox.Visible = !game.CharacterBox.Visible;
                    if (game.CharacterBox.Visible) game.CenterWindow(game.CharacterBox);
                    break;
                case 3 when game.MenuBox != null:
                    game.MenuBox.Visible = !game.MenuBox.Visible;
                    if (game.MenuBox.Visible) game.CenterWindow(game.MenuBox);
                    break;
                case 4 when game.BigPatchBox != null:
                    game.BigPatchBox.Visible = !game.BigPatchBox.Visible;
                    if (game.BigPatchBox.Visible)
                    {
                        game.BigPatchBox.OpenForUser();
                        game.BigPatchBox.BringToFront();
                    }
                    break;
                case 5 when game.BigMapBox != null:
                    game.BigMapBox.Visible = !game.BigMapBox.Visible;
                    if (game.BigMapBox.Visible)
                    {
                        game.BigMapBox.BringToFront();
                        game.CenterWindow(game.BigMapBox);
                    }
                    break;
                case 6 when game.GameStoreBox != null:
                    game.GameStoreBox.Visible = !game.GameStoreBox.Visible;
                    if (game.GameStoreBox.Visible)
                    {
                        game.GameStoreBox.BringToFront();
                        game.CenterWindow(game.GameStoreBox);
                    }
                    break;
                case 7 when game.ExitBox != null:
                    game.ExitBox.Visible = true;
                    game.ExitBox.BringToFront();
                    game.CenterWindow(game.ExitBox);
                    break;
                case 8 when game.ChatTextBox != null:
                    HandleChatRequest(game);
                    break;
                case 9 when game.CompanionBox != null:
                    game.CompanionBox.Visible = !game.CompanionBox.Visible;
                    if (game.CompanionBox.Visible)
                    {
                        game.CompanionBox.BringToFront();
                        game.CenterWindow(game.CompanionBox);
                    }
                    break;
                case 10:
                    SendDKeyMenu(game);
                    break;
                case 11 when game.MagicBox != null:
                    game.MagicBox.Visible = !game.MagicBox.Visible;
                    if (game.MagicBox.Visible)
                    {
                        if (MapObject.User?.Magics?.Count > 0 && game.MagicBox.Magics?.Count == 0)
                            game.MagicBox.CreateTabs();
                        game.MagicBox.BringToFront();
                        game.CenterWindow(game.MagicBox);
                    }
                    break;
                case 12 when game.QuestBox != null:
                    game.QuestBox.Visible = !game.QuestBox.Visible;
                    if (game.QuestBox.Visible)
                    {
                        game.QuestBox.BringToFront();
                        game.CenterWindow(game.QuestBox);
                    }
                    break;
                case 13 when game.CommunicationBox != null:
                    game.CommunicationBox.Visible = !game.CommunicationBox.Visible;
                    if (game.CommunicationBox.Visible)
                    {
                        game.CommunicationBox.BringToFront();
                        game.CenterWindow(game.CommunicationBox);
                    }
                    break;
                case 14 when game.GroupBox != null:
                    game.GroupBox.Visible = !game.GroupBox.Visible;
                    if (game.GroupBox.Visible)
                    {
                        game.GroupBox.BringToFront();
                        game.CenterWindow(game.GroupBox);
                    }
                    break;
                case 15 when game.GuildBox != null:
                    game.GuildBox.Visible = !game.GuildBox.Visible;
                    if (game.GuildBox.Visible)
                    {
                        game.GuildBox.BringToFront();
                        game.CenterWindow(game.GuildBox);
                    }
                    break;
                case 16 when game.RankingBox != null:
                    game.RankingBox.Visible = !game.RankingBox.Visible;
                    if (game.RankingBox.Visible)
                    {
                        game.RankingBox.BringToFront();
                        game.CenterWindow(game.RankingBox);
                    }
                    break;
                case 17 when game.ConfigBox != null:
                    game.ConfigBox.Visible = !game.ConfigBox.Visible;
                    if (game.ConfigBox.Visible)
                    {
                        game.ConfigBox.BringToFront();
                        game.CenterWindow(game.ConfigBox);
                    }
                    break;
            }
        }

        private static void ProcessHudCombatRequests(GameScene game)
        {
            UserObject user = MapObject.User;

            if (Interlocked.Exchange(ref _mountToggleRequested, 0) > 0)
            {
                if (!game.Observer && user != null && !user.Dead &&
                    CEnvir.Now >= user.NextActionTime && user.ActionQueue.Count == 0 &&
                    CEnvir.Now >= user.ServerTime)
                {
                    user.ServerTime = CEnvir.Now.AddSeconds(5);
                    CEnvir.Enqueue(new C.Mount());
                }
            }

            if (Interlocked.Exchange(ref _pickUpRequested, 0) > 0)
            {
                if (!game.Observer && user != null && !user.Dead &&
                    (CEnvir.Now - _lastPickUpAt).TotalMilliseconds >= 250)
                {
                    _lastPickUpAt = CEnvir.Now;
                    CEnvir.Enqueue(new C.PickUp());
                }
            }

            if (Interlocked.Exchange(ref _cycleTargetRequested, 0) > 0)
                CycleNearestMonsterTarget(game, user);

            if (Interlocked.Exchange(ref _basicAttackRequested, 0) > 0)
                ExecuteBasicAttack(game, user);
        }

        private static List<MonsterObject> GetNearbyAliveMonsters(GameScene game, UserObject user, int maxDistance)
        {
            List<MonsterObject> list = new List<MonsterObject>();
            if (game?.MapControl?.Objects == null || user == null)
                return list;

            foreach (MapObject ob in game.MapControl.Objects)
            {
                if (ob is not MonsterObject mob || mob.Dead || mob.CompanionObject != null)
                    continue;
                if (Functions.Distance(user.CurrentLocation, mob.CurrentLocation) > maxDistance)
                    continue;
                list.Add(mob);
            }

            list.Sort((a, b) =>
            {
                int da = Functions.Distance(user.CurrentLocation, a.CurrentLocation);
                int db = Functions.Distance(user.CurrentLocation, b.CurrentLocation);
                int cmp = da.CompareTo(db);
                return cmp != 0 ? cmp : a.ObjectID.CompareTo(b.ObjectID);
            });
            return list;
        }

        private static void CycleNearestMonsterTarget(GameScene game, UserObject user)
        {
            if (game.Observer || user == null)
                return;

            List<MonsterObject> candidates = GetNearbyAliveMonsters(game, user, 12);
            if (candidates.Count == 0)
                return;

            int currentIdx = -1;
            if (game.FocusObject is MonsterObject current)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].ObjectID == current.ObjectID)
                    {
                        currentIdx = i;
                        break;
                    }
                }
            }

            MonsterObject next = candidates[(currentIdx + 1) % candidates.Count];
            game.FocusObject = next;
            MapObject.TargetObject = next;
        }

        private static void ExecuteBasicAttack(GameScene game, UserObject user)
        {
            if (game.Observer || user == null || user.Dead)
                return;

            MonsterObject target = null;
            if (game.FocusObject is MonsterObject focus && !focus.Dead && focus.CompanionObject == null &&
                Functions.Distance(user.CurrentLocation, focus.CurrentLocation) <= 12)
            {
                target = focus;
            }
            else if (MapObject.TargetObject is MonsterObject tgt && !tgt.Dead && tgt.CompanionObject == null &&
                     Functions.Distance(user.CurrentLocation, tgt.CurrentLocation) <= 12)
            {
                target = tgt;
            }
            else
            {
                List<MonsterObject> candidates = GetNearbyAliveMonsters(game, user, 12);
                if (candidates.Count > 0)
                    target = candidates[0];
            }

            if (target == null)
                return;

            game.FocusObject = target;
            MapObject.TargetObject = target;

            MirDirection dir = Functions.DirectionFromPoint(user.CurrentLocation, target.CurrentLocation);
            int distance = Functions.Distance(user.CurrentLocation, target.CurrentLocation);

            if (distance <= 1)
            {
                if (user.Horse != HorseType.None)
                {
                    if (CEnvir.Now >= user.NextActionTime && user.ActionQueue.Count == 0 && CEnvir.Now >= user.ServerTime)
                    {
                        user.ServerTime = CEnvir.Now.AddSeconds(3);
                        CEnvir.Enqueue(new C.Mount());
                    }
                    return;
                }

                if (CEnvir.Now > user.AttackTime)
                    user.AttemptAction(new ObjectAction(MirAction.Attack, dir, user.CurrentLocation, 0, MagicType.None, Element.None));
            }
            else
            {
                TryStep(game, user, dir, true);
            }
        }

        private static void SendDKeyMenu(GameScene game)
        {
            if (game.Observer || CEnvir.Connection == null || CEnvir.Now < _dKeyCooldown)
                return;

            _dKeyCooldown = CEnvir.Now.AddMilliseconds(300);
            if (game.NPCBox != null && game.NPCBox.Visible)
            {
                game.NPCBox.Visible = false;
                return;
            }

            CEnvir.Enqueue(new C.Chat
            {
                Text = "@菜单",
                LinkedItemIndexes = new List<int>(),
            });
        }

        private static void HandleChatRequest(GameScene game)
        {
            DXTextBox chatInput = game.ChatTextBox.TextBox;
            string pending = chatInput?.TextBox?.Text ?? string.Empty;

            if (game.ChatTextBox.Visible && pending.Trim().Length > 0)
            {
                game.ChatTextBox.SubmitText();
                return;
            }

            game.ChatTextBox.Visible = true;
            game.ChatTextBox.BringToFront();
            game.ChatTextBox.OpenChat();
            if (chatInput != null)
                RequestKeyboard(chatInput);
        }

        private static void DisplaySpellQueue()
        {
            GameScene game = GameScene.Game;
            while (_spellQueue.TryDequeue(out int slot))
            {
                if (game != null)
                    TryCastHudSlot(game, slot);
            }
        }

        private static void ProcessPendingSkillConfig(GameScene game)
        {
            if (_pendingSkillBind.HasValue)
            {
                (int slot, int magicInfoIndex) = _pendingSkillBind.Value;
                _pendingSkillBind = null;
                ApplySkillBind(game, slot, magicInfoIndex);
            }

            int pickSlot = Interlocked.Exchange(ref _pendingSkillPickerSlot, 0);
            if (pickSlot >= 1 && pickSlot <= 8)
                OpenSkillPicker(pickSlot);
        }

        private static void ApplySkillBind(GameScene game, int slot, int magicInfoIndex)
        {
            UserObject user = MapObject.User;
            if (user == null || slot < 1 || slot > 8)
                return;

            SpellKey targetKey = (SpellKey)slot;
            int spellSet = game?.MagicBarBox?.SpellSet ?? 1;

            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
            {
                ClientUserMagic magic = pair.Value;
                bool isTarget = magicInfoIndex > 0 && pair.Key.Index == magicInfoIndex;
                SpellKey current = GetMagicSlotKey(magic, spellSet);

                if (isTarget)
                {
                    if (current != targetKey)
                    {
                        SetMagicSlotKey(magic, spellSet, targetKey);
                        EnqueueMagicKey(magic);
                    }
                }
                else if (current == targetKey)
                {
                    SetMagicSlotKey(magic, spellSet, SpellKey.None);
                    EnqueueMagicKey(magic);
                }
            }

            try
            {
                game?.MagicBarBox?.UpdateIcons();
                foreach (KeyValuePair<MagicInfo, MagicCell> cell in game?.MagicBox?.Magics ?? new Dictionary<MagicInfo, MagicCell>())
                    cell.Value.Refresh();
            }
            catch { }

            PushHudSkillLabels(user);
            IosLog.Write($"skill bind slot={slot} set={spellSet} magicIdx={magicInfoIndex}");
        }

        private static void OpenSkillPicker(int slot)
        {
            UserObject user = MapObject.User;
            List<(int Index, string Name)> list = new List<(int Index, string Name)>();

            if (user?.Magics != null)
            {
                foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
                {
                    MagicInfo info = pair.Key;
                    if (info == null || info.Magic == MagicType.None)
                        continue;
                    if (info.School == MagicSchool.Passive)
                        continue;
                    if (info.Magic == MagicType.Swordsmanship || info.Magic == MagicType.SpiritSword ||
                        info.Magic == MagicType.VineTreeDance || info.Magic == MagicType.WillowDance)
                        continue;

                    string name = string.IsNullOrEmpty(info.Name) ? info.Magic.ToString() : info.Name;
                    list.Add((info.Index, name));
                }
            }

            try
            {
                SkillPickerRequested?.Invoke(slot, list.ToArray());
            }
            catch (Exception e)
            {
                IosLog.Write("skill picker callback failed: " + e.Message);
            }
        }

        private static void PushHudSkillLabels(UserObject user)
        {
            string[] labels = { "技1", "技2", "技3", "技4", "技5", "技6", "技7", "技8" };
            int spellSet = GameScene.Game?.MagicBarBox?.SpellSet ?? 1;

            if (user?.Magics != null)
            {
                for (int slot = 1; slot <= 8; slot++)
                {
                    SpellKey key = (SpellKey)slot;
                    ClientUserMagic bound = FindMagicByKey(user, key, spellSet);
                    if (bound?.Info != null && !string.IsNullOrEmpty(bound.Info.Name))
                    {
                        string name = bound.Info.Name.Trim();
                        labels[slot - 1] = name.Length > 2 ? name.Substring(0, 2) : name;
                    }
                }
            }

            try
            {
                HudSkillLabelsChanged?.Invoke(labels);
            }
            catch { }
        }

        private static SpellKey GetMagicSlotKey(ClientUserMagic magic, int spellSet) => spellSet switch
        {
            2 => magic.Set2Key,
            3 => magic.Set3Key,
            4 => magic.Set4Key,
            _ => magic.Set1Key,
        };

        private static void SetMagicSlotKey(ClientUserMagic magic, int spellSet, SpellKey key)
        {
            switch (spellSet)
            {
                case 2: magic.Set2Key = key; break;
                case 3: magic.Set3Key = key; break;
                case 4: magic.Set4Key = key; break;
                default: magic.Set1Key = key; break;
            }
        }

        private static void EnqueueMagicKey(ClientUserMagic magic)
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

        private static ClientUserMagic FindMagicByKey(UserObject user, SpellKey key, int spellSet)
        {
            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
            {
                if (GetMagicSlotKey(pair.Value, spellSet) == key)
                    return pair.Value;
            }

            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in user.Magics)
            {
                ClientUserMagic magic = pair.Value;
                if (magic.Set1Key == key || magic.Set2Key == key || magic.Set3Key == key || magic.Set4Key == key)
                    return magic;
            }

            return null;
        }

        private static bool TryCastHudSlot(GameScene game, int slot)
        {
            UserObject user = MapObject.User;
            if (game == null || user == null)
                return false;

            SpellKey key = (SpellKey)slot;
            int spellSet = game.MagicBarBox?.SpellSet ?? 1;
            ClientUserMagic bound = FindMagicByKey(user, key, spellSet);
            if (bound != null)
            {
                if (GetMagicSlotKey(bound, spellSet) == key)
                    game.UseMagic(key);
                else
                    game.UseMagicByType(bound.Info.Magic);
                return true;
            }

            // No skill bound to this slot yet: open the picker so tapping never feels dead.
            if (slot >= 1 && slot <= 8)
            {
                OpenSkillPicker(slot);
                return false;
            }

            return false;
        }

        // ------------------------------------------------------------------ joystick

        private static void ProcessJoystickInput(GameScene game)
        {
            if (game == null || game.Observer)
                return;

            UserObject user = MapObject.User;
            if (user == null)
                return;

            int direction = _hudMoveDirection;
            if (direction < 0 || user.Dead)
                return;

            if (game.MapControl != null && game.MapControl.AutoWalkActive)
                game.MapControl.CancelWalk();

            if (game.AutoPathRoute != null)
                game.CancelAutoPath();

            if (!game.MoveFrame)
                return;

            if (_hudMoveRun)
                game.CanRun = true;

            TryStep(game, user, (MirDirection)direction, _hudMoveRun);
        }

        private static void TryStep(GameScene game, UserObject user, MirDirection dir, bool run)
        {
            MapControl map = game?.MapControl;
            if (map == null)
                return;

            int steps = 1;
            if (run)
            {
                if (!game.CanRun ||
                    CEnvir.Now < user.NextRunTime ||
                    user.BagWeight > user.Stats[Stat.BagWeight] ||
                    user.WearWeight > user.Stats[Stat.WearWeight])
                {
                    run = false;
                }
                else
                {
                    steps = user.Horse != HorseType.None ? 3 : 2;
                }
            }

            if (!map.CanStep(dir, steps))
            {
                if (steps > 1 && map.CanStep(dir, 1))
                {
                    steps = 1;
                }
                else
                {
                    MirDirection slide = FindSlideDirection(map, dir);
                    if (slide == dir)
                        return;

                    dir = slide;
                    steps = 1;
                }
            }

            user.AttemptAction(new ObjectAction(
                MirAction.Moving,
                dir,
                Functions.Move(user.CurrentLocation, dir, steps),
                steps,
                MagicType.None));
        }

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
    }
}

namespace Client
{
    /// <summary>
    /// The desktop entry point in Client/Program.cs is intentionally excluded from
    /// the iOS build. TargetForm still asks it to invalidate UI textures, so keep
    /// that host helper here, in the same Client assembly.
    /// </summary>
    internal static class Program
    {
        internal static void InvalidateUiRenderCaches()
        {
            HashSet<Client.Controls.DXControl> visited = new HashSet<Client.Controls.DXControl>();
            InvalidateControlTree(Client.Controls.DXControl.ActiveScene, visited, true);

            foreach (Client.Controls.DXControl messageBox in Client.Controls.DXControl.MessageBoxList.ToArray())
                InvalidateControlTree(messageBox, visited, true);

            InvalidateControlTree(Client.Controls.DXControl.MouseControl, visited, true);
            InvalidateControlTree(Client.Controls.DXControl.FocusControl, visited, true);
            InvalidateControlTree(Client.Controls.DXControl.DebugLabel, visited, true);
            InvalidateControlTree(Client.Controls.DXControl.HintLabel, visited, true);
            InvalidateControlTree(Client.Controls.DXControl.PingLabel, visited, true);
        }

        private static void InvalidateControlTree(Client.Controls.DXControl control, HashSet<Client.Controls.DXControl> visited, bool skipWorld)
        {
            if (control == null || !visited.Add(control))
                return;

            if (skipWorld && control is Client.Scenes.Views.MapControl)
                return;

            control.DisposeTexture();

            foreach (Client.Controls.DXControl child in control.Controls.ToArray())
                InvalidateControlTree(child, visited, skipWorld);
        }
    }
}

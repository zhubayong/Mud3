using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Shared.Rendering.SilkVulkan;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZirconDroidApp
{
    [Activity(
        Label = "Mir3",
        MainLauncher = true,
        ScreenOrientation = ScreenOrientation.Landscape,
        // 键盘弹起时平移窗口而不是 resize：Vulkan 交换链绑在 Surface 尺寸上，
        // 一旦窗口被压缩会触发 surfaceChanged 重建，代价比平移大得多。
        WindowSoftInputMode = SoftInput.AdjustPan,
        Theme = "@android:style/Theme.Black.NoTitleBar.Fullscreen")]
    public class MainActivity : Activity, ISurfaceHolderCallback
    {
        [DllImport("android", EntryPoint = "ANativeWindow_fromSurface", SetLastError = true)]
        private static extern IntPtr ANativeWindow_fromSurface(IntPtr env, IntPtr surface);

        private FrameLayout _root;
        private SurfaceView _surfaceView;
        private LinearLayout _overlay;
        private TextView _titleView;
        private TextView _statusView;
        private TextView _detailView;
        private ProgressBar _progressBar;
        private Button _retryButton;

        // ---- 启动期整包更新 ----
        private Button _updateNowButton;
        private Button _laterButton;
        private Button _manualDownloadButton;
        private volatile bool _updateCheckingOrRunning;
        private volatile bool _installRunning;
        private volatile bool _waitingInstallPermission;
        private string _pendingInstallApkPath;
        private UpdateInfo _pendingUpdateInfo;
        private long _initialVersionCode;

        // ---- 移动端 HUD ----
        private FrameLayout _hud;
        private JoystickView _joystick;
        private HudStatBar _hpBar;
        private HudStatBar _mpBar;
        private TextView _hudName;
        private TextView _hudLevel;
        private TextView _hudPerf;
        private volatile bool _hudActive;
        // 头像/名字/等级/血蓝这几块在客户端对话框打开时要整块让位（见 HudStatsHidden）
        private readonly System.Collections.Generic.List<View> _statViews = new System.Collections.Generic.List<View>();
        private readonly System.Collections.Generic.List<HudHit> _hudHits = new System.Collections.Generic.List<HudHit>();

        private sealed class HudHit
        {
            public RectF Bounds;
            public Action Action;
            public Action LongAction;   // 长按（450ms）触发；为 null 表示按下即触发
            public HudButtonView View;
        }

        private Thread _gameThread;
        private int _gameStarted;

        private volatile bool _bootstrapDone;
        private volatile bool _surfaceReady;

        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            AndroidHost.Log("OnCreate enter, version=" + AppVersionName());
            AndroidHost.FatalReporter = ex => ShowFatal(ex);
            AndroidHost.ExitHandler = () => FinishGame();
            AndroidHost.CaptureContext(Assets, FilesDir?.Path);

            // Surface the renderer's swapchain/presentation decisions in device logs.
            VulkanHost.Log = AndroidHost.Log;

            try
            {
                _root = new FrameLayout(this);

                _surfaceView = new SurfaceView(this);
                _surfaceView.Holder.AddCallback(this);
                _surfaceView.Touch += OnSurfaceTouch;
                _root.AddView(_surfaceView, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                BuildOverlay();
                _root.AddView(_overlay, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                BuildHud();
                _root.AddView(_hud, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                BuildImeInput();

                AndroidHost.HudVisibilityChanged = visible => RunOnUiThread(() => SetHudActive(visible));
                AndroidHost.HudStatusChanged = (name, level, hp, hpMax, mp, mpMax) => RunOnUiThread(() =>
                {
                    if (_hudName != null && _hudName.Text != name) _hudName.Text = name;
                    if (_hudLevel != null) _hudLevel.Text = "Lv." + level;
                    _hpBar?.SetValue(hp, hpMax);
                    _mpBar?.SetValue(mp, mpMax);
                });

                AndroidHost.HudStatsHidden = hidden => RunOnUiThread(() =>
                {
                    // 客户端对话框（NPC 对话/商店/修理）贴在左上角，HUD 统计块整块让位
                    var state = hidden ? ViewStates.Gone : ViewStates.Visible;
                    for (int i = 0; i < _statViews.Count; i++)
                    {
                        if (_statViews[i].Visibility != state) _statViews[i].Visibility = state;
                    }
                });

                AndroidHost.KeyboardRequested = (show, text) => RunOnUiThread(() => ShowKeyboard(show, text));

                AndroidHost.HudPerfChanged = (fps, heapMb, heapMaxMb) => RunOnUiThread(() =>
                {
                    if (_hudPerf == null) return;
                    string text = fps + " FPS · " + heapMb + "/" + heapMaxMb + "M";
                    if (_hudPerf.Text != text) _hudPerf.Text = text;   // 值不变就不重绘
                });

                SetContentView(_root);

                // 键盘弹起时窗口不 resize（交换链会重建），所以底部被键盘盖住的区域要靠渲染层
                // 让出来：把 IME 高度交给 VulkanHost，视口会把客户端底边抬到键盘上沿，
                // 底下的空白条正好留给虚拟键盘。
                _root.SetOnApplyWindowInsetsListener(new ImeInsetsListener(this));
                _root.RequestApplyInsets();

                Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

            // 键盘浮在画面之上而不是把窗口顶走：Vulkan 交换链绑在 Surface 尺寸上，
            // 窗口一被 resize 就会重建。API 30+ 用 AdjustNothing，低版本退化为 AdjustPan。
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                Window?.SetSoftInputMode(SoftInput.AdjustNothing);
            else
                Window?.SetSoftInputMode(SoftInput.AdjustPan);

                Updater.InstallResultReceived += OnInstallResult;
                _initialVersionCode = AppVersionCode();
                CheckUpdateThenBootstrap();
            }
            catch (Exception e)
            {
                AndroidHost.ReportFatal(e, "OnCreate");
            }
        }

        // ------------------------------------------------------------------ 生命周期：权限回跳 / 安装后续接

        protected override void OnResume()
        {
            base.OnResume();

            try
            {
                long currentVersionCode = AppVersionCode();

                // 覆盖安装成功后系统通常会杀进程；万一没杀，这里清掉临时包，避免下次误装旧版
                if (_initialVersionCode > 0 && currentVersionCode > _initialVersionCode)
                {
                    Updater.CleanupStaleCache(this, currentVersionCode);
                    _updateCheckingOrRunning = false;
                    _waitingInstallPermission = false;
                    return;
                }

                // 从「安装未知应用」设置页返回：已授权就自动续接安装
                if (_waitingInstallPermission && !string.IsNullOrEmpty(_pendingInstallApkPath) &&
                    PackageManager.CanRequestPackageInstalls())
                {
                    _waitingInstallPermission = false;
                    BeginInstall(_pendingInstallApkPath);
                }
            }
            catch (Exception e)
            {
                AndroidHost.Log("OnResume update resume failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ 软键盘输入
        //
        // 游戏客户端的输入框是 WinForms TextBox 的 shim（纯内存对象，没有输入法通路），
        // 所以点进登录框打不出字。这里用一个 1x1 的透明 EditText 承载输入法：
        // 文本变化后交给游戏线程，由它写回当前活动的 DXTextBox。

        private EditText _imeInput;
        private InputMethodManager _ime;
        private bool _imeSyncing;

        private void BuildImeInput()
        {
            _ime = (InputMethodManager)GetSystemService(InputMethodService);

            _imeInput = new EditText(this)
            {
                Background = null,
                // Alpha 必须可见（0 会让系统认为视图不可见而拒绝弹 IME），
                // 这里用极小尺寸 + 透明文字藏在左上角。
                Alpha = 0.01F,
                Focusable = true,
                FocusableInTouchMode = true,
                ShowSoftInputOnFocus = true,
            };
            _imeInput.SetSingleLine(true);
            _imeInput.SetTextColor(Color.Transparent);
            _imeInput.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
            _imeInput.ImeOptions = (ImeAction)((int)ImeAction.Done
                | (int)ImeFlags.NoExtractUi
                | (int)ImeFlags.NoFullscreen);

            _imeInput.AfterTextChanged += (s, e) =>
            {
                AndroidHost.Log($"ime text changed len={_imeInput.Text?.Length ?? 0} sync={_imeSyncing}");
                if (_imeSyncing) return;
                AndroidHost.OnSoftKeyboardText(_imeInput.Text);
            };

            _root.AddView(_imeInput, new FrameLayout.LayoutParams(4, 4));
        }

        private void ShowKeyboard(bool show, string initialText)
        {
            if (_imeInput == null || _ime == null)
                return;

            _imeSyncing = true;
            try
            {
                if (show)
                {
                    _imeInput.Text = initialText ?? string.Empty;
                    _imeInput.SetSelection(_imeInput.Text?.Length ?? 0);
                    _imeInput.RequestFocus();

                    if (!_ime.IsActive)
                        _ime.ShowSoftInput(_imeInput, ShowFlags.Implicit);

                    // 部分机型（含模拟器）Implicit 不够，再强制一次；重复调用无副作用
                    _ime.ShowSoftInput(_imeInput, ShowFlags.Forced);
                    AndroidHost.Log("keyboard show: requested, focus=" + _imeInput.IsFocused + " visible=" + _imeInput.IsShown + " winFocus=" + _imeInput.HasWindowFocus);
                }
                else
                {
                    _imeInput.ClearFocus();
                    _ime.HideSoftInputFromWindow(_imeInput.WindowToken, HideSoftInputFlags.None);
                }
            }
            catch (Exception ex)
            {
                AndroidHost.Log("keyboard toggle failed: " + ex.Message);
            }
            finally
            {
                _imeSyncing = false;
            }
        }

        // ------------------------------------------------------------------ 键盘占位

        /// <summary>
        /// 把输入法占用的底部高度告诉渲染层。窗口用 AdjustNothing 保持不 resize（否则交换链重建），
        /// 因此键盘是"浮"在画面上的；只有让视口收缩，登录栏才不会被压在键盘底下。
        /// </summary>
        private sealed class ImeInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
        {
            private readonly MainActivity _activity;

            public ImeInsetsListener(MainActivity activity)
            {
                _activity = activity;
            }

            public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
            {
                _activity.ApplyImeInset(insets);
                return insets;
            }
        }

        private void ApplyImeInset(WindowInsets insets)
        {
            if (insets == null) return;

            int imeBottom = 0;
            int navBottom = 0;
            int systemBottom = 0;

            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
                    imeBottom = insets.GetInsets(WindowInsets.Type.Ime()).Bottom;
                    navBottom = insets.GetInsets(WindowInsets.Type.NavigationBars()).Bottom;
                    systemBottom = insets.GetInsets(WindowInsets.Type.SystemBars()).Bottom;
                }
                else
                {
#pragma warning disable CS0618, CA1422
                    imeBottom = insets.SystemWindowInsetBottom;
#pragma warning restore CS0618, CA1422
                }
            }
            catch { }

            // 键盘和导航条都要让：登录条贴在 1024x768 客户区最底部，
            // 不把这两块高度扣掉，最后一行就会被手势条/键盘压住。
            int bottom = Math.Max(imeBottom, Math.Max(navBottom, systemBottom));
            if (bottom < 0) bottom = 0;

            if (bottom == VulkanHost.BottomInset) return;

            VulkanHost.BottomInset = bottom;
            AndroidHost.Log($"inset bottom={bottom} (ime={imeBottom} nav={navBottom} sysBars={systemBottom})");
        }

        // ------------------------------------------------------------------ 资源下载界面

        private void BuildOverlay()
        {
            _overlay = new LinearLayout(this) { Orientation = Orientation.Vertical };
            _overlay.SetGravity(GravityFlags.Center);
            _overlay.SetBackgroundColor(Color.ParseColor("#F0000000"));
            _overlay.SetPadding(Dp(48), Dp(32), Dp(48), Dp(32));

            _titleView = new TextView(this)
            {
                Text = "MUD3",
                TextSize = 30,
                Gravity = GravityFlags.Center,
            };
            _titleView.SetTextColor(Color.ParseColor("#F2C14E"));
            _overlay.AddView(_titleView);

            _statusView = new TextView(this)
            {
                Text = "正在检查游戏资源...",
                TextSize = 16,
                Gravity = GravityFlags.Center,
            };
            _statusView.SetTextColor(Color.White);
            _statusView.SetPadding(0, Dp(18), 0, Dp(10));
            _overlay.AddView(_statusView);

            _progressBar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max = 1000,
            };
            _overlay.AddView(_progressBar, new LinearLayout.LayoutParams(Dp(420), Dp(10)));

            _detailView = new TextView(this)
            {
                Text = "",
                TextSize = 13,
                Gravity = GravityFlags.Center,
            };
            _detailView.SetTextColor(Color.ParseColor("#C8C8C8"));
            _detailView.SetPadding(0, Dp(10), 0, 0);
            _overlay.AddView(_detailView);

            _retryButton = new Button(this) { Text = "重试", Visibility = ViewStates.Gone };
            _retryButton.Click += (s, e) =>
            {
                _retryButton.Visibility = ViewStates.Gone;
                _progressBar.Visibility = ViewStates.Visible;
                StartBootstrap();
            };
            _overlay.AddView(_retryButton, new LinearLayout.LayoutParams(Dp(140), ViewGroup.LayoutParams.WrapContent));

            // 启动期更新提示的按钮栏：默认整条隐藏，发现新版本时才由 ShowUpdatePrompt 打开
            LinearLayout updateButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            updateButtons.SetGravity(GravityFlags.Center);

            _updateNowButton = new Button(this) { Text = "立即更新", Visibility = ViewStates.Gone };
            _laterButton = new Button(this) { Text = "稍后", Visibility = ViewStates.Gone };
            _manualDownloadButton = new Button(this) { Text = "手动下载", Visibility = ViewStates.Gone };

            _updateNowButton.Click += (s, e) =>
            {
                if (_pendingUpdateInfo != null)
                    StartApkDownloadAndInstall(_pendingUpdateInfo);
            };
            _laterButton.Click += (s, e) =>
            {
                HideUpdateButtons();
                StartBootstrap();
            };
            _manualDownloadButton.Click += (s, e) => OpenManualDownload();

            updateButtons.AddView(_updateNowButton, new LinearLayout.LayoutParams(Dp(150), ViewGroup.LayoutParams.WrapContent));
            updateButtons.AddView(_laterButton, new LinearLayout.LayoutParams(Dp(110), ViewGroup.LayoutParams.WrapContent));
            updateButtons.AddView(_manualDownloadButton, new LinearLayout.LayoutParams(Dp(150), ViewGroup.LayoutParams.WrapContent));
            _overlay.AddView(updateButtons);
        }

        private int Dp(int value) => (int)(value * Resources.DisplayMetrics.Density);

        private void StartBootstrap()
        {
            HideUpdateButtons();
            _progressBar.Visibility = ViewStates.Visible;
            _progressBar.Progress = 0;
            _statusView.Text = "正在检查游戏资源...";
            _detailView.Text = "";

            DataBootstrap.FilesDir = FilesDir?.Path;

            long lastSampleBytes = 0;
            DateTime lastSampleAt = DateTime.UtcNow;
            double lastSpeed = 0;

            DataBootstrap.StatusChanged = status => RunOnUiThread(() => _statusView.Text = status);
            DataBootstrap.ProgressChanged = (done, total, files, totalFiles) => RunOnUiThread(() =>
            {
                int percent = total <= 0 ? 0 : (int)Math.Min(1000, done * 1000L / total);
                _progressBar.Progress = percent;

                DateTime now = DateTime.UtcNow;
                double elapsed = (now - lastSampleAt).TotalSeconds;
                if (elapsed >= 1)
                {
                    lastSpeed = Math.Max(0, done - lastSampleBytes) / elapsed;
                    lastSampleBytes = done;
                    lastSampleAt = now;
                }

                string downloaded = DataBootstrap.SizeText(Math.Min(done, total));
                string totalText = DataBootstrap.SizeText(total);
                string speedText = lastSpeed > 0 ? "   " + DataBootstrap.SizeText((long)lastSpeed) + "/s" : "";

                _detailView.Text = totalFiles > 0
                    ? $"{files}/{totalFiles} 个文件   {downloaded} / {totalText}{speedText}   {percent / 10.0:0.0}%"
                    : $"{downloaded} / {totalText}";
            });

            Thread thread = new Thread(() =>
            {
                bool ok = DataBootstrap.Run();

                RunOnUiThread(() =>
                {
                    if (!ok)
                    {
                        _statusView.Text = DataBootstrap.Failure ?? "资源准备失败";
                        _detailView.Text = "请检查网络与存储空间后重试";
                        _progressBar.Visibility = ViewStates.Gone;
                        _retryButton.Visibility = ViewStates.Visible;
                        return;
                    }

                    _bootstrapDone = true;
                    _root.RemoveView(_overlay);
                    AndroidHost.Log($"bootstrap done (skipped={DataBootstrap.Skipped}), starting game when surface is ready");
                    TryStartGame();
                });
            })
            { IsBackground = true, Name = "data-bootstrap" };

            thread.Start();
        }

        // ------------------------------------------------------------------ 启动期整包更新

        /// <summary>
        /// 先查 version.json 再决定进素材检查还是弹更新框。
        /// 检查失败/超时都静默落到 StartBootstrap()，不阻断进游戏。
        /// </summary>
        private void CheckUpdateThenBootstrap()
        {
            // 检查更新也要复用 download.json 的逻辑，先把私有目录注入给 DataBootstrap
            DataBootstrap.FilesDir = FilesDir?.Path;

            long localVersionCode = _initialVersionCode;

            Thread thread = new Thread(() =>
            {
                UpdateCheckResult result;

                try
                {
                    result = Updater.CheckAsync(localVersionCode).GetAwaiter().GetResult();
                }
                catch (Exception e)
                {
                    AndroidHost.Log("update check crashed: " + e);
                    result = null;
                }

                RunOnUiThread(() =>
                {
                    if (result != null && result.Status == UpdateCheckStatus.Available && result.Info != null)
                    {
                        _pendingUpdateInfo = result.Info;
                        ShowUpdatePrompt(result.Info);
                        return;
                    }

                    if (result != null && result.Status == UpdateCheckStatus.FailedSkipped)
                        AndroidHost.Log("update check skipped: " + result.Error);

                    StartBootstrap();
                });
            })
            { IsBackground = true, Name = "update-check" };

            thread.Start();
        }

        private void ShowUpdatePrompt(UpdateInfo info)
        {
            _updateCheckingOrRunning = false;

            _progressBar.Visibility = ViewStates.Gone;
            _retryButton.Visibility = ViewStates.Gone;
            _titleView.Text = "发现新版本";
            _statusView.Text = Truncate(info.versionName, 32) + "（" + DataBootstrap.SizeText(info.size) + "）";
            _detailView.Text = Truncate(string.IsNullOrWhiteSpace(info.notes) ? "建议更新到最新版本" : info.notes, 200);

            _updateNowButton.Visibility = ViewStates.Visible;
            _updateNowButton.Enabled = true;
            _laterButton.Visibility = info.IsMandatory ? ViewStates.Gone : ViewStates.Visible;
            _laterButton.Enabled = true;
            _manualDownloadButton.Visibility = ViewStates.Gone;

            AndroidHost.Log($"update prompt: v{info.versionCode} ({info.versionName}) mandatory={info.IsMandatory} size={info.size}");
        }

        private void HideUpdateButtons()
        {
            _updateNowButton.Visibility = ViewStates.Gone;
            _laterButton.Visibility = ViewStates.Gone;
            _manualDownloadButton.Visibility = ViewStates.Gone;
        }

        private void StartApkDownloadAndInstall(UpdateInfo info)
        {
            if (info == null || _updateCheckingOrRunning)
                return;

            // 防重入：连续点「立即更新」只跑一条下载线程
            _updateCheckingOrRunning = true;
            _updateNowButton.Enabled = false;
            _laterButton.Enabled = false;
            _manualDownloadButton.Visibility = ViewStates.Gone;
            _retryButton.Visibility = ViewStates.Gone;
            _progressBar.Visibility = ViewStates.Visible;
            _progressBar.Progress = 0;
            _statusView.Text = "正在准备下载更新包...";
            _detailView.Text = "";

            string cachedApk;
            if (Updater.HasVerifiedCachedApk(this, info, out cachedApk))
            {
                _pendingInstallApkPath = cachedApk;
                BeginInstall(cachedApk);
                return;
            }

            long partBytes = 0;
            try
            {
                string partPath = System.IO.Path.Combine(CacheDir?.AbsolutePath ?? FilesDir?.Path ?? ".", "update.apk.part");
                if (System.IO.File.Exists(partPath))
                    partBytes = new System.IO.FileInfo(partPath).Length;
            }
            catch
            {
                partBytes = 0;
            }

            long availableBytes;
            long requiredBytes;
            if (!Updater.HasEnoughSpace(this, info.size, partBytes, out availableBytes, out requiredBytes))
            {
                ShowUpdateError("存储空间不足：需要 " + DataBootstrap.SizeText(requiredBytes) + "，可用 " + DataBootstrap.SizeText(availableBytes));
                return;
            }

            Thread thread = new Thread(() =>
            {
                try
                {
                    string apkPath = Updater.DownloadApkAsync(
                        this,
                        info,
                        (done, total) => RunOnUiThread(() =>
                        {
                            if (total <= 0)
                                return;

                            int percent = (int)Math.Min(1000, done * 1000L / total);
                            _progressBar.Progress = percent;
                            _detailView.Text = DataBootstrap.SizeText(Math.Min(done, total)) + " / " + DataBootstrap.SizeText(total)
                                + "   " + (percent / 10.0).ToString("0.0") + "%";
                        }),
                        status => RunOnUiThread(() => _statusView.Text = status)).GetAwaiter().GetResult();

                    _pendingInstallApkPath = apkPath;
                    RunOnUiThread(() => BeginInstall(apkPath));
                }
                catch (Exception e)
                {
                    AndroidHost.Log("update download failed: " + e);
                    RunOnUiThread(() => ShowUpdateError("更新包下载失败：" + e.Message));
                }
            })
            { IsBackground = true, Name = "apk-update-download" };

            thread.Start();
        }

        private void BeginInstall(string apkPath)
        {
            // R1-02：下载完成、权限页返回、用户再点「立即更新」都可能同时走到这里。
            // 用独立门闸而不是复用 _updateCheckingOrRunning——缓存直装路径在调用前
            // 已经把它置 true，复用会被自己挡住。
            if (_installRunning)
            {
                AndroidHost.Log("install already running, ignore duplicate request");
                return;
            }

            _installRunning = true;
            _updateCheckingOrRunning = true;
            _updateNowButton.Enabled = false;
            _laterButton.Enabled = false;

            _statusView.Text = "正在准备安装...";
            _detailView.Text = "";

            Thread thread = new Thread(() =>
            {
                InstallTriggerResult result = Updater.TryInstallApk(this, apkPath);

                RunOnUiThread(() =>
                {
                    switch (result)
                    {
                        case InstallTriggerResult.PermissionRequired:
                            _waitingInstallPermission = true;
                            _pendingInstallApkPath = apkPath;

                            // 用户可能从设置页直接返回而没授权：恢复按钮，允许再点一次重试
                            _installRunning = false;
                            _updateCheckingOrRunning = false;
                            _updateNowButton.Enabled = true;
                            _laterButton.Enabled = true;

                            _statusView.Text = "请允许「Mir3」安装未知应用，返回后自动继续";
                            _detailView.Text = "系统设置 → 安装未知应用 → 允许来自此来源";
                            OpenUnknownSourcesSettings();
                            break;

                        case InstallTriggerResult.Failed:
                            _installRunning = false;
                            ShowUpdateError("启动系统安装器失败，请点「手动下载」用浏览器安装");
                            break;

                        default:
                            _statusView.Text = "已提交安装，请在系统弹窗中确认...";
                            break;
                    }
                });
            })
            { IsBackground = true, Name = "apk-update-install" };

            thread.Start();
        }

        private void OpenUnknownSourcesSettings()
        {
            try
            {
                Intent intent = new Intent(Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + PackageName));
                intent.AddFlags(ActivityFlags.NewTask);
                StartActivity(intent);
            }
            catch (Exception e)
            {
                AndroidHost.Log("open unknown sources settings failed: " + e.Message);
                _detailView.Text = "请手动到系统设置里允许「Mir3」安装未知应用";
            }
        }

        private void OpenManualDownload()
        {
            try
            {
                if (_pendingUpdateInfo == null || string.IsNullOrWhiteSpace(_pendingUpdateInfo.ResolvedApkUrl))
                    return;

                Intent intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(_pendingUpdateInfo.ResolvedApkUrl));
                intent.AddFlags(ActivityFlags.NewTask);
                StartActivity(intent);
            }
            catch (Exception e)
            {
                AndroidHost.Log("open manual download failed: " + e.Message);
            }
        }

        private void ShowUpdateError(string text)
        {
            _installRunning = false;
            _updateCheckingOrRunning = false;
            _progressBar.Visibility = ViewStates.Gone;
            _retryButton.Visibility = ViewStates.Gone;
            _statusView.Text = text;
            _detailView.Text = "可重试下载，或点「手动下载」用浏览器安装";

            _updateNowButton.Visibility = ViewStates.Visible;
            _updateNowButton.Enabled = true;
            _laterButton.Enabled = true;
            _laterButton.Visibility = (_pendingUpdateInfo != null && _pendingUpdateInfo.IsMandatory) ? ViewStates.Gone : ViewStates.Visible;
            _manualDownloadButton.Visibility = ViewStates.Visible;
        }

        private void OnInstallResult(int status, string message, string apkPath)
        {
            RunOnUiThread(() =>
            {
                try
                {
                    if (status == (int)PackageInstallStatus.PendingUserAction)
                    {
                        _statusView.Text = "请在系统弹窗中确认安装";
                        return;
                    }

                    if (status == (int)PackageInstallStatus.Success)
                    {
                        _updateCheckingOrRunning = true;
                        _statusView.Text = "安装完成，应用即将重启";
                        _detailView.Text = "游戏素材与账号配置会保留";
                        return;
                    }

                    string reason = MapInstallStatus(status);
                    if (!string.IsNullOrWhiteSpace(message))
                        reason += "：" + message;

                    _installRunning = false;
                    ShowUpdateError("安装失败（" + reason + "）");
                }
                catch (Exception e)
                {
                    AndroidHost.Log("handle install result failed: " + e.Message);
                }
            });
        }

        private static string MapInstallStatus(int status)
        {
            if (status == (int)PackageInstallStatus.FailureIncompatible)
                return "INSTALL_FAILED_UPDATE_INCOMPATIBLE（签名或版本不兼容，旧 Debug 版需先卸载一次）";
            if (status == (int)PackageInstallStatus.FailureBlocked)
                return "INSTALL_FAILED_BLOCKED";
            if (status == (int)PackageInstallStatus.FailureAborted)
                return "INSTALL_FAILED_ABORTED";
            if (status == (int)PackageInstallStatus.FailureInvalid)
                return "INSTALL_FAILED_INVALID_APK";
            if (status == (int)PackageInstallStatus.FailureConflict)
                return "INSTALL_FAILED_CONFLICTING_PROVIDER";
            if (status == (int)PackageInstallStatus.FailureStorage)
                return "INSTALL_FAILED_INSUFFICIENT_STORAGE";
            if (status == (int)PackageInstallStatus.FailureTimeout)
                return "安装超时";
            return "INSTALL_FAILED（错误码 " + status + "）";
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return value.Length <= maxLength ? value : value.Substring(0, maxLength) + "…";
        }

        // ------------------------------------------------------------------ 游戏启动

        private void TryStartGame()
        {
            if (!_bootstrapDone || !_surfaceReady)
                return;

            if (Interlocked.CompareExchange(ref _gameStarted, 1, 0) != 0)
                return;

            _gameThread = new Thread(AndroidHost.RunGame) { IsBackground = true, Name = "zircon-game" };
            _gameThread.Start();
        }

        private string AppVersionName()
        {
            try
            {
                return PackageManager.GetPackageInfo(PackageName, 0).VersionName;
            }
            catch
            {
                return "?";
            }
        }

        private long AppVersionCode()
        {
            try
            {
                PackageInfo packageInfo = PackageManager.GetPackageInfo(PackageName, 0);

                // API 26/27 没有 LongVersionCode（直接调用会 NoSuchMethodError），必须按版本分支
                if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
                    return packageInfo.LongVersionCode;

#pragma warning disable CS0618
                return packageInfo.VersionCode;
#pragma warning restore CS0618
            }
            catch (Exception e)
            {
                AndroidHost.Log("AppVersionCode failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// 系统返回键：游戏内先弹"退出游戏"确认框（误触一下直接掉线太亏），登录/选角界面照常退出。
        /// </summary>
        public override void OnBackPressed()
        {
            if (AndroidHost.IsInGame)
            {
                AndroidHost.RequestOpen(7);
                return;
            }

            base.OnBackPressed();
        }

        /// <summary>
        /// 客户端退出（ESC 菜单「退出游戏」）时由游戏线程回调：把 Activity 收掉回到桌面。
        /// 以前只停消息循环不收 Activity，屏幕就定格在最后一帧，看起来像卡死，只能强退。
        /// </summary>
        private void FinishGame()
        {
            RunOnUiThread(() =>
            {
                try
                {
                    _hudActive = false;

                    if (!IsFinishing)
                    {
                        AndroidHost.Log("finish activity (exit game)");
                        FinishAndRemoveTask();
                    }
                }
                catch (Exception e)
                {
                    AndroidHost.Log("FinishGame failed: " + e);
                }
            });
        }

        private void ShowFatal(Exception e)

        {
            RunOnUiThread(() =>
            {
                try
                {
                    string text = e?.ToString() ?? "unknown";
                    if (text.Length > 2000)
                        text = text.Substring(0, 2000);

                    // 现场排查用：标题带版本号（区分装的是哪一版），正文末尾附日志路径
                    // （外部存储，不需要 adb 就能用文件管理器取出来发回来）。
                    text += "\n\n版本: " + AppVersionName() +
                            "\n日志: /sdcard/Android/data/com.strata.mud3/files/zircon-startup.log";

                    new AlertDialog.Builder(this)
                        .SetTitle("Mir3 startup failed")
                        .SetMessage(text)
                        .SetPositiveButton("OK", (s, a) => Finish())
                        .Show();
                }
                catch (Exception ex2)
                {
                    AndroidHost.Log("ShowFatal failed: " + ex2);
                }
            });
        }

        private void OnSurfaceTouch(object sender, View.TouchEventArgs e)
        {
            if (e.Event == null)
                return;

            try
            {
                MotionEvent ev = e.Event;

                // 摇杆按住时，交给游戏的必须是"另一根手指"：
                // 否则 ev.GetX() 取到的是 index 0（很可能正是摇杆那根），点怪/点地会跳到摇杆位置。
                int index = 0;
                if (_joystick != null && _joystick.HasPointer)
                {
                    int joystickId = _joystick.PointerId;
                    bool found = false;

                    for (int i = 0; i < ev.PointerCount; i++)
                    {
                        if (ev.GetPointerId(i) == joystickId) continue;
                        index = i;
                        found = true;
                        break;
                    }

                    if (!found) return;   // 只剩摇杆手指，不往游戏里送
                }

                AndroidHost.OnTouch((int)ev.ActionMasked, ev.GetX(index), ev.GetY(index));
            }
            catch (Exception ex)
            {
                AndroidHost.Log("touch dispatch failed: " + ex.Message);
            }

            e.Handled = true;
        }

        // ------------------------------------------------------------------ 移动端 HUD

        /// <summary>
        /// 原生 View 层做 HUD：设备分辨率下清晰、天然支持多点触控、不和 1024×768 的游戏画布抢渲染。
        /// 触摸不走 View 的事件链，全部由 DispatchTouchEvent 按几何命中转发（见 TapHudAt），
        /// 这样没被 HUD 命中的点仍然照原样落给 SurfaceView 的"单指当鼠标"逻辑。
        /// </summary>
        private void BuildHud()
        {
            int sw = Resources.DisplayMetrics.WidthPixels;
            int sh = Resources.DisplayMetrics.HeightPixels;

            _hud = new FrameLayout(this) { Visibility = ViewStates.Gone };

            // 游戏线程 → UI 线程的浮动提示（技能键没反应、绑定切换等）
            AndroidHost.ToastRequested = ShowToast;

            // 左下：虚拟摇杆（压在左侧黑边上，尽量不吃游戏画面）
            int joystickSize = Math.Min((int)(sh * 0.38), Dp(150));
            _joystick = new JoystickView(this);
            _joystick.DirectionChanged = direction => AndroidHost.SetMoveDirection(direction);
            _joystick.RunChanged = running => AndroidHost.SetMoveRunning(running);

            var joystickParams = new FrameLayout.LayoutParams(joystickSize, joystickSize)
            {
                Gravity = GravityFlags.Left | GravityFlags.Bottom,
                LeftMargin = Dp(10),
                BottomMargin = Dp(10),
            };
            _hud.AddView(_joystick, joystickParams);

            // 右下：4 个技能键沿四分之一圆弧排布（180° 左 → 270° 上）
            int skillSize = Dp(52);
            float ring = Dp(88);
            float centerX = sw - Dp(52);
            float centerY = sh - Dp(52);

            for (int i = 0; i < 4; i++)
            {
                int slot = i + 1;
                double angle = (180 + i * 30) * Math.PI / 180.0;
                float cx = centerX + (float)Math.Cos(angle) * ring;
                float cy = centerY + (float)Math.Sin(angle) * ring;

                AddHudButton("技" + slot, "", skillSize, cx, cy, Color.Argb(155, 38, 30, 22),
                    Color.Argb(210, 200, 165, 90),
                    () => AndroidHost.RequestSpell(slot),
                    () => AndroidHost.RequestCycleSpell(slot));
            }

            // 右下角：包（背包）+ 商（游戏商店）并排，商铺固定在包的左边。
            // PC 端商铺按钮挂在 MainPanel 右上角（x=972），安卓已经把整个 MainPanel 藏掉，
            // 用户反馈"商铺被截取无法显示"，所以这里给原生入口。
            AddHudButton("包", "", Dp(50), sw - Dp(32), sh - Dp(40), Color.Argb(160, 46, 36, 26),
                Color.Argb(215, 210, 175, 100), () => AndroidHost.RequestOpen(1));
            AddHudButton("商", "", Dp(46), sw - Dp(88), sh - Dp(40), Color.Argb(160, 40, 48, 34),
                Color.Argb(215, 150, 200, 140), () => AndroidHost.RequestOpen(6));

            // 右侧竖排功能键：右上角是小地图（145×145 逻辑像素 ≈ 192px 高），
            // 所以从 Dp(100) 起排，落在小地图下沿之后；底部仍要避开右下角四键圆弧（技4 顶边在 sh-140dp），
            // 也不能压到菜单面板里的「设置」（约 y=611px）。
            AddHudButton("人", "", Dp(44), sw - Dp(38), Dp(100), Color.Argb(140, 34, 28, 20),
                Color.Argb(190, 190, 155, 85), () => AndroidHost.RequestOpen(2));
            AddHudButton("≡", "", Dp(44), sw - Dp(38), Dp(154), Color.Argb(140, 34, 28, 20),
                Color.Argb(190, 190, 155, 85), () => AndroidHost.RequestOpen(3));
            // 大地图：点开后在图上点一下目标，角色自己绕障碍走过去
            AddHudButton("图", "", Dp(44), sw - Dp(38), Dp(208), Color.Argb(140, 30, 40, 30),
                Color.Argb(200, 150, 195, 130), () => AndroidHost.RequestOpen(5));

            // 左侧竖排（黑边上，不压游戏画面）：
            //   聊 = 聊天/命令入口（PC 端靠回车键，安卓没有按键通路，这里补一个原生入口）
            //   辅 = PC 端 A 键的"辅助功能"面板（常用/辅助/保护/拾取…）
            //   攻 = 开关自带的「开始挂机」（同一个 Config.开始挂机），寻路/追怪/捡物全走客户端原有引擎
            AddHudButton("聊", "", Dp(46), Dp(86), sh - Dp(335),
                Color.Argb(150, 26, 34, 62), Color.Argb(215, 130, 170, 225), () => AndroidHost.RequestOpen(8));

            AddHudButton("辅", "", Dp(52), Dp(86), sh - Dp(275),
                Color.Argb(150, 26, 46, 70), Color.Argb(215, 120, 165, 220), () => AndroidHost.RequestOpen(4));

            HudButtonView attackButton = null;
            attackButton = AddHudButton("攻", "", Dp(52), Dp(86), sh - Dp(215),
                Color.Argb(150, 70, 26, 20), Color.Argb(215, 220, 120, 90), () =>
                {
                    bool on = AndroidHost.ToggleAutoAttack();
                    attackButton.Badge = on ? "停" : "";
                    attackButton.StrokeColor = on ? Color.Argb(245, 245, 90, 60) : Color.Argb(215, 220, 120, 90);
                    attackButton.Invalidate();
                });

            // 底部居中：头像 + 名字/等级 + 血蓝条。
            // 原来是顶部居中（为了躲贴在左上角 (0,0) 的 NPC 对话框），用户要求挪到"正下方"：
            // 底部正中正好夹在摇杆（左下）与技能键（右下）之间，既不挡 NPC 正文也不挡操作，
            // 内容整体收在系统手势条（约 24dp）之上。
            float textW = Dp(150);
            float blockW = Dp(50) + textW;
            float blockH = Dp(68);
            float oy = sh - Dp(28) - blockH;
            float ox = Math.Max(Dp(12), (sw - blockW) / 2F);

            var avatar = new HudButtonView(this)
            {
                Text = "头",
                TextSizeSp = 13,
                FillColor = Color.Argb(170, 28, 22, 16),
                StrokeColor = Color.Argb(215, 205, 170, 95),
            };
            _hud.AddView(avatar, new FrameLayout.LayoutParams(Dp(44), Dp(44))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)ox,
                TopMargin = (int)oy,
            });
            _statViews.Add(avatar);

            _hudName = new TextView(this) { Text = "", TextSize = 12 };
            _hudName.SetTextColor(Color.ParseColor("#F2E4C0"));
            _hudName.SetSingleLine(true);
            _hudName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            _hud.AddView(_hudName, new FrameLayout.LayoutParams((int)textW, Dp(20))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)(ox + Dp(50)),
                TopMargin = (int)oy,
            });
            _statViews.Add(_hudName);

            _hudLevel = new TextView(this) { Text = "Lv.1", TextSize = 11 };
            _hudLevel.SetTextColor(Color.ParseColor("#C8B98A"));
            _hud.AddView(_hudLevel, new FrameLayout.LayoutParams((int)textW, Dp(18))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)(ox + Dp(50)),
                TopMargin = (int)(oy + Dp(24)),
            });
            _statViews.Add(_hudLevel);

            _hpBar = new HudStatBar(this) { FillColor = Color.Argb(235, 186, 42, 42) };
            _hud.AddView(_hpBar, new FrameLayout.LayoutParams((int)textW, Dp(11))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)(ox + Dp(50)),
                TopMargin = (int)(oy + Dp(44)),
            });
            _statViews.Add(_hpBar);

            _mpBar = new HudStatBar(this) { FillColor = Color.Argb(235, 42, 96, 198) };
            _hud.AddView(_mpBar, new FrameLayout.LayoutParams((int)textW, Dp(11))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)(ox + Dp(50)),
                TopMargin = (int)(oy + Dp(57)),
            });
            _statViews.Add(_mpBar);

            // 帧率 / Java 堆读数（每帧刷新，挂在游戏线程的 PerfTick 上），压在统计块上沿
            _hudPerf = new TextView(this) { Text = "", TextSize = 10 };
            _hudPerf.SetTextColor(Color.ParseColor("#8FA88F"));
            _hudPerf.SetSingleLine(true);
            _hud.AddView(_hudPerf, new FrameLayout.LayoutParams((int)textW, Dp(16))
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = (int)(ox + Dp(50)),
                TopMargin = (int)(oy - Dp(17)),
            });

            // 右上角原本有一个小地图占位黑框，盖住了 GameScene 自带的 MiniMapBox，
            // 纯属多余（用户反馈"小地图旁边黑框多余"），已删除，直接露出客户端自己的小地图。
        }

        private HudButtonView AddHudButton(string text, string badge, int size, float centerX, float centerY,
            Color fill, Color stroke, Action action, Action longAction = null)
        {
            var button = new HudButtonView(this)
            {
                Text = text,
                Badge = badge,
                FillColor = fill,
                StrokeColor = stroke,
            };

            int left = (int)(centerX - size / 2f);
            int top = (int)(centerY - size / 2f);

            _hud.AddView(button, new FrameLayout.LayoutParams(size, size)
            {
                Gravity = GravityFlags.Left | GravityFlags.Top,
                LeftMargin = left,
                TopMargin = top,
            });

            _hudHits.Add(new HudHit
            {
                Bounds = new RectF(left, top, left + size, top + size),
                Action = action,
                LongAction = longAction,
                View = button,
            });

            return button;
        }

        private void SetHudActive(bool active)
        {
            _hudActive = active;
            if (_hud == null) return;

            _hud.Visibility = active ? ViewStates.Visible : ViewStates.Gone;

            if (!active)
                _joystick?.ReleasePointer();
        }

        /// <summary>HUD 几何命中：命中则触发动作返回 true，否则返回 false 让事件落到游戏。</summary>
        private TextView _toast;
        private int _toastToken;

        /// <summary>HUD 顶部浮动提示，2.2 秒后自动消失。游戏线程调用，这里切回 UI 线程。</summary>
        private void ShowToast(string message)
        {
            RunOnUiThread(() =>
            {
                try
                {
                    if (_hud == null) return;

                    if (_toast == null)
                    {
                        _toast = new TextView(this) { TextSize = 15 };
                        _toast.SetTextColor(Color.ParseColor("#F6ECD2"));
                        _toast.SetBackgroundColor(Color.Argb(215, 24, 18, 12));
                        _toast.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));

                        _hud.AddView(_toast, new FrameLayout.LayoutParams(
                            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                        {
                            Gravity = GravityFlags.Top | GravityFlags.CenterHorizontal,
                            TopMargin = Dp(76),
                        });
                    }

                    _toast.Text = message;
                    _toast.Visibility = ViewStates.Visible;

                    int token = ++_toastToken;
                    _toast.PostDelayed(() =>
                    {
                        if (token == _toastToken && _toast != null)
                            _toast.Visibility = ViewStates.Gone;
                    }, 2200);
                }
                catch (Exception e)
                {
                    AndroidHost.Log("toast ui failed: " + e.Message);
                }
            });
        }

        private HudHit _pendingHit;        private bool _longFired;
        private Action _longPressCallback;

        /// <summary>
        /// HUD 按下。带 LongAction 的按钮先不触发，等 450ms 没抬起才算长按；
        /// 抬手时若没到长按时长，按普通点击处理（技能键就是这样：短按施法、长按换技能）。
        /// </summary>
        private bool TryHudDown(float x, float y)
        {
            for (int i = 0; i < _hudHits.Count; i++)
            {
                HudHit hit = _hudHits[i];

                if (!hit.Bounds.Contains(x, y)) continue;

                try
                {
                    hit.View?.Flash();

                    if (hit.LongAction == null)
                    {
                        hit.Action?.Invoke();
                        return true;
                    }

                    _pendingHit = hit;
                    _longFired = false;

                    Action callback = null;
                    callback = () =>
                    {
                        if (_pendingHit != hit || _longFired) return;

                        _longFired = true;
                        AndroidHost.Log($"hud long press {(hit.View?.Text ?? "")}");

                        try
                        {
                            hit.LongAction();
                        }
                        catch (Exception e)
                        {
                            AndroidHost.Log("hud long action failed: " + e.Message);
                        }
                    };

                    _longPressCallback = callback;
                    _hud.PostDelayed(callback, 450);
                }
                catch (Exception e)
                {
                    AndroidHost.Log("hud button failed: " + e.Message);
                }

                return true;
            }

            return false;
        }

        private void FinishHudPress(bool cancelled)
        {
            if (_pendingHit == null) return;

            HudHit hit = _pendingHit;
            _pendingHit = null;

            if (_longPressCallback != null)
            {
                _hud.RemoveCallbacks(_longPressCallback);
                _longPressCallback = null;
            }

            bool fired = _longFired;
            _longFired = false;

            if (cancelled || fired) return;

            try
            {
                hit.Action?.Invoke();
            }
            catch (Exception e)
            {
                AndroidHost.Log("hud button failed: " + e.Message);
            }
        }

        public override bool DispatchTouchEvent(MotionEvent e)
        {
            if (e == null)
                return base.DispatchTouchEvent(e);

            try
            {
                if (_hudActive)
                {
                    int masked = (int)e.ActionMasked;
                    int index = e.ActionIndex;
                    int pointerId = e.GetPointerId(index);
                    float x = e.GetX(index);
                    float y = e.GetY(index);

                    if (masked == (int)MotionEventActions.Down || masked == (int)MotionEventActions.PointerDown)
                    {
                        // 摇杆优先认领手指，按住后这根手指的移动不再交给游戏
                        if (_joystick.Contains(x, y) && !_joystick.HasPointer)
                        {
                            _joystick.CapturePointer(pointerId, x, y);
                            return true;
                        }

                        if (TryHudDown(x, y))
                            return true;
                    }
                    else if (masked == (int)MotionEventActions.Move)
                    {
                        if (_joystick.Owns(pointerId))
                        {
                            _joystick.DragPointer(x, y);
                            return true;
                        }
                    }
                    else if (masked == (int)MotionEventActions.Up || masked == (int)MotionEventActions.PointerUp)
                    {
                        if (_joystick.Owns(pointerId))
                        {
                            _joystick.ReleasePointer();
                            return true;
                        }

                        if (_pendingHit != null)
                        {
                            FinishHudPress(false);
                            return true;
                        }
                    }
                    else if (masked == (int)MotionEventActions.Cancel)
                    {
                        if (_joystick.HasPointer)
                            _joystick.ReleasePointer();

                        FinishHudPress(true);
                    }
                }
            }
            catch (Exception ex)
            {
                AndroidHost.Log("hud dispatch failed: " + ex.Message);
            }

            return base.DispatchTouchEvent(e);
        }

        public void SurfaceCreated(ISurfaceHolder holder)
        {
        }

        public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
        {
            try
            {
                AndroidHost.Log($"SurfaceChanged {width}x{height}");

                object surfaceObject = holder.Surface;
                IntPtr surfaceHandle = surfaceObject is IntPtr direct
                    ? direct
                    : (surfaceObject as Java.Lang.Object)?.Handle ?? IntPtr.Zero;

                if (surfaceHandle == IntPtr.Zero)
                {
                    AndroidHost.Log("surface handle unavailable");
                    return;
                }

                IntPtr env = JNIEnv.Handle;
                if (env == IntPtr.Zero)
                {
                    AndroidHost.Log("GetJNIEnv failed");
                    return;
                }

                IntPtr window = ANativeWindow_fromSurface(env, surfaceHandle);
                if (window == IntPtr.Zero)
                {
                    AndroidHost.Log("ANativeWindow_fromSurface returned null");
                    return;
                }

                VulkanHost.NativeWindow = window;
                VulkanHost.DisplayWidth = width;
                VulkanHost.DisplayHeight = height;
                AndroidHost.SurfaceWidth = width;
                AndroidHost.SurfaceHeight = height;

                _surfaceReady = true;
                TryStartGame();
            }
            catch (Exception e)
            {
                AndroidHost.ReportFatal(e, "SurfaceChanged");
            }
        }

        public void SurfaceDestroyed(ISurfaceHolder holder)
        {
            _surfaceReady = false;
            System.Windows.Forms.Application.Exit("surface destroyed");
        }

        protected override void OnDestroy()
        {
            Updater.InstallResultReceived -= OnInstallResult;
            System.Windows.Forms.Application.Exit("activity destroy");
            _gameThread?.Join(2000);
            base.OnDestroy();
        }
    }
}

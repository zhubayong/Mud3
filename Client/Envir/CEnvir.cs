using Client.Controls;
using Client.Envir.Translations;
using Client.Models;
using Shared.Rendering;
using Client.Scenes;
using Client.Scenes.Views;
using Client.UserModels;
using Library;
using Library.Localization;
using Library.Network;
using Library.SystemModels;
using MirDB;
using Sentry;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Client.Envir
{
    public static class CEnvir
    {
        public static TargetForm Target;
        public static Random Random = new Random();

        private static DateTime _FPSTime;
        private static int FPSCounter;
        private static int FPSCount;
        private static readonly long LimitFPSTicks = Stopwatch.Frequency / 60;
        private static readonly long SimulationStepTicks = Stopwatch.Frequency / 60;
        private static long _nextLimitedFrameTicks;
        private static long _nextSimulationTicks;
        private static bool _reportedZeroSize;

        public static int DPSCounter;
        private static int DPSCount;

        // 上一秒统计到的帧数，供宿主（Android HUD / 性能叠加层）读取
        public static int FPS => FPSCount;

        public static bool Shift, Alt, Ctrl;
        public static DateTime Now;
        public static Point MouseLocation;

        public static CConnection Connection;
        public static bool WrongVersion;

        public static Dictionary<LibraryFile, MirLibrary> LibraryList = new Dictionary<LibraryFile, MirLibrary>();

        public static ClientUserItem[] Storage, MainStorage, PartsStorage, MainPartsStorage;

        public static List<ClientBlockInfo> BlockList = new List<ClientBlockInfo>();
        public static DBCollection<KeyBindInfo> KeyBinds;
        public static DBCollection<WindowSetting> WindowSettings;
        public static DBCollection<CastleInfo> CastleInfoList;
        public static MirDB.Session Session;
        public static string ClientSystemDatabaseVersion, ServerSystemDatabaseVersion;
        public static bool ClientSystemDatabaseExists;

        public static ConcurrentQueue<string> ChatLog = new ConcurrentQueue<string>();

        public static bool Loaded;
        public static bool DatabaseLoadAttempted;
        public static bool Loading { get; private set; }

        public static string BuyAddress;
        public static string C;

        public static bool TestServer;

        public static StringMessages Language { get; set; }

        public static event Action LanguageChanged;


        static CEnvir()
        {
            LoadLanguage();

            Thread workThread = new Thread(SaveChatLoop) { IsBackground = true };
            workThread.Start();

            try
            { A(); }
            catch { }
        }

        public static void Init(string[] args)
        {
            ProcessArgs(args);
        }

        private static void ProcessArgs(string[] args)
        {
            if (args == null || args.Length == 0) return;
        }

        /// <summary>将任意历史/地区语言标识归一化为 "Chinese" 或 "TraditionalChinese"。</summary>
        public static string NormalizeLanguageCode(string language)
        {
            switch ((language ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "TRADITIONALCHINESE":
                case "ZH-TW":
                case "ZH_TW":
                case "ZH-HK":
                case "ZH_HK":
                case "ZH-MO":
                case "ZH_MO":
                case "ZH-HANT":
                case "ZH_HANT":
                case "繁體中文":
                case "繁体中文":
                    return "TraditionalChinese";
                default:
                    return "Chinese";
            }
        }

        /// <summary>按 Config.Language 加载对应静态语言包并同步 ChineseTextConverter.UseTraditional。</summary>
        public static void LoadLanguage()
        {
            // 本服为中文服：历史 ini 里 Language=English 的客户端也统一走中文，
            // 避免升级后老客户端整片 UI 变英文（2026-11-24）。
            if (NormalizeLanguageCode(Config.Language) == "TraditionalChinese")
            {
                Language = GetMessages<TraditionalChineseMessages>();
                ChineseTextConverter.UseTraditional = true;
            }
            else
            {
                Language = GetMessages<ChineseMessages>();
                ChineseTextConverter.UseTraditional = false;
            }
        }

        /// <summary>触发语言变更事件，通知当前场景与已打开弹窗刷新文本纹理与布局。</summary>
        public static void NotifyLanguageChanged()
        {
            LanguageChanged?.Invoke();
        }

        /// <summary>
        /// 取语言包实例。
        /// 原实现直接 ConfigReader.ConfigObjects[typeof(T)]，一旦 ConfigReader.Load 因为反射/裁剪/程序集
        /// 加载差异没能注册到该类型，静态构造就会抛 KeyNotFoundException，表现成"启动即崩"，而且现场
        /// 拿不到任何有用信息（Android 真机已复现，模拟器正常）。
        /// 这里改成"取不到就用类型默认值兜底并补注册"，让客户端无论如何都能起来，
        /// 同时把异常细节打到启动日志，便于定位真正的注册失败原因。
        /// </summary>
        private static StringMessages GetMessages<T>() where T : StringMessages, new()
        {
            object value;
            if (ConfigReader.ConfigObjects.TryGetValue(typeof(T), out value) && value is StringMessages messages)
                return messages;

            messages = new T();
            ConfigReader.ConfigObjects[typeof(T)] = messages;

            try
            {
                DiagnosticLog.Info($"[Config] language pack {typeof(T).Name} was not registered by ConfigReader.Load " +
                    $"(registered={ConfigReader.ConfigObjects.Count}), fell back to defaults.");
            }
            catch { }

            return messages;
        }

        private static void A()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Zircon");

            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            if (File.Exists(path + "\\CheckSum.bin"))
            {
                using (BinaryReader E = new BinaryReader(File.OpenRead(path + "\\CheckSum.bin")))
                    C = E.ReadString();
            }
            else
            {
                using (BinaryWriter E = new BinaryWriter(File.Create(path + "\\CheckSum.bin")))
                    E.Write(C = Functions.RandomString(Random, 20));
            }

        }

        public static void SaveChatLoop()
        {
            List<string> lines = new List<string>();
            while (true)
            {
                while (ChatLog.IsEmpty)
                    Thread.Sleep(1000);

                while (!ChatLog.IsEmpty)
                {
                    string line;

                    if (!ChatLog.TryDequeue(out line)) continue;

                    lines.Add(line);
                }

                try
                {
                    File.AppendAllLines(@".\Chat Logs.txt", lines);
                    lines.Clear();
                }
                catch
                {
                }
            }
        }

        public static void GameLoop()
        {
            if (RenderingPipelineManager.ApplyPendingPipelineSwitch())
                return;

            // 图形设置（垂直同步等）改动后要重建交换链。必须等到帧起点再做：
            // 在控件的 CheckedChanged 里当场重建，会导致本帧后续绘制引用已销毁的交换链图像，安卓上直接闪退。
            if (RenderingPipelineManager.ApplyPendingDeviceReset())
            {
#if ANDROID || IOS
                MobileHostBridge.Log("render: deferred device reset applied at frame start");
#endif
                return;
            }

            UpdateRealtime();
            UpdateSimulation();
            RenderGame();

            if (Config.LimitFPS)
                LimitFrameRate();
            else
                _nextLimitedFrameTicks = 0;
        }

        private static void LimitFrameRate()
        {
            long now = Stopwatch.GetTimestamp();

            if (_nextLimitedFrameTicks == 0 || _nextLimitedFrameTicks < now - LimitFPSTicks)
                _nextLimitedFrameTicks = now + LimitFPSTicks;

            while (true)
            {
                now = Stopwatch.GetTimestamp();
                long remainingTicks = _nextLimitedFrameTicks - now;

                if (remainingTicks <= 0)
                    break;

                int remainingMilliseconds = (int)(remainingTicks * 1000 / Stopwatch.Frequency);

                if (remainingMilliseconds > 1)
                    Thread.Sleep(remainingMilliseconds - 1);
                else
                    Thread.Sleep(0);
            }

            _nextLimitedFrameTicks += LimitFPSTicks;
        }

        private static void UpdateRealtime()
        {
            Now = Time.Now;
            DXControl.ActiveScene?.OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, MouseLocation.X, MouseLocation.Y, 0));

            if (Time.Now >= _FPSTime)
            {
                _FPSTime = Time.Now.AddSeconds(1);
                FPSCount = FPSCounter;
                FPSCounter = 0;
                DPSCount = DPSCounter;
                DPSCounter = 0;
                RenderingPipelineManager.MemoryClear();
            }

            Connection?.Process();

            string debugText = $"FPS: {FPSCount}";

            if (DXControl.MouseControl != null)
                debugText += $", Mouse Control: {DXControl.MouseControl.GetType().Name}";

            if (DXControl.FocusControl != null)
                debugText += $", Focus Control: {DXControl.FocusControl.GetType().Name}";

            debugText += $", Mouse: {CEnvir.MouseLocation}";

            if (GameScene.Game != null)
            {
                if (DXControl.MouseControl is MapControl)
                    debugText += $", Co Ords: {GameScene.Game.MapControl.MapLocation}";

                debugText += $", Objects: {GameScene.Game.MapControl.Objects.Count}";

                if (MapObject.MouseObject != null)
                    debugText += $", Mouse Object: {MapObject.MouseObject.Name}";
            }
            debugText += $", DPS: {DPSCount}";

            string connectionText = string.Empty;

            if (Connection != null)
            {
                const decimal KB = 1024;
                const decimal MB = KB * 1024;

                string sent, received;

                if (Connection.TotalBytesSent > MB)
                    sent = $"{Connection.TotalBytesSent / MB:#,##0.0}MB";
                else if (Connection.TotalBytesSent > KB)
                    sent = $"{Connection.TotalBytesSent / KB:#,##0}KB";
                else
                    sent = $"{Connection.TotalBytesSent:#,##0}B";

                if (Connection.TotalBytesReceived > MB)
                    received = $"{Connection.TotalBytesReceived / MB:#,##0.0}MB";
                else if (Connection.TotalBytesReceived > KB)
                    received = $"{Connection.TotalBytesReceived / KB:#,##0}KB";
                else
                    received = $"{Connection.TotalBytesReceived:#,##0}B";

                connectionText = $"Ping: {Connection.Ping}, Sent: {sent}, Received: {received}";
            }

            if (Config.FullScreen || Config.Borderless)
            {
                DXControl.DebugLabel.Text = debugText;
                DXControl.DebugLabel.IsVisible = Config.DebugLabel;
                DXControl.PingLabel.IsVisible = Config.DebugLabel;

                if (Connection != null)
                {
                    DXControl.PingLabel.Text = connectionText;
                    DXControl.PingLabel.Location = new Point(DXControl.DebugLabel.DisplayArea.Right + 5, DXControl.DebugLabel.DisplayArea.Y);
                }
            }
            else
            {
                CEnvir.Target.Text = Config.DebugLabel ? $"{Globals.ClientName} - {debugText} - {connectionText}" : Globals.ClientName;

                DXControl.PingLabel.Text = string.Empty;
                DXControl.DebugLabel.Text = string.Empty;

                DXControl.DebugLabel.Visible = false;
                DXControl.PingLabel.Visible = false;
            }

            if (DXControl.MouseControl != null && DXControl.ActiveScene != null)
            {
                DXControl.HintLabel.Text = DXControl.MouseControl.Hint;

                var c = DXControl.MouseControl;

                int x;
                int y;

                switch (DXControl.MouseControl.HintPosition)
                {
                    default:
                    case HintPosition.TopLeft:
                        x = c.DisplayArea.Left;
                        y = c.DisplayArea.Top - DXControl.HintLabel.Size.Height;
                        break;
                    case HintPosition.BottomLeft:
                        x = c.DisplayArea.Left;
                        y = c.DisplayArea.Bottom;
                        break;
                    case HintPosition.FixedY:
                        x = MouseLocation.X;
                        y = c.DisplayArea.Top - DXControl.HintLabel.Size.Height;
                        break;
                    case HintPosition.Fluid:
                        x = MouseLocation.X;
                        y = MouseLocation.Y + 17;
                        break;
                }

                Point location = new(x, y);

                if (location.X + DXControl.HintLabel.Size.Width > DXControl.SceneLayoutSize.Width)
                    location.X = DXControl.SceneLayoutSize.Width - DXControl.HintLabel.Size.Width - 1;

                if (location.Y + DXControl.HintLabel.Size.Height > DXControl.SceneLayoutSize.Height)
                    location.Y = DXControl.SceneLayoutSize.Height - DXControl.HintLabel.Size.Height - 1;

                if (location.X < 0) location.X = 0;
                if (location.Y < 0) location.Y = 0;

                DXControl.HintLabel.Location = location;
            }
            else
            {
                DXControl.HintLabel.Text = null;
            }
        }
        private static void UpdateSimulation()
        {
            long now = Stopwatch.GetTimestamp();

            if (_nextSimulationTicks == 0 || _nextSimulationTicks < now - SimulationStepTicks * 4)
                _nextSimulationTicks = now;

            if (now < _nextSimulationTicks) return;

            DXControl.ActiveScene?.Process();
            _nextSimulationTicks += SimulationStepTicks;
        }
        private static void RenderGame()
        {
            if (Target.ClientSize.Width == 0 || Target.ClientSize.Height == 0)
            {
                // 没有画面尺寸时整帧跳过，帧计数不增长 —— 外部观测就是 FPS 归零、画面定格。
                // 只在状态切换时打一条，避免每帧刷日志。
                if (!_reportedZeroSize)
                {
                    _reportedZeroSize = true;
                    DebugLog?.Invoke($"render stall: client size {Target.ClientSize.Width}x{Target.ClientSize.Height}");
                }

                Thread.Sleep(1);
                return;
            }

            _reportedZeroSize = false;

            static void drawScene() => DXControl.ActiveScene?.Draw();

            if (RenderingPipelineManager.RenderFrame(drawScene))
                FPSCounter++;
        }

        //DG3 客户端 System.db 里 半兽人/副本-半兽剑客 的 MonsterInfo.Image 为 None(官方旧页族/旧素材映射被移除),
        //客户端怪物外观按 MonsterInfo.Image 选择 Zl 素材库，Image=None 就完全没有外观图形。
        //这里与服务端 SEnvir.FixMissingMonsterImages 使用同一映射，仅在客户端内存中补齐外观，
        //不修改任何 DB 文件、不改数据标识，只恢复显示行为。
        private static void FixMissingMonsterImages()
        {
            var fixes = new Dictionary<int, MonsterImage>
            {
                [10015] = MonsterImage.Oma,    // 半兽人 -> Mon-3.Zl 素材(与游戏内其他半兽人同款外观)
                [106066] = MonsterImage.SDMob7 // 副本-半兽剑客 -> Mon-29.Zl 素材(半兽剑士既有外观)
            };

            int patched = 0;
            foreach (MonsterInfo monster in Globals.MonsterInfoList.Binding)
            {
                if (!fixes.TryGetValue(monster.Index, out MonsterImage image)) continue;
                if (monster.Image != MonsterImage.None) continue;

                monster.Image = image;
                patched++;
                Console.WriteLine($"[MonsterImage] Fixed {monster.MonsterName} (Index {monster.Index}) image None -> {(int)image}");
            }

            if (patched > 0) Console.WriteLine($"[MonsterImage] Patched {patched} monsters with missing images.");
        }

        public static void ReturnToLogin()
        {
            if (DXControl.ActiveScene is LoginScene) return; // handle ?

            DXControl.ActiveScene.Dispose();
            DXSoundManager.StopAllSounds();
            DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

            BlockList = new List<ClientBlockInfo>();
        }

        public static void LoadDatabase()
        {
            DatabaseLoadAttempted = true;
            Loaded = false;
            ClientSystemDatabaseVersion = null;
            ClientSystemDatabaseExists = false;

            Loading = true;
            Task.Run(() =>
            {
                try
                {
                    string dataRoot = Path.GetFullPath(Paths.ToLocal(@".\Data\"));
                    string backupRoot = Path.GetFullPath(Paths.ToLocal(@".\Backup\"));
                    string sep = Path.DirectorySeparatorChar.ToString();
                    if (!dataRoot.EndsWith(sep, StringComparison.Ordinal))
                        dataRoot += sep;
                    if (!backupRoot.EndsWith(sep, StringComparison.Ordinal))
                        backupRoot += sep;

                    Session = new MirDB.Session(SessionMode.Users, dataRoot, backupRoot) { BackUp = false };

                    Session.Initialize(
                        Assembly.GetAssembly(typeof(ItemInfo)),
                        Assembly.GetAssembly(typeof(WindowSetting))
                    );

                    ClientSystemDatabaseVersion = Session.SystemDatabaseVersion;
                    ClientSystemDatabaseExists = Session.SystemDatabaseExists;

#if IOS
                    MobileHostBridge.Log($"db init exists={ClientSystemDatabaseExists} ver={ClientSystemDatabaseVersion ?? "null"} path={Session.SystemPath}");
#endif

                    if (!ClientSystemDatabaseExists) return;

                    Globals.ItemInfoList = Session.GetCollection<ItemInfo>();
                    Globals.MagicInfoList = Session.GetCollection<MagicInfo>();
                    Globals.MapInfoList = Session.GetCollection<MapInfo>();
                    Globals.CurrencyInfoList = Session.GetCollection<CurrencyInfo>();
                    Globals.InstanceInfoList = Session.GetCollection<InstanceInfo>();
                    Globals.NPCPageList = Session.GetCollection<NPCPage>();
                    Globals.MonsterInfoList = Session.GetCollection<MonsterInfo>();
                    Globals.FishingInfoList = Session.GetCollection<FishingInfo>();
                    Globals.StoreInfoList = Session.GetCollection<StoreInfo>();
                    Globals.NPCInfoList = Session.GetCollection<NPCInfo>();
                    Globals.MovementInfoList = Session.GetCollection<MovementInfo>();
                    Globals.QuestInfoList = Session.GetCollection<QuestInfo>();
                    Globals.QuestTaskList = Session.GetCollection<QuestTask>();
                    Globals.CompanionInfoList = Session.GetCollection<CompanionInfo>();
                    Globals.CompanionLevelInfoList = Session.GetCollection<CompanionLevelInfo>();
                    Globals.DisciplineInfoList = Session.GetCollection<DisciplineInfo>();
                    Globals.FameInfoList = Session.GetCollection<FameInfo>();
                    Globals.BundleInfoList = Session.GetCollection<BundleInfo>();
                    Globals.LootBoxInfoList = Session.GetCollection<LootBoxInfo>();
                    Globals.HelpInfoList = Session.GetCollection<HelpInfo>();
                    Globals.MilestoneInfoList = Session.GetCollection<MilestoneInfo>();
                    Globals.MilestoneTaskInfoList = Session.GetCollection<MilestoneInfoTask>();
                    Globals.CraftingLevelInfoList = Session.GetCollection<CraftingLevelInfo>();
                    Globals.CraftingRecipeInfoList = Session.GetCollection<CraftingRecipeInfo>();

                    KeyBinds = Session.GetCollection<KeyBindInfo>();
                    WindowSettings = Session.GetCollection<WindowSetting>();
                    CastleInfoList = Session.GetCollection<CastleInfo>();

                    Globals.GoldInfo = Globals.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.Gold).DropItem;

                    CheckKeyBinds();

                    FixMissingMonsterImages();

#if ANDROID || IOS
                    // 移动端画布尺寸是宿主按屏幕宽高比算出来的（AndroidHost.ApplyGameSizeForScreen）。
                    // 这里绝不能走下面那段"就近吸附到预设分辨率"的逻辑：预设列表是 PC 的 16:9/4:3
                    // 模式，20:9 的屏幕一旦被吸附过去，左右立刻又冒出几百像素黑边，画面重新变小。
#else
                    IReadOnlyList<Size> supportedResolutions = RenderingPipelineManager.GetSupportedResolutions();

                    if (supportedResolutions.Count > 0)
                    {
                        if (!supportedResolutions.Contains(Config.GameSize))
                        {
                            long configuredArea = (long)Config.GameSize.Width * Config.GameSize.Height;
                            Config.GameSize = supportedResolutions
                                .OrderBy(x => Math.Abs((long)x.Width * x.Height - configuredArea))
                                .ThenBy(x => Math.Abs(x.Width - Config.GameSize.Width) + Math.Abs(x.Height - Config.GameSize.Height))
                                .First();
                        }
                    }
                    else
                    {
                        // Handle the case where no valid resolutions are found.
                        // For example, set a default resolution.
                        Config.GameSize = new Size(1024, 768);  // Default resolution
                    }
#endif

                    Loaded = true;
#if IOS
                    MobileHostBridge.Log($"db loaded ok ver={ClientSystemDatabaseVersion ?? "null"}");
#endif
                }
                catch (Exception ex)
                {
#if IOS
                    MobileHostBridge.Log($"SAVE_ERR: LoadDB: {ex.GetType().Name}: {ex.Message}");
#endif
                    SaveException(ex);
                }
                finally
                {
                    Loading = false;
                }
            });
        }

        public static IEnumerable<KeyBindAction> GetKeyAction(Keys key)
        {
            if (!Loaded) yield break;

            switch (key)
            {
                case Keys.NumPad0:
                    key = Keys.D0;
                    break;
                case Keys.NumPad1:
                    key = Keys.D1;
                    break;
                case Keys.NumPad2:
                    key = Keys.D2;
                    break;
                case Keys.NumPad3:
                    key = Keys.D3;
                    break;
                case Keys.NumPad4:
                    key = Keys.D4;
                    break;
                case Keys.NumPad5:
                    key = Keys.D5;
                    break;
                case Keys.NumPad6:
                    key = Keys.D6;
                    break;
                case Keys.NumPad7:
                    key = Keys.D7;
                    break;
                case Keys.NumPad8:
                    key = Keys.D8;
                    break;
                case Keys.NumPad9:
                    key = Keys.D9;
                    break;
            }

            foreach (KeyBindInfo bind in KeyBinds.Binding)
            {
                if ((bind.Control1 == Ctrl && bind.Alt1 == Alt && bind.Shift1 == Shift && bind.Key1 == key) ||
                    (bind.Control2 == Ctrl && bind.Alt2 == Alt && bind.Shift2 == Shift && bind.Key2 == key))
                    yield return bind.Action;
            }
        }

        public static string GetKeyBindLabel(KeyBindAction action)
        {
            var bind = KeyBinds.Binding.FirstOrDefault(x => x.Action == action);

            if (bind == null)
            {
                return Keys.None.ToString();
            }

            string text = "";
            if (bind.Control1)
                text += "Ctrl + ";

            if (bind.Alt1)
                text += "Alt + ";

            if (bind.Shift1)
                text += "Shift + ";

            text += CEnvir.GetText(bind.Key1);

            if (bind.Key2 != Keys.None)
            {
                text += ", ";
                if (bind.Control2)
                    text += "Ctrl + ";

                if (bind.Alt2)
                    text += "Alt + ";

                if (bind.Shift2)
                    text += "Shift + ";

                text += CEnvir.GetText(bind.Key2);
            }

            return text;
        }

        public static void FillStorage(List<ClientUserItem> items, bool observer)
        {
            Storage = new ClientUserItem[1000];
            PartsStorage = new ClientUserItem[1000];

            if (!observer)
            {
                MainStorage = Storage;
                MainPartsStorage = PartsStorage;
            }

            foreach (ClientUserItem item in items)
                if (item.Slot >= 2000)
                    PartsStorage[item.Slot - Globals.PartsStorageOffset] = item;
                else
                    Storage[item.Slot] = item;
        }
        public static void Enqueue(Packet packet)
        {
            Connection?.Enqueue(packet);
        }

        public static void ResetKeyBinds()
        {
            for (int i = KeyBinds.Count - 1; i >= 0; i--)
                KeyBinds[i].Delete();

            CheckKeyBinds();
        }
        public static void CheckKeyBinds()
        {
            foreach (KeyBindAction action in Enum.GetValues(typeof(KeyBindAction)).Cast<KeyBindAction>())
            {
                switch (action)
                {
                    case KeyBindAction.None:
                        break;
                    default:
                        if (KeyBinds.Binding.Any(x => x.Action == action)) continue;

                        ResetKeyBind(action);
                        break;
                }
            }

            // D 键已改作唤出 @菜单，旧配置里裸 D 绑定的自动奔跑自动迁移为 Ctrl+D
            KeyBindInfo autoRunBind = KeyBinds.Binding.FirstOrDefault(x => x.Action == KeyBindAction.AutoRunToggle);
            if (autoRunBind != null && autoRunBind.Key1 == Keys.D && !autoRunBind.Control1 && !autoRunBind.Alt1 && !autoRunBind.Shift1)
                autoRunBind.Control1 = true;
        }

        public static void ResetKeyBind(KeyBindAction action)
        {
            KeyBindInfo bind = KeyBinds.CreateNewObject();
            bind.Action = action;

            switch (action)
            {
                case KeyBindAction.MenuWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.N;
                    break;
                case KeyBindAction.HelpWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.H;
                    break;
                case KeyBindAction.HelperWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.A;      // 辅助（挂机/拾取/自动喝药）合并到 A 键
                    break;
                case KeyBindAction.ConsignmentWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.C;      // 寄售行
                    break;
                case KeyBindAction.ConfigWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.O;
                    break;
                case KeyBindAction.CharacterWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Q;
                    break;
                case KeyBindAction.InventoryWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.W;
                    break;
                case KeyBindAction.MagicWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.E;
                    break;
                case KeyBindAction.MagicBarWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.E;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.RankingWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.R;
                    break;
                case KeyBindAction.GameStoreWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Y;
                    break;
                case KeyBindAction.DungeonFinderWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.D;
                    bind.Shift1 = true;
                    break;
                case KeyBindAction.CompanionWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.U;
                    break;
                case KeyBindAction.GroupWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.P;
                    break;
                case KeyBindAction.AutoPotionWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.I;      // 自动喝药窗口（A 键已绑定 HelperWindow，避免重复绑定被吞掉）
                    break;
                case KeyBindAction.StorageWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.S;
                    break;
                case KeyBindAction.BlockListWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.F;
                    break;
                case KeyBindAction.GuildWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.G;
                    break;
                case KeyBindAction.QuestLogWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.J;
                    break;
                case KeyBindAction.QuestTrackerWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.L;
                    break;
                case KeyBindAction.BeltWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Z;
                    break;
                case KeyBindAction.UNUSED:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.C;
                    break;
                case KeyBindAction.MapMiniWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.V;
                    break;
                case KeyBindAction.MapBigWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.B;
                    break;
                case KeyBindAction.MailBoxWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Oemcomma;
                    break;
                case KeyBindAction.MailSendWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.OemPeriod;
                    break;
                case KeyBindAction.ChatOptionsWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.O;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ExitGameWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Q;
                    bind.Alt1 = true;
                    bind.Key2 = Keys.X;
                    bind.Alt2 = true;
                    break;
                case KeyBindAction.ChangeAttackMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.H;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ChangePetMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.A;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.GroupAllowSwitch:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.P;
                    bind.Alt1 = true;
                    break;
                case KeyBindAction.GroupTarget:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.G;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.TradeRequest:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.T;
                    break;
                case KeyBindAction.TradeAllowSwitch:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.T;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.MountToggle:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.M;
                    break;
                case KeyBindAction.AutoRunToggle:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.D;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ChangeChatMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.K;
                    break;
                case KeyBindAction.ItemPickUp:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Tab;
                    break;
                case KeyBindAction.PartnerTeleport:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Z;
                    bind.Shift1 = true;
                    break;
                case KeyBindAction.ToggleItemLock:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Scroll;
                    break;
                case KeyBindAction.UseBelt01:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D1;
                    bind.Key2 = Keys.D1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt02:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D2;
                    bind.Key2 = Keys.D2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt03:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D3;
                    bind.Key2 = Keys.D3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt04:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D4;
                    bind.Key2 = Keys.D4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt05:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D5;
                    bind.Key2 = Keys.D5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt06:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D6;
                    bind.Key2 = Keys.D6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt07:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D7;
                    bind.Key2 = Keys.D7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt08:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D8;
                    bind.Key2 = Keys.D8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt09:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D9;
                    bind.Key2 = Keys.D9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt10:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D0;
                    bind.Key2 = Keys.D0;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellSet01:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F1;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet02:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F2;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet03:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F3;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet04:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F4;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellUse01:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F1;
                    bind.Key2 = Keys.F1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse02:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F2;
                    bind.Key2 = Keys.F2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse03:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F3;
                    bind.Key2 = Keys.F3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse04:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F4;
                    bind.Key2 = Keys.F4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse05:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F5;
                    bind.Key2 = Keys.F5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse06:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F6;
                    bind.Key2 = Keys.F6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse07:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F7;
                    bind.Key2 = Keys.F7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse08:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F8;
                    bind.Key2 = Keys.F8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse09:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F9;
                    bind.Key2 = Keys.F9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse10:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F10;
                    bind.Key2 = Keys.F10;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse11:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F11;
                    bind.Key2 = Keys.F11;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse12:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F12;
                    bind.Key2 = Keys.F12;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse13:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse14:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse15:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse16:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse17:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse18:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse19:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse20:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse21:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse22:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse23:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse24:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.FortuneWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.W;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.CurrencyWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.C;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.FilterDropWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.F;
                    bind.Control1 = true;
                    break;
            }
        }

        public static float FontSize(float size)
        {
            return size - Config.FontSizeMod;
        }

        public static int ErrorCount;
        private static string LastError;

        /// <summary>
        /// 诊断日志出口。宿主（AndroidHost）把 Log 挂上来后，Client 侧就能把
        /// 运行期状态写进 zircon-startup.log，便于在真机/模拟器上定位渲染问题。
        /// 未挂接时静默丢弃，不影响 Windows 端行为。
        /// </summary>
        public static Action<string> DebugLog;

        public static void LogDebug(string message)
        {
            try
            {
                DebugLog?.Invoke(message);
            }
            catch
            {
            }
        }

        public static void SaveError(string ex)
        {
            try
            {
                if (++ErrorCount > 20 || String.Compare(ex, LastError, StringComparison.OrdinalIgnoreCase) == 0) return;

#if IOS
                string firstLine = (ex ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                MobileHostBridge.Log("SAVE_ERR: " + firstLine);
#endif

                string LogPath = Paths.ToLocal(@".\Errors\");

                LastError = ex;
                string state = $"State = {Target?.DisplayRectangle}";

                if (!Directory.Exists(LogPath))
                    Directory.CreateDirectory(LogPath);

                File.AppendAllText($"{LogPath}{Now.Year}-{Now.Month}-{Now.Day}.txt", LastError + Environment.NewLine + state + Environment.NewLine);
            }
            catch
            { }
        }

        public static void SaveException(Exception ex)
        {
            SaveError(ex.ToString());
            if (Config.SentryEnabled) SentrySdk.CaptureException(ex);
        }

        public static void Unload()
        {
            CConnection con = Connection;

            Connection = null;

            con?.Disconnect();
        }
        public static KeyBindInfo GetKeyBind(KeyBindAction action)
        {
            return KeyBinds.Binding.FirstOrDefault(x => x.Action == action);
        }
        public static string GetText(Keys key)
        {
            switch (key)
            {
                case Keys.None:
                    return string.Empty;
                case Keys.Back:
                    return "Backspace";
                case Keys.Capital:
                    return "Cap Lock";
                case Keys.Scroll:
                    return "Scroll Lock";
                case Keys.NumLock:
                    return "Num Lock";
                case Keys.Prior:
                    return "Page Up";
                case Keys.Next:
                    return "Page Down";
                case Keys.Multiply:
                    return "Num Pad *";
                case Keys.Add:
                    return "Num Pad +";
                case Keys.Subtract:
                    return "Num Pad -";
                case Keys.Decimal:
                    return "Num Pad .";
                case Keys.Divide:
                    return "Num Pad /";
                case Keys.OemSemicolon:
                    return ";";
                case Keys.Oemplus:
                    return "=";
                case Keys.Oemcomma:
                    return ",";
                case Keys.OemMinus:
                    return "-";
                case Keys.OemPeriod:
                    return ".";
                case Keys.OemQuestion:
                    return "/";
                case Keys.Oemtilde:
                    return "'";
                case Keys.OemOpenBrackets:
                    return "[";
                case Keys.OemCloseBrackets:
                    return "]";
                case Keys.OemQuotes:
                    return "#";
                case Keys.Oem8:
                    return "`";
                case Keys.OemBackslash:
                    return "\\";
                case Keys.D1:
                    return "1";
                case Keys.D2:
                    return "2";
                case Keys.D3:
                    return "3";
                case Keys.D4:
                    return "4";
                case Keys.D5:
                    return "5";
                case Keys.D6:
                    return "6";
                case Keys.D7:
                    return "7";
                case Keys.D8:
                    return "8";
                case Keys.D9:
                    return "9";
                case Keys.D0:
                    return "0";
                default:
                    return key.ToString();
            }
        }

        public static bool IsCurrencyItem(ItemInfo info)
        {
            return Globals.CurrencyInfoList.Binding.FirstOrDefault(x => x.DropItem == info) != null;
        }

        public static int CurrencyImage(ItemInfo info, long count)
        {
            var currency = Globals.CurrencyInfoList.Binding.FirstOrDefault(x => x.DropItem == info);

            if (currency == null)
                return 0;

            var image = currency.Images.OrderByDescending(x => x.Amount).FirstOrDefault(x => x.Amount <= count);

            if (image != null)
                return image.Image;
            else
                return currency.DropItem.Image;
        }
    }
}

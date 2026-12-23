using Shared.Rendering;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace Client.Envir
{
    [ConfigPath(@".\Zircon.ini")]
    public static class Config
    {
        public static readonly Size IntroSceneSize = new Size(1024, 768);

        // 登录服务器地址：桌面端连本机/内网，Android 包直连正式服务器。
        // 这里用编译期常量，客户端在没有 Zircon.ini 时就直接用这组值（UseNetworkConfig=false 走的就是它）。
#if ANDROID || IOS
        public const string DefaultIPAddress = "mir3.roote.cn";
        public const int DefaultPort = 9540;
#else
        public const string DefaultIPAddress = "127.0.0.1";
        public const int DefaultPort = 7000;
#endif

        [ConfigSection("Network")]
        public static bool UseNetworkConfig { get; set; } = false;
        public static string IPAddress { get; set; } = DefaultIPAddress;
        public static int Port { get; set; } = DefaultPort;
        public static TimeSpan TimeOutDuration { get; set; } = TimeSpan.FromSeconds(15);

        /// <summary>
        /// 上次选中的区服索引（落在 Zircon.ini 的 [Network] 段；越界或指向未开放区服时自动夹紧）。
        /// </summary>
        public static int SelectedRegionIndex { get; set; } = 0;

        /// <summary>
        /// 单个区服的显示名、连接端点与状态标签。
        /// </summary>
        public sealed class RegionInfo
        {
            public string Name { get; set; } = string.Empty;
            public string IP { get; set; } = string.Empty;
            public int Port { get; set; }
            public string Section { get; set; } = string.Empty;
            public string StatusTag { get; set; } = string.Empty;
            public bool AllowConnect { get; set; } = true;
            public string DisabledMessage { get; set; } = string.Empty;

            public string DisplayName => string.IsNullOrWhiteSpace(StatusTag)
                ? Name
                : $"{Name} [{StatusTag}]";

            public RegionInfo Clone() => new RegionInfo
            {
                Name = Name,
                IP = IP,
                Port = Port,
                Section = Section,
                StatusTag = StatusTag,
                AllowConnect = AllowConnect,
                DisabledMessage = DisabledMessage,
            };
        }

        // 内置正式区服表：不依赖任何外部文件，PC 与 Android 开箱即用。
        // 二区 永夜 = 当前默认区服；三区 破晓 = 预上线，默认禁止发起 TCP 连接。
        private static readonly RegionInfo[] BuiltInRegions =
        {
            new RegionInfo
            {
                Name = "二区 永夜",
                IP = "mir3.roote.cn",
                Port = 9540,
                Section = "Network",
                StatusTag = string.Empty,
                AllowConnect = true,
                DisabledMessage = string.Empty,
            },
            new RegionInfo
            {
                Name = "三区 破晓",
                IP = "mir3.roote.cn",
                Port = 9550,
                Section = "Network2",
                StatusTag = "预上线",
                AllowConnect = false,
                DisabledMessage = "三区 破晓 正在预上线筹备中，敬请期待",
            },
        };

        /// <summary>
        /// 必须加 [ConfigPropertyIgnore]：ConfigReader 会反射扫描 Config 上 [ConfigSection] 之后的
        /// 全部 public static 属性，并按属性类型查找 Read/Write 重载；List&lt;RegionInfo&gt; 没有对应
        /// 重载，缺少本特性会在启动读写 Zircon.ini 时抛 NullReferenceException。
        /// </summary>
        [ConfigPropertyIgnore]
        public static List<RegionInfo> Regions { get; } = new List<RegionInfo>();

        public static void EnsureRegionsLoaded()
        {
            if (Regions.Count == 0)
                LoadRegions();
        }

        public static RegionInfo GetSelectedRegion()
        {
            EnsureRegionsLoaded();

            if (SelectedRegionIndex < 0 || SelectedRegionIndex >= Regions.Count)
                SelectedRegionIndex = 0;

            return Regions[SelectedRegionIndex];
        }

        public static string GetRegionIP()
        {
            RegionInfo region = GetSelectedRegion();
            return region != null && !string.IsNullOrWhiteSpace(region.IP) ? region.IP : DefaultIPAddress;
        }

        public static int GetRegionPort()
        {
            RegionInfo region = GetSelectedRegion();
            return region != null && region.Port > 0 && region.Port <= 65535 ? region.Port : DefaultPort;
        }

        public static string GetRegionDisplayName()
        {
            RegionInfo region = GetSelectedRegion();
            return region?.DisplayName ?? string.Empty;
        }

        /// <summary>
        /// 加载多区服列表：
        /// 1. 若指定 overrideFilePath 或客户端目录存在独立 Servers.ini，解析其中全部 [Network*] 段（顺序保留）；
        /// 2. 文件不存在或未解析到任何有效区服（IP 非空且 1 &lt;= Port &lt;= 65535）时回退内置 BuiltInRegions；
        /// 3. 自动把 SelectedRegionIndex 夹紧到 [0, Regions.Count - 1]，并跳过 AllowConnect=false 的区服。
        /// 注意：本方法只读 Servers.ini，绝不写或删除 Zircon.ini。
        /// </summary>
        public static void LoadRegions(string overrideFilePath = null)
        {
            Regions.Clear();

            string iniPath = ResolveRegionsFilePath(overrideFilePath);
            if (!string.IsNullOrEmpty(iniPath) && File.Exists(iniPath))
            {
                try
                {
                    ParseRegionsFromIni(File.ReadAllLines(iniPath));
                }
                catch
                {
                    Regions.Clear();
                }
            }

            if (Regions.Count == 0)
            {
                foreach (RegionInfo item in BuiltInRegions)
                    Regions.Add(item.Clone());
            }

            if (SelectedRegionIndex < 0 || SelectedRegionIndex >= Regions.Count)
                SelectedRegionIndex = 0;

            if (!Regions[SelectedRegionIndex].AllowConnect)
            {
                int firstOpen = Regions.FindIndex(r => r.AllowConnect);
                if (firstOpen >= 0)
                    SelectedRegionIndex = firstOpen;
            }
        }

        private static string ResolveRegionsFilePath(string overrideFilePath)
        {
            if (!string.IsNullOrWhiteSpace(overrideFilePath))
                return overrideFilePath;

            string baseDirPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Servers.ini");
            if (File.Exists(baseDirPath))
                return baseDirPath;

            string cwdPath = Path.Combine(Directory.GetCurrentDirectory(), "Servers.ini");
            if (File.Exists(cwdPath))
                return cwdPath;

            return null;
        }

        private static void ParseRegionsFromIni(string[] lines)
        {
            if (lines == null || lines.Length == 0) return;

            var orderedSections = new List<(string Name, Dictionary<string, string> Props)>();
            var sectionLookup = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> currentProps = null;

            foreach (string rawLine in lines)
            {
                if (rawLine == null) continue;

                // 兼容 UTF-8 BOM、前后空白、; 与 # 注释行。
                string t = rawLine.Trim().TrimStart('\uFEFF');
                if (string.IsNullOrEmpty(t) || t.StartsWith(";") || t.StartsWith("#")) continue;

                if (t.StartsWith("[") && t.EndsWith("]") && t.Length > 2)
                {
                    string secName = t.Substring(1, t.Length - 2).Trim();
                    if (string.IsNullOrEmpty(secName))
                    {
                        currentProps = null;
                        continue;
                    }

                    if (!sectionLookup.TryGetValue(secName, out currentProps))
                    {
                        currentProps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        sectionLookup[secName] = currentProps;
                        orderedSections.Add((secName, currentProps));
                    }
                }
                else if (currentProps != null)
                {
                    int eq = t.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = t.Substring(0, eq).Trim();
                        string val = t.Substring(eq + 1).Trim();
                        if (!string.IsNullOrEmpty(key))
                            currentProps[key] = val;
                    }
                }
            }

            int regionIdx = 0;
            foreach (var (secName, props) in orderedSections)
            {
                if (!secName.StartsWith("Network", StringComparison.OrdinalIgnoreCase)) continue;

                if (!props.TryGetValue("IPAddress", out string ip) || string.IsNullOrWhiteSpace(ip)) continue;
                if (!props.TryGetValue("Port", out string portStr) || !int.TryParse(portStr, out int port)) continue;
                if (port < 1 || port > 65535) continue;

                if (!props.TryGetValue("RegionName", out string name) || string.IsNullOrWhiteSpace(name))
                    props.TryGetValue(secName + "RegionName", out name);
                if (string.IsNullOrWhiteSpace(name))
                    name = regionIdx < BuiltInRegions.Length ? BuiltInRegions[regionIdx].Name : secName;

                props.TryGetValue("StatusTag", out string statusTag);

                bool allowConnect = true;
                if (props.TryGetValue("AllowConnect", out string allowStr) && bool.TryParse(allowStr, out bool parsedAllow))
                    allowConnect = parsedAllow;

                props.TryGetValue("DisabledMessage", out string disabledMsg);

                Regions.Add(new RegionInfo
                {
                    Name = name.Trim(),
                    IP = ip.Trim(),
                    Port = port,
                    Section = secName,
                    StatusTag = statusTag ?? string.Empty,
                    AllowConnect = allowConnect,
                    DisabledMessage = disabledMsg ?? string.Empty,
                });
                regionIdx++;
            }
        }


        [ConfigSection("Audit")]
        public static bool SentryEnabled { get; set; } = false;
        public static string SentryDSN { get; set; } = "";


        [ConfigSection("Graphics")]
        public static bool FullScreen { get; set; } = true;
        public static bool VSync { get; set; }
        public static bool LimitFPS { get; set; }
        public static bool ExtendedLogin { get; set; }
        public static Size GameSize { get; set; } = IntroSceneSize;
        public static string DefaultMonitor { get; set; } = string.Empty;
        // Zero follows the current monitor DPI.
        public static int WindowScalePercent { get; set; } = 0;
        public static int UIScalePercent { get; set; } = 100;
        public static string RenderingPipeline { get; set; } = RenderingPipelineIds.SilkDXD3D11;
        public static bool UseZlAtlasPages { get; set; } = true;
        public static bool UseD3D11SpriteBatch { get; set; } = false;
        public static TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(30);
        public static string FontName { get; set; } = "Microsoft Sans Serif";
        public static string MapPath { get; set; } = Paths.ToLocal(@".\Map\");
        public static bool ClipMouse { get; set; } = false;
        public static bool DebugLabel { get; set; } = false;
        public const float MinimumFontSizeModifier = -2F;
        public const float MaximumFontSizeModifier = 2F;

        public static float FontSizeMod
        {
            get => _FontSizeMod;
            set => _FontSizeMod = Math.Max(MinimumFontSizeModifier, Math.Min(MaximumFontSizeModifier, value));
        }
        private static float _FontSizeMod;
        public static string Language { get; set; } = "Chinese";
        public static bool Borderless { get; set; } = false;
        public static bool SmoothMove { get; set; } = false;
        public static float ShadowOpacity { get; set; } = 0.5F;
        public static bool ColourGrading { get; set; } = true;


        [ConfigSection("Sound")]
        public static bool SoundInBackground { get; set; } = true;
        public static int SoundOverLap { get; set; } = 5;
        public static int SystemVolume { get; set; } = 25;
        public static bool SystemVolumeMuted { get; set; } = false;
        public static int MusicVolume { get; set; } = 25;
        public static bool MusicVolumeMuted { get; set; } = false;
        public static int PlayerVolume { get; set; } = 25;
        public static bool PlayerVolumeMuted { get; set; } = false;
        public static int MonsterVolume { get; set; } = 25;
        public static bool MonsterVolumeMuted { get; set; } = false;
        public static int MagicVolume { get; set; } = 25;
        public static bool MagicVolumeMuted { get; set; } = false;

        [ConfigSection("Login")]
        public static bool RememberDetails { get; set; } = false;
        public static string RememberedEMail { get; set; } = string.Empty;
        public static string RememberedPassword { get; set; } = string.Empty;

        [ConfigSection("MonsterImage")]
        // 数据修复：DG3 数据里个别怪物 Image=0（没有外观 → 完全看不见）。
        // 格式："怪物Index=外观值,怪物Index=外观值"，例如：
        //   [MonsterImage]
        //   FallbackOverrides=40039=124,40040=124
        // 这里只影响客户端渲染，不需要改数据库、不需要重编。
        public static string FallbackOverrides { get; set; } = "";

        /// <summary>
        /// [MonsterImage] 段的"直接外观覆盖"原文，例如 "40039=Mon_9:7"（库名:BodyShape）。
        /// 与 FallbackOverrides 同段；它本身是 string，ConfigReader 可以正常读写。
        /// </summary>
        public static string DirectOverrides { get; set; } = "";

        static Dictionary<int, MonsterImage> _monsterImageOverrides;

        /// <summary>
        /// 解析后的"怪物外观覆盖表"。
        /// 必须加 [ConfigPropertyIgnore]：ConfigReader 会遍历类型的**所有 public static 属性**，
        /// 用反射找 `Read(Type,string,string,属性类型)` 重载；Dictionary 没有对应重载会拿到 null 并 NRE
        /// （表现为客户端一启动就 NullReferenceException）。
        /// </summary>
        [ConfigPropertyIgnore]
        public static Dictionary<int, MonsterImage> MonsterImageOverrides
        {
            get
            {
                if (_monsterImageOverrides != null) return _monsterImageOverrides;

                var map = new Dictionary<int, MonsterImage>();

                foreach (string part in (FallbackOverrides ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] pair = part.Split('=');
                    if (pair.Length != 2) continue;

                    if (!int.TryParse(pair[0].Trim(), out int monsterIndex)) continue;
                    if (!int.TryParse(pair[1].Trim(), out int image)) continue;

                    map[monsterIndex] = (MonsterImage)image;
                }

                _monsterImageOverrides = map;
                return map;
            }
        }

        [ConfigPropertyIgnore]
        public static Dictionary<int, (LibraryFile Library, int BodyShape)> MonsterDirectAppearanceOverrides
        {
            get
            {
                if (_monsterDirectOverrides != null) return _monsterDirectOverrides;

                var map = new Dictionary<int, (LibraryFile, int)>();

                // 格式："40039=Mon_9:7,40040=Mon_9:7"（库名:BodyShape）
                foreach (string part in (DirectOverrides ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] pair = part.Split('=');
                    if (pair.Length != 2) continue;

                    if (!int.TryParse(pair[0].Trim(), out int monsterIndex)) continue;

                    string[] value = pair[1].Trim().Split(':');
                    if (value.Length != 2) continue;

                    if (!Enum.TryParse(value[0].Trim(), true, out LibraryFile library)) continue;
                    if (!int.TryParse(value[1].Trim(), out int bodyShape)) continue;

                    map[monsterIndex] = (library, bodyShape);
                }

                _monsterDirectOverrides = map;
                return map;
            }
        }

        static Dictionary<int, (LibraryFile Library, int BodyShape)> _monsterDirectOverrides;

        [ConfigSection("Game")]
        public static bool DrawEffects { get; set; } = true;
        public static bool DrawParticles { get; set; } = false;
        public static bool DrawWeather { get; set; } = true;
        public static bool ShowTargetOutline { get; set; } = true;
        public static bool ShowItemNames { get; set; } = true;
        public static bool DenseLoot { get; set; } = false;
        public static bool ShowMonsterNames { get; set; } = true;
        public static bool ShowPlayerNames { get; set; } = true;
        public static bool ShowNPCNames { get; set; } = true;
        public static bool ShowUserHealth { get; set; } = true;
        public static bool ShowMonsterHealth { get; set; } = true;
        public static bool ShowDamageNumbers { get; set; } = true;
        public static bool EscapeCloseAll { get; set; } = false;
        public static bool ShiftOpenChat { get; set; } = true;
        public static bool SpecialRepair { get; set; } = true;
        public static bool RightClickDeTarget { get; set; } = true;
        public static bool HideChatBar { get; set; } = true;
        public static bool ShowMagicBarFrames { get; set; } = true;

        public static bool MonsterBoxExpanded { get; set; } = true;
        public static bool MonsterBoxVisible { get; set; } = true;
        public static bool QuestTrackerVisible { get; set; } = true;

        public static bool LogChat { get; set; } = true;

        public static int RankingClass { get; set; } = (int)RequiredClass.All;
        public static bool RankingOnline { get; set; } = true;
        public static string HighlightedItems { get; set; } = string.Empty;

        /// <summary>拾取过滤：角色不拾取（物品名，逗号分隔）。</summary>
        public static string PickFilterCharacter { get; set; } = string.Empty;

        /// <summary>拾取过滤：宠物不拾取（物品名，逗号分隔）。</summary>
        public static string PickFilterCompanion { get; set; } = string.Empty;

        [ConfigSection("Colours")]
        public static Color LocalTextForeColour { get; set; } = Color.White;
        public static Color GMWhisperInTextForeColour { get; set; } = Color.Red;
        public static Color WhisperInTextForeColour { get; set; } = Color.Cyan;
        public static Color WhisperOutTextForeColour { get; set; } = Color.Aquamarine;
        public static Color GroupTextForeColour { get; set; } = Color.Plum;
        public static Color GuildTextForeColour { get; set; } = Color.LightPink;
        public static Color ShoutTextForeColour { get; set; } = Color.Yellow;
        public static Color GlobalTextForeColour { get; set; } = Color.Lime;
        public static Color ObserverTextForeColour { get; set; } = Color.Silver;
        public static Color HintTextForeColour { get; set; } = Color.AntiqueWhite;
        public static Color SystemTextForeColour { get; set; } = Color.Red;
        public static Color GainsTextForeColour { get; set; } = Color.GreenYellow;
        public static Color AnnouncementTextForeColour { get; set; } = Color.DarkBlue;

        public static Color LocalTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GMWhisperInTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);
        public static Color WhisperInTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color WhisperOutTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GroupTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GuildTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color ShoutTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GlobalTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color ObserverTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color HintTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color SystemTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);
        public static Color GainsTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color AnnouncementTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);

        [ConfigSection("Target Colours")]
        public static Color TargetMonsterLowLevelColour { get; set; } = Color.LimeGreen;
        public static Color TargetMonsterSameLevelColour { get; set; } = Color.Yellow;
        public static Color TargetMonsterHighLevelColour { get; set; } = Color.Red;
        public static Color TargetMonsterFriendlyColour { get; set; } = Color.Cyan;
        public static Color TargetPlayerFriendlyColour { get; set; } = Color.Cyan;
        public static Color TargetPlayerEnemyColour { get; set; } = Color.Red;
        public static Color TargetNPCColour { get; set; } = Color.Cyan;



        // ==== 旧客户端辅助面板兼容配置（1:1 移植用，不写入 ini）====
        [ConfigPropertyIgnore] public static bool Boss提示 { get; set; }
        [ConfigPropertyIgnore] public static System.Collections.Generic.List<Client.Compat.MagicHelper> magics { get; set; } = new System.Collections.Generic.List<Client.Compat.MagicHelper>();
        [ConfigPropertyIgnore] public static bool Tab捡取 { get; set; }
        [ConfigPropertyIgnore] public static long 多少秒无经验或者未杀死目标自动随机 { get; set; }
        [ConfigPropertyIgnore] public static long 多少秒一次自动喊话 { get; set; }
        [ConfigPropertyIgnore] public static bool 范围挂机 { get; set; }
        [ConfigPropertyIgnore] public static System.Drawing.Point 范围挂机坐标 { get; set; }
        [ConfigPropertyIgnore] public static long 范围距离 { get; set; }
        [ConfigPropertyIgnore] public static long 隔多少秒自动练技能 { get; set; }
        [ConfigPropertyIgnore] public static long 隔多少秒自动随机一次 { get; set; }
        [ConfigPropertyIgnore] public static bool 攻击锁定目标 { get; set; }
        [ConfigPropertyIgnore] public static Library.MagicType 挂机自动技能 { get; set; }
        [ConfigPropertyIgnore] public static bool 关闭经验提示 { get; set; }
        [ConfigPropertyIgnore] public static bool 金币自动换金票 { get; set; }
        [ConfigPropertyIgnore] public static bool 开始挂机 { get; set; }
        [ConfigPropertyIgnore] public static bool 快速小退 { get; set; }
        public static bool 快速自动拾取 { get; set; }
        [ConfigPropertyIgnore] public static bool 免SHIFT { get; set; }
        [ConfigPropertyIgnore] public static bool 免蜡烛 { get; set; }
        [ConfigPropertyIgnore] public static bool 免助跑 { get; set; }
        [ConfigPropertyIgnore] public static bool 跑不停 { get; set; }
        [ConfigPropertyIgnore] public static bool 清理尸体 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否关闭NPC话 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否关闭怪物话 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启挂机自动技能 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启回城保护 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启每间隔自动随机 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启鼠标中间按钮自动使用技能 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启鼠标中间按钮自动使用坐骑 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启随机保护 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启指定时间无经验或者未杀死目标自动随机 { get; set; }
        [ConfigPropertyIgnore] public static object 自动技能1 { get; set; }
        [ConfigPropertyIgnore] public static object 自动技能2 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启自动练技能 { get; set; }
        [ConfigPropertyIgnore] public static int 鼠标中间按钮使用F几的技能 { get; set; }
        [ConfigPropertyIgnore] public static bool 数字显血 { get; set; }
        [ConfigPropertyIgnore] public static bool 死亡红屏 { get; set; }
        [ConfigPropertyIgnore] public static bool 死亡回城 { get; set; }
        [ConfigPropertyIgnore] public static bool 锁怪效果 { get; set; }
        [ConfigPropertyIgnore] public static int 天气效果 { get; set; }
        [ConfigPropertyIgnore] public static bool 稳如泰山 { get; set; }
        [ConfigPropertyIgnore] public static long 血量剩下百分之多少时自动回城 { get; set; }
        [ConfigPropertyIgnore] public static long 血量剩下百分之多少时自动随机 { get; set; }
        [ConfigPropertyIgnore] public static bool 在安全处有效 { get; set; }
        [ConfigPropertyIgnore] public static bool 转生残影 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动躲避 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动风之闪避 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动风之守护 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动关组 { get; set; }
        [ConfigPropertyIgnore] public static System.Collections.Generic.List<string> 自动喊话内内容 { get; set; } = new System.Collections.Generic.List<string>();
        [ConfigPropertyIgnore] public static bool 自动换毒 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动换符 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动回复 { get; set; }
        [ConfigPropertyIgnore] public static int 自动回复时用第几行句子 { get; set; }
        [ConfigPropertyIgnore] public static long 自动技能1多长时间使用一次 { get; set; }
        [ConfigPropertyIgnore] public static long 自动技能2多长时间使用一次 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动莲月 { get; set; }
        [ConfigPropertyIgnore] public static int 自动练F几技能 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动烈火 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动魔法盾 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动魔光盾 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动凝血 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动破血 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动上毒 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动四花 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动天打雷劈 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动铁布衫 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动翔空 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动阴阳盾 { get; set; }
        [ConfigPropertyIgnore] public static bool 组队数字显血 { get; set; }

        [ConfigPropertyIgnore] public static bool 是否开启自动技能1 { get; set; }
        [ConfigPropertyIgnore] public static bool 是否开启自动技能2 { get; set; }

        /// <summary>保护页：恢复石自动补红药。</summary>
        public static bool AutoHealthStone { get; set; }

        /// <summary>保护页：补红药触发血量百分比。</summary>
        public static int AutoHealthPercent { get; set; } = 50;

        /// <summary>保护页：恢复石自动补蓝药。</summary>
        public static bool AutoManaStone { get; set; }

        /// <summary>保护页：补蓝药触发魔法百分比。</summary>
        public static int AutoManaPercent { get; set; } = 50;

        // ==== 辅助-职业自动技能（1:1 面板用）====
        [ConfigPropertyIgnore] public static bool 自动刺杀 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动半月弯刀 { get; set; }
        [ConfigPropertyIgnore] public static bool 刀刀烈火 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动冷酷 { get; set; }
        [ConfigPropertyIgnore] public static bool 自动暗影形态 { get; set; }
    }
}

// 旧客户端辅助面板（BigPatchDialog 1:1 移植）所需的兼容桩。
// 这些类型在旧 shenhua 分支存在、当前源码没有；这里提供最小实现，
// 对应功能在当前版本不生效（界面控件应置灰）。
using System.Collections.Generic;
using Library;
using Library.SystemModels;
using MirDB;

namespace Client.Compat
{
    /// <summary>旧面板里的天气选项。</summary>
    public enum WeatherSetting
    {
        None = 0,
        Default = 1,
        Fog = 2,
        BurningFog = 3,
        Rain = 4,
        Snow = 5,
        SandStorm = 6,
        Everfall = 7,
    }

    /// <summary>旧面板里的自动战斗配置槽（当前版本不发送该包）。</summary>
    public sealed class AutoFightConfChanged
    {
        public object Slot { get; set; }
        public bool Enabled { get; set; }
    }

    /// <summary>旧客户端全局快捷设置（仅用于界面绑定，当前不生效）。</summary>
    public static class AutoSetConf
    {
        public static object SetAutojinpiaoBox { get; set; }
        public static object Kuaisuxiaotui { get; set; }
        public static object SetFlamingSwordBox { get; set; }
        public static object SetDragobRiseBox { get; set; }
        public static object SetBladeStormBox { get; set; }
        public static object SetDragonRiseBox { get; set; }
        public static object SetAutoOnHookBox { get; set; }
    }

    /// <summary>旧客户端的全局表集合。</summary>
    public static class CartoonGlobals
    {
        public static int MaxGold = int.MaxValue;
        public static DBCollection<MagicInfo> MagicInfoList => Globals.MagicInfoList;
    }

    /// <summary>旧面板的魔法助手条目（当前版本只保留界面字段）。</summary>
    public sealed class MagicHelper
    {
        public object obj { get; set; }
        public string Name { get; set; }
        public MagicType TypeID { get; set; }
        public object Key { get; set; }
        public bool LockPlayer { get; set; }
        public bool LockMonster { get; set; }
        public object Amulet { get; set; }
    }

    /// <summary>旧面板的整理背包动作（当前版本不支持，置灰）。</summary>
    public sealed class SortBagItem { public object Value { get; set; } }

    /// <summary>接受旧包对象但不发送（对应功能置灰）。</summary>
    public static class OldCompat
    {
        public static void NoOp(object ignored) { }

        public static readonly List<object> Ignored = new List<object>();
    }
}

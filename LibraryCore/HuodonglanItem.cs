using System;

namespace Library
{
    /// <summary>
    /// 活动栏图标所在图库。
    /// 只暴露「必定加载」的通用图库，不直接使用顺序敏感的 LibraryFile 枚举
    /// （Libraries.cs 中部分枚举成员没有文件映射，运行期取不到图库会表现为图标空白且无报错）。
    /// </summary>
    public enum HuodongIcon
    {
        无 = 0,
        GameInter = 1,
        GameInter2 = 2,
    }

    /// <summary>
    /// 活动栏条目：一条结构化活动数据。
    /// 本类同时被 ini 持久化（ConfigReader）与网络下发（Packet 反射序列化）使用，因此：
    /// 1) 属性必须是 public 且带 setter；
    /// 2) 必须保留 public 无参构造（Packet.ReadObject 用 Activator.CreateInstance）；
    /// 3) 属性顺序改动会影响网络包结构，客户端与服务端必须使用同一份 LibraryCore。
    /// </summary>
    public sealed class HuodonglanItem
    {
        /// <summary>活动标题，显示在标签页上。</summary>
        public string Biaoti { get; set; } = string.Empty;

        /// <summary>活动正文，多行用换行分隔。</summary>
        public string Neirong { get; set; } = string.Empty;

        /// <summary>活动图标所在的通用图库。</summary>
        public HuodongIcon Tuku { get; set; } = HuodongIcon.无;

        /// <summary>图库内的图片索引，-1 表示不显示图标。</summary>
        public int TukuIndex { get; set; } = -1;

        /// <summary>活动开始时间，DateTime.MinValue 表示不限。</summary>
        public DateTime Kaishi { get; set; } = DateTime.MinValue;

        /// <summary>活动结束时间，DateTime.MinValue 表示不限。</summary>
        public DateTime Jieshu { get; set; } = DateTime.MinValue;

        /// <summary>显示顺序，值小的排在前面。</summary>
        public int Paixu { get; set; }

        /// <summary>是否启用。</summary>
        public bool Qiyong { get; set; } = true;

        public HuodonglanItem()
        {
        }

        public HuodonglanItem Clone()
        {
            return new HuodonglanItem
            {
                Biaoti = Biaoti,
                Neirong = Neirong,
                Tuku = Tuku,
                TukuIndex = TukuIndex,
                Kaishi = Kaishi,
                Jieshu = Jieshu,
                Paixu = Paixu,
                Qiyong = Qiyong,
            };
        }

        /// <summary>配置界面表格与日志中显示用的简短描述。</summary>
        public override string ToString()
        {
            if (!string.IsNullOrEmpty(Biaoti))
                return Biaoti;

            return string.IsNullOrEmpty(Neirong) ? "(空活动)" : Neirong;
        }
    }
}

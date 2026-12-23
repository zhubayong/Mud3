using Library.Network;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Library
{
    public sealed class Stats
    {
        public SortedDictionary<Stat, int> Values { get; set; } = new SortedDictionary<Stat, int>();

        [IgnorePropertyPacket]
        public int Count => Values.Sum(pair => Math.Abs(pair.Value));

        [IgnorePropertyPacket]
        public int this[Stat stat]
        {
            get
            {
                int result;

                return !Values.TryGetValue(stat, out result) ? 0 : result;
            }
            set
            {
                if (value == 0)
                {
                    if (Values.ContainsKey(stat))
                        Values.Remove(stat);
                    return;
                }

                Values[stat] = value;
            }
        }

        public Stats()
        { }

        // DG3 data can contain stat values outside this (older) enum. Reflection by name then
        // finds no member, so return null instead of throwing IndexOutOfRange.
        private static StatDescription GetStatDescription(Stat stat)
        {
            MemberInfo[] infos = stat.GetType().GetMember(stat.ToString());

            if (infos.Length == 0) return null;

            return infos[0].GetCustomAttribute<StatDescription>();
        }

        public Stats(Stats stats, bool client = false)
        {
            foreach (KeyValuePair<Stat, int> pair in stats.Values)
            {
                var stat = pair.Key;

                StatDescription info = GetStatDescription(stat);

                if (!client || info == null || !info.ServerOnly)
                {
                    this[pair.Key] += pair.Value;
                }
            }
        }
        public Stats(BinaryReader reader)
        {
            int count = reader.ReadInt32();

            for (int i = 0; i < count; i++)
                Values[(Stat)reader.ReadInt32()] = reader.ReadInt32();
        }
        public void Add(Stats stats, bool addElements = true)
        {
            foreach (KeyValuePair<Stat, int> pair in stats.Values)
                switch (pair.Key)
                {
                    case Stat.FireAttack:
                    case Stat.LightningAttack:
                    case Stat.IceAttack:
                    case Stat.WindAttack:
                    case Stat.HolyAttack:
                    case Stat.DarkAttack:
                    case Stat.PhantomAttack:
                        if (addElements)
                            this[pair.Key] += pair.Value;
                        break;
                    case Stat.ItemReviveTime:
                        if (pair.Value == 0) continue;

                        if (this[pair.Key] == 0)
                            this[pair.Key] = pair.Value;
                        else
                            this[pair.Key] = Math.Min(this[pair.Key], pair.Value);
                        break;
                    default:
                        this[pair.Key] += pair.Value;
                        break;
                }
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(Values.Count);

            foreach (KeyValuePair<Stat, int> pair in Values)
            {
                writer.Write((int)pair.Key);
                writer.Write(pair.Value);
            }
        }

        public string GetTitle(Stat stat, bool groupSpellPower = true)
        {
            StatDescription description = GetStatDescription(stat);

            if (description == null) return null;

            List<Stat> list;
            string value;
            switch (description.Mode)
            {
                case StatType.None:
                    return null;
                case StatType.Default:
                    return description.Title;
                case StatType.Min:
                    if (this[description.MaxStat] != 0) return null;

                    return description.Title;
                case StatType.Max:
                    return description.Title;
                case StatType.Percent:
                    return description.Title;
                case StatType.Text:
                    return description.Title;
                case StatType.Time:
                    if (this[stat] < 0)
                        return description.Title;

                    return description.Title;
                case StatType.SpellPower:
                    if (description.MinStat == stat && this[description.MaxStat] != 0) return null;

                    if (this[Stat.MinMC] != this[Stat.MinSC] || this[Stat.MaxMC] != this[Stat.MaxSC] || !groupSpellPower)
                        return description.Title;

                    if (stat != Stat.MaxSC) return null;

                    return "Spell Power";
                case StatType.AttackElement:
                    return $"E. Atk";
                case StatType.ElementResistance:

                    list = new List<Stat>();
                    foreach (KeyValuePair<Stat, int> pair in Values)
                    {
                        if (GetStatDescription(pair.Key)?.Mode == StatType.ElementResistance) list.Add(pair.Key);
                    }

                    if (list.Count == 0)
                        return null;

                    bool ei;
                    bool hasAdv = false, hasDis = false;

                    foreach (Stat s in list)
                    {
                        if (this[s] > 0)
                            hasAdv = true;

                        if (this[s] < 0)
                            hasDis = true;
                    }

                    if (!hasAdv) // EV Online
                    {
                        ei = false;

                        if (list[0] != stat) return null;
                    }
                    else
                    {
                        if (!hasDis && list[0] != stat) return null;

                        ei = list[0] == stat;

                        if (!ei && list[1] != stat) return null; //Impossible to be false and have less than 2 stats.
                    }

                    value = ei ? $"E. Adv" : $"E. Dis";

                    return value;
                default: return null;
            }
        }

        public string GetDisplay(Stat stat)
        {
            StatDescription description = GetStatDescription(stat);

            if (description == null) return null;

            List<Stat> list;
            string value;
            bool neecComma;
            switch (description.Mode)
            {
                case StatType.None:
                    return null;
                case StatType.Default:
                    return description.Title + ": " + string.Format(description.Format, this[stat]);
                case StatType.Min:
                    if (this[description.MaxStat] != 0) return null;

                    return description.Title + ": " + string.Format(description.Format, this[stat]);
                case StatType.Max:
                    return description.Title + ": " + string.Format(description.Format, this[description.MinStat], this[stat]);
                case StatType.Percent:
                    return description.Title + ": " + string.Format(description.Format, this[stat] / 100D);
                case StatType.Text:
                    return description.Title;
                case StatType.Time:
                    if (this[stat] < 0)
                        return description.Title + ": Permanent";

                    return description.Title + ": " + Functions.ToString(TimeSpan.FromSeconds(this[stat]), true);
                case StatType.SpellPower:
                    if (description.MinStat == stat && this[description.MaxStat] != 0) return null;

                    if (this[Stat.MinMC] != this[Stat.MinSC] || this[Stat.MaxMC] != this[Stat.MaxSC])
                        return description.Title + ": " + string.Format(description.Format, this[description.MinStat], this[stat]);

                    if (this[Stat.MaxSC] != 0)
                    {
                        if (stat != Stat.MaxSC) return null;
                    }
                    else
                    {
                        if (stat != Stat.MinSC) return null;
                    }

                    return "Spell Power: " + string.Format(description.Format, this[description.MinStat], this[stat]);
                case StatType.AttackElement:

                    list = new List<Stat>();
                    foreach (KeyValuePair<Stat, int> pair in Values)
                        if (GetStatDescription(pair.Key)?.Mode == StatType.AttackElement) list.Add(pair.Key);

                    if (list.Count == 0 || list[0] != stat)
                        return null;

                    value = $"E. Atk: ";

                    neecComma = false;
                    foreach (Stat s in list)
                    {
                        description = GetStatDescription(s);

                        if (description == null) continue;

                        if (neecComma)
                            value += $", ";

                        value += $"{description.Title} +" + this[s];
                        neecComma = true;
                    }
                    return value;
                case StatType.ElementResistance:

                    list = new List<Stat>();
                    foreach (KeyValuePair<Stat, int> pair in Values)
                    {
                        if (GetStatDescription(pair.Key)?.Mode == StatType.ElementResistance) list.Add(pair.Key);
                    }

                    if (list.Count == 0)
                        return null;

                    bool ei;
                    bool hasAdv = false, hasDis = false;

                    foreach (Stat s in list)
                    {
                        if (this[s] > 0)
                            hasAdv = true;

                        if (this[s] < 0)
                            hasDis = true;
                    }

                    if (!hasAdv) // EV Online
                    {
                        ei = false;

                        if (list[0] != stat) return null;
                    }
                    else
                    {
                        if (!hasDis && list[0] != stat) return null;

                        ei = list[0] == stat;

                        if (!ei && list[1] != stat) return null; //Impossible to be false and have less than 2 stats.
                    }


                    value = ei ? $"E. Adv: " : $"E. Dis: ";

                    neecComma = false;


                    foreach (Stat s in list)
                    {
                        description = GetStatDescription(s);

                        if (description == null) continue;

                        if ((this[s] > 0) != ei) continue;

                        if (neecComma)
                            value += $", ";

                        value += $"{description.Title} x" + Math.Abs(this[s]);
                        neecComma = true;
                    }

                    return value;
                default: return null;
            }
        }

        public string GetFormat(Stat stat)
        {
            StatDescription description = GetStatDescription(stat);

            if (description == null) return null;

            switch (description.Mode)
            {
                case StatType.Default:
                    return string.Format(description.Format, this[stat]);
                case StatType.Min:
                    return this[description.MaxStat] == 0 ? (string.Format(description.Format, this[stat])) : null;
                case StatType.Max:
                case StatType.SpellPower:
                    return string.Format(description.Format, this[description.MinStat], this[stat]);
                case StatType.Percent:
                    return string.Format(description.Format, this[stat] / 100D);
                case StatType.Text:
                    return description.Format;
                case StatType.Time:
                    if (this[stat] < 0)
                        return "Permanent";

                    return Functions.ToString(TimeSpan.FromSeconds(this[stat]), true);
                default: return null;
            }
        }

        public bool Compare(Stats s2)
        {
            if (Values.Count != s2.Values.Count) return false;

            foreach (KeyValuePair<Stat, int> value in Values)
                if (s2[value.Key] != value.Value) return false;

            return true;
        }

        public void Clear()
        {
            Values.Clear();
        }

        public bool HasElementalWeakness()
        {
            return
                this[Stat.FireResistance] <= 0 && this[Stat.IceResistance] <= 0 && this[Stat.LightningResistance] <= 0 && this[Stat.WindResistance] <= 0 &&
                this[Stat.HolyResistance] <= 0 && this[Stat.DarkResistance] <= 0 &&
                this[Stat.PhantomResistance] <= 0 && this[Stat.PhysicalResistance] <= 0;
        }

        public Stat GetWeaponElement()
        {
            switch ((Element)this[Stat.WeaponElement])
            {
                case Element.Fire:
                    return Stat.FireAttack;
                case Element.Ice:
                    return Stat.IceAttack;
                case Element.Lightning:
                    return Stat.LightningAttack;
                case Element.Wind:
                    return Stat.WindAttack;
                case Element.Holy:
                    return Stat.HolyAttack;
                case Element.Dark:
                    return Stat.DarkAttack;
                case Element.Phantom:
                    return Stat.PhantomAttack;
            }

            foreach (KeyValuePair<Stat, int> pair in Values)
            {
                switch (pair.Key)
                {
                    case Stat.FireAttack:
                        return Stat.FireAttack;
                    case Stat.IceAttack:
                        return Stat.IceAttack;
                    case Stat.LightningAttack:
                        return Stat.LightningAttack;
                    case Stat.WindAttack:
                        return Stat.WindAttack;
                    case Stat.HolyAttack:
                        return Stat.HolyAttack;
                    case Stat.DarkAttack:
                        return Stat.DarkAttack;
                    case Stat.PhantomAttack:
                        return Stat.PhantomAttack;
                }
            }

            return Stat.None;
        }

        public int GetWeaponElementValue()
        {
            return this[Stat.FireAttack] + this[Stat.IceAttack] + this[Stat.LightningAttack] + this[Stat.WindAttack] + this[Stat.HolyAttack] + this[Stat.DarkAttack] + this[Stat.PhantomAttack];
        }

        public int GetElementValue(Element element)
        {
            switch (element)
            {
                case Element.Fire:
                    return this[Stat.FireAttack];
                case Element.Ice:
                    return this[Stat.IceAttack];
                case Element.Lightning:
                    return this[Stat.LightningAttack];
                case Element.Wind:
                    return this[Stat.WindAttack];
                case Element.Holy:
                    return this[Stat.HolyAttack];
                case Element.Dark:
                    return this[Stat.DarkAttack];
                case Element.Phantom:
                    return this[Stat.PhantomAttack];
                default:
                    return 0;
            }
        }

        public int GetAffinityValue(Element element)
        {
            switch (element)
            {
                case Element.Fire:
                    return this[Stat.FireAffinity];
                case Element.Ice:
                    return this[Stat.IceAffinity];
                case Element.Lightning:
                    return this[Stat.LightningAffinity];
                case Element.Wind:
                    return this[Stat.WindAffinity];
                case Element.Holy:
                    return this[Stat.HolyAffinity];
                case Element.Dark:
                    return this[Stat.DarkAffinity];
                case Element.Phantom:
                    return this[Stat.PhantomAffinity];
                default:
                    return 0;
            }
        }

        public int GetResistanceValue(Element element)
        {
            switch (element)
            {
                case Element.Fire:
                    return this[Stat.FireResistance];
                case Element.Ice:
                    return this[Stat.IceResistance];
                case Element.Lightning:
                    return this[Stat.LightningResistance];
                case Element.Wind:
                    return this[Stat.WindResistance];
                case Element.Holy:
                    return this[Stat.HolyResistance];
                case Element.Dark:
                    return this[Stat.DarkResistance];
                case Element.Phantom:
                    return this[Stat.PhantomResistance];
                case Element.None:
                    return this[Stat.PhysicalResistance];
                default:
                    return 0;
            }
        }
        public Element GetAffinityElement()
        {
            return Functions.GetAffinityElement(this);
        }
    }

    public enum Stat
    {
        [StatDescription(Title = "基础生命值", Format = "{0:+#0;-#0;#0}", Mode = StatType.None)]
        BaseHealth = 0,
        [StatDescription(Title = "基础魔法值", Format = "{0:+#0;-#0;#0}", Mode = StatType.None)]
        BaseMana,

        [StatDescription(Title = "生命值", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Health,
        [StatDescription(Title = "魔法值", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Mana,

        [StatDescription(Title = "防御", Format = "{0}-0", Mode = StatType.Min, MinStat = MinAC, MaxStat = MaxAC)]
        MinAC,
        [StatDescription(Title = "防御", Format = "{0}-{1}", Mode = StatType.Max, MinStat = MinAC, MaxStat = MaxAC)]
        MaxAC,
        [StatDescription(Title = "魔防", Format = "{0}-0", Mode = StatType.Min, MinStat = MinMR, MaxStat = MaxMR)]
        MinMR,
        [StatDescription(Title = "魔防", Format = "{0}-{1}", Mode = StatType.Max, MinStat = MinMR, MaxStat = MaxMR)]
        MaxMR,
        [StatDescription(Title = "攻击", Format = "{0}-0", Mode = StatType.Min, MinStat = MinDC, MaxStat = MaxDC)]
        MinDC,
        [StatDescription(Title = "攻击", Format = "{0}-{1}", Mode = StatType.Max, MinStat = MinDC, MaxStat = MaxDC)]
        MaxDC,
        [StatDescription(Title = "魔法", Format = "{0}-0", Mode = StatType.SpellPower, MinStat = MinMC, MaxStat = MaxMC)]
        MinMC,
        [StatDescription(Title = "魔法", Format = "{0}-{1}", Mode = StatType.SpellPower, MinStat = MinMC, MaxStat = MaxMC)]
        MaxMC,
        [StatDescription(Title = "道术", Format = "{0}-0", Mode = StatType.SpellPower, MinStat = MinSC, MaxStat = MaxSC)]
        MinSC,
        [StatDescription(Title = "道术", Format = "{0}-{1}", Mode = StatType.SpellPower, MinStat = MinSC, MaxStat = MaxSC)]
        MaxSC,

        [StatDescription(Title = "准确", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Accuracy,
        [StatDescription(Title = "敏捷", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Agility,
        [StatDescription(Title = "攻击速度", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        AttackSpeed,

        [StatDescription(Title = "照明距离", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Light,
        [StatDescription(Title = "力量", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Strength, //Also known as Inten (Intensity)
        [StatDescription(Title = "幸运", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Luck,

        [StatDescription(Title = "火属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        FireAttack,
        [StatDescription(Title = "火属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        FireResistance,

        [StatDescription(Title = "冰属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        IceAttack,
        [StatDescription(Title = "冰属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        IceResistance,

        [StatDescription(Title = "雷属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        LightningAttack,
        [StatDescription(Title = "雷属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        LightningResistance,

        [StatDescription(Title = "风属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        WindAttack,
        [StatDescription(Title = "风属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        WindResistance,

        [StatDescription(Title = "神圣属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        HolyAttack,
        [StatDescription(Title = "神圣属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        HolyResistance,

        [StatDescription(Title = "黑暗属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        DarkAttack,
        [StatDescription(Title = "黑暗属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        DarkResistance,

        [StatDescription(Title = "幻影属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.AttackElement)]
        PhantomAttack,
        [StatDescription(Title = "幻影属性", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        PhantomResistance,

        [StatDescription(Title = "舒适", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Comfort, //Regen Timer
        [StatDescription(Title = "生命吸取", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        LifeSteal,

        [StatDescription(Title = "经验获取率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        ExperienceRate,
        [StatDescription(Title = "掉落率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        DropRate,
        [StatDescription(Title = "空白属性", Mode = StatType.None)]
        None,
        [StatDescription(Title = "技能熟练度倍率", Format = "x{0}", Mode = StatType.Default)]
        SkillRate,

        [StatDescription(Title = "拾取范围", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        PickUpRadius,

        [StatDescription(Title = "总治疗量", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Healing,
        [StatDescription(Title = "单次最大治疗量", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        HealingCap,

        [StatDescription(Title = "隐身", Mode = StatType.Text)]
        Invisibility,

        [StatDescription(Title = "元素亲和：火", Mode = StatType.Text)]
        FireAffinity,
        [StatDescription(Title = "元素亲和：冰", Mode = StatType.Text)]
        IceAffinity,
        [StatDescription(Title = "元素亲和：雷", Mode = StatType.Text)]
        LightningAffinity,
        [StatDescription(Title = "元素亲和：风", Mode = StatType.Text)]
        WindAffinity,
        [StatDescription(Title = "元素亲和：神圣", Mode = StatType.Text)]
        HolyAffinity,
        [StatDescription(Title = "元素亲和：黑暗", Mode = StatType.Text)]
        DarkAffinity,
        [StatDescription(Title = "元素亲和：幻影", Mode = StatType.Text)]
        PhantomAffinity,

        [StatDescription(Title = "伤害反弹", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        ReflectDamage,

        [StatDescription(Mode = StatType.None)]
        WeaponElement,
        [StatDescription(Title = "临时无罪状态", Mode = StatType.Text)]
        Redemption,
        [StatDescription(Title = "生命值", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        HealthPercent,

        [StatDescription(Title = "暴击率", Format = "{0:+#0;-#0;#0}%", Mode = StatType.Default)]
        CriticalChance,

        [StatDescription(Title = "出售价提升5%", Format = "需{0}件及以上", Mode = StatType.Default)]
        SaleBonus5,
        [StatDescription(Title = "出售价提升10%", Format = "需{0}件及以上", Mode = StatType.Default)]
        SaleBonus10,
        [StatDescription(Title = "出售价提升15%", Format = "需{0}件及以上", Mode = StatType.Default)]
        SaleBonus15,
        [StatDescription(Title = "出售价提升20%", Format = "需{0}件及以上", Mode = StatType.Default)]
        SaleBonus20,

        [StatDescription(Title = "魔法护盾", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MagicShield,
        [StatDescription(Title = "隐身", Mode = StatType.Text)]
        Cloak,
        [StatDescription(Title = "潜行附加伤害", Format = "{0} per tick", Mode = StatType.Default)]
        CloakDamage,

        [StatDescription(Title = "重生次数", Format = "{0}", Mode = StatType.Default)]
        TheNewBeginning,

        [StatDescription(Title = "红名状态：任何玩家都可以攻击你", Mode = StatType.Text)]
        Brown,
        [StatDescription(Title = "PK值", Format = "{0}", Mode = StatType.Default)]
        PKPoint,

        [StatDescription(Title = "全服喊话（无等级限制）", Mode = StatType.Text)]
        GlobalShout,

        [StatDescription(Title = "魔法", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MCPercent,

        [StatDescription(Title = "审判触发几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        JudgementOfHeaven,

        [StatDescription(Title = "透明", Mode = StatType.Text)]
        Transparency,

        [StatDescription(Title = "生命恢复", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        CelestialLight,

        [StatDescription(Title = "魔法转化", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        DarkConversion,

        [StatDescription(Title = "生命恢复", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        RenounceHPLost,

        [StatDescription(Title = "背包负重", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        BagWeight,
        [StatDescription(Title = "穿戴负重", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        WearWeight,
        [StatDescription(Title = "手持负重", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        HandWeight,

        [StatDescription(Title = "金币获取率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        GoldRate,

        [StatDescription(Title = "剩余时间", Mode = StatType.Time)]
        UNUSED1,//UNUSED

        [StatDescription(Title = "可用狩猎币", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        AvailableHuntGold,
        [StatDescription(Title = "狩猎币上限", Format = "{0:#0}", Mode = StatType.Default)]
        AvailableHuntGoldCap,
        [StatDescription(Title = "复活冷却", Mode = StatType.Time)]
        ItemReviveTime,
        [StatDescription(Title = "最大精炼几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxRefineChance,

        [StatDescription(Title = "伙伴背包空间", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        CompanionInventory,
        [StatDescription(Title = "伙伴背包负重", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        CompanionBagWeight,
        [StatDescription(Title = "攻击", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        DCPercent,
        [StatDescription(Title = "道术", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        SCPercent,
        [StatDescription(Title = "伙伴饥饿度", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        CompanionHunger,

        [StatDescription(Title = "宠物攻击", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        PetDCPercent,

        [StatDescription(Title = "可在地图上探测BOSS怪物", Mode = StatType.Text)]
        BossTracker,
        [StatDescription(Title = "可在地图上探测玩家", Mode = StatType.Text)]
        PlayerTracker,

        [StatDescription(Title = "伙伴成长倍率", Format = "x{0}", Mode = StatType.Default)]
        CompanionRate,

        [StatDescription(Title = "负重倍率", Format = "x{0}", Mode = StatType.Default)]
        WeightRate,
        [StatDescription(Title = "魔法防御加成", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MagicDefencePercent,
        [StatDescription(Title = "物理防御加成", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        PhysicalDefencePercent,
        [StatDescription(Title = "魔法值", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        ManaPercent,

        [StatDescription(Title = "召回指令：@GroupRecall", Mode = StatType.Text)]
        RecallSet,

        [StatDescription(Title = "普通怪物基础经验提升", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MonsterExperience,

        [StatDescription(Title = "普通怪物基础金币", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MonsterGold,

        [StatDescription(Title = "普通怪物基础掉落提升", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MonsterDrop,

        [StatDescription(Title = "普通怪物基础伤害降低", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MonsterDamage,

        [StatDescription(Title = "普通怪物基础生命降低", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MonsterHealth,

        [StatDescription(Mode = StatType.None)]
        ItemIndex,

        [StatDescription(Title = "提升伙伴自动拾取物品的能力。", Mode = StatType.Text)]
        CompanionCollection,
        [StatDescription(Title = "护身戒指效果", Mode = StatType.Text)]
        ProtectionRing,
        [StatDescription(Mode = StatType.None)]
        ClearRing,
        [StatDescription(Mode = StatType.None)]
        TeleportRing,

        [StatDescription(Title = "基础经验获取率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        BaseExperienceRate,

        [StatDescription(Title = "基础金币获取率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        BaseGoldRate,

        [StatDescription(Title = "基础掉落率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        BaseDropRate,

        [StatDescription(Title = "霜咬伤害", Format = "{0}", Mode = StatType.Default)]
        FrostBiteDamage,

        [StatDescription(Title = "普通怪物基础经验提升上限", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxMonsterExperience,

        [StatDescription(Title = "普通怪物基础金币上限", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxMonsterGold,

        [StatDescription(Title = "普通怪物基础掉落提升上限", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxMonsterDrop,

        [StatDescription(Title = "普通怪物基础伤害降低上限", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxMonsterDamage,

        [StatDescription(Title = "普通怪物基础生命降低上限", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        MaxMonsterHealth,

        [StatDescription(Title = "暴击伤害(PvE)", Format = "x{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        CriticalDamage,

        [StatDescription(Title = "经验值", Format = "{0}", Mode = StatType.Default)]
        Experience,

        [StatDescription(Title = "死亡时掉落物品。", Mode = StatType.Text)]
        DeathDrops,

        [StatDescription(Title = "物理", Format = "{0:+#0;-#0;#0}", Mode = StatType.ElementResistance)]
        PhysicalResistance,

        [StatDescription(Title = "每碎片提升成功率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        FragmentRate,

        [StatDescription(Title = "召唤地图几率", Mode = StatType.Text)]
        MapSummoning,

        [StatDescription(Title = "霜咬触发几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        FrostBiteChance,

        [StatDescription(Title = "麻痹触发几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        ParalysisChance,
        [StatDescription(Title = "减速触发几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        SlowChance,
        [StatDescription(Title = "沉默触发几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        SilenceChance,
        [StatDescription(Title = "格挡几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        BlockChance,
        [StatDescription(Title = "闪避几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        EvasionChance,

        [StatDescription(Mode = StatType.None)]
        IgnoreStealth,
        [StatDescription(Mode = StatType.None)]
        FootballArmourAction,

        [StatDescription(Title = "毒防御", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        PoisonResistance,

        [StatDescription(Title = "重生次数", Format = "{0}", Mode = StatType.Default)]
        Rebirth,

        [StatDescription(Title = "专注", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default)]
        Focus,

        [StatDescription(Title = "体型百分比", Mode = StatType.None)]
        SizePercent,

        [StatDescription(Title = "成长等级", Format = "{0}", Mode = StatType.Default)]
        GrowthLevel,

        [StatDescription(Title = "你免疫所有伤害。", Mode = StatType.Text)]
        Invincibility,

        [StatDescription(Title = "护盾吸收之力", Format = "{0:+#0;-#0;#0}", Mode = StatType.Default, UsageHint = "Used in Superior Magic Shield Skill to represent remaining power to absorb.")]
        SuperiorMagicShield,

        [StatDescription(Title = "防御精通", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent, UsageHint = "Used in Defensive Mastery Skill to give Luck on AC")]
        DefensiveMastery,

        [StatDescription(Title = "你与另一名玩家灵魂绑定。", Mode = StatType.Text, UsageHint = "Used in Soul Resonance to tie together 2 players HP")]
        SoulResonance,

        [StatDescription(Mode = StatType.None)]
        Fame,

        [StatDescription(Title = "元素之剑", Format = "{0}", Mode = StatType.Text, UsageHint = "Used in Elemental Swords to track remaining swords")]
        ElementalSwords,

        [StatDescription(Mode = StatType.None, ServerOnly = true)]
        RoamDistance,

        [StatDescription(Mode = StatType.None, ServerOnly = true, UsageHint = "Monsters with this stat provoke vengeance in eligible living monsters in the same dungeon when they die.")]
        VengeanceSource,
        [StatDescription(Mode = StatType.None, ServerOnly = true, UsageHint = "Percentage added to this monster's combat stats for each Vengeance Source that dies while this monster is alive in the same dungeon.")]
        VengeancePercent,
        [StatDescription(Title = "复仇响应几率", Format = "{0}%", Mode = StatType.Default, ServerOnly = true, UsageHint = "Percentage chance that this monster moves toward a nearby Vengeance Source when it dies and grants a stack.")]
        VengeanceResponseChance,

        [StatDescription(Title = "锻造成功率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        CraftingSuccess,

        [StatDescription(Title = "投掷距离", Format = "{0}", Mode = StatType.Default, UsageHint = "1 to 4")]
        ThrowDistance = 200,
        [StatDescription(Title = "自动施法", Mode = StatType.Text)]
        AutoCast,
        [StatDescription(Title = "灵活性", Format = "{0}", Mode = StatType.Default)]
        Flexibility,
        [StatDescription(Title = "浮力", Format = "{0}", Mode = StatType.Default)]
        FloatStrength,
        [StatDescription(Title = "收线加成", Format = "{0}", Mode = StatType.Default)]
        ReelBonus,
        [StatDescription(Title = "咬钩几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        NibbleChance,
        [StatDescription(Title = "探鱼几率", Format = "{0:+#0%;-#0%;#0%}", Mode = StatType.Percent)]
        FinderChance,

        [StatDescription(Mode = StatType.None, ServerOnly = true)]
        Random1 = 250,
        [StatDescription(Mode = StatType.None, ServerOnly = true)]
        Random2,
        [StatDescription(Mode = StatType.None)]
        Counter1,
        [StatDescription(Mode = StatType.None)]
        Counter2,

        [StatDescription(Title = "持续时间", Mode = StatType.Time)]
        Duration = 10000,

        [StatDescription(Title = "每次恢复HP", Format = "+{0}", Mode = StatType.Default)]
        RecoveryStoneHP = 70001,
        [StatDescription(Title = "每次恢复MP", Format = "+{0}", Mode = StatType.Default)]
        RecoveryStoneMP = 70002,
    }

    public enum StatSource
    {
        None,
        Added,
        Refine,
        Enhancement, //Temporary Buff!?
        Other,
    }

    public enum StatType
    {
        None,
        Default,
        Min,
        Max,
        Percent,
        Text,
        AttackElement,
        ElementResistance,
        SpellPower,
        Time,
    }

    [AttributeUsage(AttributeTargets.Field)]
    public class StatDescription : Attribute
    {
        public string Title { get; set; }
        public string Format { get; set; }
        public StatType Mode { get; set; }
        public Stat MinStat { get; set; }
        public Stat MaxStat { get; set; }
        public string UsageHint { get; set; }
        public bool ServerOnly { get; set; }
    }
}

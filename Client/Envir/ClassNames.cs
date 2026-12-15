using Library;

namespace Client.Envir
{
    /// <summary>
    /// 客户端职业名称统一中文显示，避免直接使用 MirClass.ToString() 输出 Warrior/Wizard 等英文。
    /// </summary>
    public static class ClassNames
    {

        public static string GetGender(MirGender value)
        {
            switch (value)
            {
                case MirGender.Male: return "男";
                case MirGender.Female: return "女";
                default: return value.ToString();
            }
        }

        public static string Get(MirClass value)
        {
            switch (value)
            {
                case MirClass.Warrior: return "战士";
                case MirClass.Wizard: return "法师";
                case MirClass.Taoist: return "道士";
                case MirClass.Assassin: return "刺客";
                default: return value.ToString();
            }
        }
    }
}

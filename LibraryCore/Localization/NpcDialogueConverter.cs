using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Library.Localization
{
    public static class NpcDialogueConverter
    {
        private static readonly Regex HtmlFontRegex = new Regex(
            @"<font\s+color\s*=\s*[""']?(?:0x|#)?([0-9a-fA-F]{6,8})[""']?\s*>(.*?)</font>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        private static readonly Regex TagRegex = new Regex(
            @"\[(?<BText>.*?):(?<BID>[^\[\]{}:<>]+)\]" +
            @"|\{(?<CText>.*?):(?<CColour>[^{}\[\]:<>]+)\}" +
            @"|<(?<VKey>.*?):(?<VDefault>.+?)>",
            RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>
        /// 将脚本里常见的 &lt;font color="0xAARRGGBB"&gt;文本&lt;/font&gt; 归一化为原生 {文本:#AARRGGBB} 标记，
        /// 并将 inner 内的半角冒号 ':' 替换为全角 '：' 避免截断 ColourRegex。
        /// </summary>
        public static string NormalizeHtmlFontTags(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("<font", StringComparison.OrdinalIgnoreCase) < 0)
                return text;

            return HtmlFontRegex.Replace(text, match =>
            {
                string hex = match.Groups[1].Value;
                string inner = match.Groups[2].Value;
                if (inner.IndexOf(':') >= 0)
                    inner = inner.Replace(':', '：');
                return "{" + inner + ":#" + hex + "}";
            });
        }

        /// <summary>
        /// 对已完成 NormalizeHtmlFontTags 的 NPC 对话文本执行标记安全简→繁转换：
        /// - 普通正文：调用 ChineseTextConverter.ToTraditional
        /// - [Text:ID]：仅转换 Text，严格原样保留 :ID
        /// - {Text:Colour}：仅转换 Text，严格原样保留 :Colour（如 Red、Lime、#FF00FF00）
        /// - &lt;Key:Default&gt;：严格原样保留 Key，仅转换 Default
        /// 支持任意顺序与相邻/嵌套组合；输入为 null/空字符串时原样返回。
        /// </summary>
        public static string ConvertNpcSayText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return raw;

            StringBuilder builder = new StringBuilder(raw.Length + 8);
            int lastCopied = 0;

            foreach (Match match in TagRegex.Matches(raw))
            {
                if (match.Index > lastCopied)
                    builder.Append(ChineseTextConverter.ToTraditional(raw.Substring(lastCopied, match.Index - lastCopied)));

                if (match.Groups["BID"].Success)
                {
                    builder.Append('[');
                    builder.Append(ConvertNpcSayText(match.Groups["BText"].Value));
                    builder.Append(':');
                    builder.Append(match.Groups["BID"].Value);
                    builder.Append(']');
                }
                else if (match.Groups["CColour"].Success)
                {
                    builder.Append('{');
                    builder.Append(ConvertNpcSayText(match.Groups["CText"].Value));
                    builder.Append(':');
                    builder.Append(match.Groups["CColour"].Value);
                    builder.Append('}');
                }
                else
                {
                    builder.Append('<');
                    builder.Append(match.Groups["VKey"].Value);
                    builder.Append(':');
                    builder.Append(ChineseTextConverter.ToTraditional(match.Groups["VDefault"].Value));
                    builder.Append('>');
                }

                lastCopied = match.Index + match.Length;
            }

            if (lastCopied < raw.Length)
                builder.Append(ChineseTextConverter.ToTraditional(raw.Substring(lastCopied)));

            return builder.Length == raw.Length && builder.ToString() == raw
                ? raw
                : builder.ToString();
        }
    }
}

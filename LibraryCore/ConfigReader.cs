using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Library
{
    public static class ConfigReader
    {
        private static readonly Regex HeaderRegex = new Regex(@"^\[(?<Header>.+)\]$", RegexOptions.Compiled);
        private static readonly Regex EntryRegex = new Regex(@"^(?<Key>.*?)=(?<Value>.*)$", RegexOptions.Compiled);
        private static readonly Regex ColorRegex = new Regex(@"\[A:\s?(?<A>[0-9]{1,3}),\s?R:\s?(?<R>[0-9]{1,3}),\s?G:\s?(?<G>[0-9]{1,3}),\s?B:\s?(?<B>[0-9]{1,3})\]", RegexOptions.Compiled);

        public static readonly Dictionary<Type, object> ConfigObjects = new Dictionary<Type, object>();

        private static readonly Dictionary<Type, Dictionary<string, Dictionary<string, string>>> ConfigContents = new Dictionary<Type, Dictionary<string, Dictionary<string, string>>>();

        public static void Load(Assembly assembly)
        {
            Type[] types = GetLoadableTypes(assembly);

            foreach (Type type in types)
            {
                // 单个类型出问题不再中断整轮注册：旧实现里只要有一个类型在 GetCustomAttribute /
                // Activator.CreateInstance / ReadConfig 上抛异常，排在它后面的配置对象（含语言包
                // ChineseMessages）就全部没注册，客户端随后在 CEnvir 静态构造里 KeyNotFound 崩溃。
                try
                {
                    ConfigPath config = type.GetCustomAttribute<ConfigPath>();

                    if (config == null) continue;

                    object ob = null;
                    if (!type.IsAbstract || !type.IsSealed)
                        ConfigObjects[type] = ob = Activator.CreateInstance(type);

                    if (!config.Disabled)
                        ReadConfig(type, AdjustPath(config.Path, assembly), ob);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"[ConfigReader] skipped {type.FullName}: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        /// <summary>
        /// 取程序集里的类型；部分类型加载失败时退化为"能取到的那些"。
        /// Android 上应用程序集混入了 Activity/Android 宿主类型，个别类型在特定设备上可能加载失败，
        /// 旧实现的 assembly.GetTypes() 会整体抛 ReflectionTypeLoadException，等于一个类型拖垮全部配置。
        /// </summary>
        private static Type[] GetLoadableTypes(Assembly assembly)
        {
            if (assembly == null) return new Type[0];

            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                List<Type> loaded = new List<Type>();

                for (int i = 0; i < e.Types.Length; i++)
                {
                    if (e.Types[i] != null)
                        loaded.Add(e.Types[i]);
                }

                Console.WriteLine($"[ConfigReader] ReflectionTypeLoadException on {assembly.GetName().Name}: " +
                    $"{loaded.Count}/{e.Types.Length} types loaded, first loader error: " +
                    $"{e.LoaderExceptions[0]?.Message}");

                return loaded.ToArray();
            }
        }

        public static void Save(Assembly assembly)
        {
            Type[] types = assembly.GetTypes();

            foreach (Type type in types)
            {
                ConfigPath config = type.GetCustomAttribute<ConfigPath>();

                if (config == null) continue;

                object ob = null;

                if (!type.IsAbstract || !type.IsSealed)
                    ob = ConfigObjects[type];

                if (!config.Disabled)
                    SaveConfig(type, AdjustPath(config.Path, assembly), ob);
            }
        }

        public static string DefaultBaseDirectory { get; set; }

        public static string AdjustPath(string originalPath, Assembly assembly)
        {
            // 配置路径同样写成 ".\Zircon.ini"：Android 上反斜杠不是分隔符，先归一化
            originalPath = Paths.ToLocal(originalPath);

            string baseDir = !string.IsNullOrEmpty(DefaultBaseDirectory)
                ? DefaultBaseDirectory
                : AppDomain.CurrentDomain.BaseDirectory;

            var subFolder = GetSubFolder(assembly);

            if (!string.IsNullOrEmpty(subFolder))
            {
                return Path.GetFullPath(Path.Combine(baseDir, subFolder, $"{originalPath}"));
            }

            return Path.GetFullPath(Path.Combine(baseDir, $"{originalPath}"));
        }

        private static string GetSubFolder(Assembly assembly)
        {
            string assemblyName = assembly.GetName().Name;

            if (assemblyName.StartsWith("Plugin.", StringComparison.OrdinalIgnoreCase))
            {
                return Globals.PluginPath(assemblyName);
            }

            return null;
        }

        private static void ReadConfig(Type type, string path, object ob)
        {
            if (!File.Exists(path)) return;

            PropertyInfo[] properties = type.GetProperties();

            Dictionary<string, Dictionary<string, string>> contents = ConfigContents[type] = new Dictionary<string, Dictionary<string, string>>();

            string[] lines = File.ReadAllLines(path);

            Dictionary<string, string> section = null;

            foreach (string line in lines)
            {
                Match match = HeaderRegex.Match(line);
                if (match.Success)
                {
                    section = new Dictionary<string, string>();
                    contents[match.Groups["Header"].Value] = section;
                    continue;
                }

                if (section == null) continue;

                match = EntryRegex.Match(line);

                if (!match.Success) continue;

                section[match.Groups["Key"].Value] = UnescapeSpecialCharacters(match.Groups["Value"].Value);
            }

            string lastSection = null;

            foreach (PropertyInfo property in properties)
            {
                ConfigSection config = property.GetCustomAttribute<ConfigSection>();

                if (config != null) lastSection = config.Section;

                if (lastSection == null) continue;

                ConfigPropertyIgnore ignore = property.GetCustomAttribute<ConfigPropertyIgnore>();

                if (ignore != null) continue;

                MethodInfo method = typeof(ConfigReader).GetMethod("Read", new[] { typeof(Type), typeof(string), typeof(string), property.PropertyType });

                property.SetValue(ob, method.Invoke(null, new[] { type, lastSection, property.Name, property.GetValue(ob) }));
            }
        }

        private static void SaveConfig(Type type, string path, object ob)
        {
            PropertyInfo[] properties = type.GetProperties();
            Dictionary<string, Dictionary<string, string>> contents = ConfigContents[type] = new Dictionary<string, Dictionary<string, string>>();

            string lastSection = null;

            foreach (PropertyInfo property in properties)
            {
                ConfigSection config = property.GetCustomAttribute<ConfigSection>();

                if (config != null) lastSection = config.Section;

                if (lastSection == null) continue;

                ConfigPropertyIgnore ignore = property.GetCustomAttribute<ConfigPropertyIgnore>();

                if (ignore != null) continue;

                MethodInfo method = typeof(ConfigReader).GetMethod("Write", new[] { typeof(Type), typeof(string), typeof(string), property.PropertyType });

                method.Invoke(ob, new[] { type, lastSection, property.Name, property.GetValue(ob) });
            }

            List<string> lines = new List<string>();

            foreach (KeyValuePair<string, Dictionary<string, string>> header in contents)
            {
                lines.Add($"[{header.Key}]");

                foreach (KeyValuePair<string, string> entries in header.Value)
                {
                    string escapedValue = EscapeSpecialCharacters(entries.Value);

                    lines.Add($"{entries.Key}={escapedValue}");
                }

                lines.Add(string.Empty);
            }

            if (!Directory.Exists(Path.GetDirectoryName(path)))
                Directory.CreateDirectory(Path.GetDirectoryName(path));

            File.WriteAllLines(path, lines, Encoding.Unicode);
        }

        private static string EscapeSpecialCharacters(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;

            // 先转义反斜杠本身再转义控制字符，否则值里的字面 \n 读回时会被误还原成换行（往返损坏）。
            return value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
        }
        private static string UnescapeSpecialCharacters(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;

            // 从左到右单次扫描：\\→\、\n→换行、\r→回车、\t→制表符；其余 \X 原样保留。
            // 不含反斜杠的旧配置文件行为与旧版 Replace 链完全一致（向后兼容）。
            StringBuilder builder = new StringBuilder(value.Length);

            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];

                if (character != '\\' || index + 1 >= value.Length)
                {
                    builder.Append(character);
                    continue;
                }

                char next = value[++index];

                switch (next)
                {
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case '\\': builder.Append('\\'); break;
                    default: builder.Append('\\').Append(next); break;
                }
            }

            return builder.ToString();
        }

        private static bool TryGetEntry(Type type, string section, string key, out string value)
        {
            value = null;
            Dictionary<string, Dictionary<string, string>> contents;
            Dictionary<string, string> entries;

            if (!ConfigContents.TryGetValue(type, out contents))
                ConfigContents[type] = contents = new Dictionary<string, Dictionary<string, string>>();

            if (contents.TryGetValue(section, out entries))
                return entries.TryGetValue(key, out value);

            entries = new Dictionary<string, string>();
            contents[section] = entries;

            return false;
        }

        #region Reads
        public static Boolean Read(Type type, string section, string key, Boolean value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Boolean result;

                if (Boolean.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }

        public static Byte Read(Type type, string section, string key, Byte value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Byte result;

                if (Byte.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static Int16 Read(Type type, string section, string key, Int16 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Int16 result;

                if (Int16.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static Int32 Read(Type type, string section, string key, Int32 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Int32 result;

                if (Int32.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static Int64 Read(Type type, string section, string key, Int64 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Int64 result;

                if (Int64.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }

        public static SByte Read(Type type, string section, string key, SByte value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                SByte result;

                if (SByte.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static UInt16 Read(Type type, string section, string key, UInt16 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                UInt16 result;

                if (UInt16.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static UInt32 Read(Type type, string section, string key, UInt32 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                UInt32 result;

                if (UInt32.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static UInt64 Read(Type type, string section, string key, UInt64 value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                UInt64 result;

                if (UInt64.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }

        public static Single Read(Type type, string section, string key, Single value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Single result;

                if (Single.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);

            return value;
        }
        public static Double Read(Type type, string section, string key, Double value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Double result;

                if (Double.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);

            return value;
        }
        public static Decimal Read(Type type, string section, string key, Decimal value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Decimal result;

                if (Decimal.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);

            return value;
        }

        public static Char Read(Type type, string section, string key, Char value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                Char result;

                if (Char.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static String Read(Type type, string section, string key, String value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
                return entry;

            ConfigContents[type][section][key] = value;

            return value;
        }

        public static Point Read(Type type, string section, string key, Point value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                string[] data = entry.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

                int x, y;

                if (data.Length == 2 && int.TryParse(data[0], out x) && int.TryParse(data[1], out y))
                    return new Point(x, y);
            }

            ConfigContents[type][section][key] = $"{value.X}, {value.Y}";

            return value;
        }
        public static Size Read(Type type, string section, string key, Size value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                string[] data = entry.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

                int width, height;

                if (data.Length == 2 && int.TryParse(data[0], out width) && int.TryParse(data[1], out height))
                    return new Size(width, height);
            }

            ConfigContents[type][section][key] = $"{value.Width}, {value.Height}";

            return value;
        }
        public static SizeF Read(Type type, string section, string key, SizeF value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                string[] data = entry.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

                float width, height;

                if (data.Length == 2 && float.TryParse(data[0], out width) && float.TryParse(data[1], out height))
                    return new SizeF(width, height);
            }

            ConfigContents[type][section][key] = $"{value.Width}, {value.Height}";

            return value;
        }

        public static TimeSpan Read(Type type, string section, string key, TimeSpan value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                TimeSpan result;

                if (TimeSpan.TryParse(entry, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString();

            return value;
        }
        public static DateTime Read(Type type, string section, string key, DateTime value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                DateTime result;

                if (DateTime.TryParse(entry, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
                    return result;
            }

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);

            return value;
        }

        public static Color Read(Type type, string section, string key, Color value)
        {
            string entry;


            if (TryGetEntry(type, section, key, out entry))
            {
                Match match = ColorRegex.Match(entry);
                if (match.Success)
                {
                    int a = int.Parse(match.Groups["A"].Value);
                    int r = int.Parse(match.Groups["R"].Value);
                    int g = int.Parse(match.Groups["G"].Value);
                    int b = int.Parse(match.Groups["B"].Value);

                    return Color.FromArgb(
                        Math.Min(Byte.MaxValue, Math.Max(Byte.MinValue, a)),
                        Math.Min(Byte.MaxValue, Math.Max(Byte.MinValue, r)),
                        Math.Min(Byte.MaxValue, Math.Max(Byte.MinValue, g)),
                        Math.Min(Byte.MaxValue, Math.Max(Byte.MinValue, b)));
                }
            }

            ConfigContents[type][section][key] = $"[A:{value.A}, R:{value.R}, G:{value.G}, B:{value.B}]";

            return value;
        }

        /// <summary>
        /// 多行文本（每行一条）读取。落盘时以真实换行分隔，SaveConfig 会把它转义成 \n 单行存储。
        /// </summary>
        public static List<string> Read(Type type, string section, string key, List<string> value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                List<string> result = new List<string>();

                if (!string.IsNullOrEmpty(entry))
                {
                    foreach (string line in entry.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
                        result.Add(line);
                }

                return result;
            }

            ConfigContents[type][section][key] = HuodongJoinLines(value);

            return value;
        }

        /// <summary>
        /// 活动栏条目读取。
        /// ini 中一行存全部条目，格式：[T:标题,I:图标,X:图库索引,K:开始,J:结束,P:排序,Q:启用,N:正文]|...
        /// 字符串字段中的 % , [ ] | 与换行会被转义，详见 HuodongEscape。
        /// </summary>
        public static List<HuodonglanItem> Read(Type type, string section, string key, List<HuodonglanItem> value)
        {
            string entry;

            if (TryGetEntry(type, section, key, out entry))
            {
                List<HuodonglanItem> list = new List<HuodonglanItem>();

                foreach (string input in entry.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string body = input.Trim();
                    if (body.Length == 0) continue;

                    if (body.Length >= 2 && body[0] == '[' && body[body.Length - 1] == ']')
                        body = body.Substring(1, body.Length - 2);

                    HuodonglanItem item = new HuodonglanItem();

                    foreach (string field in body.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int pos = field.IndexOf(':');
                        if (pos <= 0) continue;

                        string fieldKey = field.Substring(0, pos).Trim();
                        string fieldValue = ConfigReader.HuodongUnescape(field.Substring(pos + 1));

                        switch (fieldKey)
                        {
                            case "T": item.Biaoti = fieldValue; break;
                            case "N": item.Neirong = fieldValue; break;
                            case "I":
                                {
                                    int icon;
                                    if (int.TryParse(fieldValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out icon) && Enum.IsDefined(typeof(HuodongIcon), icon))
                                        item.Tuku = (HuodongIcon)icon;
                                    break;
                                }
                            case "X":
                                {
                                    int index;
                                    if (int.TryParse(fieldValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                                        item.TukuIndex = index;
                                    break;
                                }
                            case "K": item.Kaishi = ConfigReader.HuodongParseTime(fieldValue); break;
                            case "J": item.Jieshu = ConfigReader.HuodongParseTime(fieldValue); break;
                            case "P":
                                {
                                    int paixu;
                                    if (int.TryParse(fieldValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out paixu))
                                        item.Paixu = paixu;
                                    break;
                                }
                            case "Q": item.Qiyong = fieldValue == "1" || string.Equals(fieldValue, "true", StringComparison.OrdinalIgnoreCase); break;
                        }
                    }

                    list.Add(item);
                }

                return list;
            }

            ConfigContents[type][section][key] = ConfigReader.HuodongEncode(value);

            return value;
        }
        #endregion

        #region Writes
        public static void Write(Type type, string section, string key, Boolean value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }

        public static void Write(Type type, string section, string key, Byte value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, Int16 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, Int32 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, Int64 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }

        public static void Write(Type type, string section, string key, SByte value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, UInt16 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, UInt32 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, UInt64 value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }

        public static void Write(Type type, string section, string key, Single value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);
        }
        public static void Write(Type type, string section, string key, Double value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);
        }
        public static void Write(Type type, string section, string key, Decimal value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);
        }

        public static void Write(Type type, string section, string key, Char value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, String value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value;
        }

        public static void Write(Type type, string section, string key, Point value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = $"{value.X}, {value.Y}";
        }
        public static void Write(Type type, string section, string key, Size value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = $"{value.Width}, {value.Height}";
        }

        public static void Write(Type type, string section, string key, TimeSpan value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString();
        }
        public static void Write(Type type, string section, string key, DateTime value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = value.ToString(CultureInfo.InvariantCulture);
        }
        public static void Write(Type type, string section, string key, Color value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = $"[A:{value.A}, R:{value.R}, G:{value.G}, B:{value.B}]";
        }

        /// <summary>多行文本（每行一条）写入，格式与 Read(List&lt;string&gt;) 对应。</summary>
        public static void Write(Type type, string section, string key, List<string> value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = HuodongJoinLines(value);
        }

        /// <summary>活动栏条目写入，格式与 Read(List&lt;HuodonglanItem&gt;) 对应。</summary>
        public static void Write(Type type, string section, string key, List<HuodonglanItem> value)
        {
            if (!ConfigContents[type].ContainsKey(section)) ConfigContents[type][section] = new Dictionary<string, string>();

            ConfigContents[type][section][key] = ConfigReader.HuodongEncode(value);
        }
        #endregion

        #region 活动栏编码辅助

        /// <summary>把多行文本拼成真实换行分隔的一行，交给 SaveConfig 统一转义。</summary>
        private static string HuodongJoinLines(List<string> value)
        {
            if (value == null || value.Count == 0) return string.Empty;

            StringBuilder builder = new StringBuilder();

            foreach (string line in value)
            {
                if (string.IsNullOrEmpty(line)) continue;

                if (builder.Length > 0) builder.Append('\n');

                builder.Append(line);
            }

            return builder.ToString();
        }

        /// <summary>
        /// 字符串字段转义：使用 %XX 百分号编码，避免与 ConfigReader 自己的 \n \r \t 转义互相干扰。
        /// % , [ ] | 必须转义（它们是条目格式的分隔符），换行转成 %0A，回车丢弃。
        /// </summary>
        private static string HuodongEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;

            StringBuilder builder = new StringBuilder(value.Length + 8);

            foreach (char c in value)
            {
                switch (c)
                {
                    case '%': builder.Append("%25"); break;
                    case ',': builder.Append("%2C"); break;
                    case '[': builder.Append("%5B"); break;
                    case ']': builder.Append("%5D"); break;
                    case '|': builder.Append("%7C"); break;
                    case '\r': break;
                    case '\n': builder.Append("%0A"); break;
                    default: builder.Append(c); break;
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// 还原 HuodongEscape 的 %XX 转义。
        /// 注意：不再把反斜杠序列（\n \r \t 等）当转义——条目正文里合法出现 "C:\new"、"A\tB"
        /// 时必须原样保留，否则 qwen 报告 M36 修复后活动栏字段仍会往返损坏。
        /// </summary>
        private static string HuodongUnescape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;

            StringBuilder builder = new StringBuilder(value.Length);

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];

                if (c == '%' && i + 2 < value.Length)
                {
                    int high = HexValue(value[i + 1]);
                    int low = HexValue(value[i + 2]);

                    if (high >= 0 && low >= 0)
                    {
                        builder.Append((char)(high * 16 + low));
                        i += 2;
                        continue;
                    }
                }

                builder.Append(c);
            }

            return builder.ToString();
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }

        /// <summary>时间格式化为 yyyy-MM-dd HH:mm:ss，MinValue 存空串。</summary>
        private static string HuodongFormatTime(DateTime value)
        {
            return value == DateTime.MinValue ? string.Empty : value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>时间解析，失败返回 DateTime.MinValue（即「不限」）。</summary>
        private static DateTime HuodongParseTime(string value)
        {
            DateTime result;

            if (DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
                return result;

            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
                return result;

            return DateTime.MinValue;
        }

        /// <summary>编码整份条目列表。</summary>
        private static string HuodongEncode(List<HuodonglanItem> value)
        {
            if (value == null) return string.Empty;

            StringBuilder builder = new StringBuilder();

            foreach (HuodonglanItem item in value)
            {
                if (item == null) continue;

                if (builder.Length > 0) builder.Append('|');

                builder.Append("[T:").Append(ConfigReader.HuodongEscape(item.Biaoti));
                builder.Append(",I:").Append(((int)item.Tuku).ToString(CultureInfo.InvariantCulture));
                builder.Append(",X:").Append(item.TukuIndex.ToString(CultureInfo.InvariantCulture));
                builder.Append(",K:").Append(ConfigReader.HuodongFormatTime(item.Kaishi));
                builder.Append(",J:").Append(ConfigReader.HuodongFormatTime(item.Jieshu));
                builder.Append(",P:").Append(item.Paixu.ToString(CultureInfo.InvariantCulture));
                builder.Append(",Q:").Append(item.Qiyong ? "1" : "0");
                builder.Append(",N:").Append(ConfigReader.HuodongEscape(item.Neirong));
                builder.Append(']');
            }

            return builder.ToString();
        }

        #endregion
    }

    [AttributeUsage(AttributeTargets.Class)]
    public class ConfigPath : Attribute
    {
        public string Path { get; set; }
        public bool Disabled { get; set; } // Skip the local ini file

        public ConfigPath(string path) : this(path, false) { }

        public ConfigPath(string path, bool disabled)
        {
            Path = path;
            Disabled = disabled;
        }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public class ConfigSection : Attribute
    {
        public string Section { get; set; }

        public ConfigSection(string section)
        {
            Section = section;
        }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public class ConfigPropertyIgnore : Attribute
    {
        public ConfigPropertyIgnore() { }
    }

}

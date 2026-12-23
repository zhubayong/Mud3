using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace Library.Localization
{
    public static class ChineseTextConverter
    {
        public const int MaxCacheEntries = 4096;

        private const string ResourcePrefix = "Library.Localization.Dictionaries.";
        private static readonly object CacheGate = new object();

        private static readonly ConcurrentDictionary<string, string> TraditionalCache =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, string> SimplifiedCache =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static int _traditionalCacheCount;
        private static int _simplifiedCacheCount;

        private static readonly Trie TraditionalTrie;
        private static readonly Trie TwVariantTrie;
        private static readonly Trie SimplifiedTrie;

        /// <summary>客户端全局是否处于繁体显示模式（由 CEnvir.LoadLanguage 维护，volatile 保证跨线程可见）。</summary>
        public static bool UseTraditional
        {
            get => _useTraditional;
            set => _useTraditional = value;
        }
        private static volatile bool _useTraditional;

        public static int TraditionalCacheCount => Volatile.Read(ref _traditionalCacheCount);
        public static int SimplifiedCacheCount => Volatile.Read(ref _simplifiedCacheCount);

        static ChineseTextConverter()
        {
            List<DictionaryEntry> characters = LoadEntries("st_characters.txt");
            List<DictionaryEntry> phrases = LoadEntries("st_phrases.txt");
            List<DictionaryEntry> glossary = LoadEntries("mir3_glossary.txt");

            // s2t priority is enforced by overlaying equal-length source keys in
            // this order. Longest match is handled by the trie itself.
            Dictionary<string, string> forward = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in characters)
                forward[entry.Source] = entry.Targets[0];
            foreach (DictionaryEntry entry in phrases)
                forward[entry.Source] = entry.Targets[0];
            foreach (DictionaryEntry entry in glossary)
                forward[entry.Source] = entry.Targets[0];
            TraditionalTrie = Trie.Build(forward);

            Dictionary<string, string> twVariants = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in phrases)
            {
                if (entry.IsTwVariant)
                    twVariants[entry.Source] = entry.Targets[0];
            }
            TwVariantTrie = Trie.Build(twVariants);

            // t2s reverse lookup. Character entries come first, then phrase
            // entries, then glossary entries override both. @reverse-ignore
            // blocks (BMP coverage identities and TWVariants) are intentionally
            // absent from the t2s direction.
            Dictionary<string, string> reverse = new Dictionary<string, string>(StringComparer.Ordinal);
            AddReverseEntries(reverse, characters);

            Dictionary<string, string> phraseReverse = new Dictionary<string, string>(StringComparer.Ordinal);
            AddReverseEntries(phraseReverse, phrases);
            foreach (KeyValuePair<string, string> pair in phraseReverse)
                reverse[pair.Key] = pair.Value;

            Dictionary<string, string> glossaryReverse = new Dictionary<string, string>(StringComparer.Ordinal);
            AddReverseEntries(glossaryReverse, glossary);
            foreach (KeyValuePair<string, string> pair in glossaryReverse)
                reverse[pair.Key] = pair.Value;

            // TWVariants use traditional variant forms as keys and the
            // preferred Taiwanese form as target.  Both directions must reduce
            // to the same simplified text for search.  Use whichever side was
            // already resolved by the STCharacters/STPhrases reverse map.
            foreach (DictionaryEntry entry in phrases)
            {
                if (!entry.IsTwVariant) continue;

                for (int index = 0; index < entry.Targets.Length; index++)
                {
                    string target = entry.Targets[index];
                    if (reverse.TryGetValue(entry.Source, out string simplifiedSource))
                    {
                        if (!reverse.ContainsKey(target))
                            reverse[target] = simplifiedSource;
                    }
                    else if (reverse.TryGetValue(target, out string simplifiedTarget))
                    {
                        reverse[entry.Source] = simplifiedTarget;
                    }
                }
            }

            SimplifiedTrie = Trie.Build(reverse);
        }

        /// <summary>
        /// 强制将简体转为繁体（正向最大匹配 Trie：mir3_glossary &gt; st_phrases &gt; st_characters，命中 4,096 条有界缓存）。
        /// 语义：input 为 null/空字符串、或不含任何 CJK 统一表意文字（\u3400-\u4DBF、\u4E00-\u9FFF、\uF900-\uFAFF）时，直接原样返回 input 引用（零分配）。
        /// </summary>
        public static string ToTraditional(string input)
        {
            if (string.IsNullOrEmpty(input) || !ContainsCjk(input))
                return input;

            if (TraditionalCache.TryGetValue(input, out string cached))
                return cached;

            // OpenCC's s2tw pipeline applies TWVariants after the STPhrases /
            // STCharacters pass.  Do the same so phrases whose first target is
            // e.g. 裏/爲 still surface as the preferred 裡/為 glyphs.
            string result = TraditionalTrie.Convert(input);
            result = TwVariantTrie.Convert(result);
            AddCache(TraditionalCache, ref _traditionalCacheCount, input, result);
            return result;
        }

        /// <summary>
        /// 强制将繁体归一化为简体（供服务端寄售搜索、指令兼容使用；优先匹配繁→简专词逆向表，再逐字查单字逆向表，命中 4,096 条有界缓存）。
        /// 语义：input 为 null/空字符串、或不含任何 CJK 字符时直接原样返回 input 引用（零分配）。
        /// </summary>
        public static string ToSimplified(string input)
        {
            if (string.IsNullOrEmpty(input) || !ContainsCjk(input))
                return input;

            if (SimplifiedCache.TryGetValue(input, out string cached))
                return cached;

            string result = SimplifiedTrie.Convert(input);
            AddCache(SimplifiedCache, ref _simplifiedCacheCount, input, result);
            return result;
        }

        /// <summary>
        /// 按当前客户端开关返回展示文本：UseTraditional == false 时直接原样返回 input（零分配、零锁）；
        /// UseTraditional == true 时返回 ToTraditional(input)。
        /// </summary>
        public static string Display(string input)
        {
            return _useTraditional ? ToTraditional(input) : input;
        }

        /// <summary>清空简→繁与繁→简两套运行时缓存（供单测及内存回收使用）。</summary>
        public static void ClearCache()
        {
            lock (CacheGate)
            {
                TraditionalCache.Clear();
                SimplifiedCache.Clear();
                Interlocked.Exchange(ref _traditionalCacheCount, 0);
                Interlocked.Exchange(ref _simplifiedCacheCount, 0);
            }
        }

        private static void AddCache(ConcurrentDictionary<string, string> cache, ref int counter, string key, string value)
        {
            // The write lock keeps the exposed count <= MaxCacheEntries even
            // under concurrent misses. Cache hits remain lock-free.
            lock (CacheGate)
            {
                if (cache.Count >= MaxCacheEntries)
                {
                    cache.Clear();
                    Interlocked.Exchange(ref counter, 0);
                }

                if (cache.TryAdd(key, value))
                    Interlocked.Increment(ref counter);
            }
        }

        private static void AddReverseEntries(Dictionary<string, string> target, List<DictionaryEntry> entries)
        {
            foreach (DictionaryEntry entry in entries)
            {
                if (!entry.ReverseAllowed) continue;

                foreach (string value in entry.Targets)
                {
                    // Prefer the character's own simplified form over another
                    // source that happens to emit the same traditional glyph.
                    if (!target.TryGetValue(value, out string existing) || (existing != value && entry.Source == value))
                        target[value] = entry.Source;
                }
            }
        }

        private static bool ContainsCjk(string value)
        {
            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                if ((character >= '\u4E00' && character <= '\u9FFF')
                    || (character >= '\u3400' && character <= '\u4DBF')
                    || (character >= '\uF900' && character <= '\uFAFF'))
                    return true;
            }

            return false;
        }

        private sealed class DictionaryEntry
        {
            public string Source;
            public string[] Targets;
            public bool ReverseAllowed = true;
            public bool IsTwVariant;
        }

        private static List<DictionaryEntry> LoadEntries(string fileName)
        {
            List<DictionaryEntry> entries = new List<DictionaryEntry>();
            string resourceName = ResourcePrefix + fileName;
            Assembly assembly = typeof(ChineseTextConverter).Assembly;

            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded dictionary resource: " + resourceName);

                using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), false))
                {
                    bool reverseAllowed = true;
                    bool isTwVariant = false;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0)
                            continue;

                        if (line[0] == '#')
                        {
                            if (line.IndexOf("@reverse-ignore", StringComparison.Ordinal) >= 0)
                            {
                                reverseAllowed = false;
                                if (line.IndexOf("TWVariants", StringComparison.Ordinal) >= 0)
                                    isTwVariant = true;
                            }
                            continue;
                        }

                        int tab = line.IndexOf('\t');
                        if (tab <= 0 || tab == line.Length - 1)
                            continue;

                        string source = line.Substring(0, tab);
                        string[] targets = line.Substring(tab + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (targets.Length == 0)
                            continue;

                        entries.Add(new DictionaryEntry
                        {
                            Source = source,
                            Targets = targets,
                            ReverseAllowed = reverseAllowed,
                            IsTwVariant = isTwVariant
                        });
                    }
                }
            }

            return entries;
        }

        private sealed class Trie
        {
            private readonly int[] _firstChild;
            private readonly int[] _childCount;
            private readonly char[] _edgeCharacters;
            private readonly int[] _edgeChildren;
            private readonly string[] _values;

            private Trie(int[] firstChild, int[] childCount, char[] edgeCharacters, int[] edgeChildren, string[] values)
            {
                _firstChild = firstChild;
                _childCount = childCount;
                _edgeCharacters = edgeCharacters;
                _edgeChildren = edgeChildren;
                _values = values;
            }

            public static Trie Build(Dictionary<string, string> entries)
            {
                BuildNode root = new BuildNode();

                foreach (KeyValuePair<string, string> entry in entries)
                {
                    if (string.IsNullOrEmpty(entry.Key) || entry.Value == null) continue;

                    BuildNode node = root;
                    for (int index = 0; index < entry.Key.Length; index++)
                    {
                        char character = entry.Key[index];
                        if (!node.Children.TryGetValue(character, out BuildNode child))
                        {
                            child = new BuildNode();
                            node.Children[character] = child;
                        }

                        node = child;
                    }

                    node.Replacement = entry.Value;
                }

                List<int> firstChild = new List<int>();
                List<int> childCount = new List<int>();
                List<char> edgeCharacters = new List<char>();
                List<int> edgeChildren = new List<int>();
                List<string> values = new List<string>();

                AddNode(root, firstChild, childCount, edgeCharacters, edgeChildren, values);
                return new Trie(firstChild.ToArray(), childCount.ToArray(), edgeCharacters.ToArray(), edgeChildren.ToArray(), values.ToArray());
            }

            private static int AddNode(
                BuildNode node,
                List<int> firstChild,
                List<int> childCount,
                List<char> edgeCharacters,
                List<int> edgeChildren,
                List<string> values)
            {
                int nodeIndex = values.Count;
                values.Add(node.Replacement);
                firstChild.Add(edgeCharacters.Count);
                childCount.Add(node.Children.Count);

                List<KeyValuePair<char, BuildNode>> ordered = node.Children.OrderBy(item => item.Key).ToList();
                int firstEdge = edgeChildren.Count;
                for (int index = 0; index < ordered.Count; index++)
                {
                    edgeCharacters.Add(ordered[index].Key);
                    edgeChildren.Add(0);
                }

                for (int index = 0; index < ordered.Count; index++)
                {
                    int childIndex = AddNode(ordered[index].Value, firstChild, childCount, edgeCharacters, edgeChildren, values);
                    edgeChildren[firstEdge + index] = childIndex;
                }

                return nodeIndex;
            }

            public string Convert(string input)
            {
                StringBuilder builder = null;
                int lastCopied = 0;
                int index = 0;

                while (index < input.Length)
                {
                    string replacement = FindLongest(input, index, out int matchLength);
                    if (matchLength == 0)
                    {
                        index++;
                        continue;
                    }

                    if (builder == null)
                        builder = new StringBuilder(input.Length + 8);

                    if (index > lastCopied)
                        builder.Append(input, lastCopied, index - lastCopied);
                    builder.Append(replacement);

                    index += matchLength;
                    lastCopied = index;
                }

                if (builder == null)
                    return input;

                if (lastCopied < input.Length)
                    builder.Append(input, lastCopied, input.Length - lastCopied);
                return builder.ToString();
            }

            private string FindLongest(string input, int start, out int matchLength)
            {
                int node = 0;
                int index = start;
                int bestNode = -1;
                int bestLength = 0;

                while (index < input.Length)
                {
                    int child = FindChild(node, input[index]);
                    if (child < 0) break;

                    node = child;
                    index++;

                    if (_values[node] != null)
                    {
                        bestNode = node;
                        bestLength = index - start;
                    }
                }

                if (bestNode < 0)
                {
                    matchLength = 0;
                    return null;
                }

                matchLength = bestLength;
                return _values[bestNode];
            }

            private int FindChild(int node, char character)
            {
                int first = _firstChild[node];
                int low = 0;
                int high = _childCount[node] - 1;

                while (low <= high)
                {
                    int middle = low + ((high - low) >> 1);
                    char candidate = _edgeCharacters[first + middle];
                    if (candidate == character)
                        return _edgeChildren[first + middle];
                    if (candidate < character)
                        low = middle + 1;
                    else
                        high = middle - 1;
                }

                return -1;
            }

            private sealed class BuildNode
            {
                public readonly Dictionary<char, BuildNode> Children = new Dictionary<char, BuildNode>();
                public string Replacement;
            }
        }
    }
}

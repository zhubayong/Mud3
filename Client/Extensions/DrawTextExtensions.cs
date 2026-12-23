using System.Collections.Generic;
using Client.Envir;
using Shared.Rendering;
using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Client.Extensions
{
    public class DXButtonIndex
    {
        public CharacterRange Range;
        public DXButtonType Type;
    };

    public class ButtonInfo
    {
        public Rectangle Region;
        public int Index;
        public int Length;
    }

    public enum DXButtonType
    {
        Button,
        Label
    };

    public partial class DrawTextExtensions
    {
        [GeneratedRegex("\\<(?<Text>.*?):(?<Default>.+?)\\>", RegexOptions.Compiled)]
        public static partial Regex ValueRegex();

        [GeneratedRegex("\\{(?<Text>.*?):(?<Colour>.+?)\\}", RegexOptions.Compiled)]
        public static partial Regex ColourRegex();

        [GeneratedRegex("\\[(?<Text>.*?):(?<ID>.+?)\\]", RegexOptions.Compiled)]
        public static partial Regex ButtonRegex();

        [GeneratedRegex(@"(?<Words>\S+)", RegexOptions.Compiled)]
        private static partial Regex WordsRegex();

        public sealed class WordRegionLayout : IDisposable
        {
            private readonly struct WordEntry
            {
                public readonly int First;
                public readonly int Length;
                public readonly int LineStart;
                public readonly int PhysicalHeight;
                public readonly bool StartsNewLine;

                public WordEntry(int first, int length, int lineStart, int physicalHeight, bool startsNewLine)
                {
                    First = first;
                    Length = length;
                    LineStart = lineStart;
                    PhysicalHeight = physicalHeight;
                    StartsNewLine = startsNewLine;
                }
            }

            private readonly string _text;
            private readonly TextFormatFlags _flags;
            private readonly float _rasterScale;
            private readonly Font _rasterFont;
            private readonly Size _measureBounds;
            private readonly int _physicalLineHeight;
            private readonly int _logicalLineHeight;
            private readonly int _leading;
            private readonly List<WordEntry> _words;

            internal WordRegionLayout(string text, Font font, TextFormatFlags flags, int width)
            {
                _text = text ?? string.Empty;
                _flags = flags;
                _rasterScale = Math.Max(1F, CEnvir.Target?.TextRasterScale ?? 1F);
                _rasterFont = RenderingPipelineManager.CreatePixelFont(font, _rasterScale);
                _measureBounds = new Size(
                    Math.Max(1, (int)Math.Ceiling(width * _rasterScale)),
                    Math.Max(1, (int)Math.Ceiling(9999 * _rasterScale)));

                Size tSize = Measure("A");
                _physicalLineHeight = tSize.Height;
                _logicalLineHeight = ToLogicalLength(_physicalLineHeight);
                _leading = tSize.Width - (Measure("AA").Width - tSize.Width);
                int lineStep = Math.Max(1, Measure("A\nA").Height - _physicalLineHeight);

                _words = BuildWords(lineStep);
            }

            private Size Measure(string value) =>
                RenderingPipelineManager.MeasureText(value, _rasterFont, _measureBounds, _flags);

            private int ToLogicalPosition(int value) =>
                (int)Math.Round(value / _rasterScale, MidpointRounding.AwayFromZero);

            private int ToLogicalLength(int value) =>
                (int)Math.Ceiling(value / _rasterScale);

            private List<WordEntry> BuildWords(int lineStep)
            {
                List<WordEntry> words = new List<WordEntry>();
                if (string.IsNullOrEmpty(_text))
                    return words;

                MatchCollection matches = WordsRegex().Matches(_text);
                if (matches.Count == 0)
                    return words;

                int matchIndex = 0;
                int lineStart = 0;
                int lastHeight = _physicalLineHeight;
                int baseHeight = 0;
                int paraStart = 0;
                int textLen = _text.Length;

                while (paraStart <= textLen && matchIndex < matches.Count)
                {
                    int lfIndex = _text.IndexOf('\n', paraStart);
                    int nextParaStart = lfIndex >= 0 ? lfIndex + 1 : textLen + 1;
                    int paraEnd = lfIndex >= 0 ? lfIndex : textLen;
                    if (paraEnd > paraStart && _text[paraEnd - 1] == '\r')
                        paraEnd--;

                    int paraWordStart = matchIndex;
                    while (matchIndex < matches.Count && matches[matchIndex].Index < paraEnd)
                        matchIndex++;
                    int paraWordEnd = matchIndex;

                    int paraLen = paraEnd - paraStart;
                    if (paraLen == 0)
                    {
                        baseHeight += lineStep;
                        paraStart = nextParaStart;
                        continue;
                    }

                    string paraText = paraStart == 0 && paraEnd == textLen
                        ? _text
                        : _text.Substring(paraStart, paraLen);
                    int paraHeight = Measure(paraText).Height;

                    if (paraWordEnd > paraWordStart)
                    {
                        if (paraHeight <= _physicalLineHeight)
                        {
                            int wordHeight = baseHeight + _physicalLineHeight;
                            for (int i = paraWordStart; i < paraWordEnd; i++)
                            {
                                Match match = matches[i];
                                bool startsNewLine = wordHeight > lastHeight;
                                if (startsNewLine)
                                {
                                    lineStart = match.Index;
                                    lastHeight = wordHeight;
                                }
                                words.Add(new WordEntry(match.Index, match.Length, lineStart, wordHeight, startsNewLine));
                            }
                        }
                        else
                        {
                            for (int i = paraWordStart; i < paraWordEnd; i++)
                            {
                                Match match = matches[i];
                                int localEnd = match.Index + match.Length - paraStart;
                                int localHeight = localEnd == paraLen
                                    ? paraHeight
                                    : Measure(paraText.Substring(0, localEnd)).Height;
                                int wordHeight = baseHeight + localHeight;
                                bool startsNewLine = wordHeight > lastHeight;
                                if (startsNewLine)
                                {
                                    lineStart = match.Index;
                                    lastHeight = wordHeight;
                                }
                                words.Add(new WordEntry(match.Index, match.Length, lineStart, wordHeight, startsNewLine));
                            }
                        }
                    }

                    baseHeight += paraHeight > 0 ? (paraHeight - _physicalLineHeight + lineStep) : lineStep;
                    paraStart = nextParaStart;
                }

                return words;
            }

            public List<ButtonInfo> GetRegions(int index, int length)
            {
                List<ButtonInfo> regions = new List<ButtonInfo>();
                if (length <= 0 || _words.Count == 0)
                    return regions;

                int end = index + length;

                // Binary search for the first word with First >= index.
                int lo = 0;
                int hi = _words.Count;
                while (lo < hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    if (_words[mid].First < index)
                        lo = mid + 1;
                    else
                        hi = mid;
                }

                ButtonInfo currentInfo = null;
                for (int i = lo; i < _words.Count; i++)
                {
                    WordEntry word = _words[i];
                    if (word.First >= end)
                        break;

                    if (word.StartsNewLine)
                    {
                        FinalizeWidth(currentInfo);
                        currentInfo = new ButtonInfo
                        {
                            Region = new Rectangle
                            {
                                X = 0,
                                Y = ToLogicalPosition(word.PhysicalHeight - _physicalLineHeight),
                                Width = 0,
                                Height = _logicalLineHeight,
                            },
                            Index = word.First,
                            Length = word.Length,
                        };
                        regions.Add(currentInfo);
                    }
                    else if (currentInfo == null)
                    {
                        int physicalX = word.First > word.LineStart
                            ? Measure(_text.Substring(word.LineStart, word.First - word.LineStart)).Width
                            : 0;
                        if (physicalX > 0)
                            physicalX -= _leading;

                        currentInfo = new ButtonInfo
                        {
                            Region = new Rectangle
                            {
                                X = ToLogicalPosition(physicalX),
                                Y = ToLogicalPosition(word.PhysicalHeight - _physicalLineHeight),
                                Width = 0,
                                Height = _logicalLineHeight,
                            },
                            Index = word.First,
                            Length = word.Length,
                        };
                        regions.Add(currentInfo);
                    }
                    else
                    {
                        currentInfo.Length = word.First + word.Length - currentInfo.Index;
                    }
                }

                FinalizeWidth(currentInfo);
                return regions;
            }

            private void FinalizeWidth(ButtonInfo info)
            {
                if (info == null)
                    return;

                info.Region.Width = ToLogicalLength(Measure(_text.Substring(info.Index, info.Length)).Width);
            }

            public void Dispose()
            {
                _rasterFont?.Dispose();
            }
        }

        public static WordRegionLayout CreateWordRegionLayout(string text, Font font, TextFormatFlags flags, int width)
        {
            return new WordRegionLayout(text, font, flags, width);
        }

        public static List<ButtonInfo> GetWordRegionsNew(string text, Font font, TextFormatFlags flags, int width, int index, int length)
        {
            using WordRegionLayout layout = new WordRegionLayout(text, font, flags, width);
            return layout.GetRegions(index, length);
        }

    }
}

using BiSheng.Editor.Model;
using System.Text.RegularExpressions;

namespace BiSheng.Editor.Parsing
{
    /// <summary>
    /// 单行 Markdown 快速分析器，用于行级渲染决策
    /// </summary>
    public static class LineMarkdownAnalyzer
    {
        // 无序列表: - * + 开头
        private static readonly Regex BulletListRegex = new(@"^(\s*)([-*+])\s+", RegexOptions.Compiled);
        // 有序列表: 数字. 开头
        private static readonly Regex OrderedListRegex = new(@"^(\s*)(\d+)\.\s+", RegexOptions.Compiled);
        // 水平分割线: --- 或 ***
        private static readonly Regex HorizontalRuleRegex = new(@"^(-{3,}|\*{3,}|_{3,})\s*$", RegexOptions.Compiled);
        // 图片: ![alt](url)，url 允许一层成对括号（同链接）
        private static readonly Regex ImageRegex = new(@"!\[([^\]]*)\]\(((?:[^()]|\([^()]*\))+)\)", RegexOptions.Compiled);
        // 行内代码: `code`
        private static readonly Regex InlineCodeRegex = new(@"`([^`]+)`", RegexOptions.Compiled);
        // 粗斜体: ***text*** 或 ___text___（须先于加粗识别，否则 ** 会吃掉三连符号中的两个）
        private static readonly Regex BoldItalicRegex = new(@"(\*{3}|_{3})(?!\s)(.+?)(?<!\s)\1", RegexOptions.Compiled);
        // 加粗: **text** 或 __text__
        private static readonly Regex BoldRegex = new(@"(\*\*|__)(.*?)\1", RegexOptions.Compiled);
        // 斜体: *text* 或 _text_
        private static readonly Regex ItalicRegex = new(@"(?<![*\\])(\*|_)(?!\s)(.*?)(?<!\s)\1(?!\*)", RegexOptions.Compiled);
        // 链接: [text](url)，url 允许一层成对括号，如 https://en.wikipedia.org/wiki/C_(language)
        private static readonly Regex LinkRegex = new(@"\[([^\]]+)\]\(((?:[^()]|\([^()]*\))+)\)", RegexOptions.Compiled);

        /// <summary>
        /// 分析单行文本的类型
        /// </summary>
        public static LineType AnalyzeLineType(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return LineType.EmptyLine;
            }

            line = line.TrimStart();

            int level = GetHeadingLevel(line, out _);
            if (level > 0)
            {
                return level switch
                {
                    1 => LineType.Heading1,
                    2 => LineType.Heading2,
                    3 => LineType.Heading3,
                    4 => LineType.Heading4,
                    5 => LineType.Heading5,
                    6 => LineType.Heading6,
                    _ => LineType.Normal
                };
            }

            if (CodeFence.Parse(line).IsPresent)
            {
                return LineType.CodeBlock;
            }

            // 只有少数起始字符可能构成块级语法，普通中英文段落无需逐个执行正则。
            char first = line[0];
            if (first is '-' or '*' or '_' && HorizontalRuleRegex.IsMatch(line))
            {
                return LineType.HorizontalRule;
            }

            if (first is '-' or '*' or '+')
            {
                var bulletMatch = BulletListRegex.Match(line);
                if (bulletMatch.Success)
                {
                    return GetBulletPrefixInfo(line, bulletMatch).TaskStateOffset.HasValue
                        ? LineType.TaskList
                        : LineType.BulletList;
                }
            }

            if (char.IsDigit(first) && OrderedListRegex.IsMatch(line))
            {
                return LineType.OrderedList;
            }

            return first == '>' ? LineType.BlockQuote : LineType.Normal;
        }

        /// <summary>
        /// 分析行内 Markdown 元素
        /// </summary>
        public static List<InlineMarker> AnalyzeInlineElements(string line)
        {
            var markers = new List<InlineMarker>();
            // 代码、强调、链接和图片至少需要其中一种符号。
            if (string.IsNullOrEmpty(line) || !line.AsSpan().ContainsAny("`*_["))
            {
                return markers;
            }

            // 行内代码
            foreach (Match match in InlineCodeRegex.Matches(line))
            {
                markers.Add(new InlineMarker
                {
                    SyntaxStartIndex = match.Index,
                    StartIndex = match.Index + 1,
                    EndIndex = match.Index + match.Length - 2,
                    SyntaxEndIndex = match.Index + match.Length - 1,
                    Style = InlineStyle.InlineCode
                });
            }

            // 图片（优先于链接检测）
            foreach (Match match in ImageRegex.Matches(line))
            {
                // 排除已在行内代码中的
                if (IsInsideExisting(markers, match.Index)) continue;
                markers.Add(new InlineMarker
                {
                    SyntaxStartIndex = match.Index,
                    StartIndex = match.Index,
                    EndIndex = match.Index + match.Length - 1,
                    SyntaxEndIndex = match.Index + match.Length - 1,
                    Style = InlineStyle.Image
                });
            }

            // 粗斜体：拆成外层斜体（单个符号）+ 内层粗体（两个符号），渲染时两种字形属性叠加
            AddNestable(markers, BoldItalicRegex, line, match => new InlineMarker
            {
                SyntaxStartIndex = match.Index,
                StartIndex = match.Index + 1,
                EndIndex = match.Index + match.Length - 2,
                SyntaxEndIndex = match.Index + match.Length - 1,
                Style = InlineStyle.Italic
            },
            outer => new InlineMarker
            {
                SyntaxStartIndex = outer.StartIndex,
                StartIndex = outer.StartIndex + 2,
                EndIndex = outer.EndIndex - 2,
                SyntaxEndIndex = outer.EndIndex,
                Style = InlineStyle.Bold
            });

            // 加粗
            AddNestable(markers, BoldRegex, line, match =>
            {
                int delimLen = match.Groups[1].Length;
                return new InlineMarker
                {
                    SyntaxStartIndex = match.Index,
                    StartIndex = match.Index + delimLen,
                    EndIndex = match.Index + match.Length - delimLen - 1,
                    SyntaxEndIndex = match.Index + match.Length - 1,
                    Style = InlineStyle.Bold
                };
            });

            // 斜体（在加粗之后：加粗的 ** 会先被正则当成空斜体匹配到，由重叠规则拒掉）
            AddNestable(markers, ItalicRegex, line, match => new InlineMarker
            {
                SyntaxStartIndex = match.Index,
                StartIndex = match.Index + 1,
                EndIndex = match.Index + match.Length - 2,
                SyntaxEndIndex = match.Index + match.Length - 1,
                Style = InlineStyle.Italic
            });

            // 链接
            AddNestable(markers, LinkRegex, line, match => new InlineMarker
            {
                SyntaxStartIndex = match.Index,
                StartIndex = match.Index + 1,
                EndIndex = match.Index + match.Groups[1].Length,
                SyntaxEndIndex = match.Index + match.Length - 1,
                Style = InlineStyle.Link
            });

            return markers;
        }

        /// <summary>
        /// 逐个匹配并加入可嵌套的行内标记（粗体、斜体、链接）。
        /// 某个匹配被拒后从下一个字符重新匹配，而不是跳过整段：
        /// 否则 "**粗 *斜* 粗**" 中开头的 ** 被当作空斜体吞掉后，真正的 *斜* 就再也匹配不到。
        /// </summary>
        /// <param name="buildInner">可选：外层被接受后随之加入的内层标记（用于粗斜体），不再单独做重叠检查</param>
        private static void AddNestable(
            List<InlineMarker> markers,
            Regex regex,
            string line,
            Func<Match, InlineMarker> build,
            Func<InlineMarker, InlineMarker>? buildInner = null)
        {
            int position = 0;
            while (position < line.Length)
            {
                var match = regex.Match(line, position);
                if (!match.Success)
                {
                    break;
                }

                var candidate = build(match);
                if (!IsIntrawordUnderscore(line, candidate) && CanPlace(markers, candidate))
                {
                    markers.Add(candidate);
                    if (buildInner != null)
                    {
                        markers.Add(buildInner(candidate));
                    }

                    position = match.Index + match.Length;
                }
                else
                {
                    position = match.Index + 1;
                }
            }
        }

        /// <summary>
        /// 新标记能否放入：行内代码与图片内部按字面量处理，任何重叠都拒绝；
        /// 其余标记允许完全嵌套（一方整体落在另一方的内容区内），但不允许交叉或压住对方的语法符号
        /// </summary>
        private static bool CanPlace(List<InlineMarker> markers, InlineMarker candidate)
        {
            foreach (var existing in markers)
            {
                bool disjoint = candidate.SyntaxEndIndex < existing.SyntaxStartIndex
                                || candidate.SyntaxStartIndex > existing.SyntaxEndIndex;
                if (disjoint)
                {
                    continue;
                }

                if (existing.Style is InlineStyle.InlineCode or InlineStyle.Image)
                {
                    return false;
                }

                bool candidateInsideExisting = candidate.SyntaxStartIndex >= existing.StartIndex
                                               && candidate.SyntaxEndIndex <= existing.EndIndex;
                bool existingInsideCandidate = existing.SyntaxStartIndex >= candidate.StartIndex
                                               && existing.SyntaxEndIndex <= candidate.EndIndex;
                if (!candidateInsideExisting && !existingInsideCandidate)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 下划线强调不能出现在单词中间（CommonMark 规则）：snake_case_name、my_file_v2.md 不应变成斜体
        /// </summary>
        private static bool IsIntrawordUnderscore(string line, InlineMarker candidate)
        {
            if (line[candidate.SyntaxStartIndex] != '_')
            {
                return false;
            }

            int before = candidate.SyntaxStartIndex - 1;
            int after = candidate.SyntaxEndIndex + 1;
            return (before >= 0 && char.IsLetterOrDigit(line[before]))
                   || (after < line.Length && char.IsLetterOrDigit(line[after]));
        }

        /// <summary>图片只需避开行内代码（代码里的 ![..](..) 是字面量）</summary>
        private static bool IsInsideExisting(List<InlineMarker> markers, int index)
        {
            return markers.Any(m => index >= m.SyntaxStartIndex && index <= m.SyntaxEndIndex);
        }

        /// <summary>
        /// 获取标题前缀总长度（含行首空白 + "# "…），供视觉折叠与样式定位。
        /// 不改写源文本：缩进标题在渲染时顶格显示。
        /// 例如 "  # 标题" 返回 4；无标题返回 0。
        /// </summary>
        public static int GetHeadingPrefixLength(string line)
        {
            GetHeadingLevel(line, out int prefixLength);
            return prefixLength;
        }

        /// <summary>正文和大纲共用的标题规则。前缀含缩进及井号后的连续空白，非标题返回零。</summary>
        public static int GetHeadingLevel(ReadOnlySpan<char> line, out int prefixLength)
        {
            prefixLength = 0;
            var trimmed = line.TrimStart();
            int level = 0;
            while (level < trimmed.Length && level < 6 && trimmed[level] == '#')
            {
                level++;
            }

            if (level == 0 || level == trimmed.Length || !char.IsWhiteSpace(trimmed[level]))
            {
                return 0;
            }

            prefixLength = line.Length - trimmed[level..].TrimStart().Length;
            return level;
        }

        /// <summary>
        /// 获取引用前缀总长度（含缩进、各层标记与末层至多一个空白），供视觉折叠与退格删除前缀。
        /// 与 <see cref="AnalyzeLineType"/> 的判定口径一致：缩进的引用同样识别并折叠。
        /// 例如 "  &gt; 引用" 返回 4；非引用返回 0。
        /// </summary>
        public static int GetBlockQuotePrefixLength(string line)
        {
            return string.IsNullOrEmpty(line) ? 0 : GetQuotePrefix(line).Length;
        }

        /// <summary>
        /// 连续或以空白分隔的 &gt; 都属于嵌套引用。最后一层只折叠一个分隔空白，
        /// 其余空白留给正文。续写时保留这些空白，退出时仅删除最内层。
        /// </summary>
        internal static (int Length, int Depth, int LastMarker, int ContentStart) GetQuotePrefix(string text)
        {
            int depth = 0;
            int length = 0;
            int lastMarker = 0;
            int index = 0;
            while (index < text.Length)
            {
                if (text[index] == '>')
                {
                    lastMarker = depth == 0 ? 0 : index;
                    depth++;
                    length = index + 1;
                    if (length < text.Length && char.IsWhiteSpace(text[length]))
                    {
                        length++;
                    }
                }
                else if (!char.IsWhiteSpace(text[index]))
                {
                    break;
                }

                index++;
            }

            return (length, depth, lastMarker, index);
        }

        /// <summary>
        /// 获取列表前缀长度
        /// </summary>
        public static int GetListPrefixLength(string line)
        {
            return TryGetListPrefixInfo(line, out var info) ? info.PrefixLength : 0;
        }

        /// <summary>
        /// 解析列表前缀，提供缩进、前缀长度、序号和任务状态字符的位置。
        /// </summary>
        public static bool TryGetListPrefixInfo(string line, out ListPrefixInfo info)
        {
            var bulletMatch = BulletListRegex.Match(line);
            if (bulletMatch.Success)
            {
                info = GetBulletPrefixInfo(line, bulletMatch);
                return true;
            }

            var orderedMatch = OrderedListRegex.Match(line);
            if (orderedMatch.Success)
            {
                info = new ListPrefixInfo(
                    orderedMatch.Groups[1].Length,
                    orderedMatch.Length,
                    orderedMatch.Groups[2].Value);
                return true;
            }

            info = default;
            return false;
        }

        /// <summary>复用无序列表前缀，识别任务标记；行尾的空任务项也可以继续编辑。</summary>
        private static ListPrefixInfo GetBulletPrefixInfo(string line, Match bulletMatch)
        {
            int indent = bulletMatch.Groups[1].Length;
            int markerStart = bulletMatch.Length;
            int markerEnd = markerStart + 3;
            if (markerEnd > line.Length
                || line[markerStart] != '['
                || line[markerStart + 1] is not (' ' or '\t' or 'x' or 'X')
                || line[markerStart + 2] != ']'
                || (markerEnd < line.Length && !char.IsWhiteSpace(line[markerEnd])))
            {
                return new ListPrefixInfo(indent, markerStart, orderedNumber: null);
            }

            int prefixEnd = markerEnd;
            while (prefixEnd < line.Length && char.IsWhiteSpace(line[prefixEnd]))
            {
                prefixEnd++;
            }

            return new ListPrefixInfo(indent, prefixEnd, orderedNumber: null, taskStateOffset: markerStart + 1);
        }
    }

    /// <summary>列表行前缀解析结果</summary>
    public readonly struct ListPrefixInfo
    {
        /// <summary>前导空白长度</summary>
        public int IndentLength { get; }

        /// <summary>含缩进与标记在内的前缀总长度</summary>
        public int PrefixLength { get; }

        /// <summary>有序列表数字；无序为 null</summary>
        public string? OrderedNumber { get; }

        /// <summary>任务项方括号内的字符相对于行首的位置；普通列表为 null。</summary>
        public int? TaskStateOffset { get; }

        /// <summary>是否为有序列表</summary>
        public bool IsOrdered => OrderedNumber != null;

        /// <summary>构造前缀信息</summary>
        public ListPrefixInfo(int indentLength, int prefixLength, string? orderedNumber, int? taskStateOffset = null)
        {
            IndentLength = indentLength;
            PrefixLength = prefixLength;
            OrderedNumber = orderedNumber;
            TaskStateOffset = taskStateOffset;
        }
    }
}

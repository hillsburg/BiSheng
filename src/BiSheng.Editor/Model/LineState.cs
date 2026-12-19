namespace BiSheng.Editor.Model
{
    /// <summary>
    /// 行类型枚举
    /// </summary>
    public enum LineType
    {
        Normal,
        Heading1,
        Heading2,
        Heading3,
        Heading4,
        Heading5,
        Heading6,
        BulletList,
        OrderedList,
        BlockQuote,
        CodeBlock,
        CodeBlockContent,
        HorizontalRule,
        Image,
        EmptyLine,
        TaskList
    }

    /// <summary>
    /// 行状态信息
    /// </summary>
    public class LineState
    {
        public int LineNumber { get; set; }
        public LineType Type { get; set; } = LineType.Normal;
        public int BlockStartLine { get; set; } = -1;
        public int BlockEndLine { get; set; } = -1;
        public string RawText { get; set; } = string.Empty;

        private List<InlineMarker>? _inlineMarkers;

        /// <summary>首次排版或编辑需要时才解析行内标记。各行独立持有列表，源码行不共享可变状态。</summary>
        public List<InlineMarker> InlineMarkers
        {
            get
            {
                if (_inlineMarkers == null)
                {
                    _inlineMarkers = Type is LineType.CodeBlock or LineType.CodeBlockContent || !AnalyzedType.HasValue
                        ? new List<InlineMarker>()
                        : Parsing.LineMarkdownAnalyzer.AnalyzeInlineElements(RawText);
                }

                return _inlineMarkers;
            }
            set => _inlineMarkers = value;
        }

        /// <summary>行文本不变时仍可能因前方的围栏变化进出代码块，旧的标记此时不能再用。</summary>
        internal void SetResolvedType(LineType type)
        {
            if (Type != type)
            {
                Type = type;
                _inlineMarkers = null;
            }
        }

        // ===== 增量更新缓存：只由行文本决定，行未编辑时跨按键复用 =====

        /// <summary>缓存候选围栏，是否为结束行由当前打开的围栏决定。</summary>
        internal Parsing.CodeFence Fence { get; set; }

        /// <summary>不考虑代码块上下文的行类型，尚未解析过的代码行保持为空。</summary>
        internal LineType? AnalyzedType { get; set; }
    }

    /// <summary>
    /// 行内样式标记
    /// </summary>
    public enum InlineStyle
    {
        Bold,
        Italic,
        InlineCode,
        Link,
        Image
    }

    public class InlineMarker
    {
        public int StartIndex { get; set; }
        public int EndIndex { get; set; }
        public InlineStyle Style { get; set; }
        public int SyntaxStartIndex { get; set; }
        public int SyntaxEndIndex { get; set; }
    }
}

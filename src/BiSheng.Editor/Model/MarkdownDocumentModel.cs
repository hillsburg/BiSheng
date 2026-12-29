using System.Collections.Generic;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Model
{
    /// <summary>非空标题的不可变快照。行号从 1 开始，与 AvalonEdit 的文档行一致。</summary>
    public readonly record struct MarkdownHeading(int LineNumber, int Level, string Title, int Indent);

    /// <summary>
    /// 文档模型：维护每一行的状态信息
    ///
    /// 增量更新策略（避免长笔记每次按键整篇跑正则）：
    /// - 每行的正则分析结果只取决于该行文本，编辑后只重新分析被改动的行；
    /// - 代码块配对是全局的（一个 ``` 会改变其后所有行的类型），但只依赖缓存的栅栏标记，
    ///   仅在行结构或围栏可能变化时重新配对，普通单行编辑保留原有块上下文；
    /// - 扫描时发现编辑区之外的行类型变化（如新增/删除栅栏），通过 <see cref="LineTypesChanged"/>
    ///   通知视图重绘这些行——AvalonEdit 自身只会重绘被编辑的行。
    /// </summary>
    public class MarkdownDocumentModel
    {
        private readonly TextDocument _document;

        /// <summary>按 0-based 行号索引的行状态，始终与文档行数一致</summary>
        private readonly List<LineState> _lines = new();

        // 结构变化时按行号顺序追加，复用数组容量，避免每次换行都重建整棵索引树。
        private readonly SortedList<int, MarkdownHeading> _headings = new();

        /// <summary>仅在文档所属线程枚举，按实际行号排列，排除代码块和空标题。</summary>
        public IEnumerable<MarkdownHeading> Headings => _headings.Values;

        /// <summary>折叠计算按逆序访问标题，直接使用索引，避免复制整个大纲。</summary>
        internal IEnumerable<MarkdownHeading> HeadingsInReverse()
        {
            for (int i = _headings.Count - 1; i >= 0; i--)
            {
                yield return _headings.Values[i];
            }
        }

        internal MarkdownTables Tables { get; }

        /// <summary>标题变化或行结构重排后通知宿主刷新大纲。</summary>
        public event Action? HeadingsChanged;

        public MarkdownDocumentModel(TextDocument document)
        {
            _document = document;
            Tables = new MarkdownTables(this, document);
            _document.Changed += OnDocumentChanged;
            RebuildAll();
        }

        public event Action? DocumentModelUpdated;

        /// <summary>
        /// 编辑区之外有行的类型发生变化（0-based 首行、末行，闭区间），视图需要重绘这些行
        /// </summary>
        public event Action<int, int>? LineTypesChanged;

        /// <summary>
        /// 获取指定行（0-based）的状态；越界时返回默认状态（不写入模型）
        /// </summary>
        public LineState GetLineState(int lineNumber)
        {
            if (lineNumber >= 0 && lineNumber < _lines.Count)
            {
                return _lines[lineNumber];
            }

            return new LineState { LineNumber = lineNumber };
        }

        /// <summary>
        /// 判断某行是否处于代码块内部
        /// </summary>
        public bool IsInsideCodeBlock(int lineNumber)
        {
            var state = GetLineState(lineNumber);
            return state.Type == LineType.CodeBlockContent
                || state.Type == LineType.CodeBlock
                || state.BlockStartLine >= 0;
        }

        /// <summary>
        /// 重建所有行状态
        /// </summary>
        public void RebuildAll() => RebuildAll(_document);

        /// <summary>按文档行顺序读取对应文本源，利用实际分隔符长度推进偏移，避免逐行查找行号和位置。</summary>
        private void RebuildAll(ITextSource source, DocumentChangeEventArgs? change = null)
        {
            _lines.Clear();

            int lineCount = _document.LineCount;
            // 为后续编辑留少量空间，避免打开长笔记后第一次回车就扩容并复制全部行引用。
            const int editingReserve = 64;
            _lines.EnsureCapacity(lineCount + editingReserve);
            int offset = 0;
            foreach (var line in _document.Lines)
            {
                _lines.Add(CreateLineState(_lines.Count, source.GetText(offset, line.Length)));
                offset += line.TotalLength;
            }

            ResolveBlocks(editedFirst: 0, editedLast: lineCount - 1);
            if (change == null)
            {
                Tables.Reset();
            }
            else
            {
                // 局部编辑回退到重建行状态时，视图仍需收到相邻表格行的刷新通知。
                Tables.InvalidateStructure(change);
            }

            DocumentModelUpdated?.Invoke();
            HeadingsChanged?.Invoke();
        }

        /// <summary>普通行原位更新，结构变化才重新配对围栏并通知受影响的其他行。</summary>
        private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
        {
            // 切换笔记时所有旧行都会被替换，直接填充已有列表，省去中间列表和整段复制。
            if (e.Offset == 0 && e.InsertionLength == _document.TextLength
                && (_lines.Count > 1 || _document.LineCount > 1))
            {
                RebuildAll(e.InsertedText);
                return;
            }

            if (!TryApplyIncremental(e, out int editedFirst, out int editedLast, out var previousLine))
            {
                RebuildAll(_document, e);
                return;
            }

            if (previousLine != null)
            {
                // 旧状态用于区分普通正文、被删除的表格行和合并起来的候选行。
                Tables.UpdateSingleLine(previousLine, _lines[editedFirst], e);
                DocumentModelUpdated?.Invoke();
                return;
            }

            var (changedFirst, changedLast) = ResolveBlocks(editedFirst, editedLast);
            Tables.InvalidateStructure(e);
            DocumentModelUpdated?.Invoke();
            HeadingsChanged?.Invoke();

            if (changedFirst >= 0)
            {
                LineTypesChanged?.Invoke(changedFirst, changedLast);
            }
        }

        /// <summary>
        /// 只替换受本次变更影响的行。
        /// 变更之前的行（前缀）和之后的行（尾部）文本都不变，因此：
        /// 新受影响行数 − 旧受影响行数 = 新总行数 − 旧总行数。
        /// 推算结果与实际行数对不上时返回 false，由调用方回退全量重建。
        /// </summary>
        private bool TryApplyIncremental(DocumentChangeEventArgs e, out int editedFirst, out int editedLast,
            out LineState? previousLine)
        {
            previousLine = null;
            editedFirst = editedLast = -1;
            int oldTotal = _lines.Count;
            int newTotal = _document.LineCount;
            if (oldTotal == 0)
            {
                return false;
            }

            int changeEnd = Math.Min(e.Offset + e.InsertionLength, _document.TextLength);
            int first = _document.GetLineByOffset(Math.Min(e.Offset, _document.TextLength)).LineNumber - 1;
            int last = _document.GetLineByOffset(changeEnd).LineNumber - 1;

            int newAffected = last - first + 1;
            int oldAffected = newAffected - (newTotal - oldTotal);
            if (oldAffected < 1 || first + oldAffected > oldTotal)
            {
                return false;
            }

            // 行数不变且只编辑一行时直接替换，避免移动整段尾部。围栏变化仍须重新配对。
            if (newAffected == 1 && oldAffected == 1)
            {
                var previous = _lines[first];
                var current = CreateLineState(first);
                _lines[first] = current;
                editedFirst = editedLast = first;
                if (!previous.Fence.IsPresent && !current.Fence.IsPresent)
                {
                    UpdateSingleLine(previous, current);
                    previousLine = previous;
                }

                return true;
            }

            var replacement = new List<LineState>(newAffected);
            for (int i = first; i <= last; i++)
            {
                replacement.Add(CreateLineState(i));
            }

            _lines.RemoveRange(first, oldAffected);
            _lines.InsertRange(first, replacement);

            if (_lines.Count != newTotal)
            {
                return false;
            }

            editedFirst = first;
            editedLast = last;
            return true;
        }

        /// <summary>没有触及围栏的单行编辑不会影响其他行，代码块内部继续跳过行内解析。</summary>
        private void UpdateSingleLine(LineState previous, LineState current)
        {
            if (previous.Type == LineType.CodeBlockContent)
            {
                current.SetResolvedType(LineType.CodeBlockContent);
                current.BlockStartLine = previous.BlockStartLine;
                return;
            }

            ApplyNormalLine(current);
            if (previous.Type is >= LineType.Heading1 and <= LineType.Heading6
                || current.Type is >= LineType.Heading1 and <= LineType.Heading6)
            {
                IndexHeading(current);
                HeadingsChanged?.Invoke();
            }
        }

        /// <summary>从已判定的标题行提取大纲文本，空标题仍允许在正文中继续输入。</summary>
        private void IndexHeading(LineState state)
        {
            if (state.Type is < LineType.Heading1 or > LineType.Heading6)
            {
                _headings.Remove(state.LineNumber);
                return;
            }

            var text = state.RawText.AsSpan();
            int level = LineMarkdownAnalyzer.GetHeadingLevel(text, out int prefix);
            var title = text[prefix..].TrimEnd();
            if (!title.IsEmpty)
            {
                _headings[state.LineNumber] = new MarkdownHeading(
                    state.LineNumber + 1, level, title.ToString(), text.Length - text.TrimStart().Length);
            }
            else
            {
                _headings.Remove(state.LineNumber);
            }
        }

        /// <summary>为指定行建立状态：只做栅栏判断，正则分析延后到确认不在代码块内时</summary>
        private LineState CreateLineState(int lineIndex)
        {
            var line = _document.GetLineByNumber(lineIndex + 1);
            return CreateLineState(lineIndex, _document.GetText(line.Offset, line.Length));
        }

        /// <summary>整篇加载与局部编辑共用相同的围栏识别规则。</summary>
        private static LineState CreateLineState(int lineIndex, string text)
        {
            return new LineState
            {
                LineNumber = lineIndex,
                RawText = text,
                Fence = CodeFence.Parse(text)
            };
        }

        /// <summary>
        /// 线性扫描配对代码块并确定每行最终类型。
        /// 返回编辑区之外类型发生变化的行范围（闭区间）；无变化时返回 (-1, -1)。
        /// </summary>
        private (int First, int Last) ResolveBlocks(int editedFirst, int editedLast)
        {
            int changedFirst = -1;
            int changedLast = -1;
            CodeFence open = default;
            int codeBlockStart = -1;
            _headings.Clear();

            for (int i = 0; i < _lines.Count; i++)
            {
                var state = _lines[i];
                var previousType = state.Type;

                state.LineNumber = i;
                state.BlockStartLine = -1;
                state.BlockEndLine = -1;

                if (state.Fence.TryAdvance(ref open))
                {
                    state.SetResolvedType(LineType.CodeBlock);
                    if (open.IsPresent)
                    {
                        codeBlockStart = i;
                    }
                    else
                    {
                        state.BlockStartLine = codeBlockStart;
                        // 回填起始行的 BlockEndLine
                        _lines[codeBlockStart].BlockEndLine = i;
                        codeBlockStart = -1;
                    }
                }
                else if (open.IsPresent)
                {
                    state.SetResolvedType(LineType.CodeBlockContent);
                    state.BlockStartLine = codeBlockStart;
                }
                else
                {
                    ApplyNormalLine(state);
                    if (state.Type is >= LineType.Heading1 and <= LineType.Heading6)
                    {
                        IndexHeading(state);
                    }
                }

                bool outsideEdit = i < editedFirst || i > editedLast;
                if (outsideEdit && state.Type != previousType)
                {
                    if (changedFirst < 0)
                    {
                        changedFirst = i;
                    }

                    changedLast = i;
                }
            }

            return (changedFirst, changedLast);
        }

        /// <summary>大纲和围栏只需要行类型，行内格式由视图首次读取时解析。</summary>
        private static void ApplyNormalLine(LineState state)
        {
            state.AnalyzedType ??= LineMarkdownAnalyzer.AnalyzeLineType(state.RawText);
            state.SetResolvedType(state.AnalyzedType.Value);
        }
    }
}

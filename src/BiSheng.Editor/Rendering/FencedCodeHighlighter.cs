using System.Runtime.CompilerServices;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Utils;

namespace BiSheng.Editor.Rendering;

/// <summary>
/// 每个开始围栏独立维护语言规则与跨行词法状态，避免代码块之间传递未闭合的注释或字符串。
/// 近期行仅缓存主题无关的语法片段，实际颜色仍由当前主题决定。
/// </summary>
internal sealed class FencedCodeHighlighter(MarkdownDocumentModel model)
{
    private readonly ConditionalWeakTable<LineState, Block> _blocks = new();
    // 按行号循环覆盖，所有代码块共用上限。仅保留常规长度的行，避免缓存超长压缩源码。
    private const int CacheSize = 128;
    private const int MaxCachedLineLength = 2048;
    private CachedLine[]? _recent;

    /// <summary>着色片段使用绝对偏移，前文编辑后须同时验证行对象、起始位置和所属围栏。</summary>
    private readonly record struct CachedLine(LineState State, LineState Opening, int Offset, HighlightedLine Result);

    /// <summary>围栏重新配对或切换笔记时，同时释放词法状态和近期着色结果。</summary>
    internal void Clear()
    {
        _blocks.Clear();
        _recent = null;
    }

    /// <summary>从缓存的行首状态继续解析，未标注或未知语言沿用主题等宽正文。</summary>
    internal HighlightedLine? Highlight(TextDocument document, DocumentLine line, LineState state)
    {
        var opening = model.GetLineState(state.BlockStartLine);
        int slot = state.LineNumber % CacheSize;
        if (_recent != null)
        {
            var cached = _recent[slot];
            if (ReferenceEquals(cached.State, state) && ReferenceEquals(cached.Opening, opening)
                && cached.Offset == line.Offset && ReferenceEquals(cached.Result.DocumentLine, line))
            {
                return cached.Result;
            }
        }

        var block = _blocks.GetValue(opening, static key => new Block(ResolveLanguage(key)));
        var result = block.Highlight(document, line, opening.LineNumber);
        if (result != null && line.Length <= MaxCachedLineLength)
        {
            _recent ??= new CachedLine[CacheSize];
            _recent[slot] = new CachedLine(state, opening, line.Offset, result);
        }

        return result;
    }

    /// <summary>围栏被替换时新行对象对应新缓存。单行编辑只在影响后续着色时请求重绘。</summary>
    internal bool Invalidate(TextDocument document, LineState opening, int firstChanged, bool singleLine)
    {
        if (!_blocks.TryGetValue(opening, out var block))
        {
            return true;
        }

        int index = Math.Max(0, firstChanged - opening.LineNumber - 1);
        var editedLine = singleLine ? document.GetLineByNumber(firstChanged + 1) : null;
        // 跨行删除可能将另一代码块并入本块。即使本块没有高亮缓存，合并来的行也要重绘。
        bool spansChanged = block.Invalidate(document, index, editedLine);
        if (!singleLine || spansChanged)
        {
            // 同一行的内容未变，前面新增的跨行注释也可能改变它的颜色。
            if (_recent != null)
            {
                Array.Clear(_recent);
            }

            return true;
        }

        return false;
    }

    /// <summary>只读取围栏信息串的第一个词，使用本地内置语言及常用别名。</summary>
    private static IHighlightingDefinition? ResolveLanguage(LineState opening)
    {
        string? language = opening.Fence.GetLanguage(opening.RawText);
        if (language == null)
        {
            return null;
        }

        string extension = language switch
        {
            "csharp" or "c#" => "cs",
            "c++" => "cpp",
            "javascript" => "js",
            "python" => "py",
            "powershell" or "pwsh" => "ps1",
            "tsql" => "sql",
            var name => name
        };
        return HighlightingManager.Instance.GetDefinitionByExtension("." + extension);
    }

    /// <summary>按需记录每行结束时的不可变栈，滚动回看时无需从围栏重新扫描。</summary>
    private sealed class Block(IHighlightingDefinition? definition)
    {
        private readonly HighlightingEngine? _engine = definition == null ? null : new(definition.MainRuleSet);
        private readonly List<ImmutableStack<HighlightingSpan>> _ends = new();

        /// <summary>输入普通标识符通常不改变行尾的注释或字符串状态，保留后续行缓存。</summary>
        internal bool Invalidate(TextDocument document, int index, DocumentLine? editedLine)
        {
            if (_engine == null || index >= _ends.Count)
            {
                return false;
            }

            if (editedLine != null)
            {
                _engine.CurrentSpanStack = index == 0 ? ImmutableStack<HighlightingSpan>.Empty : _ends[index - 1];
                _engine.ScanLine(document, editedLine);
                if (_engine.CurrentSpanStack.SequenceEqual(_ends[index]))
                {
                    return false;
                }
            }

            _ends.RemoveRange(index, _ends.Count - index);
            return true;
        }

        /// <summary>从最近的已知状态补扫屏幕外的行，只有请求显示的行才生成着色片段。</summary>
        internal HighlightedLine? Highlight(TextDocument document, DocumentLine line, int openingIndex)
        {
            if (_engine == null)
            {
                return null;
            }

            // 模型从 0 编号，文档从 1 编号，围栏下一行是第一行代码。
            int firstLine = openingIndex + 2;
            int index = line.LineNumber - firstLine;
            int known = Math.Min(index, _ends.Count);
            _engine.CurrentSpanStack = known == 0 ? ImmutableStack<HighlightingSpan>.Empty : _ends[known - 1];
            while (_ends.Count < index)
            {
                _engine.ScanLine(document, document.GetLineByNumber(firstLine + _ends.Count));
                _ends.Add(_engine.CurrentSpanStack);
            }

            var result = _engine.HighlightLine(document, line);
            if (_ends.Count == index)
            {
                _ends.Add(_engine.CurrentSpanStack);
            }

            return result;
        }
    }
}

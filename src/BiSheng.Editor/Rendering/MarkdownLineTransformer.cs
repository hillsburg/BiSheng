using System.Windows;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering
{
    /// <summary>
    /// AvalonEdit 行级即时渲染 Transformer
    /// 预览行块级语法由 SyntaxCollapser 替换，本 Transformer 负责：
    /// - 标题/引用内容样式（字号、颜色、字体）
    /// - 列表前缀透明隐藏但保留字号占位（供 Bullet / 序号完整绘制）
    /// - 行内语法标记隐藏与内容样式
    ///
    /// 行内标记隐藏策略（便于输入）：
    /// - 成对标记中间无内容时不隐藏（如 ****、**）
    /// - 光标所在行不隐藏行内标记（源码可见）
    /// - 光标落在某标记语法区间内时，该标记不隐藏
    /// </summary>
    public class MarkdownLineTransformer : DocumentColorizingTransformer
    {
        private readonly MarkdownDocumentModel _documentModel;
        private MarkdownTheme _theme;

        internal FencedCodeHighlighter CodeHighlighter { get; }

        /// <summary>复用现有转换器，切换主题时保留光标行状态。</summary>
        internal void SetTheme(MarkdownTheme theme)
        {
            _theme = theme;
        }

        /// <summary>当前光标行号（0-based），-1 表示未知</summary>
        private int _currentLineNumber = -1;

        /// <summary>当前光标文档偏移</summary>
        private int _caretOffset = -1;

        public MarkdownLineTransformer(MarkdownDocumentModel documentModel, MarkdownTheme theme)
        {
            _documentModel = documentModel;
            CodeHighlighter = new FencedCodeHighlighter(documentModel);
            _theme = theme;
        }

        /// <summary>
        /// 更新光标位置（行号 0-based + 文档偏移），供行内标记显隐决策
        /// </summary>
        public void SetCaretPosition(int lineNumber, int caretOffset)
        {
            _currentLineNumber = lineNumber;
            _caretOffset = caretOffset;
        }

        /// <summary>兼容旧调用：仅更新行号</summary>
        public void SetCurrentLine(int lineNumber)
        {
            _currentLineNumber = lineNumber;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            int lineIndex = line.LineNumber - 1; // 0-based

            var state = _documentModel.GetLineState(lineIndex);
            // 空代码行也要对齐插入点。预览顶栏自行占满视口，编辑围栏时则与代码正文对齐。
            if (state.Type == LineType.CodeBlockContent
                || state.Type == LineType.CodeBlock && lineIndex == _currentLineNumber)
            {
                CurrentContext.VisualLine.HorizontalPadding = 14;
            }

            var text = state.RawText;
            if (text.Length == 0 || CurrentContext.VisualLine.Elements.FirstOrDefault() is TableRowElement)
            {
                return;
            }

            // 根据行类型应用块级样式
            ApplyBlockStyle(line, state, text);

            // 应用行内样式
            ApplyInlineStyles(line, state, text, lineIndex);
        }

        private void ApplyBlockStyle(DocumentLine line, LineState state, string text)
        {
            switch (state.Type)
            {
                case LineType.Heading1:
                case LineType.Heading2:
                case LineType.Heading3:
                case LineType.Heading4:
                case LineType.Heading5:
                case LineType.Heading6:
                    ApplyHeadingStyle(line, state, text);
                    break;

                case LineType.BulletList:
                case LineType.OrderedList:
                    if (state.LineNumber != _currentLineNumber)
                    {
                        ApplyListStyle(line, text);
                    }
                    break;

                case LineType.BlockQuote:
                    ApplyQuoteStyle(line);
                    break;

                case LineType.CodeBlockContent:
                    ApplyCodeContentStyle(line, state);
                    break;

                case LineType.CodeBlock when state.LineNumber == _currentLineNumber:
                    ApplyCodeContentStyle(line, state);
                    break;
            }
        }

        private void ApplyHeadingStyle(DocumentLine line, LineState state, string text)
        {
            int prefixLen = LineMarkdownAnalyzer.GetHeadingPrefixLength(text);
            if (prefixLen == 0)
            {
                return;
            }

            var fontSize = state.Type switch
            {
                LineType.Heading1 => _theme.Heading1FontSize,
                LineType.Heading2 => _theme.Heading2FontSize,
                LineType.Heading3 => _theme.Heading3FontSize,
                LineType.Heading4 => _theme.Heading4FontSize,
                LineType.Heading5 => _theme.Heading5FontSize,
                LineType.Heading6 => _theme.Heading6FontSize,
                _ => _theme.BaseFontSize
            };

            int lineStart = line.Offset;

            // 当前行的井号与标题采用相同字号，离开后只对折叠前缀之后的内容设置样式。
            int start = state.LineNumber == _currentLineNumber ? lineStart : lineStart + prefixLen;
            ChangeLinePart(start, lineStart + line.Length, element =>
            {
                element.TextRunProperties.SetForegroundBrush(_theme.HeadingColor);
                element.TextRunProperties.SetFontRenderingEmSize(fontSize);
                element.TextRunProperties.SetFontHintingEmSize(fontSize);
                element.TextRunProperties.SetTypeface(new Typeface(
                    _theme.BaseFontFamily,
                    FontStyles.Normal,
                    FontWeights.Bold,
                    FontStretches.Normal));
            });
        }

        private void ApplyListStyle(DocumentLine line, string text)
        {
            int prefixLen = LineMarkdownAnalyzer.GetListPrefixLength(text);
            if (prefixLen == 0)
            {
                return;
            }

            int lineStart = line.Offset;

            // 仅透明隐藏前缀，保留原始字号占位，供 Bullet/序号绘制且不被裁切
            ConcealPreserveWidth(lineStart, lineStart + prefixLen);
        }

        private void ApplyQuoteStyle(DocumentLine line)
        {
            int lineStart = line.Offset;

            // 给整行添加引用样式
            ChangeLinePart(lineStart, lineStart + line.Length, element =>
            {
                element.TextRunProperties.SetForegroundBrush(_theme.QuoteTextColor);
                element.TextRunProperties.SetTypeface(new Typeface(
                    _theme.BaseFontFamily,
                    FontStyles.Italic,
                    FontWeights.Normal,
                    FontStretches.Normal));
            });
        }

        /// <summary>代码块使用主题正文色作底色，按语言规则将语法片段映射到当前主题的配色。</summary>
        private void ApplyCodeContentStyle(DocumentLine line, LineState state)
        {
            ChangeLinePart(line.Offset, line.EndOffset, element =>
            {
                element.TextRunProperties.SetForegroundBrush(_theme.TextColor);
                element.TextRunProperties.SetTypeface(new Typeface(
                    _theme.CodeFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal));
            });

            if (state.Type != LineType.CodeBlockContent
                || CodeHighlighter.Highlight(CurrentContext.Document, line, state) is not { } highlighted)
            {
                return;
            }

            foreach (var section in highlighted.Sections)
            {
                string name = section.Color.Name ?? string.Empty;
                Brush brush = name switch
                {
                    _ when name.Contains("Comment", StringComparison.OrdinalIgnoreCase) => _theme.QuoteTextColor,
                    _ when name.Contains("String", StringComparison.OrdinalIgnoreCase) => _theme.InlineCodeForeground,
                    _ when name.Contains("Number", StringComparison.OrdinalIgnoreCase) => _theme.HeadingColor,
                    "Char" => _theme.InlineCodeForeground,
                    "Punctuation" => _theme.TextColor,
                    _ => _theme.LinkColor
                };
                ChangeLinePart(section.Offset, section.Offset + section.Length,
                    element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }

        private void ApplyInlineStyles(DocumentLine line, LineState state, string text, int lineIndex)
        {
            // 代码块已由语言高亮器处理，避免为每行分配空的行内标记列表。
            if (state.Type is LineType.CodeBlockContent or LineType.CodeBlock || state.InlineMarkers.Count == 0)
            {
                return;
            }

            int lineStart = line.Offset;

            // 光标所在行：保留行内源码标记，避免成对符号被藏后无法继续输入
            bool isCaretLine = lineIndex == _currentLineNumber;

            foreach (var marker in state.InlineMarkers)
            {
                int absSyntaxStart = lineStart + marker.SyntaxStartIndex;
                int absContentStart = lineStart + marker.StartIndex;
                int absContentEnd = lineStart + marker.EndIndex + 1;
                int absSyntaxEnd = lineStart + marker.SyntaxEndIndex + 1;

                // 确保不越界
                absSyntaxEnd = Math.Min(absSyntaxEnd, lineStart + line.Length);
                absContentEnd = Math.Min(absContentEnd, lineStart + line.Length);
                absContentStart = Math.Min(absContentStart, absSyntaxEnd);

                bool hasContent = marker.StartIndex <= marker.EndIndex
                    && absContentStart < absContentEnd;

                // 光标落在该标记整段语法内（含两侧符号）时也不隐藏
                bool caretInsideMarker = _caretOffset >= absSyntaxStart
                    && _caretOffset <= absSyntaxEnd;

                bool concealMarkers = hasContent
                    && !isCaretLine
                    && !caretInsideMarker;

                switch (marker.Style)
                {
                    case InlineStyle.Bold:
                        if (concealMarkers)
                        {
                            HideSyntax(absSyntaxStart, absContentStart);
                            HideSyntax(absContentEnd, absSyntaxEnd);
                        }

                        if (hasContent)
                        {
                            ChangeLinePart(absContentStart, absContentEnd, element =>
                            {
                                var oldTypeface = element.TextRunProperties.Typeface;
                                element.TextRunProperties.SetTypeface(new Typeface(
                                    oldTypeface.FontFamily,
                                    oldTypeface.Style,
                                    FontWeights.Bold,
                                    oldTypeface.Stretch));
                            });
                        }

                        break;

                    case InlineStyle.Italic:
                        if (concealMarkers)
                        {
                            HideSyntax(absSyntaxStart, absContentStart);
                            HideSyntax(absContentEnd, absSyntaxEnd);
                        }

                        if (hasContent)
                        {
                            ChangeLinePart(absContentStart, absContentEnd, element =>
                            {
                                var oldTypeface = element.TextRunProperties.Typeface;
                                element.TextRunProperties.SetTypeface(new Typeface(
                                    oldTypeface.FontFamily,
                                    FontStyles.Italic,
                                    oldTypeface.Weight,
                                    oldTypeface.Stretch));
                            });
                        }

                        break;

                    case InlineStyle.InlineCode:
                        if (concealMarkers)
                        {
                            HideSyntax(absSyntaxStart, absContentStart);
                            HideSyntax(absContentEnd, absSyntaxEnd);
                        }

                        if (hasContent)
                        {
                            ChangeLinePart(absContentStart, absContentEnd, element =>
                            {
                                element.TextRunProperties.SetForegroundBrush(_theme.InlineCodeForeground);
                                element.TextRunProperties.SetTypeface(new Typeface(
                                    _theme.CodeFontFamily,
                                    FontStyles.Normal,
                                    FontWeights.Normal,
                                    FontStretches.Normal));
                            });
                        }

                        break;

                    case InlineStyle.Link:
                        if (concealMarkers)
                        {
                            // 隐藏 [ 和 ](url)
                            HideSyntax(absSyntaxStart, absSyntaxStart + 1);
                            if (absContentEnd <= lineStart + line.Length && absSyntaxEnd <= lineStart + line.Length)
                            {
                                HideSyntax(absContentEnd, absSyntaxEnd);
                            }
                        }

                        if (hasContent)
                        {
                            ChangeLinePart(absContentStart, absContentEnd, element =>
                            {
                                element.TextRunProperties.SetForegroundBrush(_theme.LinkColor);
                                element.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
                            });
                        }

                        break;
                }
            }
        }

        /// <summary>
        /// 隐藏语法符号：透明前景色 + 极小字号（零宽度，不占视觉空间）
        /// </summary>
        private void HideSyntax(int start, int end)
        {
            if (start >= end)
            {
                return;
            }

            var doc = CurrentContext.Document;
            end = Math.Min(end, doc.TextLength);
            start = Math.Min(start, end);
            if (start >= end)
            {
                return;
            }

            ChangeLinePart(start, end, element =>
            {
                element.TextRunProperties.SetForegroundBrush(Brushes.Transparent);
                element.TextRunProperties.SetFontHintingEmSize(0.1);
            });
        }

        /// <summary>
        /// 隐藏列表等前缀但仍保留字号宽度，避免自定义标记画到可视区外被裁切
        /// </summary>
        private void ConcealPreserveWidth(int start, int end)
        {
            if (start >= end)
            {
                return;
            }

            var doc = CurrentContext.Document;
            end = Math.Min(end, doc.TextLength);
            start = Math.Min(start, end);
            if (start >= end)
            {
                return;
            }

            ChangeLinePart(start, end, element =>
            {
                element.TextRunProperties.SetForegroundBrush(Brushes.Transparent);
            });
        }
    }
}

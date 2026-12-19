using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering
{
    /// <summary>
    /// 预览行折叠标题前缀、结束围栏和分割线，开始围栏显示复制按钮，引用前缀替换为竖线。
    /// 列表的占位和标记分别由行转换器与背景渲染器处理，所有替换均不改写文档。
    /// </summary>
    public class SyntaxCollapser : VisualLineElementGenerator
    {
        private readonly MarkdownDocumentModel _documentModel;

        public SyntaxCollapser(MarkdownDocumentModel documentModel)
        {
            _documentModel = documentModel;
        }

        /// <summary>编辑行直接显示源字符，其余行才用占位元素替换前缀。</summary>
        internal int CurrentLine { get; set; } = -1;

        internal Brush QuoteBorderColor { get; set; } = Brushes.Gray;

        /// <summary>由宿主线程写入剪贴板，测试时可替换为内存接收器。</summary>
        internal Action<string> CopyText { get; set; } = System.Windows.Clipboard.SetText;

        public override int GetFirstInterestedOffset(int startOffset)
        {
            var line = CurrentContext.Document.GetLineByOffset(startOffset);
            int index = line.LineNumber - 1;
            if (startOffset != line.Offset || index == CurrentLine)
            {
                return -1;
            }

            return _documentModel.GetLineState(index).Type switch
            {
                >= LineType.Heading1 and <= LineType.Heading6 or LineType.BlockQuote
                    or LineType.CodeBlock or LineType.HorizontalRule => startOffset,
                _ => -1
            };
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            var line = CurrentContext.Document.GetLineByOffset(offset);
            var state = _documentModel.GetLineState(line.LineNumber - 1);
            if (state.Type == LineType.CodeBlock && state.BlockStartLine < 0)
            {
                return new InlineObjectElement(line.Length, CreateCopyButton(CurrentContext.Document, line));
            }

            if (state.Type == LineType.BlockQuote)
            {
                var quote = LineMarkdownAnalyzer.GetQuotePrefix(state.RawText);
                return new InlineObjectElement(quote.Length, CreateQuoteGuides(quote.Depth));
            }

            int length = state.Type switch
            {
                >= LineType.Heading1 and <= LineType.Heading6
                    => LineMarkdownAnalyzer.GetHeadingPrefixLength(state.RawText),
                LineType.CodeBlock or LineType.HorizontalRule => line.Length,
                _ => 0
            };

            return length > 0 ? new InlineObjectElement(length, new Border { Width = 0, Height = 0 }) : null;
        }

        /// <summary>复制按钮绑定文档行而非固定偏移，正文改动后点击始终复制最新的围栏内部原文。</summary>
        private Button CreateCopyButton(TextDocument document, DocumentLine opening)
        {
            var button = new Button
            {
                Content = "复制代码",
                ToolTip = "复制代码块内容，不含围栏",
                Cursor = Cursors.Hand,
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = Math.Max(11, TextBlock.GetFontSize(CurrentContext.TextView) * 0.8),
                Focusable = false
            };
            button.MouseLeave += (_, _) => button.Content = "复制代码";
            button.Click += (_, args) =>
            {
                args.Handled = true;
                if (opening.IsDeleted)
                {
                    return;
                }

                var state = _documentModel.GetLineState(opening.LineNumber - 1);
                if (state.Type != LineType.CodeBlock || state.BlockStartLine >= 0)
                {
                    return;
                }

                int start = opening.Offset + opening.TotalLength;
                int end = state.BlockEndLine < 0
                    ? document.TextLength
                    : document.GetLineByNumber(state.BlockEndLine + 1).Offset;
                if (end <= start)
                {
                    button.Content = "暂无代码";
                    return;
                }

                try
                {
                    CopyText(document.GetText(start, end - start));
                    button.Content = "已复制";
                }
                catch (ExternalException)
                {
                    // 剪贴板可能暂时被其他进程占用，允许直接重试。
                    button.Content = "复制失败，重试";
                }
            };
            return button;
        }

        /// <summary>引用线参与首行排版，跟随字体和滚动。极深嵌套最多显示八层，避免挤走正文。</summary>
        private FrameworkElement CreateQuoteGuides(int depth)
        {
            var view = CurrentContext.TextView;
            double step = Math.Max(8, view.WideSpaceWidth * 1.5);
            var guides = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = view.DefaultLineHeight,
                IsHitTestVisible = false
            };
            TextBlock.SetBaselineOffset(guides, view.DefaultBaseline);
            for (int level = 0; level < Math.Min(depth, 8); level++)
            {
                guides.Children.Add(new Border
                {
                    Width = step,
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    BorderBrush = QuoteBorderColor
                });
            }

            return guides;
        }
    }
}

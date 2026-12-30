using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering
{
    /// <summary>
    /// 行背景渲染器：代码块/引用块背景、水平分割线、列表 Bullet 绘制
    /// </summary>
    public class LineBackgroundRenderer : IBackgroundRenderer
    {
        private readonly MarkdownDocumentModel _documentModel;
        private MarkdownTheme _theme;
        private int _currentLineNumber = -1;

        // 同一视图重复绘制相同项目符号和序号。限制缓存大小，避免随滚动遍历过的编号持续增长。
        private const int MarkerCacheLimit = 128;
        private readonly Dictionary<(string? Number, double Width), FormattedText> _markers = new();
        private (FontFamily Font, double Size, Brush Brush, double Dpi) _markerStyle;

        /// <summary>下次绘制直接使用新主题，避免重复注册背景渲染器。</summary>
        internal void SetTheme(MarkdownTheme theme)
        {
            _theme = theme;
            _markers.Clear();
        }

        /// <summary>列表标记与正文左缘的水平间隙（像素）</summary>
        private const double ListMarkerContentGap = 6;

        /// <summary>无序列表 Bullet 相对正文字号的倍率上限</summary>
        private const double BulletFontScale = 1.15;

        public LineBackgroundRenderer(MarkdownDocumentModel documentModel, MarkdownTheme theme)
        {
            _documentModel = documentModel;
            _theme = theme;
        }

        public KnownLayer Layer => KnownLayer.Background;

        public void SetCurrentLine(int lineNumber)
        {
            _currentLineNumber = lineNumber;
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (textView.VisualLines.Count == 0)
            {
                return;
            }

            // 编辑器可直接修改原主题对象的字号，跨屏移动还会改变像素密度。
            var style = (_theme.BaseFontFamily, _theme.BaseFontSize, _theme.BulletColor,
                VisualTreeHelper.GetDpi(textView).PixelsPerDip);
            if (_markerStyle != style)
            {
                _markers.Clear();
                _markerStyle = style;
            }

            var lines = textView.VisualLines;
            for (int index = 0; index < lines.Count; index++)
            {
                var visualLine = lines[index];
                if (visualLine.IsDisposed)
                {
                    continue;
                }

                var firstLine = visualLine.FirstDocumentLine;
                int lineIndex = firstLine.LineNumber - 1;

                var state = _documentModel.GetLineState(lineIndex);
                if (state == null)
                {
                    continue;
                }

                if (state.Type is LineType.CodeBlock or LineType.CodeBlockContent)
                {
                    index = DrawCodeBlockBackground(drawingContext, textView, index, state);
                    continue;
                }

                var lineTop = visualLine.GetTextLineVisualYPosition(
                    visualLine.TextLines[0], VisualYPosition.TextTop);
                var lineBottom = visualLine.GetTextLineVisualYPosition(
                    visualLine.TextLines[visualLine.TextLines.Count - 1], VisualYPosition.TextBottom);

                var rect = new Rect(0, lineTop - textView.ScrollOffset.Y,
                    textView.ActualWidth, lineBottom - lineTop);

                bool showSource = lineIndex == _currentLineNumber;
                switch (state.Type)
                {
                    case LineType.BlockQuote:
                        // 引用竖线由前缀占位元素绘制，背景不遮挡标记和源码。
                        drawingContext.DrawRectangle(_theme.QuoteBackground, null, rect);
                        break;
                    case LineType.HorizontalRule when !showSource:
                        DrawHorizontalRule(drawingContext, rect);
                        break;
                    case LineType.BulletList when !showSource:
                    case LineType.OrderedList when !showSource:
                        DrawListMarker(drawingContext, visualLine, textView, state.RawText);
                        break;
                }
            }
        }

        /// <summary>合并同一围栏的可见行，连同行间距和折行一次绘制，返回已处理的最后一个视图索引。</summary>
        private int DrawCodeBlockBackground(DrawingContext dc, TextView view, int index, LineState state)
        {
            const double radius = 8;
            var lines = view.VisualLines;
            var first = lines[index];
            var opening = state.BlockStartLine < 0 ? state : _documentModel.GetLineState(state.BlockStartLine);
            int lastNumber = opening.BlockEndLine < 0 ? view.Document.LineCount : opening.BlockEndLine + 1;
            while (index + 1 < lines.Count && !lines[index + 1].IsDisposed
                && lines[index + 1].FirstDocumentLine.LineNumber <= lastNumber)
            {
                index++;
            }

            // 围栏在视口外时将圆角移出可见区，滚动到长代码块中间时只看见连续的左右边线。
            var last = lines[index];
            double top = first.VisualTop - view.ScrollOffset.Y;
            double bottom = last.VisualTop + last.Height - view.ScrollOffset.Y;
            if (state.BlockStartLine >= 0)
            {
                top -= radius + 1;
            }

            if (last.LastDocumentLine.LineNumber < lastNumber)
            {
                bottom += radius + 1;
            }
            else if (opening.BlockEndLine >= 0 && opening.BlockEndLine != _currentLineNumber)
            {
                // 预览时隐藏的结束围栏提供底部留白，匀出一部分给相邻段落。
                bottom -= last.Height * 0.4;
            }

            if (view.ActualWidth > 1 && bottom - top > 1)
            {
                var bounds = new Rect(0.5, top + 0.5, view.ActualWidth - 1, bottom - top - 1);
                dc.DrawRoundedRectangle(_theme.CodeBlockBackground, new Pen(_theme.CodeBlockBorder, 1),
                    bounds, radius, radius);
            }

            return index;
        }

        private void DrawHorizontalRule(DrawingContext dc, Rect rect)
        {
            double y = rect.Top + rect.Height / 2;
            var pen = new Pen(_theme.HorizontalRuleColor, 1);
            dc.DrawLine(pen,
                new Point(20, y),
                new Point(rect.Width - 20, y));
        }

        /// <summary>在标记自身的占位内右对齐，使用首行真实基线并将文档坐标换算到视口。</summary>
        private void DrawListMarker(DrawingContext dc, VisualLine visualLine, TextView textView, string text)
        {
            if (!LineMarkdownAnalyzer.TryGetListPrefixInfo(text, out var info))
            {
                return;
            }

            var first = visualLine.TextLines[0];
            int start = visualLine.GetVisualColumn(info.IndentLength);
            int end = visualLine.GetVisualColumn(info.PrefixLength);
            // 极窄窗口中缩进或分隔空白可能已折到下一行，不能用下一行列号查询首行。
            if (start >= first.Length)
            {
                return;
            }

            double left = visualLine.GetTextLineVisualXPosition(first, start);
            double right = visualLine.GetTextLineVisualXPosition(first, Math.Min(end, first.Length));
            double width = right - left;
            if (width <= 0)
            {
                return;
            }

            double gap = Math.Min(ListMarkerContentGap, width * 0.25);
            var key = (info.OrderedNumber, width - gap);
            if (!_markers.TryGetValue(key, out var marker))
            {
                var typeface = new Typeface(_theme.BaseFontFamily, FontStyles.Normal,
                    info.IsOrdered ? FontWeights.Normal : FontWeights.Bold, FontStretches.Normal);
                marker = CreateFittedMarkerText(
                    info.IsOrdered ? $"{info.OrderedNumber}." : "•",
                    typeface,
                    info.IsOrdered ? _theme.BaseFontSize : _theme.BaseFontSize * BulletFontScale,
                    width - gap,
                    _markerStyle.Dpi);
                if (_markers.Count >= MarkerCacheLimit)
                {
                    _markers.Clear();
                }

                _markers.Add(key, marker);
            }

            double x = Math.Max(left, right - gap - marker.WidthIncludingTrailingWhitespace);
            double baseline = visualLine.GetTextLineVisualYPosition(first, VisualYPosition.Baseline);
            dc.DrawText(marker, new Point(x - textView.ScrollOffset.X,
                baseline - marker.Baseline - textView.ScrollOffset.Y));
        }

        /// <summary>
        /// 生成不超过可用宽度的标记 FormattedText；过宽则等比缩小字号
        /// </summary>
        private FormattedText CreateFittedMarkerText(
            string markerText,
            Typeface typeface,
            double preferredFontSize,
            double maxWidth,
            double pixelsPerDip)
        {
            var marker = CreateMarkerText(markerText, typeface, preferredFontSize, pixelsPerDip);
            if (marker.WidthIncludingTrailingWhitespace <= maxWidth)
            {
                return marker;
            }

            // 按实测宽度一次缩放，避免缩进不同的相同编号反复试排或字号不一致。
            double scale = maxWidth / marker.WidthIncludingTrailingWhitespace;
            return CreateMarkerText(markerText, typeface, preferredFontSize * scale, pixelsPerDip);
        }

        /// <summary>创建标记用 FormattedText</summary>
        private FormattedText CreateMarkerText(
            string markerText,
            Typeface typeface,
            double fontSize,
            double pixelsPerDip)
        {
            return new FormattedText(
                markerText,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                _theme.BulletColor,
                pixelsPerDip);
        }

    }
}

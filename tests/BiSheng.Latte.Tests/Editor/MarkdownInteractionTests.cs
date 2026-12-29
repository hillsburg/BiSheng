using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Rendering;
using BiSheng.Latte.Models;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>检查真实排版元素和点击行为，不启动浏览器，也不覆盖系统剪贴板。</summary>
[Collection("WpfSta")]
public sealed class MarkdownInteractionTests
{
    /// <summary>正文标签与源码使用相同目标，支持成对括号和多个链接。</summary>
    [StaFact]
    public void Link_LabelsUseWebTargetsAndRequireControl()
    {
        const string source = "[首页](https://example.com/a(b)) 和 [文档](http://example.org/doc)";
        var editor = CreateEditor("正文\n" + source);
        editor.SetTextFocus(true);
        foreach (int offset in new[] { 0, editor.Document.TextLength })
        {
            editor.CaretOffset = offset;
            var links = GetLine(editor, 2).Elements.OfType<VisualLineLinkText>()
                .Where(link => link.TextRunProperties.ForegroundBrush != Brushes.Transparent).ToArray();
            Assert.All(links, link => Assert.True(link.RequireControlModifierForClick));
            Assert.Contains(links, link => link.RelativeTextOffset <= 1
                && link.RelativeTextOffset + link.DocumentLength > 1
                && link.NavigateUri.AbsoluteUri == "https://example.com/a(b)");
            Assert.Contains(links, link => link.NavigateUri.AbsoluteUri == "http://example.org/doc");
        }
    }

    /// <summary>禁止把文档提供的本地路径、脚本、用户信息或自定义协议交给系统执行。</summary>
    [StaFact]
    public void Link_InvalidDestinationsRemainText()
    {
        var editor = CreateEditor(string.Empty);
        foreach (var target in new[] { "javascript:alert(1)", "file:///C:/test", "bisheng://img/abc",
            "../relative", "https://name@example.org", "mailto:user@example.com" })
        {
            editor.Text = $"正文\n[查看]({target})";
            Assert.Empty(GetLine(editor, 2).Elements.OfType<VisualLineLinkText>());
        }
    }

    /// <summary>代码里的地址保留普通文字，同行真实链接仍可点击。</summary>
    [StaFact]
    public void Link_CodeExamplesNeverBecomeNavigationTargets()
    {
        var editor = CreateEditor("正文\n[站点](https://example.org) 和 `https://example.com`\n~~~\nhttps://example.com\n~~~");
        var links = GetLine(editor, 2).Elements.OfType<VisualLineLinkText>().ToArray();
        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.Equal("example.org", link.NavigateUri.Host));
        Assert.Empty(GetLine(editor, 4).Elements.OfType<VisualLineLinkText>());
    }

    /// <summary>按钮只在开始围栏出现，点击从当前文档读取原文，保留缩进和换行。</summary>
    [StaFact]
    public void Copy_UsesLiveCodeWithoutFencesAndPreservesSelection()
    {
        var editor = CreateEditor("正文\r\n~~~cs\r\n  int i;\r\n\r\n~~~\r\n尾部");
        var renderer = Assert.Single(editor.TextArea.TextView.ElementGenerators.OfType<SyntaxCollapser>());
        string? copied = null;
        renderer.CopyText = value => copied = value;
        var button = GetCopyButton(editor, 2);
        Assert.DoesNotContain(GetLine(editor, 5).Elements.OfType<InlineObjectElement>(), item => item.Element is CodeBlockHeader);
        editor.Document.Insert(editor.Document.GetLineByNumber(3).Offset + 2, "public ");
        editor.Select(0, 2);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("  public int i;\r\n\r\n", copied);
        Assert.Equal("正文", editor.SelectedText);
        Assert.Equal("已复制", button.Content);

        editor.Text = "正文\n~~~\n没有结束围栏";
        editor.IsReadOnly = true;
        button = GetCopyButton(editor, 2);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("没有结束围栏", copied);
        renderer.CopyText = _ => throw new COMException();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("失败", button.Content.ToString());
    }

    /// <summary>空代码块不能覆盖剪贴板的既有内容。</summary>
    [StaFact]
    public void Copy_EmptyFenceLeavesClipboardAlone()
    {
        var editor = CreateEditor("正文\n~~~\n~~~");
        var renderer = Assert.Single(editor.TextArea.TextView.ElementGenerators.OfType<SyntaxCollapser>());
        renderer.CopyText = _ => Assert.Fail("空代码不应写入剪贴板");
        var button = GetCopyButton(editor, 2);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("暂无代码", button.Content);
    }

    /// <summary>缩放只操作已加载的预览，不请求新图片，不需要显示窗口。</summary>
    [StaFact]
    public void ImageZoom_BoundsScaleAndReusesBitmap()
    {
        var image = BitmapSource.Create(200, 100, 96, 96, PixelFormats.Bgra32, null, new byte[80000], 800);
        image.Freeze();
        var window = new ImageZoomWindow(image);
        try
        {
            window.SetZoom(20);
            Assert.Equal(8, window.Scale);
            Assert.Equal(1600, window.Preview.Width);
            window.SetZoom(0);
            Assert.Equal(0.05, window.Scale);
            Assert.Equal(5, window.Preview.Height);
            window.SetZoom(1);
            Assert.Same(image, window.Preview.Source);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>转义分隔符仍属于单元格。表格布局随对齐语法变化，离开当前行后恢复。</summary>
    [StaFact]
    public void Table_RendersCellsAndReactsToSeparatorChanges()
    {
        const string source = "正文\n| 名称 | 值 |\n| :---: | ---: |\n| **甲** | 左\\|右 |\n结束";
        var editor = CreateEditor(source);
        var view = editor.TextArea.TextView;
        var size = new Size(560, 360);
        view.Measure(size);
        view.Arrange(new Rect(size));
        // WPF 在首次 Arrange 后发布 ActualWidth，等待宽度绑定完成再检查行布局。
        view.UpdateLayout();
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Equal(size.Width, view.ActualWidth);
        var header = GetCells(editor, 2);
        var headerGrid = Assert.IsType<TableRowGrid>(Assert.IsType<Border>(header[0].Parent).Parent);
        Assert.Equal(size.Width, Assert.IsType<Border>(headerGrid.Parent).Width);
        Assert.Equal(new[] { "名称", "值" }, header.Select(item => item.Text).ToArray());
        Assert.Equal(FontWeights.SemiBold, header[0].FontWeight);
        Assert.Equal(TextAlignment.Center, header[0].TextAlignment);
        var data = GetCells(editor, 4);
        var dataGrid = Assert.IsType<TableRowGrid>(Assert.IsType<Border>(data[0].Parent).Parent);
        Assert.Equal(headerGrid.ActualWidth, dataGrid.ActualWidth);
        Assert.Equal("甲", ReadCell(data[0]));
        Assert.IsType<Bold>(data[0].Inlines.FirstInline);
        Assert.Equal("左|右", ReadCell(data[1]));
        Assert.Equal(TextAlignment.Right, data[1].TextAlignment);

        var narrower = new Size(380, 360);
        view.Measure(narrower);
        view.Arrange(new Rect(narrower));
        view.UpdateLayout();
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        data = GetCells(editor, 4);
        var resized = Assert.IsType<TableRowGrid>(Assert.IsType<Border>(data[0].Parent).Parent);
        Assert.Equal(narrower.Width, Assert.IsType<Border>(resized.Parent).Width);

        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        };
        Assert.IsType<Border>(data[1].Parent).RaiseEvent(click);
        Assert.True(click.Handled);
        Assert.Equal(source.IndexOf("左", StringComparison.Ordinal), editor.CaretOffset);
        // 离屏的表格点击无法实际激活窗口，补发正文收到的焦点事件。
        editor.SetTextFocus(true);
        Assert.Empty(GetLine(editor, 4).Elements.OfType<TableRowElement>());
        editor.CaretOffset = 0;
        Assert.Equal(2, GetCells(editor, 4).Length);
        Assert.Equal(source, editor.Text);

        var separator = editor.Document.GetLineByNumber(3);
        editor.Document.Replace(separator.Offset, separator.Length, "失效的分隔行");
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Empty(GetLine(editor, 2).Elements.OfType<TableRowElement>());
        Assert.Empty(GetLine(editor, 4).Elements.OfType<TableRowElement>());
        editor.Undo();
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Equal(2, GetCells(editor, 4).Length);
    }

    /// <summary>使用实际字形的左半边模拟点击，覆盖重复文字、内嵌控件、实体、转义符以及折行后的源码位置。</summary>
    [StaFact]
    public void Table_HitTestUsesRenderedCharacterAndMarkdownSource()
    {
        const string raw = "| **甲乙** [甲乙](https://example.org) `代码` 左\\|右 &amp; 后 | 右对齐 |";
        var editor = CreateEditor("正文\n| 名称 | 状态 |\n| --- | ---: |\n" + raw);
        ArrangeTable(editor, 270, 360);
        var model = new BiSheng.Editor.Model.MarkdownDocumentModel(editor.Document);
        var row = model.Tables.GetRow(3)!.Cells!;
        var cells = GetCells(editor, 4);
        var inlines = cells[0].Inlines;
        var bold = Assert.Single(inlines.OfType<Bold>());
        Check(0, Assert.IsType<Run>(bold.Inlines.FirstInline), 1, raw.IndexOf('乙'));
        var link = Assert.Single(inlines.OfType<Span>(), span => span is not Bold);
        Check(0, Assert.IsType<Run>(link.Inlines.FirstInline), 1, raw.LastIndexOf('乙'));
        var chip = Assert.IsType<Border>(Assert.Single(inlines.OfType<InlineUIContainer>()).Child);
        var code = Assert.IsType<TextBlock>(chip.Child);
        Check(0, Assert.IsType<Run>(code.Inlines.FirstInline), 1, raw.IndexOf('码'), code);
        var escaped = Assert.Single(inlines.OfType<Run>(), run => run.Text.Contains('右'));
        Check(0, escaped, escaped.Text.IndexOf('右'), raw.IndexOf('右'));
        var last = Assert.IsType<Run>(inlines.LastInline);
        Check(0, last, last.Text.IndexOf('后'), raw.IndexOf('后'));
        Check(1, Assert.IsType<Run>(cells[1].Inlines.FirstInline), 1, raw.IndexOf('对'));

        void Check(int column, Run run, int index, int expected, TextBlock? inner = null)
        {
            var pointer = run.ContentStart.GetPositionAtOffset(index, LogicalDirection.Forward);
            var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
            var point = new Point(rect.Left + 1, rect.Top + rect.Height / 2);
            if (inner != null)
            {
                point = inner.TranslatePoint(point, cells[column]);
            }

            Assert.Equal(expected, MarkdownTableRenderer.GetSourceColumn(cells[column], point,
                (Markdig.Extensions.Tables.TableCell)row[column], raw, -1));
        }
    }

    /// <summary>多倍行距下表格仍连续，长说明优先获得空间，缩窄窗口时各行同步换行对齐。</summary>
    [StaFact]
    public void Table_SharesColumnWidthsAndJoinsRowsAcrossThemes()
    {
        var control = new MarkdownEditorControl
        {
            Text = "名称 | 说明 | 数量\n--- | --- | ---:\n甲 | *备注* 与 `code` | 3\n乙 | 这是一段相对较长的说明文字 | 28"
        };
        var editor = control.TextEditor;
        editor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var view = editor.TextArea.TextView;
        control.LineSpacing = 1.6;
        foreach (var (theme, width) in new[] { (MarkdownTheme.Latte, 580), (MarkdownTheme.Dark, 260) })
        {
            control.Theme = theme;
            var size = new Size(width, 400);
            view.Measure(size);
            view.Arrange(new Rect(size));
            // 首轮布局发布视口宽度后再测量内嵌网格，避免读取宽度仍为零的占位行。
            view.UpdateLayout();
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            view.Measure(size);
            view.Arrange(new Rect(size));

            var header = GetCells(editor, 1);
            var data = GetCells(editor, 3);
            var last = GetCells(editor, 4);
            Assert.True(header[1].ActualWidth > header[0].ActualWidth);
            Assert.Equal(header[1].ActualWidth, last[1].ActualWidth, 2);
            Assert.StartsWith("备注 与 ", ReadCell(data[1]));
            Assert.IsType<Italic>(data[1].Inlines.FirstInline);
            var container = Assert.Single(data[1].Inlines.OfType<InlineUIContainer>());
            var label = Assert.IsType<Border>(container.Child);
            var code = Assert.IsType<TextBlock>(label.Child);
            Assert.Equal("code", code.Text);
            Assert.Same(theme.InlineCodeBackground, label.Background);
            Assert.Same(theme.CodeFontFamily, code.FontFamily);
            Assert.Equal(1, GetLine(editor, 2).Height);
            for (int line = 1; line <= 3; line++)
            {
                var current = GetLine(editor, line);
                Assert.Equal(current.VisualTop + current.TextLines[0].Height, GetLine(editor, line + 1).VisualTop, 2);
            }
        }
    }

    /// <summary>编辑表格正文时复用表头排版，离开编辑行应能看到最新的单元格内容。</summary>
    [StaFact]
    public void Table_TypingDoesNotRebuildHeader()
    {
        var editor = CreateEditor("正文\n| 名称 | 值 |\n| --- | --- |\n| 甲 | 123 |");
        editor.SetTextFocus(true);
        var header = GetLine(editor, 2);
        editor.CaretOffset = editor.Document.GetLineByNumber(4).Offset + 3;
        foreach (string value in new[] { "乙", "丙" })
        {
            editor.Document.Insert(editor.CaretOffset, value);
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.Same(header, GetLine(editor, 2));
        }

        editor.CaretOffset = 0;
        Assert.Equal("甲乙丙", GetCells(editor, 4)[0].Text);

        // 继续键入使第一列超过最小宽度。退出编辑后，已缓存的表头也必须采用新的列宽。
        editor.CaretOffset = editor.Document.GetLineByNumber(4).Offset + 5;
        editor.Document.Insert(editor.CaretOffset, "丁");
        editor.CaretOffset = 0;
        var data = GetCells(editor, 4);
        Assert.Equal("甲乙丙丁", data[0].Text);
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        ArrangeTable(editor, 500, 320);
        var headerGrid = GetGrid(editor, 2);
        Assert.True(headerGrid.Layout.Widths[0] > headerGrid.Layout.Widths[1]);
    }

    /// <summary>普通字符和标点复用未编辑的预览。删除最宽值后从同列缓存恢复次宽值，撤销时再次扩展。</summary>
    [StaFact]
    public void Table_IncrementalWidthsGrowShrinkAndUndo()
    {
        const string widest = "用于验证列宽收缩的最长说明";
        var editor = CreateEditor($"正文\n名称 | 值\n--- | ---\n短 | 1\n{widest} | 2\n次长的说明文字 | 3");
        ArrangeTable(editor, 620, 360);
        var header = GetGrid(editor, 2);
        var layout = header.Layout;
        var widths = layout.Widths;
        double initial = widths[0];
        var other = GetGrid(editor, 6);
        editor.Document.Insert(editor.Document.GetLineByNumber(4).Offset + 1, "，");
        ArrangeTable(editor, 620, 360);
        Assert.Same(header, GetGrid(editor, 2));
        Assert.Same(other, GetGrid(editor, 6));
        Assert.Equal("短，", ReadCell(GetCells(editor, 4)[0]));
        Assert.Equal(initial, widths[0]);

        editor.Document.Replace(editor.Document.GetLineByNumber(5).Offset, widest.Length, "小");
        ArrangeTable(editor, 620, 360);
        Assert.Same(widths, GetGrid(editor, 2).Layout.Widths);
        Assert.True(widths[0] < initial);
        Assert.True(widths[0] > widths[1]);
        Assert.Equal(widths[0], GetGrid(editor, 6).Children[0].RenderSize.Width, 2);
        editor.Undo();
        ArrangeTable(editor, 620, 360);
        Assert.Equal(initial, GetGrid(editor, 2).Layout.Widths[0], 2);
        Assert.Equal(widest, ReadCell(GetCells(editor, 5)[0]));
    }

    /// <summary>窄窗口优先保留完整数据，拖动只影响当前表；窗口变宽后恢复原点。</summary>
    [StaFact]
    public void Table_NumericCellsScrollTogetherAndResetWhenWidened()
    {
        const string table = "日期 | 金额 | 进度 | 工时\n--- | ---: | ---: | ---:\n2026-12-28 | ¥12,800.00 | 75.98% | 18:32";
        var editor = CreateEditor(table + "\n\n" + table);
        ArrangeTable(editor, 180, 480);
        var header = GetGrid(editor, 1);
        var data = GetGrid(editor, 3);
        var other = GetGrid(editor, 7);
        var scroll = Assert.Single(data.Children.OfType<ScrollBar>());
        Assert.True(scroll.Maximum > 0);
        Assert.Same(header.Layout, data.Layout);
        Assert.NotSame(data.Layout, other.Layout);
        foreach (var cell in GetCells(editor, 3))
        {
            Assert.Null(cell.ContentStart.GetLineStartPosition(1));
        }

        scroll.SetCurrentValue(RangeBase.ValueProperty, scroll.Maximum);
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Equal(-scroll.Maximum, ((TranslateTransform)header.Children[0].RenderTransform).X);
        Assert.Equal(scroll.Maximum, data.Layout.Offset);
        Assert.Equal(0, other.Layout.Offset);
        editor.Text = table.Replace("金额", "预算");
        ArrangeTable(editor, 180, 480);
        var replacement = GetGrid(editor, 3);
        Assert.Equal(0, replacement.Layout.Offset);
        replacement.Layout.Offset = replacement.Layout.Overflow;
        ArrangeTable(editor, 720, 480);
        var expanded = GetGrid(editor, 3);
        Assert.Equal(0, expanded.Layout.Offset);
        Assert.Equal(Visibility.Collapsed, Assert.Single(expanded.Children.OfType<ScrollBar>()).Visibility);
        Assert.Equal(table.Replace("金额", "预算"), editor.Text);
    }

    /// <summary>滚动到长表中间只保留一个表头，与正文共用水平偏移，离开该表时隐藏。</summary>
    [StaFact]
    public void Table_PinsHeaderOnlyInsideScrolledTable()
    {
        var editor = CreateEditor("日期 | [备注](https://example.org)\n--- | ---\n"
            + string.Concat(Enumerable.Repeat("2026-12-28 | 事项\n", 24))
            + "\n" + string.Concat(Enumerable.Repeat("正文\n", 20)));
        var view = editor.TextArea.TextView;
        var scroll = (IScrollInfo)view;
        scroll.CanVerticallyScroll = true;
        ArrangeTable(editor, 360, 200);
        var layout = GetGrid(editor, 1).Layout;
        var regularLink = Assert.IsType<Span>(GetCells(editor, 1)[1].Inlines.FirstInline);
        scroll.SetVerticalOffset(190);
        ArrangeTable(editor, 360, 200);
        var pinned = Assert.Single(view.Layers.OfType<Border>(), border => border.Child is TableRowGrid);
        Assert.Equal(Visibility.Visible, pinned.Visibility);
        var pinnedGrid = Assert.IsType<TableRowGrid>(pinned.Child);
        Assert.Same(layout, pinnedGrid.Layout);
        var pinnedCell = Assert.IsType<TextBlock>(Assert.IsType<Border>(pinnedGrid.Children[1]).Child);
        var pinnedLink = Assert.IsType<Span>(pinnedCell.Inlines.FirstInline);
        Assert.Same(regularLink.Foreground, pinnedLink.Foreground);
        scroll.SetVerticalOffset(scroll.ExtentHeight);
        ArrangeTable(editor, 360, 200);
        Assert.NotEqual(Visibility.Visible, pinned.Visibility);
    }

    /// <summary>四套内置主题在同一个编辑器内切换后，链接、滚动条滑块和悬停反馈都采用当前主题。</summary>
    [StaFact]
    public void Table_InteractionColorsFollowThemeWithReadableContrast()
    {
        var control = new MarkdownEditorControl
        {
            Text = "[日期](https://example.org) | 金额 | 进度 | 工时\n--- | ---: | ---: | ---:\n"
                + "[明细](https://example.org) | ¥12,800.00 | 75.98% | 18:32"
        };
        var editor = control.TextEditor;
        editor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var themes = new[] { ThemeDefinition.LightPreset(), ThemeDefinition.DarkPreset(),
            ThemeDefinition.LattePreset(), ThemeDefinition.HanmoShuxiangPreset() };
        var previous = new HashSet<(Color HeaderLink, Color BodyLink, Color Thumb, Color Hover)>();

        foreach (var preset in themes)
        {
            var theme = preset.ToMarkdownTheme();
            control.Theme = theme;
            ArrangeTable(editor, 165, 400);
            var header = Assert.IsType<Border>(GetGrid(editor, 1).Parent);
            var data = GetGrid(editor, 3);
            var frame = Assert.IsType<Border>(data.Parent);
            var scroll = Assert.Single(data.Children.OfType<ScrollBar>());
            var headerLink = Assert.IsType<Span>(GetCells(editor, 1)[0].Inlines.FirstInline);
            var bodyLink = Assert.IsType<Span>(GetCells(editor, 3)[0].Inlines.FirstInline);

            Assert.Same(theme.InlineCodeBackground, header.Background);
            Assert.Same(theme.InlineCodeBackground, scroll.Background);
            Assert.Same(theme.LinkColor, editor.TextArea.TextView.LinkTextForegroundBrush);
            Assert.Equal(Visibility.Visible, scroll.Visibility);
            AssertReadable(headerLink.Foreground, header.Background, 4.5);
            AssertReadable(bodyLink.Foreground, theme.BackgroundColor, 4.5);
            AssertReadable(scroll.Foreground, scroll.Background, 3);

            frame.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            var hover = frame.Background;
            AssertReadable(hover, theme.BackgroundColor, 1.08);
            AssertReadable(bodyLink.Foreground, hover, 4.5);
            frame.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            Assert.Same(Brushes.Transparent, frame.Background);

            Assert.True(previous.Add((GetColor(headerLink.Foreground), GetColor(bodyLink.Foreground),
                GetColor(scroll.Foreground), GetColor(hover))), preset.Name);
        }

        // 直接测量控件最终使用的画刷，避免仅检查派生颜色而遗漏渲染绑定。
        static void AssertReadable(Brush foreground, Brush background, double threshold)
        {
            double fg = GetLuminance(GetColor(foreground));
            double bg = GetLuminance(GetColor(background));
            double actual = (Math.Max(fg, bg) + 0.05) / (Math.Min(fg, bg) + 0.05);
            Assert.True(actual >= threshold, $"{GetColor(foreground)} 与 {GetColor(background)} 的对比度为 {actual:F2}，目标为 {threshold:F2}");
        }

        static Color GetColor(Brush brush) => Assert.IsType<SolidColorBrush>(brush).Color;

        static double GetLuminance(Color color) => 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;
    }

    /// <summary>仅有效网页地址带导航样式，长说明换行时其他单元格贴齐首行。</summary>
    [StaFact]
    public void Table_StylesWebLinksAndWrapsLongCells()
    {
        var editor = CreateEditor("入口 | 说明\n--- | ---\n[文档](https://example.org) | " + new string('字', 40)
            + "\n[本地](file:///tmp/notes) | `" + new string('x', 100) + "`");
        ArrangeTable(editor, 280, 650);
        var first = GetCells(editor, 3);
        var link = Assert.IsType<Span>(first[0].Inlines.FirstInline);
        Assert.Contains("https://example.org", link.ToolTip.ToString());
        Assert.Equal(VerticalAlignment.Top, first[0].VerticalAlignment);
        Assert.True(first[1].ActualHeight > first[0].ActualHeight);
        var second = GetCells(editor, 4);
        Assert.Empty(second[0].Inlines.OfType<Span>());
        Assert.Equal("本地", ReadCell(second[0]));
        var code = Assert.IsType<Border>(Assert.Single(second[1].Inlines.OfType<InlineUIContainer>()).Child);
        Assert.True(code.ActualWidth <= second[1].ActualWidth + 1);
    }

    /// <summary>没有首尾竖线的表格仍保留空单元格和超出表头的正文，不截断内容。</summary>
    [StaFact]
    public void Table_WithoutOuterPipesKeepsCellText()
    {
        var editor = CreateEditor("正文\na | b\n--- | ---\n甲 | | 丙");
        var cells = GetCells(editor, 4);
        Assert.Equal(new[] { "甲", "", "丙" }, cells.Select(cell => cell.Text).ToArray());
        Assert.Equal(cells.Length, GetCells(editor, 2).Length);
    }

    /// <summary>代码示例和只有管道符的段落不应变成表格。</summary>
    [StaFact]
    public void Table_RequiresHeaderAndExcludesFencedCode()
    {
        var editor = CreateEditor("正文\na | b\nc | d\n~~~\na | b\n--- | ---\n1 | 2\n~~~");
        foreach (int line in new[] { 2, 3, 5, 6, 7 })
        {
            Assert.Empty(GetLine(editor, line).Elements.OfType<TableRowElement>());
        }
    }

    /// <summary>接入生产使用的控件模板和事件绑定。</summary>
    private static TextEditor CreateEditor(string text)
    {
        var control = new MarkdownEditorControl { Text = text };
        control.TextEditor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return control.TextEditor;
    }

    private static VisualLine GetLine(TextEditor editor, int number)
        => editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(number));

    private static Button GetCopyButton(TextEditor editor, int number)
        => Assert.IsType<CodeBlockHeader>(Assert.Single(GetLine(editor, number).Elements.OfType<InlineObjectElement>()).Element).CopyButton;

    /// <summary>含强调和代码的单元格需读取完整的行内元素树。</summary>
    private static string ReadCell(TextBlock cell) => new TextRange(cell.ContentStart, cell.ContentEnd).Text;

    /// <summary>先发布视口宽度，再按宽度绑定重新测量可见行。</summary>
    private static void ArrangeTable(TextEditor editor, double width, double height)
    {
        var view = editor.TextArea.TextView;
        var size = new Size(width, height);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        view.Measure(size);
        view.Arrange(new Rect(size));
    }

    private static TableRowGrid GetGrid(TextEditor editor, int number)
    {
        var element = Assert.Single(GetLine(editor, number).Elements.OfType<TableRowElement>());
        return Assert.IsType<TableRowGrid>(Assert.IsType<Border>(element.Element).Child);
    }

    /// <summary>从实际表格行中获取排版后的单元格文字。</summary>
    private static TextBlock[] GetCells(TextEditor editor, int number)
    {
        var grid = GetGrid(editor, number);
        return grid.Children.OfType<Border>().Select(cell => Assert.IsType<TextBlock>(cell.Child)).ToArray();
    }
}

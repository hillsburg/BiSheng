using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using BiSheng.Latte.ViewModels;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Xunit.Abstractions;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>在同一 STA 线程重放长笔记操作，只断言功能正确性，避免把机器相关的耗时作为测试门槛。</summary>
[Collection("WpfSta")]
public sealed class MarkdownPerformanceTests(ITestOutputHelper output)
{
    /// <summary>即使尾行比表头多一列，普通行的文字编辑也必须复用整表和未编辑行。</summary>
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Table_LargeDocumentReusesUneditedRows(bool widerTail)
    {
        const int count = 3000;
        string source = CreateLargeTable(count, widerTail);
        var document = new TextDocument(source);
        var tables = new MarkdownDocumentModel(document).Tables;
        Measure("tableParse3000", () => Assert.NotNull(tables.GetRow(count + 1)));
        var table = tables.GetRow(0)!.Table;
        Assert.Equal(count + 1, table.Count);
        int columns = widerTail ? 6 : 5;
        Assert.Equal(TableColumnAlign.Right, table.ColumnDefinitions[2].Alignment);
        foreach (int number in new[] { 1, 128, 129, 256, 257, count })
        {
            var cells = tables.GetRow(number + 1)!.Cells!;
            Assert.Same(table[number], cells);
            Assert.Equal(columns, cells.Count);
            Assert.Equal($"项目 {number}", string.Concat(cells[0].Descendants<LeafInline>().Select(MarkdownTables.GetLeafText)));
        }

        var tail = table[count];
        int changes = 0;
        tables.RowsChanged += (_, _) => Assert.Fail("单元格内编辑不应使整表失效");
        tables.DataRowChanged += (_, row, column) =>
        {
            Assert.Equal(129, row);
            Assert.Equal(0, column);
            changes++;
        };
        int start = document.GetLineByNumber(131).Offset + 2;
        Measure("tableEdit100", () =>
        {
            for (int i = 0; i < 50; i++)
            {
                document.Insert(start, "甲，乙");
                document.Remove(start, 3);
            }
        });
        Assert.Equal(100, changes);
        Assert.Same(table, tables.GetRow(130)!.Table);
        Assert.Same(tail, tables.GetRow(count + 1)!.Cells);
        Assert.Equal(columns, tables.GetRow(130)!.Cells!.Count);
        Assert.Equal(source, document.Text);
    }

    /// <summary>通过真实 WPF 控件测量表格首屏，验证表格进入视口时仍只生成可见行。</summary>
    [StaFact]
    public void Table_LargeDocumentFirstViewport()
    {
        const int count = 3000;
        string source = CreateLargeTable(count, widerTail: true);
        var control = new MarkdownEditorControl();
        var editor = control.TextEditor;
        editor.ApplyTemplate();
        var view = editor.TextArea.TextView;
        ((IScrollInfo)view).CanVerticallyScroll = true;
        var size = new Size(900, 640);

        Measure("tableFirstViewport3000", () =>
        {
            control.Text = source;
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
        });

        Assert.Contains(view.VisualLines, line => line.Elements.OfType<TableRowElement>().Any());
        Assert.True(view.VisualLines.Count < count);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }

    /// <summary>宽表即使单批超过解析深度也应自动缩小批次，且重试不重复或遗漏数据。</summary>
    [Fact]
    public void Table_WideBatchesPreserveAllColumns()
    {
        string labels = string.Join('|', Enumerable.Repeat("名称", 100));
        string separator = string.Join('|', Enumerable.Repeat("---", 100));
        string cells = string.Concat(Enumerable.Repeat("甲|", 99));
        string source = $"{labels}\n{separator}\n" + string.Join('\n', Enumerable.Range(1, 130).Select(i => cells + i));
        var tables = new MarkdownDocumentModel(new TextDocument(source)).Tables;
        var table = tables.GetRow(0)!.Table;
        Assert.Equal(131, table.Count);
        for (int index = 1; index <= 130; index++)
        {
            var row = Assert.IsType<TableRow>(table[index]);
            Assert.Equal(100, row.Count);
            Assert.Equal(index.ToString(), string.Concat(row[99].Descendants<LeafInline>().Select(MarkdownTables.GetLeafText)));
        }
    }

    /// <summary>后一批超出表头的列应补齐到首批；转义竖线、行内代码和撤销仍沿用完整表格语义。</summary>
    [Fact]
    public void Table_ExtraColumnsAcrossBatchesStayAligned()
    {
        const string tail = "甲\\|乙 | `x` | 丙";
        string source = "名称 | 值\n--- | ---\n" + string.Concat(Enumerable.Repeat("左 | 右\n", 128)) + tail;
        var document = new TextDocument(source);
        var tables = new MarkdownDocumentModel(document).Tables;
        var header = tables.GetRow(0)!;
        var last = tables.GetRow(130)!;
        Assert.Equal(3, header.Cells!.Count);
        Assert.Equal(3, tables.GetRow(129)!.Cells!.Count);
        Assert.Same(header.Table, last.Table);
        int lastOffset = document.GetLineByNumber(131).Offset;
        document.Insert(lastOffset, "新，");
        Assert.Same(header, tables.GetRow(0));
        Assert.Equal("新，甲|乙", ReadColumn(0));
        Assert.Equal("x", ReadColumn(1));
        Assert.Equal("丙", ReadColumn(2));
        // 清空末列内容即可让尾部竖线变成外边界，即使没有删除竖线也必须收缩列数。
        document.Remove(document.TextLength - 1, 1);
        Assert.Equal(2, tables.GetRow(0)!.Cells!.Count);
        document.UndoStack.Undo();
        Assert.Equal("丙", ReadColumn(2));

        string ReadColumn(int column)
        {
            var cell = tables.GetRow(130)!.Cells![column];
            return string.Concat(cell.Descendants<LeafInline>().Select(MarkdownTables.GetLeafText));
        }
    }

    /// <summary>正文不会使邻近表格失效，一张表的单行结构变化也不会让另一张表重新解析。</summary>
    [Fact]
    public void Table_SingleLineChangesKeepUnrelatedRowsCached()
    {
        var document = new TextDocument("甲 | 乙\n--- | ---\n1 | 2\n正文\n\n丙 | 丁\n--- | ---\n3 | 4");
        var model = new MarkdownDocumentModel(document);
        var tables = model.Tables;
        var first = Assert.IsType<MarkdownTables.Row>(tables.GetRow(0));
        var second = Assert.IsType<MarkdownTables.Row>(tables.GetRow(5));
        var ranges = new List<(int First, int Last)>();
        tables.RowsChanged += (start, end) => ranges.Add((start, end));

        var paragraph = document.GetLineByNumber(4);
        document.Insert(paragraph.EndOffset, "\\");
        Assert.Same(first, tables.GetRow(0));
        Assert.Same(second, tables.GetRow(5));
        Assert.Empty(ranges);

        var separator = document.GetLineByNumber(2);
        document.Replace(separator.Offset, separator.Length, "表格已断开");
        Assert.Null(tables.GetRow(0));
        Assert.Same(second, tables.GetRow(5));
        Assert.Equal((0, 2), Assert.Single(ranges));
        document.UndoStack.Undo();
        Assert.NotNull(tables.GetRow(0));
        Assert.Same(second, tables.GetRow(5));

        // 围栏会改变后续行类型，仍需让围栏另一侧的表格重新检查。
        document.Replace(paragraph.Offset, paragraph.Length, "~~~");
        Assert.Null(tables.GetRow(5));
        document.UndoStack.Undo();
        Assert.NotNull(tables.GetRow(5));
    }

    /// <summary>为解析和首屏测量生成相同的宽度与数据量。</summary>
    private static string CreateLargeTable(int count, bool widerTail)
    {
        string source = "| 项目 | 日期 | 数量 | 说明 | 进度 |\r\n| --- | --- | ---: | --- | ---: |\r\n"
            + string.Join("\r\n", Enumerable.Range(1, count)
                .Select(i => $"| 项目 {i} | 2026-12-28 | {i} | 今天的工作记录 {i} | 90% |"));
        return widerTail ? source + " 附注 |" : source;
    }

    /// <summary>设置 BISHENG_PROFILE=1 时预热并重复五轮，用详细测试日志对比 Release 版本。</summary>
    [StaFact]
    public void LongNote_LoadEditAndScroll()
    {
        bool profile = Environment.GetEnvironmentVariable("BISHENG_PROFILE") == "1";
        string[] lines =
        [
            "## 工作记录", "项目进展与下一步安排", "- 同步测试结果", "- 更新说明文档", "1. 审阅本次变更",
            "包含 **加粗**、*斜体* 与 `inline`", "[相关链接](https://example.org/notes)", "> 引用段落",
            "普通段落中的中文内容与 English words 123", "", "~~~cs", "int count = 42;", "~~~",
            "### 详细记录", "第一段内容", "第二段包含 **标记**", "这里是比较长的记录，包含标点、空格和数字 2026。",
            "- 下午继续跟进", "未完成的事项将在明天继续处理。", ""
        ];
        int groups = profile ? 500 : 50;
        string source = string.Join("\n", Enumerable.Repeat(string.Join("\n", lines), groups));
        var size = new Size(900, 640);
        int iterations = profile ? 6 : 1;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var control = new MarkdownEditorControl
            {
                EnableHeadingFolding = true
            };
            var editor = control.TextEditor;
            var view = editor.TextArea.TextView;
            var document = editor.Document;
            Measure("load", () =>
            {
                control.Text = source;
                control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                // 离屏控件没有宿主 ScrollViewer，显式启用纵向滚动才能实际切换可见行。
                ((IScrollInfo)view).CanVerticallyScroll = true;
                view.Measure(size);
                view.Arrange(new Rect(size));
            });
            Assert.Equal(groups * 20, document.LineCount);
            Assert.Equal(groups * 2, control.Headings.Count());

            Measure("scroll", () =>
            {
                var background = Assert.Single(view.BackgroundRenderers.OfType<LineBackgroundRenderer>());
                var scroll = (IScrollInfo)view;
                for (int step = 1; step <= 40; step++)
                {
                    scroll.SetVerticalOffset(step * 80);
                    view.Measure(size);
                    view.Arrange(new Rect(size));
                    using var context = new DrawingGroup().Open();
                    background.Draw(view, context);
                }
            });
            Assert.True(view.VisualLines[0].FirstDocumentLine.LineNumber > 1);

            int offset = document.GetLineByNumber(document.LineCount / 2 + 2).EndOffset;
            Measure("typing", () => InsertText("字", 100));
            Measure("newline", () => InsertText("\n", 20));
            control.FindBar.Open(false);
            control.FindBar.Query.Text = "记录";
            Measure("findTyping", () => InsertText("字", 50));
            Assert.Equal(groups * 20 + 20, document.LineCount);
            Assert.Equal(groups * 2, control.Headings.Count());
            // 同级章节反复出现时，父子章节都应止于下一组的标题之前。
            var manager = Assert.IsAssignableFrom<FoldingManager>(view.Services.GetService(typeof(FoldingManager)));
            var sections = manager.AllFoldings.ToArray();
            Assert.Equal(groups * 2, sections.Length);
            Assert.Equal(document.GetLineByNumber(20).EndOffset, sections[0].EndOffset);
            Assert.Equal(sections[0].EndOffset, sections[1].EndOffset);
            Assert.Equal(document.TextLength, sections[^1].EndOffset);
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

            // 每个字符单独提交，模拟连续输入时逐次触发的文档更新。
            void InsertText(string text, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    document.Insert(offset, text);
                    offset += text.Length;
                }
            }
        }
    }

    /// <summary>模拟切换长笔记、标题改名及反复查看代码尾部，独立统计大纲同步和语法着色。</summary>
    [StaFact]
    public void LongNote_SwitchOutlineAndCodeRevisit()
    {
        bool profile = Environment.GetEnvironmentVariable("BISHENG_PROFILE") == "1";
        int groups = profile ? 500 : 50;
        string note = string.Concat(Enumerable.Repeat("# 第一章\n内容\n## 第二节\n" + new string('\n', 17), groups));
        string code = "~~~cs\n" + string.Concat(Enumerable.Repeat("var sum = count + 42; // 合计\n", groups * 20)) + "~~~";
        var control = new MarkdownEditorControl { Text = code };
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var document = control.TextEditor.Document;
        var outline = new OutlineViewModel();
        var codeDocument = new TextDocument(code);
        var model = new MarkdownDocumentModel(codeDocument);
        // 切换整篇笔记会触发较多分配，预热五轮后再测二十五轮，降低单次回收对中位数的影响。
        int iterations = profile ? 30 : 1;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            Measure("switchNote", () => control.Text = note);
            outline.ApplyHeadings(document, control.Headings);
            document.Insert(3, "新");
            Measure("outline", () => outline.ApplyHeadings(document, control.Headings));
            Assert.Equal(groups, outline.Items.Count);
            Assert.Equal("第新一章", outline.Items[0].Title);
            outline.Reset();

            control.Text = code;
            var highlighter = new FencedCodeHighlighter(model);
            int first = codeDocument.LineCount - 60;
            int expected = HighlightPage();
            Assert.True(expected > 0);
            Measure("codeRevisit", () =>
            {
                for (int pass = 0; pass < 10; pass++)
                {
                    Assert.Equal(expected, HighlightPage());
                }
            });

            // 首次定位建立跨行词法状态，复测只计入同一批可见行的语法高亮。
            int HighlightPage()
            {
                int count = 0;
                for (int number = first; number < codeDocument.LineCount; number++)
                {
                    var line = codeDocument.GetLineByNumber(number);
                    var result = highlighter.Highlight(codeDocument, line, model.GetLineState(number - 1));
                    count += result!.Sections.Count;
                }

                return count;
            }
        }

        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }

    /// <summary>仅统计当前线程的托管分配量，不包含原生图形资源或进程总内存。</summary>
    private void Measure(string name, Action action)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        action();
        var elapsed = Stopwatch.GetElapsedTime(start);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        output.WriteLine($"PERF {name} {elapsed.TotalMilliseconds:F2} {allocated}");
    }
}

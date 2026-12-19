using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit.Folding;
using Xunit.Abstractions;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>在同一 STA 线程重放长笔记操作，只断言功能正确性，避免把机器相关的耗时作为测试门槛。</summary>
[Collection("WpfSta")]
public sealed class MarkdownPerformanceTests(ITestOutputHelper output)
{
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
            var control = new MarkdownEditorControl();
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

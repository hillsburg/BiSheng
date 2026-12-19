using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>验证预览的像素预算、可见行失效及异步结果的生命周期。</summary>
[Collection("WpfSta")]
public sealed class ImagePreviewTests
{
    /// <summary>像素预算先淘汰最久未访问的图片，小图仍受数量上限约束。</summary>
    [StaFact]
    public void Cache_EvictsByBytesAndCountAndHonorsRequestedWidth()
    {
        var cache = new ImagePreviewCache(byteLimit: 32, countLimit: 2);
        var bitmap = CreateBitmap(2, 2);
        cache.Put("A", 512, bitmap);
        cache.Put("B", 512, bitmap);
        Assert.Same(bitmap, cache.Get("A", 256));
        Assert.Null(cache.Get("A", 1024));
        cache.Put("C", 512, bitmap);
        Assert.Null(cache.Get("B", 512));
        Assert.Same(bitmap, cache.Get("A", 512));

        var large = CreateBitmap(4, 2);
        cache.Put("D", 512, large);
        Assert.Null(cache.Get("A", 256));
        Assert.Null(cache.Get("C", 256));
        Assert.Same(large, cache.Get("D", 512));

        var small = CreateBitmap(1, 1);
        cache.Put("1", 512, small);
        cache.Put("2", 512, small);
        cache.Put("3", 512, small);
        Assert.Null(cache.Get("1", 512));
        Assert.Same(small, cache.Get("2", 512));
    }

    /// <summary>预览按比例缩小、不会放大小图，冻结后即使原始输入流已关闭仍可显示。</summary>
    [StaFact]
    public void Decode_UsesPixelBudgetAndKeepsSmallImages()
    {
        using var stream = new MemoryStream();
        WritePng(stream);
        stream.Position = 0;
        var preview = ImagePreviewLoader.Decode(stream, 128);
        Assert.True(preview.IsFrozen);
        Assert.Equal(128, preview.PixelWidth);
        Assert.Equal(64, preview.PixelHeight);

        stream.Position = 0;
        var original = ImagePreviewLoader.Decode(stream, 1024);
        Assert.Equal(512, original.PixelWidth);
        Assert.Equal(256, original.PixelHeight);
    }

    /// <summary>同一图片引用两次时两个占位行都应刷新，其他行不重排，切换主题仍使用原位图。</summary>
    [StaFact]
    public void Preview_RefreshesOnlyWaitingLinesAndSurvivesThemeChanges()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.png");
        try
        {
            using (var stream = File.Create(path))
            {
                WritePng(stream);
            }

            var control = new MarkdownEditorControl { Text = $"正文\n![一]({path})\n![二]({path})" };
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var editor = control.TextEditor;
            var view = editor.TextArea.TextView;
            var renderer = Assert.Single(view.ElementGenerators.OfType<ImageRenderer>());
            var first = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1));
            var second = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
            var third = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(3));
            WaitFor(() => second.IsDisposed && third.IsDisposed);
            Assert.False(first.IsDisposed);

            ImageSource GetPreview(int number)
            {
                var line = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(number));
                var element = Assert.Single(line.Elements.OfType<InlineObjectElement>());
                var border = Assert.IsType<Border>(element.Element);
                return Assert.IsType<Image>(border.Child).Source;
            }

            var image = GetPreview(2);
            Assert.Same(image, GetPreview(3));
            control.Theme = MarkdownTheme.Dark;
            Assert.Same(renderer, Assert.Single(view.ElementGenerators.OfType<ImageRenderer>()));
            Assert.Same(image, GetPreview(2));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>同一轮布局期间连续到达两张图片，第二张延后刷新，正文行可复用。</summary>
    [StaFact]
    public void RefreshImage_HandlesConsecutiveDownloadsWithoutRedrawingBody()
    {
        var control = new MarkdownEditorControl { Text = "正文\n![一](bisheng://img/a)\n![二](bisheng://img/b)" };
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var view = control.TextEditor.TextArea.TextView;
        view.Measure(new Size(800, 600));
        view.EnsureVisualLines();
        var body = view.GetVisualLine(1);
        var first = view.GetVisualLine(2);
        var second = view.GetVisualLine(3);
        control.RefreshImage("bisheng://img/a");
        control.RefreshImage("bisheng://img/b");
        Assert.True(first.IsDisposed);
        view.EnsureVisualLines();
        WaitFor(() => second.IsDisposed);
        Assert.False(body.IsDisposed);
    }

    /// <summary>切换笔记后即使旧预览完成，也不能使新笔记的行失效。</summary>
    [StaFact]
    public void NoteSwitch_DiscardsQueuedPreview()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.png");
        try
        {
            using (var stream = File.Create(path))
            {
                WritePng(stream);
            }

            var control = new MarkdownEditorControl { Text = $"旧笔记\n![一]({path})" };
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var editor = control.TextEditor;
            var view = editor.TextArea.TextView;
            var oldLine = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
            control.Text = $"新笔记\n![二]({path})";
            Assert.True(oldLine.IsDisposed);
            var body = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1));
            var newLine = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
            WaitFor(() => newLine.IsDisposed);
            Assert.False(body.IsDisposed);
            var rendered = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
            var element = Assert.Single(rendered.Elements.OfType<InlineObjectElement>());
            Assert.IsType<Image>(Assert.IsType<Border>(element.Element).Child);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>重复引用只发起一次加载。重排仍有等待行时保留请求，滚出视口后立即释放名额。</summary>
    [StaFact]
    public void Preview_ScrollCancelsOnlyRequestsWithoutLiveLines()
    {
        var editor = new TextEditor { Text = "![甲](a.png)\n![乙](a.png)\n![丙](b.png)" + new string('\n', 200) };
        var view = editor.TextArea.TextView;
        var requests = new List<(string Path, CancellationToken Token)>();
        var renderer = new ImageRenderer(new MarkdownDocumentModel(editor.Document), MarkdownTheme.Light, null, Load);
        renderer.SetTextEditor(editor);
        view.ElementGenerators.Insert(0, renderer);
        var scroll = (IScrollInfo)view;
        scroll.CanVerticallyScroll = true;
        var size = new Size(800, 400);
        Layout();
        Assert.Equal(new[] { "a.png", "b.png" }, requests.Select(request => request.Path));

        editor.Document.Replace(0, editor.Document.GetLineByNumber(1).Length, "正文");
        Layout();
        Assert.Equal(2, requests.Count);
        Assert.False(requests[0].Token.IsCancellationRequested);
        renderer.RefreshImage("b.png");
        Assert.True(requests[1].Token.IsCancellationRequested);
        Layout();
        Assert.Equal(3, requests.Count);
        Assert.False(requests[2].Token.IsCancellationRequested);

        scroll.SetVerticalOffset(1000);
        Layout();
        Assert.True(requests[0].Token.IsCancellationRequested);
        Assert.True(requests[2].Token.IsCancellationRequested);
        scroll.SetVerticalOffset(0);
        Layout();
        Assert.Equal(5, requests.Count);
        renderer.CancelPending();
        Assert.All(requests, request => Assert.True(request.Token.IsCancellationRequested));

        // 用可取消的等待模拟慢速下载，避免测试依赖外部网络或线程调度时序。
        Task<BitmapSource> Load(string path, int width, CancellationToken token)
        {
            requests.Add((path, token));
            var response = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
            return response.Task.WaitAsync(token);
        }

        // 触发真实视图的行回收和布局完成事件。
        void Layout()
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
        }
    }

    /// <summary>通过调度器等待异步回调，不阻塞执行重绘所需的界面线程。</summary>
    private static void WaitFor(Func<bool> ready)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        long end = Environment.TickCount64 + 5000;
        timer.Tick += (_, _) =>
        {
            if (ready() || Environment.TickCount64 >= end)
            {
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(ready());
    }

    /// <summary>生成真实 PNG 字节用于无网络环境的预览测试。</summary>
    private static void WritePng(Stream stream)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(CreateBitmap(512, 256)));
        encoder.Save(stream);
    }

    /// <summary>使用固定四字节像素格式，使缓存预算断言与机器显示设置无关。</summary>
    private static BitmapSource CreateBitmap(int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
            new byte[width * height * 4], width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}

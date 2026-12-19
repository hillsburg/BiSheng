using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering
{
    /// <summary>
    /// 图片渲染器：识别 ![alt](url) 语法，在非当前行注入图片 UI
    /// 支持本地文件、网络图片、以及 bisheng://img/{uuid} 自定义 URI Scheme。
    /// 识别结果取自文档模型中的 Image 行内标记（与 LineMarkdownAnalyzer 同一套规则：
    /// 行内代码中的语法不渲染、URL 支持一层成对括号），不在此处重复解析。
    /// 光标所在行保持源码可见，否则整段语法被图片控件替换后无法把光标移进 () 编辑地址。
    /// </summary>
    public class ImageRenderer : VisualLineElementGenerator
    {
        private readonly MarkdownDocumentModel _documentModel;
        internal MarkdownTheme Theme { get; set; }
        private readonly IImageResolver? _imageResolver;

        /// <summary>当前光标行号（0-based），-1 表示未知；该行不渲染图片</summary>
        private int _currentLineNumber = -1;

        private readonly ImagePreviewCache _imageCache = new();
        private readonly Dictionary<string, PendingPreview> _pending = new();
        private readonly Func<string, int, CancellationToken, Task<BitmapSource>> _loadPreview;
        private readonly Dictionary<string, long> _failures = new();
        private readonly HashSet<string> _deferredRefresh = new(StringComparer.OrdinalIgnoreCase);
        private TextView? _pendingView;
        private TextEditor? _textEditor;

        /// <summary>同一地址的可见行共用一次加载，最后一行离屏后独立取消，不影响其他地址。</summary>
        private sealed class PendingPreview
        {
            internal HashSet<VisualLine> Lines { get; } = new();
            internal CancellationTokenSource Cancellation { get; } = new();
        }

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="documentModel">Markdown 文档模型</param>
        /// <param name="theme">主题配置</param>
        /// <param name="imageResolver">可选的图片解析器，用于处理 bisheng:// 等自定义 URI</param>
        public ImageRenderer(MarkdownDocumentModel documentModel, MarkdownTheme theme,
            IImageResolver? imageResolver = null)
            : this(documentModel, theme, imageResolver, ImagePreviewLoader.LoadAsync)
        {
        }

        /// <summary>将后台读取与视图的请求生命周期分开，加载器只接触路径、目标尺寸和取消信号。</summary>
        internal ImageRenderer(MarkdownDocumentModel documentModel, MarkdownTheme theme,
            IImageResolver? imageResolver, Func<string, int, CancellationToken, Task<BitmapSource>> loadPreview)
        {
            _documentModel = documentModel;
            Theme = theme;
            _imageResolver = imageResolver;
            _loadPreview = loadPreview;
        }

        /// <summary>
        /// 设置关联的 TextEditor，用于处理图片点击时移动光标
        /// </summary>
        public void SetTextEditor(TextEditor editor)
        {
            _textEditor = editor;
        }

        /// <summary>
        /// 更新光标行号（0-based）。调用方负责在跨行时重绘离开行与进入行，图片据此显隐
        /// </summary>
        public void SetCurrentLine(int lineNumber)
        {
            _currentLineNumber = lineNumber;
        }

        public override int GetFirstInterestedOffset(int startOffset)
        {
            var doc = CurrentContext.Document;
            var line = doc.GetLineByOffset(startOffset);
            int lineIndex = line.LineNumber - 1;
            if (lineIndex == _currentLineNumber)
            {
                return -1;
            }

            var state = _documentModel.GetLineState(lineIndex);
            if (state.Type is LineType.CodeBlock or LineType.CodeBlockContent)
            {
                return -1;
            }

            int relativeOffset = startOffset - line.Offset;
            int first = -1;
            foreach (var marker in state.InlineMarkers)
            {
                if (marker.Style != InlineStyle.Image || marker.SyntaxStartIndex < relativeOffset)
                {
                    continue;
                }

                if ((first < 0 || marker.SyntaxStartIndex < first)
                    && TryReadImage(state.RawText, marker, out _, out _))
                {
                    first = marker.SyntaxStartIndex;
                }
            }

            return first < 0 ? -1 : line.Offset + first;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            var doc = CurrentContext.Document;
            var line = doc.GetLineByOffset(offset);
            int lineIndex = line.LineNumber - 1;
            var state = _documentModel.GetLineState(lineIndex);
            int relativeOffset = offset - line.Offset;

            var marker = state.InlineMarkers.Find(m => m.Style == InlineStyle.Image && m.SyntaxStartIndex == relativeOffset);
            if (marker == null || !TryReadImage(state.RawText, marker, out var altText, out var url))
            {
                return null;
            }

            int elementLength = marker.SyntaxEndIndex - marker.SyntaxStartIndex + 1;

            // 同步服务总是按标准 GUID 通知，统一其他设备可能写入的无连字符或大写形式。
            string imageUrl = url.ToString();
            if (IsBiShengUri(imageUrl) && Guid.TryParse(ExtractImageId(imageUrl), out var id))
            {
                imageUrl = $"bisheng://img/{id}";
            }

            // 记录图片在文档中的偏移，用于点击时定位光标
            var imageControl = CreateImageControl(imageUrl, altText.ToString(), offset, elementLength);
            if (imageControl is Border border)
            {
                border.Tag = imageUrl;
            }

            return new InlineObjectElement(elementLength, imageControl);
        }

        /// <summary>
        /// 从 Image 标记覆盖的 ![alt](url) 中取出 alt 与 url。
        /// url 为空白时返回 false：刚输入 ![]( ) 还没填地址，不应渲染成「图片不存在」占位
        /// </summary>
        private static bool TryReadImage(string text, InlineMarker marker,
            out ReadOnlySpan<char> altText, out ReadOnlySpan<char> url)
        {
            altText = default;
            url = default;

            int start = marker.SyntaxStartIndex;
            int end = marker.SyntaxEndIndex;
            if (start < 0 || end >= text.Length || end - start < 4)
            {
                return false;
            }

            // alt 不含 ']'（与解析器正则一致），第一个 ']' 即 alt 的结束
            int closeBracket = text.IndexOf(']', start + 2);
            if (closeBracket < 0 || closeBracket + 1 >= end || text[closeBracket + 1] != '(')
            {
                return false;
            }

            // 探测候选位置时避免分配子串，真正构造图片元素时才转换为字符串。
            altText = text.AsSpan(start + 2, closeBracket - start - 2);
            url = text.AsSpan(closeBracket + 2, end - closeBracket - 2).Trim();
            return url.Length > 0;
        }

        /// <summary>请求宽度按 256 像素取整，窗口微调时复用原预览。</summary>
        private int GetPreviewWidth()
        {
            var view = CurrentContext.TextView;
            double width = view.ActualWidth > 0 ? view.ActualWidth : 1024;
            double pixels = width * VisualTreeHelper.GetDpi(view).DpiScaleX;
            return Math.Clamp((int)Math.Ceiling(pixels / 256) * 256, 256, 4096);
        }

        /// <summary>同一地址只启动一次读取，记录所有等待它的排版行，离屏或已编辑的旧行不会收到结果。</summary>
        private UIElement CreateImageControl(string url, string altText, int docOffset, int elementLength)
        {
            int width = GetPreviewWidth();
            var cached = _imageCache.Get(url, width);
            if (cached != null)
            {
                return CreateImageBorder(cached, docOffset, elementLength);
            }

            if (_failures.TryGetValue(url, out long retryAfter) && Environment.TickCount64 < retryAfter)
            {
                return CreatePlaceholderControl(altText, url, "无法加载图片", docOffset, elementLength);
            }

            var line = CurrentContext.VisualLine;
            if (_pending.TryGetValue(url, out var pending))
            {
                pending.Lines.RemoveWhere(item => item.IsDisposed);
                pending.Lines.Add(line);
            }
            else
            {
                string path = url;
                if (IsBiShengUri(url))
                {
                    var local = _imageResolver?.ResolveLocalPath(url);
                    if (local == null)
                    {
                        return CreateBiShengImageControl(url, altText, docOffset, elementLength);
                    }

                    path = local;
                }

                if (_pendingView == null)
                {
                    _pendingView = CurrentContext.TextView;
                    _pendingView.VisualLinesChanged += OnVisualLinesChanged;
                }

                pending = new PendingPreview();
                pending.Lines.Add(line);
                _pending.Add(url, pending);
                _ = LoadPreviewAsync(_pendingView, url, path, width, pending);
            }

            return CreatePlaceholderControl(altText, url, "加载中...", docOffset, elementLength);
        }

        /// <summary>布局结束后新行已登记，旧行才可移除，避免同一图片在重排时被误取消。</summary>
        private void OnVisualLinesChanged(object? sender, EventArgs e)
        {
            foreach (var (url, pending) in _pending)
            {
                pending.Lines.RemoveWhere(line => line.IsDisposed);
                if (pending.Lines.Count == 0)
                {
                    RemovePending(url, cancel: true);
                }
            }
        }

        /// <summary>所有请求的登记与移除都在视图线程执行，没有待处理图片时无需监听滚动。</summary>
        private void RemovePending(string url, bool cancel)
        {
            if (!_pending.Remove(url, out var pending))
            {
                return;
            }

            if (_pending.Count == 0 && _pendingView != null)
            {
                _pendingView.VisualLinesChanged -= OnVisualLinesChanged;
                _pendingView = null;
            }

            if (cancel)
            {
                pending.Cancellation.Cancel();
            }

            pending.Cancellation.Dispose();
        }

        /// <summary>在排版结束后回到所属视图的调度器，避免在构造行时重入重绘。</summary>
        private async Task LoadPreviewAsync(TextView view, string url, string path, int width,
            PendingPreview pending)
        {
            var token = pending.Cancellation.Token;
            BitmapSource? bitmap = null;
            try
            {
                bitmap = await _loadPreview(path, width, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // 不把图片路径或带查询串的网络地址写入日志。
                System.Diagnostics.Trace.TraceWarning("图片预览加载失败：{0}", ex.GetType().Name);
            }

            if (token.IsCancellationRequested || view.Dispatcher.HasShutdownStarted)
            {
                return;
            }

            _ = view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                // 同步写回可能已经为同一个 URL 启动了新请求，旧请求不能清除新请求的等待行。
                if (token.IsCancellationRequested || !_pending.TryGetValue(url, out var current)
                    || !ReferenceEquals(current, pending))
                {
                    return;
                }

                RemovePending(url, cancel: false);
                if (bitmap != null)
                {
                    _failures.Remove(url);
                    _imageCache.Put(url, width, bitmap);
                }
                else
                {
                    // 短时间保留失败状态，避免绘制错误占位符时立即发起相同的请求。
                    if (_failures.Count >= 128)
                    {
                        _failures.Clear();
                    }

                    _failures[url] = Environment.TickCount64 + 30000;
                }

                foreach (var line in pending.Lines)
                {
                    if (!line.IsDisposed)
                    {
                        view.Redraw(line);
                    }
                }
            }));
        }

        /// <summary>笔记切换、控件卸载或解析器替换后，取消旧请求，保留可复用的已解码图片。</summary>
        internal void CancelPending()
        {
            if (_textEditor != null)
            {
                _textEditor.TextArea.TextView.VisualLinesChanged -= OnLayoutReady;
            }

            _deferredRefresh.Clear();
            _failures.Clear();
            foreach (string url in _pending.Keys)
            {
                RemovePending(url, cancel: true);
            }
        }

        /// <summary>同步下载完成时，仅通知当前编辑器中实际引用该图片的可见行。</summary>
        internal void RefreshImage(string uri)
        {
            RemovePending(uri, cancel: true);
            _imageCache.Remove(uri);
            _failures.Remove(uri);
            var view = _textEditor?.TextArea.TextView;
            if (view == null)
            {
                return;
            }

            _deferredRefresh.Add(uri);
            RefreshVisibleImages(view);
        }

        /// <summary>上一次重绘使可见行列表失效时，合并后续通知并等待排版完成。</summary>
        private void RefreshVisibleImages(TextView view)
        {
            if (_deferredRefresh.Count == 0)
            {
                return;
            }

            if (!view.VisualLinesValid)
            {
                view.VisualLinesChanged -= OnLayoutReady;
                view.VisualLinesChanged += OnLayoutReady;
                return;
            }

            foreach (var line in view.VisualLines)
            {
                if (line.IsDisposed)
                {
                    continue;
                }

                foreach (var element in line.Elements.OfType<InlineObjectElement>())
                {
                    if (element.Element is Border { Tag: string url } && _deferredRefresh.Contains(url))
                    {
                        view.Redraw(line);
                        break;
                    }
                }
            }

            _deferredRefresh.Clear();
        }

        /// <summary>脱离布局回调后再重绘，避免在 AvalonEdit 构造行时释放该行。</summary>
        private void OnLayoutReady(object? sender, EventArgs e)
        {
            if (sender is TextView view)
            {
                view.VisualLinesChanged -= OnLayoutReady;
                view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => RefreshVisibleImages(view)));
            }
        }

        // ==========================================================
        //  bisheng:// 自定义 URI 处理
        // ==========================================================

        /// <summary>
        /// 处理 bisheng://img/{uuid} 格式的图片 URI
        /// </summary>
        private UIElement CreateBiShengImageControl(string uri, string altText,
            int docOffset, int elementLength)
        {
            if (_imageResolver == null)
            {
                return CreatePlaceholderControl(altText, uri,
                    "图片解析器未配置", docOffset, elementLength);
            }

            // 本地未命中时由宿主负责下载。
            var status = _imageResolver.GetStatus(uri);
            switch (status)
            {
                case ImageResolveStatus.Loading:
                    return CreatePlaceholderControl(altText, uri,
                        "下载中...", docOffset, elementLength);

                case ImageResolveStatus.Unavailable:
                    // 触发下载请求
                    _imageResolver.RequestDownload(uri);
                    return CreatePlaceholderWithRetry(altText, uri,
                        "图片未同步", docOffset, elementLength);

                default:
                    return CreatePlaceholderControl(altText, uri,
                        "图片不可用", docOffset, elementLength);
            }
        }

        /// <summary>
        /// 判断是否为 bisheng:// 自定义 URI
        /// </summary>
        private static bool IsBiShengUri(string url)
        {
            return url.StartsWith("bisheng://img/");
        }

        /// <summary>
        /// 从 bisheng:// URI 中提取 UUID
        /// </summary>
        public static string? ExtractImageId(string uri)
        {
            const string prefix = "bisheng://img/";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }
            var id = uri.Substring(prefix.Length);
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }

        // ==========================================================
        //  占位符 UI
        // ==========================================================

        private Border CreateImageBorder(BitmapSource bitmap, int docOffset, int elementLength)
        {
            // 以实际文本视口为准，排版尚未完成时避免负宽度。
            double viewport = CurrentContext.TextView.ActualWidth;
            double displayMaxWidth = viewport > 0 ? Math.Max(1, viewport - 18) : bitmap.PixelWidth;
            displayMaxWidth = Math.Min(displayMaxWidth, bitmap.PixelWidth);

            var image = new System.Windows.Controls.Image
            {
                Source = bitmap,
                MaxWidth = displayMaxWidth,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(4, 4, 4, 4),
                Cursor = Cursors.Hand
            };

            var border = new Border
            {
                Child = image,
                BorderBrush = Theme.CodeBlockBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(4, 2, 4, 2),
                Cursor = Cursors.Hand
            };

            border.ToolTip = "单击编辑图片地址，Ctrl + 单击缩放预览";
            AttachClickToFocus(border, docOffset, elementLength, bitmap);

            return border;
        }

        private UIElement CreatePlaceholderControl(string altText, string url, string hint,
            int docOffset, int elementLength)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(altText) ? url : altText,
                Foreground = Theme.LinkColor,
                FontStyle = FontStyles.Italic,
                FontSize = Theme.BaseFontSize * 0.9,
                Margin = new Thickness(4, 2, 4, 0)
            });
            stack.Children.Add(new TextBlock
            {
                Text = hint,
                Foreground = new SolidColorBrush(Color.FromRgb(160, 160, 160)),
                FontSize = Theme.BaseFontSize * 0.75,
                Margin = new Thickness(4, 0, 4, 2)
            });

            var border = new Border
            {
                Child = stack,
                Background = Theme.InlineCodeBackground,
                BorderBrush = Theme.CodeBlockBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(4, 2, 4, 2),
                Cursor = Cursors.Hand
            };

            AttachClickToFocus(border, docOffset, elementLength);

            return border;
        }

        /// <summary>
        /// 创建带重试按钮的占位符（用于 bisheng:// URI 图片未同步时）
        /// </summary>
        private UIElement CreatePlaceholderWithRetry(string altText, string uri, string hint,
            int docOffset, int elementLength)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(altText) ? uri : altText,
                Foreground = Theme.LinkColor,
                FontStyle = FontStyles.Italic,
                FontSize = Theme.BaseFontSize * 0.9,
                Margin = new Thickness(4, 2, 4, 0)
            });
            stack.Children.Add(new TextBlock
            {
                Text = hint,
                Foreground = new SolidColorBrush(Color.FromRgb(160, 160, 160)),
                FontSize = Theme.BaseFontSize * 0.75,
                Margin = new Thickness(4, 0, 4, 2)
            });

            // 重试按钮
            var retryBtn = new Button
            {
                Content = "重新加载",
                FontSize = Theme.BaseFontSize * 0.75,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(4, 2, 4, 2),
                Background = new SolidColorBrush(Color.FromRgb(0, 120, 212)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            retryBtn.Click += (s, e) =>
            {
                _imageResolver?.RequestDownload(uri);
                e.Handled = true;
            };
            stack.Children.Add(retryBtn);

            var border = new Border
            {
                Child = stack,
                Background = Theme.InlineCodeBackground,
                BorderBrush = Theme.CodeBlockBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(4, 2, 4, 2),
                Cursor = Cursors.Hand
            };

            AttachClickToFocus(border, docOffset, elementLength);

            return border;
        }

        /// <summary>
        /// 给 UI 元素附加点击事件：单击时将光标定位到图片语法之后
        /// </summary>
        private void AttachClickToFocus(UIElement element, int docOffset, int elementLength, BitmapSource? bitmap = null)
        {
            var line = CurrentContext.Document.GetLineByOffset(docOffset);
            int relativeEnd = docOffset - line.Offset + elementLength;
            // 冒泡阶段处理，保留占位符内部重试按钮的点击行为。
            element.MouseLeftButtonDown += (_, e) =>
            {
                if (_textEditor == null || line.IsDeleted)
                {
                    return;
                }

                e.Handled = true;
                if (bitmap != null && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    var preview = new ImageZoomWindow(bitmap) { Owner = Window.GetWindow(_textEditor) };
                    preview.Show();
                    return;
                }

                // 图片排版后前面的行仍可发生编辑，点击时再计算绝对偏移。
                _textEditor.CaretOffset = line.Offset + Math.Min(relativeEnd, line.Length);
                _textEditor.Focus();
            };
        }
    }
}

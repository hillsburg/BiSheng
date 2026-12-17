using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using BiSheng.Editor.Clipboard;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Controls.MarkdownEditor
{
    public partial class MarkdownEditorControl : UserControl
    {
        private MarkdownDocumentModel? _documentModel;
        private MarkdownLineTransformer? _lineTransformer;
        private LineBackgroundRenderer? _backgroundRenderer;
        private ImageRenderer? _imageRenderer;
        private TaskListRenderer? _taskListRenderer;
        private BlockElementGenerator? _blockElementGenerator;
        private HorizontalRuleRenderer? _horizontalRuleRenderer;
        private SyntaxCollapser? _syntaxCollapser;
        private HeadingMargin? _headingMargin;
        private MarkdownTheme _theme = MarkdownTheme.Light;

        // ===== 滚动条自动显隐 =====
        private ScrollViewer? _scrollViewer;
        private ScrollBar? _verticalScrollBar;
        private readonly DispatcherTimer _scrollFadeTimer;
        private bool _isMouseWheel;          // 标记当前滚动是否由鼠标滚轮触发
        private const double ScrollBarFadeDuration = 300;   // 淡入淡出动画毫秒
        private const int ScrollBarHideDelay = 1200;        // 停止滚动后隐藏延迟毫秒

        // ===== 依赖属性 =====

        public static readonly DependencyProperty ThemeProperty =
            DependencyProperty.Register(nameof(Theme), typeof(MarkdownTheme),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(MarkdownTheme.Light, OnThemeChanged));

        public static readonly DependencyProperty EditorFontFamilyProperty =
            DependencyProperty.Register(nameof(EditorFontFamily), typeof(FontFamily),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(new FontFamily("Segoe UI, Microsoft YaHei"), OnEditorStyleChanged));

        public static readonly DependencyProperty EditorFontSizeProperty =
            DependencyProperty.Register(nameof(EditorFontSize), typeof(double),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(14.0, OnEditorStyleChanged));

        public static readonly DependencyProperty LineSpacingProperty =
            DependencyProperty.Register(nameof(LineSpacing), typeof(double),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(1.4, OnEditorStyleChanged));

        public static readonly DependencyProperty DocumentPathProperty =
            DependencyProperty.Register(nameof(DocumentPath), typeof(string),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(null));

        /// <summary>
        /// 图片解析器依赖属性：由宿主应用注入，用于解析 bisheng:// 等自定义 URI
        /// </summary>
        public static readonly DependencyProperty ImageResolverProperty =
            DependencyProperty.Register(nameof(ImageResolver), typeof(IImageResolver),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(null, OnImageResolverChanged));

        /// <summary>
        /// ImageResolver 变更回调：重新创建 ImageRenderer 并传入新的解析器
        /// 解决时序问题——InitializeEditor 执行时 ImageResolver 可能尚未注入
        /// </summary>
        private static void OnImageResolverChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MarkdownEditorControl control && control._imageRenderer != null)
            {
                var textView = control.Editor.TextArea.TextView;

                // 移除旧的 ImageRenderer
                textView.ElementGenerators.Remove(control._imageRenderer);

                // 创建新的 ImageRenderer（带解析器）
                control._imageRenderer = new ImageRenderer(
                    control._documentModel!, control._theme,
                    (IImageResolver?)e.NewValue);
                control._imageRenderer.SetTextEditor(control.Editor);

                // 重新注册
                textView.ElementGenerators.Add(control._imageRenderer);
                // 新渲染器也要保留当前行的图片源码，不能等到下次移动光标才同步。
                control.SyncCaretToLineTransformer();
                textView.Redraw();
            }
        }

        public MarkdownTheme Theme
        {
            get => (MarkdownTheme)GetValue(ThemeProperty);
            set => SetValue(ThemeProperty, value);
        }

        public FontFamily EditorFontFamily
        {
            get => (FontFamily)GetValue(EditorFontFamilyProperty);
            set => SetValue(EditorFontFamilyProperty, value);
        }

        public double EditorFontSize
        {
            get => (double)GetValue(EditorFontSizeProperty);
            set => SetValue(EditorFontSizeProperty, value);
        }

        /// <summary>
        /// 行间距倍数（默认 1.4）
        /// </summary>
        public double LineSpacing
        {
            get => (double)GetValue(LineSpacingProperty);
            set => SetValue(LineSpacingProperty, value);
        }

        /// <summary>
        /// 当前文档路径，供打开和保存文件时使用。
        /// </summary>
        public string? DocumentPath
        {
            get => (string?)GetValue(DocumentPathProperty);
            set => SetValue(DocumentPathProperty, value);
        }

        /// <summary>
        /// 图片解析器：用于将 bisheng://img/{uuid} 等自定义 URI 解析为本地文件路径
        /// </summary>
        public IImageResolver? ImageResolver
        {
            get => (IImageResolver?)GetValue(ImageResolverProperty);
            set => SetValue(ImageResolverProperty, value);
        }

        /// <summary>宿主指定的图片目录。独立使用控件时保留原有的相对应用目录布局。</summary>
        public string ImageSaveDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "images");

        /// <summary>
        /// 图片粘贴事件：当用户粘贴图片时触发
        /// 参数: (imageId, filePath)
        /// </summary>
        public event Action<Guid, string>? ImagePasted;

        /// <summary>按文档顺序提供标题，供宿主在 UI 线程更新大纲，无需复制正文。</summary>
        public IEnumerable<MarkdownHeading> Headings => _documentModel?.Headings ?? Enumerable.Empty<MarkdownHeading>();

        /// <summary>标题或行结构变化时通知宿主，普通正文输入不会触发。</summary>
        public event Action? HeadingsChanged;

        public TextEditor TextEditor => Editor;

        public string Text
        {
            get => Editor.Text ?? string.Empty;
            set => Editor.Text = value;
        }

        public MarkdownEditorControl()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            _scrollFadeTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromMilliseconds(ScrollBarHideDelay)
            };
            _scrollFadeTimer.Tick += OnScrollFadeTimerTick;
        }

        /// <summary>控件重新加入可视树时复用编辑器，仅刷新样式和依赖模板的滚动条。</summary>
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_documentModel == null)
            {
                InitializeEditor();
            }

            ApplyEditorStyle();
            SetupAutoHideScrollBar();
        }

        /// <summary>编辑器和文档在卸载后仍会复用，滚动条则可能随模板一起更换。</summary>
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _scrollFadeTimer.Stop();
            _isMouseWheel = false;

            if (_scrollViewer != null)
            {
                _scrollViewer.PreviewMouseWheel -= OnScrollViewerPreviewMouseWheel;
                _scrollViewer.ScrollChanged -= OnScrollChanged;
                _scrollViewer.MouseLeave -= OnScrollViewerMouseLeave;
                _scrollViewer = null;
            }

            _verticalScrollBar?.BeginAnimation(UIElement.OpacityProperty, null);
            _verticalScrollBar = null;
        }

        /// <summary>每个控件实例只注册一次文档模型、渲染组件、标题栏和编辑事件。</summary>
        private void InitializeEditor()
        {
            _documentModel = new MarkdownDocumentModel(Editor.Document);

            // 禁用 word wrap 缩进继承：行首前导空白不应影响换行后的 TextLine 缩进，
            // 否则在行首按 space/tab 会导致所有换行 TextLine 同步缩进
            Editor.Options.InheritWordWrapIndentation = false;

            _lineTransformer = new MarkdownLineTransformer(_documentModel, _theme);
            _backgroundRenderer = new LineBackgroundRenderer(_documentModel, _theme);
            _imageRenderer = new ImageRenderer(_documentModel, _theme, ImageResolver);
            _imageRenderer.SetTextEditor(Editor);
            _blockElementGenerator = new BlockElementGenerator(_documentModel, _theme);
            _horizontalRuleRenderer = new HorizontalRuleRenderer(_documentModel, _theme);
            _syntaxCollapser = new SyntaxCollapser(_documentModel);
            _taskListRenderer = new TaskListRenderer(
                _documentModel, Editor, _theme, (ControlTemplate)Resources["TaskCheckBoxTemplate"]);

            var textView = Editor.TextArea.TextView;
            textView.LineSpacing = LineSpacing;
            textView.LinkTextForegroundBrush = _theme.LinkColor;
            textView.LineTransformers.Add(_lineTransformer);
            textView.BackgroundRenderers.Add(_backgroundRenderer);
            textView.ElementGenerators.Add(_imageRenderer);
            textView.ElementGenerators.Add(_blockElementGenerator);
            textView.ElementGenerators.Add(_horizontalRuleRenderer);
            textView.ElementGenerators.Add(_syntaxCollapser);
            textView.ElementGenerators.Add(_taskListRenderer);

            // 左侧标题标记 Margin（H1~H6 标签），通过 LeftMargins 添加到 TextArea 左侧边栏。
            // 行号和分割虚线通过 ShowLineNumbers=True 自动添加到 RightMargins（右侧边栏），
            // 视觉布局：[HeadingMargin] [文本内容] | [分割虚线] [行号]
            _headingMargin = new HeadingMargin(_documentModel) { LabelBrush = _theme.HeadingColor };
            Editor.TextArea.LeftMargins.Add(_headingMargin);

            Editor.TextArea.PreviewKeyDown += OnPreviewKeyDown;
            DataObject.AddCopyingHandler(Editor.TextArea, OnCopying);
            Editor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
            Editor.TextArea.PreviewMouseLeftButtonDown += OnTextAreaMouseLeftButtonDown;
            // AvalonEdit 先完成选区命中并标记事件已处理，随后才能改变光标行的排版。
            Editor.TextArea.AddHandler(
                MouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnTextAreaMouseLeftButtonUp),
                handledEventsToo: true);
            Editor.TextArea.AddHandler(
                LostMouseCaptureEvent,
                new MouseEventHandler(OnTextAreaMouseCaptureLost),
                handledEventsToo: true);
            Editor.TextArea.MouseLeave += OnTextAreaMouseLeave;
            _documentModel.LineTypesChanged += OnLineTypesChanged;
            _documentModel.HeadingsChanged += () => HeadingsChanged?.Invoke();
            HeadingsChanged?.Invoke();
            SyncCaretToLineTransformer();
        }

        /// <summary>
        /// 上次同步的光标所在行。记录 DocumentLine 对象而非行号：
        /// 编辑导致行号整体移位时，仍能准确重绘离开的那一行
        /// </summary>
        private DocumentLine? _lastCaretLine;

        private bool _isTextAreaLeftButtonGesture;

        /// <summary>
        /// 光标移动时同步行内标记显隐（当前行保持源码可见）。
        /// 在文本区发起左键操作后保留原布局，避免图片改变行高，让松手位置误命中其他行。
        /// </summary>
        private void OnCaretPositionChanged(object? sender, EventArgs e)
        {
            if (!_isTextAreaLeftButtonGesture)
            {
                SyncCaretToLineTransformer(redrawIfLineChanged: true);
            }
        }

        /// <summary>在 AvalonEdit 或图片控件移动光标之前开始延迟同步。</summary>
        private void OnTextAreaMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isTextAreaLeftButtonGesture = true;
        }

        /// <summary>补做正常松手时尚未完成的光标行同步。</summary>
        private void OnTextAreaMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
            => FinishTextAreaLeftButtonGesture();

        /// <summary>选区结束或捕获被抢占时恢复显示，处理松手事件未送达文本区的情况。</summary>
        private void OnTextAreaMouseCaptureLost(object sender, MouseEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, Editor.TextArea) && !Editor.TextArea.IsMouseCaptured)
            {
                FinishTextAreaLeftButtonGesture();
            }
        }

        /// <summary>点击图片等未捕获鼠标的操作移出文本区后，松手事件可能发往其他控件。</summary>
        private void OnTextAreaMouseLeave(object sender, MouseEventArgs e)
        {
            if (!Editor.TextArea.IsMouseCaptured)
            {
                FinishTextAreaLeftButtonGesture();
            }
        }

        /// <summary>结束延迟，按最终光标位置一次性刷新离开行与进入行。</summary>
        private void FinishTextAreaLeftButtonGesture()
        {
            if (!_isTextAreaLeftButtonGesture)
            {
                return;
            }

            _isTextAreaLeftButtonGesture = false;
            SyncCaretToLineTransformer(redrawIfLineChanged: true);
        }

        /// <summary>
        /// 把光标行列写入 Transformer；跨行时只重绘离开行与进入行——
        /// 行内标记显隐只取决于「是否为光标行」，其余行渲染结果不受影响
        /// </summary>
        private void SyncCaretToLineTransformer(bool redrawIfLineChanged = false)
        {
            if (_lineTransformer == null)
            {
                return;
            }

            var document = Editor.Document;
            int caretOffset = Editor.CaretOffset;
            var clamped = Math.Min(caretOffset, Math.Max(0, document.TextLength));
            var caretLine = document.GetLineByOffset(clamped);

            _lineTransformer.SetCaretPosition(caretLine.LineNumber - 1, caretOffset);

            // 光标行的图片退回源码，才能编辑 () 中的地址；下面的跨行重绘会让图片在离开后恢复
            _imageRenderer?.SetCurrentLine(caretLine.LineNumber - 1);

            var previousLine = _lastCaretLine;
            _lastCaretLine = caretLine;

            if (!redrawIfLineChanged || ReferenceEquals(previousLine, caretLine))
            {
                return;
            }

            var textView = Editor.TextArea.TextView;
            if (previousLine != null && !previousLine.IsDeleted)
            {
                textView.Redraw(previousLine);
            }

            textView.Redraw(caretLine);
        }

        /// <summary>
        /// 编辑区之外的行类型变化（新增/删除 ``` 栅栏会改变其后所有行）：
        /// AvalonEdit 只重绘被编辑的行，这里补上其余受影响的行。
        /// 延后到 Normal 优先级执行，避免在文档变更事件中改动视图状态，且仍早于下一帧渲染
        /// </summary>
        private void OnLineTypesChanged(int firstLine, int lastLine)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                var document = Editor.Document;
                int lineCount = document.LineCount;
                if (firstLine >= lineCount)
                {
                    return;
                }

                var start = document.GetLineByNumber(firstLine + 1);
                var end = document.GetLineByNumber(Math.Min(lastLine, lineCount - 1) + 1);
                Editor.TextArea.TextView.Redraw(start.Offset, end.EndOffset - start.Offset);
            });
        }

        // ===== 滚动条自动显隐实现 =====

        /// <summary>每次挂载只订阅一次模板内的滚动事件，卸载时解除订阅。</summary>
        private void SetupAutoHideScrollBar()
        {
            if (_scrollViewer != null)
            {
                return;
            }

            _scrollViewer = Editor.Template?.FindName("PART_ScrollViewer", Editor) as ScrollViewer;
            if (_scrollViewer == null)
            {
                return;
            }

            // 初始状态：滚动条透明
            _scrollViewer.ApplyTemplate();
            _verticalScrollBar = _scrollViewer.Template?.FindName("PART_VerticalScrollBar", _scrollViewer) as ScrollBar;

            if (_verticalScrollBar != null)
            {
                _verticalScrollBar.Opacity = 0;
            }

            // 仅在鼠标滚轮滚动时显示滚动条，键盘/光标移动触发的滚动不显示
            _scrollViewer.PreviewMouseWheel += OnScrollViewerPreviewMouseWheel;
            _scrollViewer.ScrollChanged += OnScrollChanged;
            _scrollViewer.MouseLeave += OnScrollViewerMouseLeave;
        }

        /// <summary>鼠标滚轮触发时设置标记，后续 ScrollChanged 据此决定是否显示滚动条</summary>
        private void OnScrollViewerPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            _isMouseWheel = true;
        }

        /// <summary>滚动发生时：仅当鼠标滚轮触发时才显示滚动条并重置计时器</summary>
        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_verticalScrollBar == null) return;

            // 如果内容不需要滚动，保持隐藏
            if (_scrollViewer!.ScrollableHeight <= 0)
            {
                AnimateScrollBarOpacity(0);
                _isMouseWheel = false;
                return;
            }

            // 仅鼠标滚轮触发的滚动才显示滚动条
            if (_isMouseWheel)
            {
                AnimateScrollBarOpacity(1);
                _scrollFadeTimer.Stop();
                _scrollFadeTimer.Start();
            }

            _isMouseWheel = false;
        }

        /// <summary>鼠标离开滚动区域时启动隐藏计时</summary>
        private void OnScrollViewerMouseLeave(object sender, MouseEventArgs e)
        {
            _scrollFadeTimer.Stop();
            _scrollFadeTimer.Start();
        }

        /// <summary>计时器到期后淡出滚动条</summary>
        private void OnScrollFadeTimerTick(object? sender, EventArgs e)
        {
            _scrollFadeTimer.Stop();
            AnimateScrollBarOpacity(0);
        }

        /// <summary>对滚动条 Opacity 执行动画</summary>
        private void AnimateScrollBarOpacity(double target)
        {
            if (_verticalScrollBar == null) return;
            var current = _verticalScrollBar.Opacity;
            if (Math.Abs(current - target) < 0.01) return;

            var animation = new DoubleAnimation(current, target,
                TimeSpan.FromMilliseconds(ScrollBarFadeDuration))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            _verticalScrollBar.BeginAnimation(UIElement.OpacityProperty, animation);
        }

        // ===== 样式应用 =====

        private static void OnEditorStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MarkdownEditorControl control && control.IsLoaded)
            {
                control.ApplyEditorStyle();
            }
        }

        private void ApplyEditorStyle()
        {
            Editor.FontFamily = EditorFontFamily;
            Editor.FontSize = EditorFontSize;

            // 行间距通过 TextView.LineSpacing 原生属性实现
            Editor.TextArea.TextView.LineSpacing = LineSpacing;

            // 更新主题字体引用
            if (_theme != null)
            {
                _theme.BaseFontFamily = EditorFontFamily;
                _theme.BaseFontSize = EditorFontSize;
            }

            Editor.TextArea.TextView.Redraw();
            if (_headingMargin != null)
            {
                _headingMargin.LabelBrush = _theme.HeadingColor;
                _headingMargin.InvalidateVisual();
            }
        }

        // ===== 键盘事件 =====

        /// <summary>自定义编辑命令直接修改文档，必须在访问剪贴板和写入图片前检查只读状态。</summary>
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Editor.IsReadOnly)
            {
                return;
            }

            if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control)
            {
                WrapSelection("**");
                e.Handled = true;
            }
            else if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.Control)
            {
                WrapSelection("*");
                e.Handled = true;
            }
            else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                InsertLink();
                e.Handled = true;
            }
            else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (HandlePasteImage())
                {
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && HandleTaskListEnter())
            {
                e.Handled = true;
            }
            else if (e.Key == Key.Back && Editor.SelectionLength == 0)
            {
                if (HandleBackspaceDeleteSyntax())
                {
                    e.Handled = true;
                }
            }
        }

        /// <summary>有正文的任务项在行尾回车时续写；只有勾选框时按普通换行处理。</summary>
        private bool HandleTaskListEnter()
        {
            if (Editor.SelectionLength != 0)
            {
                return false;
            }

            var document = Editor.Document;
            var line = document.GetLineByOffset(Editor.CaretOffset);
            var state = _documentModel?.GetLineState(line.LineNumber - 1);
            if (Editor.CaretOffset != line.EndOffset || state?.Type != LineType.TaskList
                || !LineMarkdownAnalyzer.TryGetListPrefixInfo(state.RawText, out var prefix)
                || prefix.TaskStateOffset is not int stateOffset)
            {
                return false;
            }

            if (prefix.PrefixLength == line.Length)
            {
                // 单独的勾选框也有意义，交给 AvalonEdit 换行以保留上一行的内容和状态。
                return false;
            }

            // 复用原列表符号和缩进，续写项一律从未完成开始。
            string newLine = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);
            string nextTask = newLine + state.RawText[..stateOffset] + " ] ";
            int offset = line.EndOffset;
            document.Insert(offset, nextTask);
            Editor.CaretOffset = offset + nextTask.Length;
            return true;
        }

        /// <summary>
        /// Backspace 智能删除语法符号：
        /// 当光标位于块级语法前缀后方时，一次删除整个前缀
        /// </summary>
        private bool HandleBackspaceDeleteSyntax()
        {
            var doc = Editor.Document;
            int caretOffset = Editor.CaretOffset;
            if (caretOffset <= 0) return false;

            var line = doc.GetLineByOffset(caretOffset);
            string text = doc.GetText(line.Offset, line.Length);
            if (string.IsNullOrEmpty(text)) return false;

            // 光标在行内的列偏移（0-based）
            int caretColumn = caretOffset - line.Offset;

            // 分析行类型并计算前缀长度
            var lineType = _documentModel?.GetLineState(line.LineNumber - 1).Type
                ?? LineMarkdownAnalyzer.AnalyzeLineType(text);
            int prefixLen = lineType switch
            {
                LineType.Heading1 or LineType.Heading2 or LineType.Heading3
                or LineType.Heading4 or LineType.Heading5 or LineType.Heading6
                    => LineMarkdownAnalyzer.GetHeadingPrefixLength(text),
                LineType.BulletList or LineType.OrderedList or LineType.TaskList
                    => LineMarkdownAnalyzer.GetListPrefixLength(text),
                LineType.BlockQuote
                    => LineMarkdownAnalyzer.GetBlockQuotePrefixLength(text),
                LineType.CodeBlock => text.Length,
                LineType.HorizontalRule
                    => text.TrimEnd().Length,
                _ => 0
            };

            // 光标必须位于前缀末尾（或行尾对于分割线/代码块）
            if (prefixLen > 0 && caretColumn == prefixLen)
            {
                // 删除整个前缀
                doc.Remove(line.Offset, prefixLen);
                return true;
            }

            return false;
        }

        private void WrapSelection(string wrapper)
        {
            if (Editor.SelectionLength > 0)
            {
                var selectedText = Editor.SelectedText;
                Editor.Document.Replace(Editor.SelectionStart, Editor.SelectionLength,
                    $"{wrapper}{selectedText}{wrapper}");
            }
            else
            {
                int offset = Editor.CaretOffset;
                Editor.Document.Insert(offset, $"{wrapper}{wrapper}");
                Editor.CaretOffset = offset + wrapper.Length;
            }
        }

        private void InsertLink()
        {
            if (Editor.SelectionLength > 0)
            {
                var selectedText = Editor.SelectedText;
                int start = Editor.SelectionStart;
                Editor.Document.Replace(start, Editor.SelectionLength,
                    $"[{selectedText}](url)");
                Editor.Select(start + selectedText.Length + 3, 3);
            }
            else
            {
                int offset = Editor.CaretOffset;
                Editor.Document.Insert(offset, "[](url)");
                Editor.CaretOffset = offset + 1;
            }
        }

        // ===== 图片粘贴（UUID 命名 + bisheng:// URI + 通知宿主） =====

        /// <summary>
        /// 粘贴图片：以 UUID 保存文件，按实际格式记录路径，正文只引用与扩展名无关的 URI。
        /// </summary>
        private bool HandlePasteImage()
        {
            if (!ClipboardHelper.HasImageInClipboard())
            {
                return false;
            }

            // 生成 UUID 作为文件名
            var imageId = Guid.NewGuid();
            string fileName = $"{imageId}.png";

            var imagePath = ClipboardHelper.GetImageFromClipboard(ImageSaveDirectory, fileName);
            if (imagePath == null)
            {
                return false;
            }

            // 插入 bisheng:// 自定义 URI
            string insertText = $"![image](bisheng://img/{imageId})";
            int offset = Editor.CaretOffset;
            Editor.Document.Insert(offset, insertText);
            Editor.CaretOffset = offset + insertText.Length;

            // 通知宿主应用记录图片元数据
            ImagePasted?.Invoke(imageId, imagePath);
            return true;
        }

        /// <summary>仅替换选区的 HTML 格式，保留原文及整行复制标志，由 AvalonEdit 统一写入剪贴板。</summary>
        private void OnCopying(object sender, DataObjectCopyingEventArgs e)
        {
            if (e.IsDragDrop || Editor.SelectionLength == 0 || e.DataObject is not DataObject data
                || !data.GetDataPresent(DataFormats.Html))
            {
                return;
            }

            var html = ClipboardHelper.MarkdownToSimpleHtml(Editor.SelectedText.ReplaceLineEndings("\n"));
            HtmlClipboard.SetHtml(data, html);
        }

        // ===== 主题切换 =====

        private static void OnThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MarkdownEditorControl control && e.NewValue is MarkdownTheme theme)
            {
                control.ApplyTheme(theme);
            }
        }

        private void ApplyTheme(MarkdownTheme theme)
        {
            _theme = theme;
            if (_taskListRenderer != null)
            {
                _taskListRenderer.Theme = theme;
            }

            Editor.Background = theme.BackgroundColor;
            Editor.Foreground = theme.TextColor;

            // 主题携带的正文字体同步到 AvalonEdit（换主题时必须刷新）
            if (theme.BaseFontFamily != null)
            {
                Editor.FontFamily = theme.BaseFontFamily;
                EditorFontFamily = theme.BaseFontFamily;
            }

            if (theme.BaseFontSize > 0)
            {
                Editor.FontSize = theme.BaseFontSize;
                EditorFontSize = theme.BaseFontSize;
            }

            // 光标颜色：通过 Caret.CaretBrush 设置
            var caretClr = (theme.CaretColor is SolidColorBrush caretScb) ? caretScb.Color : Colors.Black;
            Editor.TextArea.Caret.CaretBrush = new SolidColorBrush(caretClr);

            // AvalonEdit 内置 URL/邮箱识别使用 LinkTextForegroundBrush（默认纯蓝），
            // 须与主题 LinkColor 同步，否则外观「链接颜色」对裸链接不生效。
            Editor.TextArea.TextView.LinkTextForegroundBrush = theme.LinkColor;

            if (_documentModel != null)
            {
                var textView = Editor.TextArea.TextView;

                if (_lineTransformer != null)
                    textView.LineTransformers.Remove(_lineTransformer);
                textView.BackgroundRenderers.Remove(_backgroundRenderer!);
                textView.ElementGenerators.Remove(_imageRenderer!);
                textView.ElementGenerators.Remove(_blockElementGenerator!);
                textView.ElementGenerators.Remove(_horizontalRuleRenderer!);

                _lineTransformer = new MarkdownLineTransformer(_documentModel, _theme);
                _backgroundRenderer = new LineBackgroundRenderer(_documentModel, _theme);
                _imageRenderer = new ImageRenderer(_documentModel, _theme, ImageResolver);
                _imageRenderer.SetTextEditor(Editor);
                _blockElementGenerator = new BlockElementGenerator(_documentModel, _theme);
                _horizontalRuleRenderer = new HorizontalRuleRenderer(_documentModel, _theme);

                textView.LineTransformers.Add(_lineTransformer);
                textView.BackgroundRenderers.Add(_backgroundRenderer);
                textView.ElementGenerators.Add(_imageRenderer);
                textView.ElementGenerators.Add(_blockElementGenerator);
                textView.ElementGenerators.Add(_horizontalRuleRenderer);

                textView.LineSpacing = LineSpacing;
                SyncCaretToLineTransformer();
                textView.Redraw();
            }

            if (_headingMargin != null)
            {
                _headingMargin.LabelBrush = theme.HeadingColor;
                _headingMargin.InvalidateVisual();
            }
        }

        // ===== 文件操作 =====

        public void LoadFile(string filePath)
        {
            if (File.Exists(filePath))
            {
                DocumentPath = filePath;
                Editor.Text = File.ReadAllText(filePath);
            }
        }

        public void SaveFile(string filePath)
        {
            DocumentPath = filePath;
            File.WriteAllText(filePath, Editor.Text);
        }
    }
}

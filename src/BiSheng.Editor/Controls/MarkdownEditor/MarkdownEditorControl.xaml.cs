using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;

namespace BiSheng.Editor.Controls.MarkdownEditor
{
    /// <summary>对宿主公开 Markdown 编辑器的属性和事件，协调编辑器实例与模板部件的生命周期。</summary>
    public partial class MarkdownEditorControl : UserControl
    {
        private MarkdownEditorRendering? _rendering;
        private MarkdownFolding? _folding;
        private bool _enableHeadingFolding;
        private AutoHideScrollBar? _scrollBar;
        private MarkdownTheme _theme = MarkdownTheme.Light;
        private bool _applyingTheme;

        // ===== 依赖属性 =====

        public static readonly DependencyProperty ThemeProperty =
            DependencyProperty.Register(nameof(Theme), typeof(MarkdownTheme),
                typeof(MarkdownEditorControl),
                new PropertyMetadata(null, OnThemeChanged));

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

        /// <summary>首次加载前由依赖属性保存解析器，加载后由渲染组件更新图片来源。</summary>
        private static void OnImageResolverChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = (MarkdownEditorControl)d;
            control._rendering?.SetImageResolver((IImageResolver?)e.NewValue);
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
        public IEnumerable<MarkdownHeading> Headings => _rendering?.Model.Headings ?? Enumerable.Empty<MarkdownHeading>();

        /// <summary>标题或行结构变化时通知宿主，普通正文输入不会触发。</summary>
        public event Action? HeadingsChanged;

        /// <summary>是否启用标题折叠。默认关闭，首次加载前设置的值在初始化时生效。</summary>
        public bool EnableHeadingFolding
        {
            get => _enableHeadingFolding;
            set
            {
                if (_enableHeadingFolding == value)
                {
                    return;
                }

                _enableHeadingFolding = value;
                UpdateHeadingFolding();
            }
        }

        public TextEditor TextEditor => Editor;

        /// <summary>宿主在图片同步完成后通知编辑器，仅失效对应图片的预览和可见行。</summary>
        public void RefreshImage(string uri) => _rendering?.RefreshImage(uri);

        public string Text
        {
            get => Editor.Text ?? string.Empty;
            set
            {
                _rendering?.EndInteraction();
                _folding?.Reset();
                FindBar.Reset();
                Editor.Text = value;
            }
        }

        public MarkdownEditorControl()
        {
            InitializeComponent();
            // 默认画刷属于当前调度线程，不能放在所有控件共享的属性元数据中。
            SetCurrentValue(ThemeProperty, _theme);
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>正文与查找框共享查找快捷键，其他输入继续交给当前聚焦控件。</summary>
        /// <param name="e">当前按键事件，查找栏处理后标记为已处理。</param>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (!e.Handled && _rendering != null && FindBar.HandleKey(e.Key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
        }

        /// <summary>控件重新加入可视树时复用编辑器，刷新样式并绑定当前模板的滚动条。</summary>
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_rendering == null)
            {
                InitializeEditor();
            }

            ApplyEditorStyle();
            _scrollBar ??= AutoHideScrollBar.Attach(Editor);
        }

        /// <summary>释放模板相关订阅，保留文档模型和一次性注册的输入、渲染组件。</summary>
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _rendering?.EndInteraction();
            _scrollBar?.Dispose();
            _scrollBar = null;
        }

        /// <summary>只为当前编辑器实例初始化一次。宿主可以在首次加载后继续更换图片目录和解析器。</summary>
        private void InitializeEditor()
        {
            // 编辑行首空白时不应改变后续自动折行的缩进。
            Editor.Options.InheritWordWrapIndentation = false;
            // 图标模板由宿主可选提供，独立编辑器沿用自带的复选框。
            var taskTemplate = TryFindResource("Editor.TaskCheckBoxTemplate") as ControlTemplate
                ?? (ControlTemplate)Resources["TaskCheckBoxTemplate"];
            _rendering = new MarkdownEditorRendering(Editor, _theme, taskTemplate, ImageResolver);
            UpdateHeadingFolding();
            FindBar.Attach(Editor, offset => _folding?.Reveal(offset));

            var clipboard = new MarkdownEditorClipboard(Editor);
            var input = new MarkdownEditorInput(Editor, _rendering.Model,
                () => clipboard.TryPasteImage(ImageSaveDirectory, ImagePasted));
            Editor.TextArea.PreviewKeyDown += input.OnPreviewKeyDown;
            Editor.TextArea.TextEntering += input.Completion.OnTextEntering;
            DataObject.AddCopyingHandler(Editor.TextArea, clipboard.OnCopying);
            _rendering.Model.HeadingsChanged += () => HeadingsChanged?.Invoke();
            HeadingsChanged?.Invoke();
        }

        /// <summary>按需安装或卸载折叠组件，复用正文模型以保留大纲、选区和撤销记录。</summary>
        private void UpdateHeadingFolding()
        {
            if (_rendering == null)
            {
                return;
            }

            if (EnableHeadingFolding)
            {
                _folding ??= new MarkdownFolding(Editor, _rendering.Model);
            }
            else
            {
                _folding?.Dispose();
                _folding = null;
            }
        }

        // ===== 样式应用 =====

        private static void OnEditorStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MarkdownEditorControl control && control.IsLoaded && !control._applyingTheme)
            {
                control.ApplyEditorStyle();
            }
        }

        /// <summary>字体与行距同时影响编辑器布局和 Markdown 文字排版。</summary>
        private void ApplyEditorStyle()
        {
            Editor.FontFamily = EditorFontFamily;
            Editor.FontSize = EditorFontSize;

            // 行间距通过 TextView.LineSpacing 原生属性实现
            Editor.TextArea.TextView.LineSpacing = LineSpacing;

            // 更新主题字体引用
            _theme.BaseFontFamily = EditorFontFamily;
            _theme.BaseFontSize = EditorFontSize;

            _rendering?.Redraw();
        }

        // ===== 主题切换 =====

        private static void OnThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MarkdownEditorControl control && e.NewValue is MarkdownTheme theme)
            {
                control.ApplyTheme(theme);
            }
        }

        /// <summary>只更新主题引用，保留已解码预览、生成器顺序和光标状态。字体变更合并为一次重绘。</summary>
        private void ApplyTheme(MarkdownTheme theme)
        {
            _theme = theme;
            _rendering?.SetTheme(theme);
            FindBar.Background = theme.InlineCodeBackground;
            FindBar.Foreground = theme.TextColor;
            FindBar.BorderBrush = theme.CodeBlockBorder;
            FoldingMargin.SetFoldingMarkerBrush(Editor.TextArea, theme.QuoteTextColor);
            FoldingMargin.SetFoldingMarkerBackgroundBrush(Editor.TextArea, theme.BackgroundColor);
            FoldingMargin.SetSelectedFoldingMarkerBrush(Editor.TextArea, theme.LinkColor);
            FoldingMargin.SetSelectedFoldingMarkerBackgroundBrush(Editor.TextArea, theme.BackgroundColor);

            Editor.Background = theme.BackgroundColor;
            Editor.Foreground = theme.TextColor;
            Editor.TextArea.Caret.CaretBrush = theme.CaretColor;
            Editor.TextArea.TextView.LinkTextForegroundBrush = theme.LinkColor;

            _applyingTheme = true;
            try
            {
                if (theme.BaseFontFamily != null)
                {
                    SetCurrentValue(EditorFontFamilyProperty, theme.BaseFontFamily);
                }

                if (theme.BaseFontSize > 0)
                {
                    SetCurrentValue(EditorFontSizeProperty, theme.BaseFontSize);
                }
            }
            finally
            {
                _applyingTheme = false;
            }

            ApplyEditorStyle();
        }

        // ===== 文件操作 =====

        /// <summary>从已有文件加载正文并记录文档路径。</summary>
        public void LoadFile(string filePath)
        {
            if (File.Exists(filePath))
            {
                DocumentPath = filePath;
                Text = File.ReadAllText(filePath);
            }
        }

        /// <summary>将当前 Markdown 原文写入指定文件。</summary>
        public void SaveFile(string filePath)
        {
            DocumentPath = filePath;
            File.WriteAllText(filePath, Editor.Text);
        }
    }
}

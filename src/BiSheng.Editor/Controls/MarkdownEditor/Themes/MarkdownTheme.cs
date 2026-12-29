using System.Windows;
using System.Windows.Media;

namespace BiSheng.Editor.Controls.MarkdownEditor.Themes
{
    /// <summary>
    /// Markdown 渲染样式主题
    /// </summary>
    public class MarkdownTheme
    {
        // 基础字体
        public FontFamily BaseFontFamily { get; set; } = new FontFamily("Segoe UI, Microsoft YaHei");
        public FontFamily CodeFontFamily { get; set; } = new FontFamily("Cascadia Code, Consolas");
        public double BaseFontSize { get; set; } = 14.0;

        // 基础颜色
        public Brush TextColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x27, 0x37, 0x4B));
        public Brush BackgroundColor { get; set; } = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));

        // 标题样式
        public double Heading1FontSize { get; set; } = 28.0;
        public double Heading2FontSize { get; set; } = 24.0;
        public double Heading3FontSize { get; set; } = 20.0;
        public double Heading4FontSize { get; set; } = 18.0;
        public double Heading5FontSize { get; set; } = 16.0;
        public double Heading6FontSize { get; set; } = 14.0;
        public Brush HeadingColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x18, 0x28, 0x3E));

        // 代码块
        public Brush InlineCodeBackground { get; set; } = new SolidColorBrush(Color.FromRgb(0xF3, 0xF6, 0xFA));
        public Brush InlineCodeForeground { get; set; } = new SolidColorBrush(Color.FromRgb(0x22, 0x5F, 0xAA));
        public Brush CodeBlockBackground { get; set; } = new SolidColorBrush(Color.FromRgb(0xF9, 0xFA, 0xFC));
        public Brush CodeBlockBorder { get; set; } = new SolidColorBrush(Color.FromRgb(0xD9, 0xE2, 0xEE));

        // 引用块
        public Brush QuoteBorderColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x22, 0x5F, 0xAA));
        public Brush QuoteTextColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x2B, 0x51, 0x83));
        public Brush QuoteBackground { get; set; } = new SolidColorBrush(Color.FromRgb(0xEF, 0xF5, 0xFD));

        // 链接
        public Brush LinkColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x22, 0x5F, 0xAA));

        // 分割线
        public Brush HorizontalRuleColor { get; set; } = new SolidColorBrush(Color.FromRgb(0xD9, 0xE2, 0xEE));

        // 光标
        public Brush CaretColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x27, 0x37, 0x4B));

        // 列表
        public Brush BulletColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x22, 0x5F, 0xAA));

        /// <summary>
        /// 默认浅色主题
        /// </summary>
        public static MarkdownTheme Light => new MarkdownTheme();

        /// <summary>
        /// 深色主题
        /// </summary>
        public static MarkdownTheme Dark => new MarkdownTheme
        {
            TextColor = new SolidColorBrush(Color.FromRgb(0xDB, 0xDD, 0xE1)),
            BackgroundColor = new SolidColorBrush(Color.FromRgb(0x21, 0x23, 0x27)),
            HeadingColor = new SolidColorBrush(Color.FromRgb(0xF5, 0xF1, 0xE9)),
            InlineCodeBackground = new SolidColorBrush(Color.FromRgb(0x2B, 0x2E, 0x34)),
            InlineCodeForeground = new SolidColorBrush(Color.FromRgb(0xE3, 0xB8, 0x80)),
            CodeBlockBackground = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x24)),
            CodeBlockBorder = new SolidColorBrush(Color.FromRgb(0x39, 0x3D, 0x44)),
            QuoteBorderColor = new SolidColorBrush(Color.FromRgb(0xE3, 0xB8, 0x80)),
            QuoteTextColor = new SolidColorBrush(Color.FromRgb(0xE7, 0xC6, 0x97)),
            QuoteBackground = new SolidColorBrush(Color.FromRgb(0x30, 0x2D, 0x2B)),
            HorizontalRuleColor = new SolidColorBrush(Color.FromRgb(0x39, 0x3D, 0x44)),
            BulletColor = new SolidColorBrush(Color.FromRgb(0xE3, 0xB8, 0x80)),
            LinkColor = new SolidColorBrush(Color.FromRgb(0xE3, 0xB8, 0x80)),
            CaretColor = new SolidColorBrush(Color.FromRgb(0xDB, 0xDD, 0xE1)),
        };

        /// <summary>
        /// Latte 暖色调主题：咖啡/琥珀色暖色配色
        /// </summary>
        public static MarkdownTheme Latte => new MarkdownTheme
        {
            TextColor = new SolidColorBrush(Color.FromRgb(0x42, 0x36, 0x2B)),
            BackgroundColor = new SolidColorBrush(Color.FromRgb(0xFF, 0xFC, 0xF8)),
            HeadingColor = new SolidColorBrush(Color.FromRgb(0x30, 0x24, 0x1A)),
            InlineCodeBackground = new SolidColorBrush(Color.FromRgb(0xF4, 0xEB, 0xDF)),
            InlineCodeForeground = new SolidColorBrush(Color.FromRgb(0x85, 0x56, 0x2F)),
            CodeBlockBackground = new SolidColorBrush(Color.FromRgb(0xFB, 0xF7, 0xF0)),
            CodeBlockBorder = new SolidColorBrush(Color.FromRgb(0xE1, 0xD5, 0xC5)),
            QuoteBorderColor = new SolidColorBrush(Color.FromRgb(0x85, 0x56, 0x2F)),
            QuoteTextColor = new SolidColorBrush(Color.FromRgb(0x69, 0x47, 0x2C)),
            QuoteBackground = new SolidColorBrush(Color.FromRgb(0xF6, 0xEE, 0xE3)),
            LinkColor = new SolidColorBrush(Color.FromRgb(0x85, 0x56, 0x2F)),
            HorizontalRuleColor = new SolidColorBrush(Color.FromRgb(0xE1, 0xD5, 0xC5)),
            BulletColor = new SolidColorBrush(Color.FromRgb(0x85, 0x56, 0x2F)),
            CaretColor = new SolidColorBrush(Color.FromRgb(0x42, 0x36, 0x2B)),
        };
    }
}

using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;

namespace BiSheng.Editor.Rendering;

/// <summary>从当前主题派生表格交互颜色，每次切换主题计算一次，供所有可见行复用。</summary>
internal sealed record MarkdownTablePalette(Brush BodyLink, Brush HeaderLink, Brush RowHover, Brush ScrollThumb)
{
    private const double LinkContrast = 4.5;
    private const double ThumbContrast = 3;
    private const double RowHoverTint = 0.08;

    /// <summary>按合成后的背景检查纯色画刷，背景无法确定时沿用主题画刷。</summary>
    internal static MarkdownTablePalette FromTheme(MarkdownTheme theme)
    {
        if (theme.BackgroundColor is not SolidColorBrush { Color.A: 255, Opacity: 1 } surface)
        {
            return new(theme.LinkColor, theme.LinkColor, theme.CodeBlockBackground, theme.QuoteBorderColor);
        }

        Color page = surface.Color;
        Color tint = theme.TextColor is SolidColorBrush ink ? Composite(ink, page) : page;
        if (tint == page)
        {
            tint = Luminance(page) > 0.5 ? Colors.Black : Colors.White;
        }

        Color hover = Blend(page, tint, RowHoverTint);
        var bodyLink = ReadableBrush(theme.LinkColor, page, hover, LinkContrast);
        if (theme.InlineCodeBackground is not SolidColorBrush track)
        {
            return new(bodyLink, theme.LinkColor, MakeBrush(hover), theme.QuoteBorderColor);
        }

        // 表头和轨道的画刷沿用主题。半透明轨道需要同时考虑普通行和悬停行的底色。
        Color header = Composite(track, page);
        var headerLink = ReadableBrush(theme.LinkColor, header, header, LinkContrast);
        var thumb = ReadableBrush(theme.QuoteBorderColor, header, Composite(track, hover), ThumbContrast);
        return new(bodyLink, headerLink, MakeBrush(hover), thumb);
    }

    /// <summary>优先保留原画刷；需要修正时只混入达到目标所需的明暗色，尽量保留主题色相。</summary>
    private static Brush ReadableBrush(Brush brush, Color first, Color second, double target)
    {
        if (brush is not SolidColorBrush solid || Contrast(Composite(solid, first), first) >= target
            && Contrast(Composite(solid, second), second) >= target)
        {
            return brush;
        }

        Color color = solid.Color;
        double dark = MinimumContrast(Colors.Black);
        double light = MinimumContrast(Colors.White);
        Color endpoint = dark >= light ? Colors.Black : Colors.White;
        // 求沿当前色到目标亮度的最小混合量，避免把主题强调色直接换成黑白。
        double lower = 0;
        double upper = 1;
        for (int i = 0; i < 8; i++)
        {
            double middle = (lower + upper) / 2;
            if (MinimumContrast(Blend(color, endpoint, middle)) >= target)
            {
                upper = middle;
            }
            else
            {
                lower = middle;
            }
        }

        return MakeBrush(Blend(color, endpoint, upper));

        double MinimumContrast(Color candidate) => Math.Min(Contrast(candidate, first), Contrast(candidate, second));
    }

    /// <summary>先把主题画刷的透明度叠到底色，比较屏幕上实际显示的颜色。</summary>
    private static Color Composite(SolidColorBrush brush, Color background)
        => Blend(background, brush.Color, brush.Color.A / 255.0 * brush.Opacity);

    private static Color Blend(Color from, Color to, double amount)
    {
        return Color.FromRgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));

        byte Mix(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
    }

    /// <summary>在线性光空间计算 sRGB 相对亮度，再比较前景与背景的对比度。</summary>
    private static double Luminance(Color color) => 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;

    private static double Contrast(Color foreground, Color background)
    {
        double fg = Luminance(foreground);
        double bg = Luminance(background);
        return (Math.Max(fg, bg) + 0.05) / (Math.Min(fg, bg) + 0.05);
    }

    /// <summary>派生颜色不可变，在视觉行重建时安全共享画刷。</summary>
    private static SolidColorBrush MakeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

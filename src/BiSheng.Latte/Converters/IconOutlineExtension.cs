using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace BiSheng.Latte.Converters;

/// <summary>把字体图标转换为可共享的轮廓，供直接使用 DrawingContext 的控件绘制。</summary>
[MarkupExtensionReturnType(typeof(Geometry))]
public sealed class IconOutlineExtension : MarkupExtension
{
    /// <summary>应用中嵌入的图标字体。</summary>
    public FontFamily? FontFamily { get; set; }

    /// <summary>图标资源中定义的单个字符。</summary>
    public string? Glyph { get; set; }

    /// <summary>由资源字典缓存结果，避免每个折叠标记在重绘时重复解析字体。</summary>
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (FontFamily == null || Glyph?.Length != 1)
        {
            return Geometry.Empty;
        }

        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!typeface.TryGetGlyphTypeface(out var font)
            || !font.CharacterToGlyphMap.TryGetValue(Glyph[0], out ushort index) || index == 0)
        {
            return Geometry.Empty;
        }

        var outline = font.GetGlyphOutline(index, 1024, 1024);
        outline.Freeze();
        return outline;
    }
}

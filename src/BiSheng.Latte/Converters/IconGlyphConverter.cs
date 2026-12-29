using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BiSheng.Latte.Converters;

/// <summary>将连接状态或窗口操作名解析为与静态按钮共用的 iconfont 字形。</summary>
public sealed class IconGlyphConverter : IValueConverter
{
    /// <summary>在视图绑定时查找资源，避免后台同步任务访问 UI 资源字典。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value == null || value == DependencyProperty.UnsetValue)
        {
            return string.Empty;
        }

        return Application.Current?.TryFindResource($"Icon.{value}") as string ?? string.Empty;
    }

    /// <summary>图标仅支持单向显示。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace BiSheng.Editor.Rendering;

/// <summary>复用已解码的预览位图，缩放时不再次访问本地路径、网络或同步服务。</summary>
internal partial class ImageZoomWindow : Window
{
    private readonly BitmapSource _source;
    private bool _fit = true;
    internal double Scale { get; private set; } = 1;

    internal ImageZoomWindow(BitmapSource source)
    {
        _source = source;
        InitializeComponent();
        Preview.Source = source;
        ApplyScale(1);
    }

    /// <summary>手动缩放限制在 5% 至 800%，缩放中心尽量维持在当前视口中心。</summary>
    internal void SetZoom(double scale)
    {
        _fit = false;
        double x = Viewport.ViewportWidth / 2;
        double y = Viewport.ViewportHeight / 2;
        // 图像小于视口时居中显示，放大前先去掉两侧留白。
        double centerX = (Viewport.HorizontalOffset + Math.Min(x, Preview.Width / 2)) / Scale;
        double centerY = (Viewport.VerticalOffset + Math.Min(y, Preview.Height / 2)) / Scale;
        ApplyScale(Math.Clamp(scale, 0.05, 8));
        Viewport.ScrollToHorizontalOffset(centerX * Scale - x);
        Viewport.ScrollToVerticalOffset(centerY * Scale - y);
    }

    /// <summary>使用位图像素尺寸作为 100% 的基准，不受图片文件中打印 DPI 的影响。</summary>
    private void ApplyScale(double scale)
    {
        Scale = scale;
        Preview.Width = _source.PixelWidth * scale;
        Preview.Height = _source.PixelHeight * scale;
        Percentage.Text = scale.ToString("P0");
    }

    /// <summary>适应窗口只缩小大图，给四周留出空隙。</summary>
    private void FitToWindow(object sender, RoutedEventArgs e)
    {
        _fit = true;
        double width = Math.Max(1, Viewport.ActualWidth - 24);
        double height = Math.Max(1, Viewport.ActualHeight - 24);
        ApplyScale(Math.Min(1, Math.Min(width / _source.PixelWidth, height / _source.PixelHeight)));
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fit)
        {
            FitToWindow(sender, e);
        }
    }

    private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetZoom(Scale * (e.Delta > 0 ? 1.25 : 0.8));
            e.Handled = true;
        }
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => SetZoom(Scale * 1.25);
    private void ZoomOut(object sender, RoutedEventArgs e) => SetZoom(Scale * 0.8);
    private void ResetZoom(object sender, RoutedEventArgs e) => SetZoom(1);
    private void ClosePreview(object sender, RoutedEventArgs e) => Close();
}

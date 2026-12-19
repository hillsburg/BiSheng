using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>仅在鼠标滚轮滚动时显示竖向滚动条。每次挂载绑定当前模板，卸载时释放定时器和事件。</summary>
internal sealed class AutoHideScrollBar : IDisposable
{
    private const int FadeMilliseconds = 300;
    private const int HideDelayMilliseconds = 1200;
    private readonly ScrollViewer _viewer;
    private readonly ScrollBar _bar;
    private readonly double _originalOpacity;
    private readonly DispatcherTimer _timer;
    private bool _isMouseWheel;

    private AutoHideScrollBar(ScrollViewer viewer, ScrollBar bar)
    {
        _viewer = viewer;
        _bar = bar;
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
        {
            Interval = TimeSpan.FromMilliseconds(HideDelayMilliseconds)
        };
        _timer.Tick += OnTimerTick;
        _originalOpacity = bar.Opacity;
        _bar.SetCurrentValue(UIElement.OpacityProperty, 0.0);
        _viewer.PreviewMouseWheel += OnMouseWheel;
        _viewer.ScrollChanged += OnScrollChanged;
        _viewer.MouseLeave += OnMouseLeave;
    }

    /// <summary>缺少标准模板部件时保留控件默认滚动行为，无需创建定时器。</summary>
    internal static AutoHideScrollBar? Attach(TextEditor editor)
    {
        if (editor.Template?.FindName("PART_ScrollViewer", editor) is not ScrollViewer viewer)
        {
            return null;
        }

        viewer.ApplyTemplate();
        if (viewer.Template?.FindName("PART_VerticalScrollBar", viewer) is not ScrollBar bar)
        {
            return null;
        }

        return new AutoHideScrollBar(viewer, bar);
    }

    /// <summary>卸载时停止尚未结束的淡出动画，避免旧模板持有事件订阅。</summary>
    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _viewer.PreviewMouseWheel -= OnMouseWheel;
        _viewer.ScrollChanged -= OnScrollChanged;
        _viewer.MouseLeave -= OnMouseLeave;
        _bar.BeginAnimation(UIElement.OpacityProperty, null);
        _bar.SetCurrentValue(UIElement.OpacityProperty, _originalOpacity);
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _isMouseWheel = true;
    }

    /// <summary>滚轮和滚动通知分开发生，键盘定位和光标移动不应唤起滚动条。</summary>
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_viewer.ScrollableHeight <= 0)
        {
            AnimateOpacity(0);
        }
        else if (_isMouseWheel)
        {
            AnimateOpacity(1);
            RestartTimer();
        }

        _isMouseWheel = false;
    }

    private void OnMouseLeave(object sender, MouseEventArgs e) => RestartTimer();

    private void RestartTimer()
    {
        _timer.Stop();
        _timer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        AnimateOpacity(0);
    }

    /// <summary>以当前透明度作为起点，避免快速连续滚动时跳变。</summary>
    private void AnimateOpacity(double target)
    {
        double current = _bar.Opacity;
        if (Math.Abs(current - target) < 0.01)
        {
            return;
        }

        var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(FadeMilliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        _bar.BeginAnimation(UIElement.OpacityProperty, animation);
    }
}

using System.Windows;
using System.Windows.Threading;
using BiSheng.Client.Core.Platform;

namespace BiSheng.Latte.Platform;

/// <summary>
/// WPF 实现的 UI 调度器：投递到 <see cref="Application.Current"/> 的 Dispatcher。
/// Application 尚未创建（如部分单元测试）时视为无 UI 线程，直接在调用线程执行。
/// </summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher? _dispatcher;

    /// <summary>生产环境始终使用当前 WPF Application 的调度器。</summary>
    public WpfUiDispatcher()
    {
    }

    /// <summary>测试专用：绑定带消息泵的调度器，不依赖进程级 Application。</summary>
    internal WpfUiDispatcher(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }
    /// <inheritdoc />
    public bool CheckAccess()
    {
        var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
        return dispatcher == null || dispatcher.CheckAccess();
    }

    /// <inheritdoc />
    public void Post(Action action)
    {
        var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    /// <inheritdoc />
    public void Send(Action action, TimeSpan timeout)
    {
        var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            action();
            return;
        }

        // 非 UI 的 STA（如 xUnit StaFact）若 Invoke 到“建在其他线程且无消息泵”的 Dispatcher 会死锁。
        // 生产后台投递一般为 MTA，仍走同步 Invoke；带超时避免 CI 永久挂起。
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            action();
            return;
        }

        dispatcher.Invoke(action, DispatcherPriority.Send, CancellationToken.None, timeout);
    }
}

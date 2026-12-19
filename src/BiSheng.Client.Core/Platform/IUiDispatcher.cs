namespace BiSheng.Client.Core.Platform;

/// <summary>
/// UI 线程调度抽象：核心库在后台线程（同步、SignalR 回调）产生的展示层通知，
/// 须经此接口投递到宿主 UI 线程，核心库本身不感知 WPF / MAUI 等具体框架。
/// </summary>
public interface IUiDispatcher
{
    /// <summary>当前线程是否可直接访问 UI（无 UI 线程的宿主应始终返回 true）</summary>
    bool CheckAccess();

    /// <summary>异步投递到 UI 线程，低优先级执行，不等待完成</summary>
    /// <param name="action">待执行的展示层回调</param>
    void Post(Action action);

    /// <summary>
    /// 同步投递到 UI 线程并等待执行完毕。
    /// 实现方须遵守 <paramref name="timeout"/>，避免 UI 线程无消息泵时调用方永久阻塞。
    /// </summary>
    /// <param name="action">待执行的展示层回调</param>
    /// <param name="timeout">最长等待时间</param>
    void Send(Action action, TimeSpan timeout);
}

namespace BiSheng.Client.Core.Platform;

/// <summary>
/// 直接在调用线程执行的调度器：用于无 UI 线程的宿主（单元测试、后台任务）。
/// </summary>
public sealed class InlineUiDispatcher : IUiDispatcher
{
    /// <summary>共享实例（无状态）</summary>
    public static InlineUiDispatcher Instance { get; } = new();

    /// <inheritdoc />
    public bool CheckAccess() => true;

    /// <inheritdoc />
    public void Post(Action action) => action();

    /// <inheritdoc />
    public void Send(Action action, TimeSpan timeout) => action();
}

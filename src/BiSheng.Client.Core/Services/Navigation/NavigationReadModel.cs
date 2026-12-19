using BiSheng.Client.Core.Platform;

namespace BiSheng.Client.Core.Services.Navigation;

/// <summary>内存导航读模型：Sync 层、本地 CRUD 与展示层的唯一边界</summary>
public sealed class NavigationReadModel : INavigationReadModel
{
    /// <summary>展示层投递目标：订阅者（导航 VM）只能在 UI 线程上被调用</summary>
    private readonly IUiDispatcher _uiDispatcher;

    /// <summary>构造读模型</summary>
    /// <param name="uiDispatcher">宿主 UI 调度器；为 null 时在调用线程直接通知（测试 / 无 UI 宿主）</param>
    public NavigationReadModel(IUiDispatcher? uiDispatcher = null)
    {
        _uiDispatcher = uiDispatcher ?? InlineUiDispatcher.Instance;
    }

    /// <inheritdoc />
    public event Action<NavigationProjectionUpdate>? Changed;

    /// <inheritdoc />
    public void Publish(NavigationProjectionUpdate update, bool waitForPresentation = false)
    {
        if (_uiDispatcher.CheckAccess())
        {
            Changed?.Invoke(update);
            return;
        }

        if (waitForPresentation)
        {
            // 同步投递带超时：UI 线程无消息泵（测试或关闭阶段）时避免后台线程永久挂起
            _uiDispatcher.Send(() => Changed?.Invoke(update), TimeSpan.FromSeconds(30));
            return;
        }

        _uiDispatcher.Post(() => Changed?.Invoke(update));
    }
}

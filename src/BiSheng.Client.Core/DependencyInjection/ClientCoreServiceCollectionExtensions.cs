using BiSheng.Client.Core.Data;
using BiSheng.Client.Core.Models;
using BiSheng.Client.Core.Platform;
using BiSheng.Client.Core.Services;
using BiSheng.Client.Core.Services.Navigation;
using BiSheng.Client.Core.Services.Search;
using Microsoft.Extensions.DependencyInjection;

namespace BiSheng.Client.Core.DependencyInjection;

/// <summary>客户端核心服务依赖注入（与 UI 框架无关的部分）</summary>
public static class ClientCoreServiceCollectionExtensions
{
    /// <summary>
    /// 注册客户端核心服务图（单例）。
    /// 宿主还必须自行注册 <see cref="ISecretProtector"/> 与 <see cref="IUiDispatcher"/>：
    /// 缺少前者时容器 ValidateOnBuild 即失败，缺少后者时首次解析导航读模型失败。
    /// 这是有意为之，避免凭据以明文落盘或在错误线程更新 UI。
    /// </summary>
    public static IServiceCollection AddBiShengClientCore(this IServiceCollection services)
    {
        services.AddSingleton<ILocalDbContextFactory, LocalDbContextFactory>();
        services.AddSingleton<Func<LocalDbContext>>(sp =>
            sp.GetRequiredService<ILocalDbContextFactory>().Create);

        services.AddSingleton<AuthService>();
        services.AddSingleton<ApiClient>();
        services.AddSingleton<SignalRService>();
        services.AddSingleton(_ => SyncSettings.Load());

        services.AddSingleton<LocalEditJournalService>();
        services.AddSingleton<SyncConflictCleanupService>();
        services.AddSingleton<LocalChangeTracker>();

        services.AddSingleton<INavigationReadModel>(sp =>
            new NavigationReadModel(sp.GetRequiredService<IUiDispatcher>()));
        services.AddSingleton<INavigationMutationPublisher, NavigationMutationPublisher>();
        services.AddSingleton<INavigationLayoutMode, NavigationLayoutContext>();
        services.AddSingleton<INavigationFilterState, NavigationFilterState>();
        services.AddSingleton<NavigationFilterBridge>();

        services.AddSingleton<SyncService>();
        services.AddSingleton<ImageStorageService>();
        services.AddSingleton<ImageSyncService>();
        services.AddSingleton<NoteRevisionService>();
        services.AddSingleton<TrashService>();
        services.AddSingleton<INoteContentSearchService, NoteContentSearchService>();

        return services;
    }
}

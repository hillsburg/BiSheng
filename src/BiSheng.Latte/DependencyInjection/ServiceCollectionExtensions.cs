using BiSheng.Client.Core.DependencyInjection;
using BiSheng.Client.Core.Platform;
using BiSheng.Latte.Platform;
using BiSheng.Latte.Services;
using BiSheng.Latte.Services.Navigation;
using BiSheng.Latte.Services.Shell;
using BiSheng.Latte.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace BiSheng.Latte.DependencyInjection;

/// <summary>BiSheng Latte 客户端依赖注入</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>注册 Latte 应用服务图（单例组合根）</summary>
    public static IServiceCollection AddBiShengLatte(this IServiceCollection services)
    {
        // 跨平台核心：本地库、同步、鉴权、搜索、导航读模型等
        services.AddBiShengClientCore();

        // Windows 平台适配：DPAPI 凭据加密、WPF Dispatcher
        services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();

        // 桌面专有服务
        services.AddSingleton<AppUpdateService>();
        services.AddSingleton<WebView2PdfExportHost>();
        services.AddSingleton<ExportService>();
        services.AddSingleton<IDialogNavigationService, DialogNavigationService>();

        // 展示层
        services.AddSingleton<NavigationViewModel>();
        services.AddSingleton<FolderTreeViewModel>();
        services.AddSingleton<NoteListViewModel>();
        services.AddSingleton<EditorViewModel>();
        services.AddSingleton<IEditorSessionService, EditorSessionService>();
        services.AddSingleton<INavigationStore, NavigationStore>();
        services.AddSingleton<INavigationPresentationCoordinator, NavigationPresentationCoordinator>();
        services.AddSingleton<MainViewModel>();

        return services;
    }
}

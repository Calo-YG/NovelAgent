using Microsoft.Extensions.DependencyInjection;
using NovelAgent.Components;

namespace NovelAgent.Services;

/// <summary>
/// 依赖注入组合根：集中注册工作台用到的持久化存储、业务服务与界面状态。
/// </summary>
public static class StudioServiceCollectionExtensions
{
    /// <summary>注册墨语工作台的全部依赖；默认使用本机用户数据目录，可传入 StudioOptions 指向临时目录。</summary>
    public static IServiceCollection AddNovelStudio(this IServiceCollection services, StudioOptions? options = null)
    {
        var opt = options ?? new StudioOptions();
        services.AddSingleton(opt);

        // ---- 持久化存储 ----
        services.AddSingleton(_ => new AppConfigStore(opt.ConfigPath));
        services.AddSingleton(_ => new BookWorkspaceStore(opt.BooksDir));
        services.AddSingleton(_ => new WritingStatsStore(opt.StatsPath));
        services.AddSingleton(_ => new SessionHistoryStore(opt.SessionsDir));

        // ---- 业务服务 ----
        services.AddSingleton<ChapterFileService>();
        services.AddSingleton<MemoryStore>();
        services.AddSingleton<ChatSessionStore>();
        services.AddSingleton<LlmService>();
        services.AddSingleton<NovelPipeline>();
        services.AddSingleton<StyleTrainingService>();
        services.AddSingleton<BookDeconstructionService>();
        services.AddSingleton<SelfCheckService>();
        services.AddSingleton(_ => new WebBookExploreService());
        services.AddSingleton<McpToolService>();
        services.AddSingleton<ChatAgentService>();
        services.AddSingleton(sp => new SkillRegistry(
            sp.GetRequiredService<BookWorkspaceStore>(), opt.BuiltInSkillsDir, opt.UserSkillsDir));
        services.AddSingleton<BookSearchService>();
        services.AddSingleton<BookOverviewFactory>();
        services.AddSingleton<BookExportService>();
        services.AddSingleton<ChapterFilterService>();
        services.AddSingleton<WorkspaceLayout>();

        // ---- 界面状态（共享单例） ----
        services.AddSingleton<StudioState>();
        return services;
    }

    /// <summary>按给定配置构建工作台的服务容器。</summary>
    public static ServiceProvider BuildStudioProvider(StudioOptions? options = null)
        => new ServiceCollection().AddNovelStudio(options).BuildServiceProvider();
}

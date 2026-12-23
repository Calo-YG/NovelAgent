using System.IO;

namespace NovelAgent.Services;

/// <summary>工作台各服务使用的路径配置：默认指向本机用户数据目录，自测或隔离运行时可指向临时目录。</summary>
public sealed class StudioOptions
{
    public string ConfigPath { get; init; } = AppPaths.ConfigFile;
    public string StatsPath { get; init; } = AppPaths.StatsFile;
    public string BooksDir { get; init; } = AppPaths.BooksDir;
    public string SessionsDir { get; init; } = AppPaths.SessionsDir;
    public string UserSkillsDir { get; init; } = AppPaths.UserSkillsDir;
    public string BuiltInSkillsDir { get; init; } = AppPaths.BuiltInSkillsDir;
    public string ExportDir { get; init; } = AppPaths.ExportDir;

    /// <summary>以指定根目录为基准生成一套隔离路径。</summary>
    public static StudioOptions ForRoot(string root) => new()
    {
        ConfigPath = Path.Combine(root, "config.json"),
        StatsPath = Path.Combine(root, "stats.json"),
        BooksDir = Path.Combine(root, "books"),
        SessionsDir = Path.Combine(root, "sessions"),
        UserSkillsDir = Path.Combine(root, "skills"),
        BuiltInSkillsDir = AppPaths.BuiltInSkillsDir,
        ExportDir = Path.Combine(root, "exports"),
    };
}

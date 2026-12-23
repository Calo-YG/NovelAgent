using System;
using System.Collections.Generic;
using System.Linq;

namespace NovelAgent.Models;

public enum LlmProvider
{
    OpenAiCompatible,
    Anthropic,
    Mock,
}

/// <summary>单个模型 API 配置档案（一个提供方 + 一组地址/密钥/模型参数）。</summary>
public sealed class LlmConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public LlmProvider Provider { get; set; } = LlmProvider.OpenAiCompatible;
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-4o-mini";
    public double Temperature { get; set; } = 0.8;
    public int MaxTokens { get; set; } = 4096;
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>启用推理模型的思考过程（按角色自动分配思考强度）。</summary>
    public bool EnableReasoning { get; set; }

    /// <summary>思考强度：low / medium / high。</summary>
    public string ReasoningEffort { get; set; } = "medium";

    /// <summary>请求失败时的最大重试次数。</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>提示缓存保留策略（留空使用提供方默认）。</summary>
    public string CacheRetention { get; set; } = "";

    /// <summary>内置模型目录中的提供方 Id（例如 deepseek / openai / anthropic），留空则自动识别。</summary>
    public string CatalogProvider { get; set; } = "";

    /// <summary>上下文窗口覆盖值（0 表示使用模型目录或默认值）。</summary>
    public int ContextWindow { get; set; }

    /// <summary>未填 API Key 且不是本地接口时，自动退回离线 Mock 模式。</summary>
    public bool IsMock => Provider == LlmProvider.Mock
        || (string.IsNullOrWhiteSpace(ApiKey) && !LlmPresets.IsLocalEndpoint(BaseUrl));

    public LlmConfig Clone() => (LlmConfig)MemberwiseClone();
}

public sealed class AppConfig
{
    /// <summary>旧版单模型字段：始终指向当前启用的配置档案，保持向后兼容。</summary>
    public LlmConfig Llm { get; set; } = new();

    /// <summary>多模型 API 配置档案列表。</summary>
    public List<LlmConfig> Profiles { get; set; } = new();

    /// <summary>当前启用的配置档案 Id。</summary>
    public string ActiveProfileId { get; set; } = "";

    public string Theme { get; set; } = "light";
    public string LastBookId { get; set; } = "";
    public string WorkspaceRoot { get; set; } = "";

    /// <summary>书本默认保存根目录；留空表示使用默认用户数据目录下的 books 文件夹。</summary>
    public string BooksRoot { get; set; } = "";
    public bool AutoMemoryExtract { get; set; } = true;
    public bool AutoValidate { get; set; } = true;

    /// <summary>关闭主窗口时最小化到系统托盘，而不是退出程序。</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>会话任务完成时弹出通知提醒（应用内 Toast + 系统通知）。</summary>
    public bool NotifyOnTaskComplete { get; set; } = true;

    /// <summary>人物自生长：记忆抽取时记录人物性格/说话方式/行为模式的渐进变化，并注入写作与审校上下文。</summary>
    public bool CharacterSelfGrowth { get; set; } = true;

    /// <summary>外部 MCP 服务列表（stdio / streamable-http），启用的服务会向对话 Agent 提供工具。</summary>
    public List<McpServerConfig> McpServers { get; set; } = new();

    /// <summary>创作台三栏宽度百分比（章节栏 / 正文区 / 会话区）。</summary>
    public List<double> WorkspaceSizes { get; set; } = new();

    /// <summary>当前生效的模型配置（找不到档案时回退到 Llm）。</summary>
    public LlmConfig ActiveLlm => Profiles.FirstOrDefault(p => p.Id == ActiveProfileId) ?? Llm;

    /// <summary>补齐配置档案、迁移旧版单模型配置，并让 Llm 指向当前启用的档案。</summary>
    public void Normalize()
    {
        Llm ??= new LlmConfig();
        Profiles ??= new List<LlmConfig>();
        McpServers ??= new List<McpServerConfig>();

        foreach (var p in Profiles) EnsureIdentity(p);

        if (Profiles.Count == 0)
        {
            var migrated = Llm.Clone();
            EnsureIdentity(migrated);
            Profiles.Add(migrated);
            ActiveProfileId = migrated.Id;
        }

        var active = Profiles.FirstOrDefault(p => p.Id == ActiveProfileId);
        if (active is null)
        {
            active = Profiles[0];
            ActiveProfileId = active.Id;
        }

        Llm = active;

        if (WorkspaceSizes is null || WorkspaceSizes.Count != 3 || WorkspaceSizes.Any(v => v <= 0))
            WorkspaceSizes = new List<double> { 13, 51, 36 };
    }

    static void EnsureIdentity(LlmConfig p)
    {
        if (string.IsNullOrWhiteSpace(p.Id)) p.Id = "llm_" + Guid.NewGuid().ToString("N").Substring(0, 10);
        if (string.IsNullOrWhiteSpace(p.Name)) p.Name = LlmPresets.GuessName(p);
    }
}

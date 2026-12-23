using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using NovelAgent.Models;
using Pi.Ai.Api;
using Pi.Ai.Models;
using Pi.Ai.Providers;
using Pi.Ai.Types;

namespace NovelAgent.Services;

public sealed class CatalogProviderInfo
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public string BaseUrl { get; init; } = "";
    public IReadOnlyList<CatalogModelInfo> Models { get; init; } = Array.Empty<CatalogModelInfo>();
}

public sealed class CatalogModelInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Reasoning { get; init; }
    public long ContextWindow { get; init; }
    public long MaxTokens { get; init; }
    public double InputCost { get; init; }
    public double OutputCost { get; init; }
}

/// <summary>
/// 基于 Pi.NET 内置模型目录（43 个提供方）的模型解析服务：
/// 为配置档案补齐上下文窗口、思考能力、费用与兼容参数，并创建对应的 Pi.Ai 提供方实例。
/// </summary>
public static class ModelCatalog
{
    static readonly Lazy<IReadOnlyList<CatalogProviderInfo>> LazyProviders = new(BuildProviders);

    public static IReadOnlyList<CatalogProviderInfo> Providers => LazyProviders.Value;

    public static CatalogProviderInfo? FindProvider(string? id)
        => string.IsNullOrWhiteSpace(id) ? null : Providers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    static IReadOnlyList<CatalogProviderInfo> BuildProviders()
    {
        var list = new List<CatalogProviderInfo>();
        foreach (string pid in All.GetBuiltinProviders())
        {
            try
            {
                var models = All.GetBuiltinModels(pid);
                if (models is null || models.Count == 0) continue;
                var infos = models
                    .OrderByDescending(m => m.Rank)
                    .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(m => new CatalogModelInfo
                    {
                        Id = m.Id,
                        Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name,
                        Reasoning = m.Reasoning,
                        ContextWindow = m.ContextWindow,
                        MaxTokens = m.MaxTokens,
                        InputCost = m.Cost?.Input ?? 0,
                        OutputCost = m.Cost?.Output ?? 0,
                    })
                    .ToList();
                list.Add(new CatalogProviderInfo
                {
                    Id = pid,
                    Label = ProviderLabel(pid),
                    BaseUrl = models[0].BaseUrl ?? "",
                    Models = infos,
                });
            }
            catch
            {
                // 单个提供方目录损坏时跳过，不影响其余目录。
            }
        }
        return list;
    }

    public static string ProviderLabel(string id)
    {
        string key = (id ?? "").Trim().ToLowerInvariant();
        return key switch
        {
            "openai" => "OpenAI",
            "anthropic" => "Anthropic",
            "deepseek" => "DeepSeek",
            "google" => "Google Gemini",
            "google-vertex" => "Google Vertex",
            "openrouter" => "OpenRouter",
            "moonshot-ai" => "Moonshot AI",
            "moonshot-ai-cn" => "月之暗面 Kimi",
            "kimi-coding" => "Kimi Coding",
            "qwen-token-plan" => "通义千问",
            "qwen-token-plan-cn" => "通义千问（国内）",
            "qwen-token-plan-individual" => "通义千问（个人）",
            "qwen-token-plan-individual-cn" => "通义千问（个人国内）",
            "mistral" => "Mistral",
            "groq" => "Groq",
            "cerebras" => "Cerebras",
            "xai" => "xAI",
            "together" => "Together",
            "fireworks" => "Fireworks",
            "nvidia" => "NVIDIA",
            "minimax" => "MiniMax",
            "minimax-cn" => "MiniMax（国内）",
            "huggingface" => "Hugging Face",
            "amazon-bedrock" => "Amazon Bedrock",
            "azure-openai-responses" => "Azure OpenAI",
            "github-copilot" => "GitHub Copilot",
            "vercel-ai-gateway" => "Vercel AI Gateway",
            "cloudflare-ai-gateway" => "Cloudflare AI Gateway",
            "cloudflare-workers-ai" => "Cloudflare Workers AI",
            "opencode" => "OpenCode",
            "opencode-go" => "OpenCode Go",
            "openai-codex" => "OpenAI Codex",
            "xiaomi" => "Xiaomi",
            _ => string.IsNullOrWhiteSpace(id) ? "未命名" : id,
        };
    }

    static string HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : "";
    }

    /// <summary>在模型目录中查找与配置最匹配的内置模型。</summary>
    public static ModelSpec? FindBuiltin(LlmConfig cfg, string modelId)
    {
        if (cfg.Provider == LlmProvider.Mock) return null;

        if (!string.IsNullOrWhiteSpace(cfg.CatalogProvider))
        {
            var direct = All.GetBuiltinModel(cfg.CatalogProvider.Trim(), modelId);
            if (direct is not null) return direct;
        }

        string host = HostOf(cfg.BaseUrl);
        if (host.Length > 0)
        {
            foreach (var p in Providers)
            {
                if (HostOf(p.BaseUrl) != host) continue;
                var found = All.GetBuiltinModel(p.Id, modelId);
                if (found is not null) return found;
            }
        }

        // 自定义代理地址：按模型名在常见提供方里查找元数据。
        string[] preferred = { "openai", "anthropic", "deepseek", "google", "openrouter", "moonshot-ai", "mistral" };
        foreach (string pid in preferred)
        {
            var found = All.GetBuiltinModel(pid, modelId);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>把配置解析为完整的 Pi.Ai ModelSpec（补齐上下文窗口、费用、思考能力与兼容参数）。</summary>
    public static ModelSpec ResolveSpec(LlmConfig cfg, int? maxTokensOverride = null)
    {
        bool anthropic = cfg.Provider == LlmProvider.Anthropic;
        string baseUrl = NormalizeBaseUrl(cfg.BaseUrl, anthropic);
        string modelId = string.IsNullOrWhiteSpace(cfg.Model) ? "gpt-4o-mini" : cfg.Model.Trim();
        int max = maxTokensOverride is > 0 ? maxTokensOverride.Value : (cfg.MaxTokens > 0 ? cfg.MaxTokens : 4096);
        var builtin = FindBuiltin(cfg, modelId);

        bool officialHost = builtin is not null
            && HostOf(cfg.BaseUrl).Length > 0
            && string.Equals(HostOf(cfg.BaseUrl), HostOf(builtin.BaseUrl), StringComparison.OrdinalIgnoreCase);
        bool trustBuiltinApi = builtin is not null
            && (officialHost || !string.IsNullOrWhiteSpace(cfg.CatalogProvider));

        string api;
        if (anthropic)
            api = "anthropic-messages";
        else if (trustBuiltinApi && !string.IsNullOrWhiteSpace(builtin!.Api) && IsSupportedApi(builtin.Api))
            api = builtin.Api;
        else
            api = "openai-completions";

        long contextWindow = cfg.ContextWindow > 0
            ? cfg.ContextWindow
            : (builtin is not null && builtin.ContextWindow > 0 ? builtin.ContextWindow : 128_000);

        JsonObject? compat;
        if (anthropic)
            compat = null;
        else if (builtin is not null && officialHost && builtin.Api == "openai-completions")
            compat = builtin.Compat;
        else
            compat = BuildOpenAiCompat(baseUrl);

        return new ModelSpec
        {
            Id = modelId,
            Name = string.IsNullOrWhiteSpace(builtin?.Name) ? modelId : builtin!.Name,
            Api = api,
            Provider = "novelstudio-" + (string.IsNullOrWhiteSpace(cfg.Id) ? "default" : cfg.Id),
            BaseUrl = baseUrl,
            Input = builtin?.Input ?? new[] { "text" },
            Cost = builtin?.Cost,
            Reasoning = builtin?.Reasoning ?? cfg.EnableReasoning,
            ContextWindow = contextWindow,
            MaxTokens = max,
            Headers = builtin?.Headers,
            ThinkingLevelMap = builtin?.ThinkingLevelMap,
            SamplingParams = builtin?.SamplingParams,
            SamplingParamsByThinkingLevel = builtin?.SamplingParamsByThinkingLevel,
            Compat = compat,
            InputLimits = builtin?.InputLimits,
            Extra = builtin?.Extra,
        };
    }

    public static IProvider CreateProvider(LlmConfig cfg, ModelSpec spec)
    {
        string providerId = spec.Provider;
        return ProviderFactory.Create(new CreateProviderOptions
        {
            Id = providerId,
            Name = string.IsNullOrWhiteSpace(cfg.Name) ? providerId : cfg.Name,
            BaseUrl = spec.BaseUrl,
            Models = new[] { spec },
            Api = ResolveApi(spec.Api),
        });
    }

    static bool IsSupportedApi(string api) => api switch
    {
        "anthropic-messages" or "openai-completions" or "openai-responses" or "google-generative-ai"
            or "mistral-conversations" or "azure-openai-responses" or "google-vertex"
            or "bedrock-converse-stream" or "openai-codex-responses" => true,
        _ => false,
    };

    static ProviderStreams ResolveApi(string api) => api switch
    {
        "anthropic-messages" => LazyApis.AnthropicMessagesApi(),
        "openai-responses" => LazyApis.OpenAiResponsesApi(),
        "google-generative-ai" => LazyApis.GoogleGenerativeAiApi(),
        "mistral-conversations" => LazyApis.MistralConversationsApi(),
        "azure-openai-responses" => LazyApis.AzureOpenAiResponsesApi(),
        "google-vertex" => LazyApis.GoogleVertexApi(),
        "bedrock-converse-stream" => LazyApis.BedrockConverseStreamApi(),
        "openai-codex-responses" => LazyApis.OpenAiCodexResponsesApi(),
        _ => LazyApis.OpenAiCompletionsApi(),
    };

    /// <summary>把配置里的接口地址规范化为 Pi.Ai 期望的形式（Anthropic 使用站点根地址，会自动拼接 /v1/messages）。</summary>
    public static string NormalizeBaseUrl(string? baseUrl, bool anthropic)
    {
        string url = string.IsNullOrWhiteSpace(baseUrl)
            ? (anthropic ? "https://api.anthropic.com" : "https://api.openai.com/v1")
            : baseUrl.Trim().TrimEnd('/');
        if (anthropic && url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            url = url.Substring(0, url.Length - 3);
        return url;
    }

    /// <summary>官方 OpenAI 端点沿用 Pi.Ai 的自动兼容探测；其余兼容端点使用更保守的请求字段。</summary>
    public static JsonObject? BuildOpenAiCompat(string baseUrl)
    {
        if (baseUrl.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase))
            return null;
        return new JsonObject
        {
            ["supportsStore"] = false,
            ["supportsDeveloperRole"] = false,
            ["supportsUsageInStreaming"] = false,
            ["maxTokensField"] = "max_tokens",
        };
    }
}

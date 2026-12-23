using System;
using System.Collections.Generic;
using System.Linq;

namespace NovelAgent.Models;

/// <summary>常用模型 API 提供方的预设模板，用于设置页「快速填充」。</summary>
public sealed record LlmPreset(
    string Key,
    string Label,
    LlmProvider Provider,
    string BaseUrl,
    string DefaultModel,
    string DefaultName);

public static class LlmPresets
{
    public static readonly IReadOnlyList<LlmPreset> All = new List<LlmPreset>
    {
        new("deepseek", "DeepSeek", LlmProvider.OpenAiCompatible, "https://api.deepseek.com/v1", "deepseek-chat", "DeepSeek"),
        new("openai", "OpenAI", LlmProvider.OpenAiCompatible, "https://api.openai.com/v1", "gpt-4o-mini", "OpenAI"),
        new("anthropic", "Anthropic", LlmProvider.Anthropic, "https://api.anthropic.com/v1", "claude-sonnet-4-5", "Anthropic"),
        new("kimi", "Kimi", LlmProvider.OpenAiCompatible, "https://api.moonshot.cn/v1", "kimi-k2-0711-preview", "Kimi"),
        new("qwen", "通义千问", LlmProvider.OpenAiCompatible, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus", "通义千问"),
        new("glm", "智谱 GLM", LlmProvider.OpenAiCompatible, "https://open.bigmodel.cn/api/paas/v4", "glm-4-plus", "智谱 GLM"),
        new("siliconflow", "SiliconFlow", LlmProvider.OpenAiCompatible, "https://api.siliconflow.cn/v1", "deepseek-ai/DeepSeek-V3", "SiliconFlow"),
        new("openrouter", "OpenRouter", LlmProvider.OpenAiCompatible, "https://openrouter.ai/api/v1", "openai/gpt-4o-mini", "OpenRouter"),
        new("ollama", "Ollama 本地", LlmProvider.OpenAiCompatible, "http://127.0.0.1:11434/v1", "qwen2.5:14b", "Ollama 本地"),
        new("mock", "Mock 离线", LlmProvider.Mock, "https://api.openai.com/v1", "mock", "Mock 离线"),
    };

    public static LlmPreset? Find(string key) => All.FirstOrDefault(p => p.Key == key);

    /// <summary>根据 BaseUrl / Provider 猜测一个可读的配置名称。</summary>
    public static string GuessName(LlmConfig cfg)
    {
        if (cfg.Provider == LlmProvider.Mock) return "Mock 离线";

        string url = (cfg.BaseUrl ?? "").ToLowerInvariant();
        if (url.Contains("deepseek")) return "DeepSeek";
        if (url.Contains("anthropic")) return "Anthropic";
        if (url.Contains("openai")) return "OpenAI";
        if (url.Contains("moonshot") || url.Contains("kimi")) return "Kimi";
        if (url.Contains("dashscope") || url.Contains("aliyun")) return "通义千问";
        if (url.Contains("bigmodel") || url.Contains("zhipu")) return "智谱 GLM";
        if (url.Contains("siliconflow")) return "SiliconFlow";
        if (url.Contains("openrouter")) return "OpenRouter";
        if (IsLocalEndpoint(cfg.BaseUrl)) return "本地模型";
        return "自定义模型";
    }

    /// <summary>是否为本机接口（本地模型通常无需 API Key）。</summary>
    public static bool IsLocalEndpoint(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return false;
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)) return false;
        string host = uri.Host.ToLowerInvariant();
        return host == "localhost" || host == "127.0.0.1" || host == "::1" || host == "[::1]" || host == "0.0.0.0";
    }

    public static string ProviderLabel(LlmProvider provider) => provider switch
    {
        LlmProvider.Anthropic => "Anthropic",
        LlmProvider.Mock => "Mock 离线",
        _ => "OpenAI 兼容",
    };
}

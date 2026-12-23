using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;
using Pi.Ai;
using Pi.Ai.Api;
using Pi.Ai.Models;
using Pi.Ai.Providers;
using Pi.Ai.Types;
using PiChatMessage = Pi.Ai.Types.ChatMessage;
using PiModels = Pi.Ai.Models.Models;
using PiUsage = Pi.Ai.Types.Usage;

namespace NovelAgent.Services;

/// <summary>单次 LLM 调用的可选参数（温度、思考强度、流式回调、角色等）。</summary>
public sealed class LlmRequestOptions
{
    public double? Temperature { get; set; }
    public int? MaxTokens { get; set; }
    public string? MockHint { get; set; }
    public string? Role { get; set; }
    public bool AllowReasoning { get; set; } = true;
    public JsonNode? ToolChoice { get; set; }
    /// <summary>启用延迟响应（提供方异步排队，稍后取回结果）。</summary>
    public bool Deferred { get; set; }
    /// <summary>延迟响应窗口（如 "24h"），仅 Deferred 为真时生效。</summary>
    public string? DeferredWindow { get; set; }
    public Action<string>? OnDelta { get; set; }
    public Action<string>? OnThinking { get; set; }
}

/// <summary>
/// 统一的 LLM 客户端：基于 Pi.NET（Pi.Ai）的多提供方流式接口，
/// 支持 OpenAI 兼容接口、Anthropic Messages、内置模型目录与 Mock 提供方。
/// 所有智能体（Architect / Writer / Auditor / Reviser / Memory / ChatAgent）都通过它调用大模型。
/// </summary>
public sealed class LlmService
{
    const int DefaultMaxTokens = 4096;
    const long DefaultContextWindow = 128_000;

    readonly AppConfigStore _config;
    readonly ConcurrentDictionary<string, ClientEntry> _clients = new();

    public LlmService(AppConfigStore config)
    {
        _config = config;
    }

    sealed record ClientEntry(ModelSpec Spec, PiModels Models);

    /// <summary>每次大模型调用完成后上报用量（token / 费用）。</summary>
    public event Action<LlmUsage>? UsageReported;

    /// <summary>诊断事件（HTTP 状态码、结构化输出回退等）。</summary>
    public event Action<string>? Diagnostic;

    /// <summary>当前启用的模型配置档案（来自多模型设置）。</summary>
    public LlmConfig Config => _config.Config.ActiveLlm;

    /// <summary>按配置档案 Id 解析模型配置；为空或找不到时回退到当前启用的配置。</summary>
    public LlmConfig ResolveProfile(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return Config;
        var profiles = _config.Config.Profiles;
        for (int i = 0; i < profiles.Count; i++)
            if (string.Equals(profiles[i].Id, profileId, StringComparison.Ordinal))
                return profiles[i];
        return Config;
    }

    /// <summary>指定配置的上下文窗口（tokens），来自模型目录或配置覆盖。</summary>
    public long ContextWindowFor(LlmConfig cfg)
    {
        long cw = ResolveSpec(cfg).ContextWindow;
        return cw > 0 ? cw : DefaultContextWindow;
    }

    /// <summary>当前模型的上下文窗口（tokens），来自模型目录或配置覆盖。</summary>
    public long ContextWindow => ContextWindowFor(Config);

    /// <summary>当前模型的最大输出 tokens。</summary>
    public int MaxOutputTokens => Config.MaxTokens > 0 ? Config.MaxTokens : DefaultMaxTokens;

    public ModelSpec ResolveSpec(LlmConfig cfg, int? maxTokensOverride = null) => ModelCatalog.ResolveSpec(cfg, maxTokensOverride);

    ClientEntry GetClient(LlmConfig cfg, int? maxTokens)
    {
        string key = string.Join("|",
            cfg.Id, cfg.Provider, cfg.BaseUrl, cfg.Model, cfg.MaxTokens, maxTokens ?? 0,
            cfg.CatalogProvider, cfg.ContextWindow, cfg.EnableReasoning);
        if (_clients.TryGetValue(key, out var entry)) return entry;
        var spec = ModelCatalog.ResolveSpec(cfg, maxTokens);
        var provider = ModelCatalog.CreateProvider(cfg, spec);
        var models = new PiModels();
        models.SetProvider(provider);
        entry = new ClientEntry(spec, models);
        if (_clients.Count > 16) _clients.Clear();
        _clients[key] = entry;
        return entry;
    }

    // ---------------- 公开补全接口 ----------------

    /// <summary>
    /// 文本补全。传入 <paramref name="onDelta"/> 时启用流式输出，
    /// 增量文本会通过回调实时推送（回调发生在后台线程，调用方需自行切回 UI 线程）。
    /// </summary>
    public async Task<string> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        double? temperature = null,
        int? maxTokens = null,
        string? mockHint = null,
        CancellationToken ct = default,
        Action<string>? onDelta = null)
    {
        var result = await CompleteWithAsync(Config, systemPrompt, userPrompt, new LlmRequestOptions
        {
            Temperature = temperature,
            MaxTokens = maxTokens,
            MockHint = mockHint,
            OnDelta = onDelta,
        }, ct).ConfigureAwait(false);
        return result.Text;
    }

    /// <summary>带思考过程、用量与角色思考强度分级的补全。</summary>
    public Task<LlmCompletion> CompleteDetailedAsync(
        string systemPrompt,
        string userPrompt,
        LlmRequestOptions? options = null,
        CancellationToken ct = default)
        => CompleteWithAsync(Config, systemPrompt, userPrompt, options ?? new LlmRequestOptions(), ct);

    /// <summary>按角色（architect / writer / auditor / reviser / memory）执行补全，自动分配思考强度。</summary>
    public async Task<string> CompleteRoleAsync(
        string role,
        string systemPrompt,
        string userPrompt,
        double? temperature = null,
        string? mockHint = null,
        CancellationToken ct = default,
        Action<string>? onDelta = null,
        Action<string>? onThinking = null)
    {
        var result = await CompleteWithAsync(Config, systemPrompt, userPrompt, new LlmRequestOptions
        {
            Temperature = temperature,
            MockHint = mockHint,
            Role = role,
            OnDelta = onDelta,
            OnThinking = onThinking,
        }, ct).ConfigureAwait(false);
        return result.Text;
    }

    /// <summary>用指定配置档案做一次最小请求，验证地址/密钥/模型是否可用。</summary>
    public async Task<string> TestProfileAsync(LlmConfig profile, CancellationToken ct = default)
    {
        var result = await CompleteWithAsync(profile,
            "You are a connectivity check. Reply with OK only.",
            "ping",
            new LlmRequestOptions { Temperature = 0, MaxTokens = 16, MockHint = "chat" },
            ct).ConfigureAwait(false);
        return result.Text.Trim();
    }

    /// <summary>
    /// JSON 补全。提供 <paramref name="schema"/> 与 <paramref name="toolName"/> 时优先通过强制工具调用做结构化输出，
    /// 失败时自动回退为文本 JSON 解析。
    /// </summary>
    public async Task<T?> CompleteJsonAsync<T>(
        string systemPrompt,
        string userPrompt,
        double? temperature = null,
        string? mockHint = null,
        CancellationToken ct = default,
        Action<string>? onDelta = null,
        JsonObject? schema = null,
        string? toolName = null,
        string? toolDescription = null,
        string? role = null)
    {
        var cfg = Config;
        if (!cfg.IsMock && schema is not null && !string.IsNullOrWhiteSpace(toolName))
        {
            try
            {
                var structured = await CompleteStructuredAsync<T>(cfg, role ?? "", systemPrompt, userPrompt, schema, toolName!, toolDescription ?? "返回结构化结果", temperature, ct).ConfigureAwait(false);
                if (structured is not null) return structured;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Diagnostic?.Invoke("结构化输出失败，回退文本 JSON：" + PromptTemplates.Truncate(ex.Message, 160));
            }
        }

        var comp = await CompleteWithAsync(cfg, systemPrompt, userPrompt, new LlmRequestOptions
        {
            Temperature = temperature,
            MockHint = mockHint,
            Role = role,
            OnDelta = onDelta,
        }, ct).ConfigureAwait(false);
        var result = JsonUtil.Deserialize<T>(JsonUtil.ExtractJson(comp.Text));
        if (result is not null) return result;
        return JsonUtil.Deserialize<T>(comp.Text);
    }

    // ---------------- 核心实现 ----------------

    async Task<LlmCompletion> CompleteWithAsync(
        LlmConfig cfg,
        string systemPrompt,
        string userPrompt,
        LlmRequestOptions opts,
        CancellationToken ct)
    {
        if (cfg.IsMock)
        {
            string hint = opts.MockHint ?? LlmMock.InferHint(systemPrompt);
            string mock = LlmMock.Respond(hint, userPrompt);
            string thinking = cfg.EnableReasoning && opts.AllowReasoning ? LlmMock.MockThinking(hint) : "";
            if (opts.OnThinking is not null && thinking.Length > 0)
                await LlmMock.StreamAsync(thinking, opts.OnThinking, ct, 8).ConfigureAwait(false);
            string text = opts.OnDelta is null ? mock : await LlmMock.StreamAsync(mock, opts.OnDelta, ct).ConfigureAwait(false);
            var mockUsage = LlmMock.EstimateUsage(systemPrompt + "\n" + userPrompt, text, thinking, "mock", opts.Role ?? hint);
            ReportUsage(mockUsage);
            return new LlmCompletion { Text = text, Thinking = thinking, Usage = mockUsage };
        }

        var entry = GetClient(cfg, opts.MaxTokens);
        var messages = new List<PiChatMessage>
        {
            new SystemMessage(MessageContent.From(systemPrompt)),
            Messages.UserText(userPrompt),
        };
        return await StreamCompletionAsync(cfg, entry, messages, opts, ct).ConfigureAwait(false);
    }

    async Task<LlmCompletion> StreamCompletionAsync(
        LlmConfig cfg,
        ClientEntry entry,
        IReadOnlyList<PiChatMessage> messages,
        LlmRequestOptions opts,
        CancellationToken ct)
    {
        var dict = BuildOptions(cfg, entry.Spec, opts, ct);
        var stream = entry.Models.StreamSimple(entry.Spec, messages, dict);
        var sb = new StringBuilder();
        var thinkingSb = new StringBuilder();
        AssistantMessage? final = null;

        await foreach (var evt in stream.WithCancellation(ct).ConfigureAwait(false))
        {
            switch (evt)
            {
                case AssistantMessageEvent.TextDelta delta:
                    if (!string.IsNullOrEmpty(delta.Delta))
                    {
                        sb.Append(delta.Delta);
                        opts.OnDelta?.Invoke(delta.Delta);
                    }
                    break;
                case AssistantMessageEvent.ThinkingDelta thinkingDelta:
                    if (!string.IsNullOrEmpty(thinkingDelta.Delta))
                    {
                        thinkingSb.Append(thinkingDelta.Delta);
                        opts.OnThinking?.Invoke(thinkingDelta.Delta);
                    }
                    break;
                case AssistantMessageEvent.Done done:
                    final = done.Message;
                    if (opts.Deferred && final.StopReason == StopReason.Deferred && final.Deferred is not null)
                        final = await AwaitDeferredAsync(entry, dict, final.Deferred, ct).ConfigureAwait(false);
                    break;
                case AssistantMessageEvent.Error error:
                    if (ct.IsCancellationRequested || error.Reason == StopReason.Aborted)
                        throw new OperationCanceledException("LLM 请求已取消", ct);
                    throw new InvalidOperationException("LLM 请求失败：" + PromptTemplates.Truncate(error.ErrorMessage ?? "未知错误", 300));
            }
        }

        string text = sb.ToString();
        if (text.Length == 0 && final is not null)
        {
            text = string.Concat(final.Content.OfType<TextContent>().Select(t => t.Text));
            if (opts.OnDelta is not null && text.Length > 0) opts.OnDelta(text);
        }
        if (text.Length == 0)
            throw new InvalidOperationException("LLM 响应缺少文本内容。");

        string thinking = thinkingSb.ToString();
        if (thinking.Length == 0 && final is not null)
            thinking = string.Concat(final.Content.OfType<ThinkingContent>().Select(t => t.Thinking));

        var usage = BuildUsage(final?.UsageStats, final?.Model ?? entry.Spec.Id, opts.Role ?? "");
        if (usage.TotalTokens == 0)
        {
            usage.Input = TokenEstimator.Estimate(FlattenMessages(messages));
            usage.Output = TokenEstimator.Estimate(text) + TokenEstimator.Estimate(thinking);
            usage.TotalTokens = usage.Input + usage.Output;
        }
        ReportUsage(usage);
        return new LlmCompletion { Text = text, Thinking = thinking, Usage = usage };
    }

    /// <summary>延迟响应取回：轮询提供方的 FetchDeferred，直到返回最终消息或超时。</summary>
    async Task<AssistantMessage> AwaitDeferredAsync(
        ClientEntry entry,
        Dictionary<string, object?> dict,
        DeferredHandle handle,
        CancellationToken ct)
    {
        var provider = entry.Models.GetProvider(entry.Spec.Provider);
        if (provider is null || !provider.SupportsFetchDeferred)
            throw new InvalidOperationException("当前提供方不支持延迟响应。");
        int maxRounds = 60;
        for (int i = 0; i < maxRounds; i++)
        {
            ct.ThrowIfCancellationRequested();
            var stream = entry.Models.StreamDeferred(entry.Spec, handle, dict);
            AssistantMessage? msg = null;
            await foreach (var evt in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                switch (evt)
                {
                    case AssistantMessageEvent.Done done:
                        msg = done.Message;
                        break;
                    case AssistantMessageEvent.Error error:
                        if (ct.IsCancellationRequested || error.Reason == StopReason.Aborted)
                            throw new OperationCanceledException("LLM 请求已取消", ct);
                        throw new InvalidOperationException("LLM 延迟响应失败：" + PromptTemplates.Truncate(error.ErrorMessage ?? "未知错误", 300));
                }
            }
            if (msg is not null && msg.StopReason != StopReason.Deferred)
                return msg;
            long delay = Math.Max(10, handle.PollAfterMs ?? 250);
            await Task.Delay((int)Math.Min(delay, 5000), ct).ConfigureAwait(false);
        }
        throw new InvalidOperationException("等待 LLM 延迟响应超时。");
    }

    async Task<T?> CompleteStructuredAsync<T>(
        LlmConfig cfg,
        string role,
        string systemPrompt,
        string userPrompt,
        JsonObject schema,
        string toolName,
        string toolDescription,
        double? temperature,
        CancellationToken ct)
    {
        var entry = GetClient(cfg, null);
        var definition = new ToolDefinition(toolName, toolDescription, new ToolSchema(StructuredOutput.ToSchemaDictionary(schema)));
        var messages = new List<PiChatMessage>
        {
            new SystemMessage(MessageContent.From(systemPrompt), ToolsAdded: new[] { definition }),
            Messages.UserText(userPrompt),
        };
        var opts = new LlmRequestOptions
        {
            Temperature = temperature,
            Role = role,
            ToolChoice = StructuredOutput.BuildToolChoice(entry.Spec.Api, toolName),
        };
        var dict = BuildOptions(cfg, entry.Spec, opts, ct);
        if (opts.ToolChoice is not null) dict["toolChoice"] = opts.ToolChoice.DeepClone();

        var stream = entry.Models.StreamSimple(entry.Spec, messages, dict);
        AssistantMessage? final = null;
        ToolCallContent? toolCall = null;
        await foreach (var evt in stream.WithCancellation(ct).ConfigureAwait(false))
        {
            switch (evt)
            {
                case AssistantMessageEvent.ToolCallEnd callEnd:
                    if (callEnd.ToolCall.Name == toolName || toolCall is null) toolCall = callEnd.ToolCall;
                    break;
                case AssistantMessageEvent.Done done:
                    final = done.Message;
                    break;
                case AssistantMessageEvent.Error error:
                    if (ct.IsCancellationRequested || error.Reason == StopReason.Aborted)
                        throw new OperationCanceledException("LLM 请求已取消", ct);
                    throw new InvalidOperationException("LLM 结构化请求失败：" + PromptTemplates.Truncate(error.ErrorMessage ?? "未知错误", 300));
            }
        }

        if (final is not null)
        {
            var fromFinal = final.Content.OfType<ToolCallContent>().FirstOrDefault(t => t.Name == toolName)
                ?? final.Content.OfType<ToolCallContent>().FirstOrDefault();
            if (fromFinal is not null) toolCall = fromFinal;
        }

        var usage = BuildUsage(final?.UsageStats, final?.Model ?? entry.Spec.Id, role);
        if (usage.TotalTokens == 0)
        {
            usage.Input = TokenEstimator.Estimate(systemPrompt + "\n" + userPrompt);
            usage.Output = TokenEstimator.Estimate(StructuredOutput.ArgumentsToJson(toolCall?.Arguments));
            usage.TotalTokens = usage.Input + usage.Output;
        }
        ReportUsage(usage);

        if (toolCall is null) return default;
        string? json = StructuredOutput.ArgumentsToJson(toolCall.Arguments);
        if (string.IsNullOrWhiteSpace(json)) return default;
        return JsonUtil.Deserialize<T>(JsonUtil.ExtractJson(json));
    }

    Dictionary<string, object?> BuildOptions(LlmConfig cfg, ModelSpec spec, LlmRequestOptions opts, CancellationToken ct)
    {
        var dict = new Dictionary<string, object?>
        {
            ["apiKey"] = string.IsNullOrWhiteSpace(cfg.ApiKey) ? "unused" : cfg.ApiKey,
            ["baseUrl"] = spec.BaseUrl,
            ["maxTokens"] = opts.MaxTokens is > 0 ? opts.MaxTokens : spec.MaxTokens,
            ["temperature"] = opts.Temperature ?? cfg.Temperature,
            ["timeoutMs"] = Math.Max(10, cfg.TimeoutSeconds) * 1000,
            ["maxRetries"] = Math.Max(0, cfg.MaxRetries),
            ["signal"] = ct,
            ["onResponse"] = (Func<ProviderResponse, ModelSpec, Task>)((resp, s) =>
            {
                Diagnostic?.Invoke($"{s.Provider}/{s.Id} → HTTP {resp.Status}");
                return Task.CompletedTask;
            }),
        };
        if (!string.IsNullOrWhiteSpace(cfg.CacheRetention)) dict["cacheRetention"] = cfg.CacheRetention;
        string? reasoning = ReasoningForRole(cfg, opts.Role);
        if (opts.AllowReasoning && !string.IsNullOrWhiteSpace(reasoning)) dict["reasoning"] = reasoning;
        if (opts.ToolChoice is not null) dict["toolChoice"] = opts.ToolChoice.DeepClone();
        if (opts.Deferred)
        {
            if (!string.IsNullOrWhiteSpace(opts.DeferredWindow))
            {
                var def = new JsonObject();
                def["window"] = opts.DeferredWindow;
                dict["deferred"] = def;
            }
            else dict["deferred"] = true;
        }
        return dict;
    }

    /// <summary>按角色分配思考强度：审校/架构师/修订师用高，记忆用低，写手与对话适中。</summary>
    public static string? ReasoningForRole(LlmConfig cfg, string? role)
    {
        if (!cfg.EnableReasoning) return null;
        string baseEffort = string.IsNullOrWhiteSpace(cfg.ReasoningEffort) ? "medium" : cfg.ReasoningEffort.Trim().ToLowerInvariant();
        if (baseEffort is not ("low" or "medium" or "high")) baseEffort = "medium";
        return (role ?? "").Trim().ToLowerInvariant() switch
        {
            "auditor" or "architect" or "reviser" => "high",
            "memory" => "low",
            "writer" => baseEffort == "low" ? "low" : "medium",
            "chat" or "agent" => baseEffort,
            _ => baseEffort,
        };
    }

    // ---------------- Agent 流式接入 ----------------

    /// <summary>创建 Pi.Agent 使用的 StreamFn：把配置解析为 ModelSpec 并复用 Pi.Ai 流式接口；可指定配置档案（如 Bot 专属模型）。</summary>
    public StreamFn CreateAgentStreamFn(LlmConfig? cfgOverride = null)
    {
        return (Model model, TranscriptContext context, SimpleStreamOptions? options, CancellationToken cancellationToken) =>
        {
            var cfg = cfgOverride ?? Config;
            if (cfg.IsMock)
                return Task.FromResult<IAssistantMessageEventStream>(MockAgentStream.Create(context, options, cancellationToken));

            var entry = GetClient(cfg, null);
            var dict = new Dictionary<string, object?>
            {
                ["apiKey"] = string.IsNullOrWhiteSpace(cfg.ApiKey) ? "unused" : cfg.ApiKey,
                ["baseUrl"] = entry.Spec.BaseUrl,
                ["maxTokens"] = options?.MaxTokens is > 0 ? options.MaxTokens : entry.Spec.MaxTokens,
                ["temperature"] = options?.Temperature ?? cfg.Temperature,
                ["timeoutMs"] = Math.Max(10, cfg.TimeoutSeconds) * 1000,
                ["maxRetries"] = Math.Max(0, cfg.MaxRetries),
                ["signal"] = cancellationToken,
                ["onResponse"] = (Func<ProviderResponse, ModelSpec, Task>)((resp, s) =>
                {
                    Diagnostic?.Invoke($"{s.Provider}/{s.Id} → HTTP {resp.Status}");
                    return Task.CompletedTask;
                }),
            };
            if (options?.Reasoning is string reasoning && !string.IsNullOrWhiteSpace(reasoning))
                dict["reasoning"] = reasoning;
            if (options?.ReasoningEffort is string effort && !string.IsNullOrWhiteSpace(effort))
                dict["reasoningEffort"] = effort;
            if (options?.ToolChoice is JsonNode toolChoice) dict["toolChoice"] = toolChoice.DeepClone();
            if (options?.Headers is not null) dict["headers"] = options.Headers;
            if (!string.IsNullOrWhiteSpace(cfg.CacheRetention)) dict["cacheRetention"] = cfg.CacheRetention;
            var stream = entry.Models.StreamSimple(entry.Spec, context.Messages, dict);
            return Task.FromResult(stream);
        };
    }

    // ---------------- 配图（图片生成） ----------------

    /// <summary>在模型目录中查找与当前配置匹配的图片生成模型（目前 Pi.NET 内置支持 OpenRouter 图片模型）。</summary>
    public ModelSpec? ResolveImageSpec(LlmConfig cfg)
    {
        if (cfg.Provider == LlmProvider.Mock) return null;
        string host = HostOf(cfg.BaseUrl);
        foreach (string pid in ImageModels.GetImageProviders())
        {
            bool matches = string.Equals(pid, cfg.CatalogProvider, StringComparison.OrdinalIgnoreCase)
                || (host.Length > 0 && string.Equals(HostOf(ModelCatalog.FindProvider(pid)?.BaseUrl ?? ""), host, StringComparison.OrdinalIgnoreCase));
            if (!matches) continue;
            var model = ImageModels.GetImageModels(pid).FirstOrDefault();
            if (model is null) continue;
            return model with
            {
                BaseUrl = ModelCatalog.NormalizeBaseUrl(cfg.BaseUrl, false),
                Provider = "novelstudio-" + (string.IsNullOrWhiteSpace(cfg.Id) ? "default" : cfg.Id),
            };
        }
        return null;
    }

    /// <summary>根据文字描述生成配图；仅在当前配置的提供方支持图片生成时可用。</summary>
    public async Task<LlmImageResult> GenerateImageAsync(string prompt, string? aspectRatio = null, string? size = null, CancellationToken ct = default)
    {
        string text = (prompt ?? "").Trim();
        if (text.Length == 0)
            return new LlmImageResult { Ok = false, Error = "请输入配图描述。" };
        var cfg = Config;
        if (cfg.IsMock)
            return new LlmImageResult { Ok = false, Error = "Mock 离线模式不生成真实图片；请在设置中配置支持配图的提供方（如 OpenRouter）。" };
        var spec = ResolveImageSpec(cfg);
        if (spec is null)
            return new LlmImageResult { Ok = false, Error = "当前模型配置不支持图片生成，请在设置中选择 OpenRouter 等支持配图的提供方。" };
        var context = new ImagesContext { Input = new ContentBlock[] { new TextContent(text) } };
        var options = new ImagesOptions
        {
            ApiKey = cfg.ApiKey,
            AspectRatio = string.IsNullOrWhiteSpace(aspectRatio) ? null : aspectRatio.Trim(),
            Size = string.IsNullOrWhiteSpace(size) ? null : size.Trim(),
            Signal = ct,
            MaxRetries = Math.Max(0, cfg.MaxRetries),
            TimeoutMs = cfg.TimeoutSeconds > 0 ? cfg.TimeoutSeconds * 1000 : 120_000,
        };
        var result = await OpenRouterImages.GenerateImages(spec, context, options, null, ct).ConfigureAwait(false);
        if (result.StopReason != ImagesStopReason.Stop || !string.IsNullOrWhiteSpace(result.ErrorMessage))
            return new LlmImageResult { Ok = false, Error = result.ErrorMessage ?? "图片生成失败。" };
        var image = result.Output.OfType<ImageContent>().FirstOrDefault();
        if (image is null || string.IsNullOrEmpty(image.Data))
            return new LlmImageResult { Ok = false, Error = "提供方未返回图片数据。" };
        var usage = BuildUsage(result.Usage, spec.Id, "image");
        ReportUsage(usage);
        return new LlmImageResult
        {
            Ok = true,
            DataBase64 = image.Data,
            MimeType = string.IsNullOrWhiteSpace(image.MimeType) ? "image/png" : image.MimeType,
            Usage = usage,
        };
    }

    static string HostOf(string? url)
        => string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            ? ""
            : uri.Host.ToLowerInvariant();
    // ---------------- 用量统计 ----------------

    public void ReportUsage(PiUsage? usage, string? role = null, string? model = null)
    {
        if (usage is null) return;
        ReportUsage(BuildUsage(usage, model ?? "", role ?? ""));
    }

    public void ReportUsage(LlmUsage usage)
    {
        try { UsageReported?.Invoke(usage); }
        catch { }
    }

    public static LlmUsage BuildUsage(PiUsage? usage, string model, string role)
    {
        var result = new LlmUsage { Model = model, Role = role };
        if (usage is null) return result;
        result.Input = usage.Input;
        result.Output = usage.Output;
        result.CacheRead = usage.CacheRead;
        result.CacheWrite = usage.CacheWrite;
        result.Reasoning = usage.Reasoning ?? 0;
        result.TotalTokens = usage.TotalTokens > 0 ? usage.TotalTokens : usage.Input + usage.Output + usage.CacheRead + usage.CacheWrite;
        result.Cost = usage.Cost?.Total ?? 0;
        return result;
    }

    static string FlattenMessages(IReadOnlyList<PiChatMessage> messages)
    {
        var sb = new StringBuilder();
        foreach (var m in messages)
        {
            if (m is SystemMessage sys) sb.Append(MockAgentStream.ContentText(sys.Content));
            else if (m is UserMessage user) sb.Append(MockAgentStream.ContentText(user.Content));
        }
        return sb.ToString();
    }
}

/// <summary>无网络环境下的确定性假模型，用于自测与演示。</summary>
internal static class LlmMock
{
    /// <summary>模拟流式输出：把完整文本切成小块逐步回调，便于离线演示界面流式效果。</summary>
    public static async Task<string> StreamAsync(string text, Action<string> onDelta, CancellationToken ct = default, int chunk = 24)
    {
        for (int i = 0; i < text.Length; i += chunk)
        {
            ct.ThrowIfCancellationRequested();
            int len = Math.Min(chunk, text.Length - i);
            if (i + len < text.Length && char.IsHighSurrogate(text[i + len - 1])) len--;
            onDelta(text.Substring(i, len));
            await Task.Delay(15, ct).ConfigureAwait(false);
        }
        return text;
    }

    public static string MockThinking(string hint) => hint switch
    {
        "auditor" => "（Mock 思考）对照审校维度检查情节、人物与节奏，找出最值得修改的问题并给出建议。",
        "memory" => "（Mock 思考）从本章正文中提取摘要、人物状态、伏笔、支线与时间线。",
        "writer" => "（Mock 思考）延续上一章结尾，围绕章节目标设计冲突与钩子，注意规避 AI 痕迹。",
        "reviser" => "（Mock 思考）只修改被指出的问题句段，保持其余内容不变。",
        "style" => "（Mock 思考）分析样本的叙述视角、句式、用词与对白特征，整理可执行的文风规则。",
        "deconstruct" => "（Mock 思考）逐章梳理事件、冲突与钩子，提炼剧情节拍、人物弧线与可复用模板。",
        "outline" or "characters" or "world" => "（Mock 思考）结合题材要求与核心设定，整理结构清晰的设定文档。",
        _ => "（Mock 思考）分析作者意图与当前作品状态，给出可执行的创作建议。",
    };

    public static LlmUsage EstimateUsage(string input, string output, string thinking, string model, string role)
    {
        long inTokens = TokenEstimator.Estimate(input);
        long outTokens = TokenEstimator.Estimate(output) + TokenEstimator.Estimate(thinking);
        return new LlmUsage
        {
            Input = inTokens,
            Output = outTokens,
            Reasoning = TokenEstimator.Estimate(thinking),
            TotalTokens = inTokens + outTokens,
            Model = model,
            Role = role,
        };
    }

    public static string InferHint(string systemPrompt)
    {
        if (systemPrompt.Contains("审校官", StringComparison.Ordinal)) return "auditor";
        if (systemPrompt.Contains("记忆管理员", StringComparison.Ordinal)) return "memory";
        if (systemPrompt.Contains("修订师", StringComparison.Ordinal)) return "reviser";
        if (systemPrompt.Contains("文风训练", StringComparison.Ordinal)) return "style";
        if (systemPrompt.Contains("拆书", StringComparison.Ordinal)) return "deconstruct";
        if (systemPrompt.Contains("架构师", StringComparison.Ordinal) && systemPrompt.Contains("大纲", StringComparison.Ordinal)) return "outline";
        if (systemPrompt.Contains("架构师", StringComparison.Ordinal) && systemPrompt.Contains("人物", StringComparison.Ordinal)) return "characters";
        if (systemPrompt.Contains("架构师", StringComparison.Ordinal) && systemPrompt.Contains("世界观", StringComparison.Ordinal)) return "world";
        if (systemPrompt.Contains("写手", StringComparison.Ordinal)) return "writer";
        return "chat";
    }

    public static string Respond(string hint, string userPrompt)
    {
        return hint switch
        {
            "auditor" => AuditJson,
            "memory" => MemoryJson,
            "reviser" => string.IsNullOrWhiteSpace(userPrompt) ? SampleChapter : SampleChapter,
            "style" => StyleGuideSample,
            "deconstruct" => DeconstructionSample,
            "outline" => Outline,
            "characters" => Characters,
            "world" => World,
            "writer" => SampleChapter,
            "chat" => "好的，我已经理解了你的要求。你可以让我写下一章、审校已写章节、修订问题段落，或维护本书的大纲、人物与记忆。需要我先做什么？",
            _ => SampleChapter,
        };
    }

    public const string StyleGuideSample =
        "# 文风指南\n\n" +
        "## 一句话文风画像\n冷峻克制、短句推进，以动作与细节承载情绪，对白留白，章末保留悬念钩子。\n\n" +
        "## 叙述视角与人称\n以第三人称有限视角为主，紧贴主角的观察与判断展开；叙述者不直接评判人物，不随意切入全知视角。\n\n" +
        "## 句式与节奏\n- 以 8-18 字短句为主，关键动作单独成句，长短句交替推进。\n- 段落短促，单段 2-4 句；场景转换用动作或环境细节衔接，避免大段说明。\n\n" +
        "## 用词偏好与修辞\n- 少用形容词与副词，多用具体名词和动词；比喻取自日常器物与自然景象。\n- 情绪通过动作、停顿与环境反光呈现，不做空洞抒情与辞藻堆砌。\n\n" +
        "## 对白风格\n- 对白简洁、带潜台词，人物不把话说满；用称呼、停顿和回避表现关系。\n- 不同角色句式与口癖明显区分，少用解释性台词标签。\n\n" +
        "## 描写与氛围\n- 优先听觉、触觉与光线变化；环境描写服务于冲突与情绪，不写天气流水账。\n- 动作描写强调顺序与阻力，追逐与冲突场景用短句加速。\n\n" +
        "## 情绪与张力\n- 冲突靠目标受阻与信息差推进；高潮前留一处静默或停顿。\n- 章末用决定、悬念或反转收束，不总结道理。\n\n" +
        "## 风格示例\n- 样本原句：「夜色压下来的时候，城东的老巷子已经空了大半。」\n- 仿写示例：「雨停在檐角，灯影被风推了一下，他把手按在门环上。」\n\n" +
        "## 禁止与避免\n- 禁止「不是……而是……」句式、破折号、元叙事、报告术语、作者说教与集体反应套话。\n- 禁止连续长句和形容词堆砌，避免所有角色一个腔调。\n\n" +
        "## 写作执行清单\n1. 每章开头 200 字内进入场景或冲突，首段不交代背景设定。\n2. 对话控制在三句以内，至少一处潜台词或回避。\n3. 每场戏用动作或环境细节收尾，不直接解释人物心理。\n4. 关键转折前插入停顿或静默，章末留下悬而未决的动作或信息。";

    public const string DeconstructionSample =
        "# 拆书报告\n\n" +
        "> 分析范围：基于所提供章节样本（节选）拆解；未提供部分不臆测后续剧情。\n\n" +
        "## 一、作品概览\n- 题材判定：东方玄幻 / 悬疑冒险。\n- 核心卖点：旧案悬疑 + 青铜信物 + 强目标推动，主角在有限时间内追查真相。\n- 叙事视角：第三人称有限视角，紧贴主角行动与观察。\n- 主线一句话：隐忍多年的追查者回到旧地，在对手归来前拼出被掩埋的真相。\n- 目标读者：偏好强悬念、快节奏与冷峻文风的长篇读者。\n\n" +
        "## 二、章节拆解\n| 章节 | 核心事件 | 冲突 | 转折 | 信息释放 | 章末钩子 | 叙事功能 |\n| --- | --- | --- | --- | --- | --- | --- |\n| 第 1 章 | 主角夜探旧地，窃听交易 | 被察觉的风险 | 得知目标次日归来 | 铜牌与七年之约 | 倒计时启动 | 开篇立钩、建立目标 |\n| 第 2 章 | 与旧识交换线索 | 信息真假难辨 | 发现交易背后另有其人 | 交易暗号 | 新对手出现 | 扩大冲突、加深谜团 |\n\n" +
        "## 三、剧情结构与节拍\n- 开局钩子：首段即进入夜探场景，200 字内抛出「交易」与「旧物」。\n- 激励事件：确认关键人物归期，倒计时成立。\n- 上升冲突：线索获取受阻，旧识立场摇摆。\n- 当前悬念：新对手身份与旧物来源尚未揭示，节拍密度约每章 1 个新信息 + 1 个新问题。\n\n" +
        "## 四、人物拆解\n- 主角：欲望是查明旧案，缺陷是习惯独行，秘密与旧铜牌相关；行动以观察、试探为主，成长方向是从独行走向有限信任。\n- 旧识：掌握局部信息，立场摇摆，承担「信息源 + 阻力」双重作用。\n- 暗线对手：前期只露声音与安排，制造持续压迫感。\n\n" +
        "## 五、伏笔与回收\n- 已埋设：旧铜牌上的刻字、交易暗号、七年前的时间节点。\n- 已回收：暂无明确回收，旧识透露的暗号与交易细节形成第一处呼应。\n- 待验证：新对手与旧物的关系，需在后续样本中确认。\n\n" +
        "## 六、节奏与钩子\n- 冲突密度：每章约 2-3 次小型受阻，平均每 800-1000 字出现一次信息增量。\n- 信息差：主角知道一部分、读者知道一部分、对手掌握另一部分，推动读者追更。\n- 章末钩子类型：倒计时型、身份悬念型、决定型轮换使用。\n\n" +
        "## 七、可复用模板\n1. **倒计时开场**：第一章给出明确时限（人物归来/事件发生），此后每章推进时间刻度。\n2. **信物 + 旧约**：用一件旧物承载秘密与情感，每次出现都释放一点新信息。\n3. **三层信息差**：主角、读者、对手各掌握部分真相，用信息差制造反转。\n4. **每章一钩**：章末用新问题、新对手或临时决定收束，避免总结式结尾。\n\n" +
        "## 八、可学习要点与避坑\n- 值得学习：开篇快速进入冲突；把背景信息拆碎融入动作与对白；用倒计时维持张力。\n- 需要避免：线索揭示过度依赖巧合；配角只做传声筒；伏笔只埋不收导致读者疲劳。\n- 迁移建议：在当前作品中先确定一条主悬念与对应倒计时，再为每章分配一个信息增量和章末钩子。";

    public const string SampleChapter =
        "夜色压下来的时候，城东的老巷子已经空了大半。\n\n" +
        "林砚贴着墙根往前走，脚步很轻。他数着屋檐下漏下来的灯影，走到第七盏时停下，侧耳听了一会儿。巷子尽头有两个人压着嗓子说话，声音像从旧棉被里挤出来，又闷又急。\n\n" +
        "\"东西呢？\"其中一人问。\n\n" +
        "\"急什么。\"另一人往地上啐了一口，\"天亮前，货自然到。倒是你，后头有没有尾巴，查清楚了没有？\"\n\n" +
        "林砚没有再听。他退进阴影里，把袖口往上推了半寸，露出一截泛着旧铜色的小牌子。牌子上刻着一个字，被他的指腹一点点擦亮。\n\n" +
        "明天，就是那个人回来的日子。他等这一天，已经等了七年。";

    const string AuditJson =
        "{\"score\":86,\"summary\":\"本章节奏紧凑、对话自然，人物动机清晰。\",\"issues\":[" +
        "{\"dimension\":\"节奏与场景转换\",\"severity\":\"minor\",\"description\":\"开篇环境描写略多，进入冲突稍慢。\",\"suggestion\":\"可压缩前两段的环境铺垫，让主角更快进入核心事件。\",\"excerpt\":\"夜色压下来的时候\"}]}";

    const string MemoryJson =
        "{\"summary\":{\"summary\":\"林砚夜探城东老巷，窃听一场神秘交易，得知关键人物将于次日归来。\",\"keyEvents\":[\"林砚夜探老巷\",\"窃听到交易对话\",\"确定目标明日归来\"],\"characters\":[\"林砚\"],\"foreshadowing\":[\"铜牌上的字\"],\"endingHook\":\"等了七年的人明天回来\"}," +
        "\"characterStates\":[{\"characterName\":\"林砚\",\"location\":\"城东老巷\",\"physicalState\":\"轻伤未愈\",\"mentalState\":\"隐忍而警觉\",\"powerLevel\":\"\",\"possessions\":\"旧铜牌\",\"relationships\":\"\",\"notes\":\"\"}]," +
        "\"arcMilestones\":[]," +
        "\"characterGrowth\":[{\"characterName\":\"林砚\",\"chapterNumber\":1,\"type\":\"behavior\",\"before\":\"凡事独自承担，不轻易开口\",\"after\":\"开始主动确认线索，学会借助他人\",\"evidence\":\"向旧识打探交易细节\",\"trigger\":\"窃听交易后意识到自己掌握的信息不足\",\"importance\":3}]," +
        "\"memories\":[{\"type\":\"plot\",\"title\":\"七年前的约定\",\"content\":\"林砚与某人立下七年之约，如今期限将至。\",\"importance\":\"high\",\"characters\":[\"林砚\"],\"tags\":[\"约定\",\"主线\"]}]," +
        "\"foreshadowing\":[{\"title\":\"铜牌上的字\",\"description\":\"林砚随身携带的旧铜牌上刻有一个字，含义未明。\",\"action\":\"plant\",\"payoff\":\"\"}]," +
        "\"subplots\":[]," +
        "\"timeline\":[{\"time\":\"第七夜\",\"title\":\"夜探老巷\",\"description\":\"林砚窃听交易，确认目标明日归来。\",\"location\":\"城东老巷\",\"characters\":[\"林砚\"]}]}";

    const string Outline =
        "# 《试稿》大纲\n\n" +
        "## 一句话故事\n一个蛰伏七年的复仇者，在仇人归来的前夜卷入一场远超预想的阴谋。\n\n" +
        "## 核心冲突\n复仇与真相的拉扯：林砚要杀的人，或许并不是真正的仇人。\n\n" +
        "## 主角与关键人物\n- 林砚：主角，隐忍七年，身负旧仇。\n- 神秘归来者：关键人物，真相的钥匙。\n\n" +
        "## 分卷规划\n1. 卷一：归期——归来者现身，旧案重提。\n2. 卷二：迷雾——真相层层反转。\n3. 卷三：了断——复仇与救赎的抉择。\n\n" +
        "## 前十章细纲\n1. 夜探老巷，窃听交易，确认归期。\n2. 与旧识重逢，线索交织。\n3. 交易背后的人浮出水面。\n\n" +
        "## 伏笔与回收计划\n- 铜牌上的字：揭示主角真实身份。\n- 七年之约：真相的引信。";

    const string Characters =
        "# 人物设定\n\n" +
        "## 林砚（主角）\n" +
        "- 身份：隐姓埋名的复仇者\n" +
        "- 外貌：身形清瘦，右手虎口有旧疤\n" +
        "- 核心性格特质：冷静、隐忍、重情义、记仇、做事留有余地\n" +
        "- 动机：为七年前的旧案讨一个说法\n" +
        "- 背景：七年前家族因一桩旧案败落，他隐姓埋名蛰伏至今\n" +
        "- 说话方式：语气平淡克制，节奏偏慢；用词精准简短，不喜寒暄；句式多为短句，少用感叹；口头禅「急什么」；口癖：说到关键处会停顿；示例台词：「天亮之前，账总要算的。」\n" +
        "- 行为模式：先观察后动手；不轻易承诺，承诺必守；习惯把情绪压在细节里；遇到旧识先试探再交底\n" +
        "- 关系：与旧识保持距离，对恩人有求必应\n" +
        "- 成长弧线方向：从独自承担的复仇者，逐渐学会信任他人并面对真相的复杂";

    const string World =
        "# 世界观设定\n\n" +
        "## 地理\n一座被河流一分为二的古城，城东旧巷密集，城西商贾云集。\n\n" +
        "## 势力\n- 商会：暗中把持水运与货物。\n- 官府：表面清明，内有盘根错节。\n\n" +
        "## 禁忌\n- 入夜后城东旧巷不得生火点灯。";
}
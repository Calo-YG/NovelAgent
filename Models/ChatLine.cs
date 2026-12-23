using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NovelAgent.Models;

/// <summary>会话面板中的一条消息：用户指令、助手回复、工具调用卡片或流水线日志。</summary>
public sealed class ChatLine
{
    public ChatLine()
    {
    }

    public ChatLine(int id, string role, string kind, string text, string time)
    {
        Id = id;
        Role = role;
        Kind = kind;
        Text = text;
        Time = time;
    }

    public int Id { get; set; }
    public string Role { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string Time { get; set; } = "";

    /// <summary>推理模型的思考过程（可折叠展示）。</summary>
    public string? Thinking { get; set; }

    /// <summary>本轮调用的 token / 费用摘要。</summary>
    public string? UsageText { get; set; }

    /// <summary>工具调用卡片（role = "tool" 时使用）。</summary>
    public List<ToolCallInfo>? ToolCalls { get; set; }

    /// <summary>产出这条回复的 Bot（用于多 Bot 协作时的归属展示）。</summary>
    public string? BotId { get; set; }
    public string? BotName { get; set; }
    public string? BotEmoji { get; set; }

    [JsonIgnore] public bool HasBot => IsAssistant && !string.IsNullOrWhiteSpace(BotName);
    [JsonIgnore] public bool IsUser => Role == "user";
    [JsonIgnore] public bool IsAssistant => Role == "assistant";
    [JsonIgnore] public bool IsLog => Role == "log";
    [JsonIgnore] public bool IsTool => Role == "tool";
    [JsonIgnore] public bool HasThinking => !string.IsNullOrWhiteSpace(Thinking);
    [JsonIgnore] public bool HasUsage => !string.IsNullOrWhiteSpace(UsageText);
    [JsonIgnore] public bool HasToolCalls => ToolCalls is { Count: > 0 };

    public ToolCallInfo? Tool => ToolCalls is { Count: > 0 } ? ToolCalls[0] : null;
}
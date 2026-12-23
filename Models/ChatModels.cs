using System.Collections.Generic;

namespace NovelAgent.Models;

public enum ChatRole
{
    User,
    Assistant,
    System,
    Tool,
}

public sealed class ToolCallInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string Result { get; set; } = "";
    public bool IsError { get; set; }
    public bool IsRunning { get; set; }
}

public sealed class ChatMessage
{
    public string Id { get; set; } = "";
    public ChatRole Role { get; set; }
    public string Content { get; set; } = "";
    public string? Thinking { get; set; }
    public List<ToolCallInfo> ToolCalls { get; set; } = new();
    public string CreatedAt { get; set; } = "";
    public string? SkillName { get; set; }
    public bool IsError { get; set; }
}

public sealed class ChatSession
{
    public string BookId { get; set; } = "";
    public List<ChatMessage> Messages { get; set; } = new();
    public string UpdatedAt { get; set; } = "";
}

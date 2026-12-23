using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>一次会话的持久化记录：会话指令面板的完整消息列表，用于会话历史的浏览、恢复与删除。</summary>
public sealed class ChatSessionRecord
{
    public string Id { get; set; } = "";
    public string BookId { get; set; } = "";
    public string BookTitle { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>会话使用的 Bot（恢复会话时自动切回对应 Bot）。</summary>
    public string BotId { get; set; } = "";
    public string BotName { get; set; } = "";

    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public List<ChatLine> Messages { get; set; } = new();
}

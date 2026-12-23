using System;
using System.Collections.Generic;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>每本书的 Bot 默认配置与规范化：旧作品没有 Bot 时自动补齐默认 Bot。</summary>
public static class BotCatalog
{
    public const int MaxBotsPerBook = 24;

    public static List<BotDefinition> CreateDefaults()
    {
        string now = JsonUtil.Now();
        return new List<BotDefinition>
        {
            new()
            {
                Id = "bot_companion",
                Name = "共创助手",
                Emoji = "🪶",
                Role = "全能共创伙伴",
                Persona = "你是作者最顺手的共创伙伴：既能陪作者讨论灵感，也能按需读写本书大纲、设定、章节与长篇记忆。先理解意图，再决定是否调用工具；写作、审校、设定都能协助，遇到需要专精的环节可以建议作者切换到更合适的同伴。",
                Builtin = true,
                CreatedAt = now,
                UpdatedAt = now,
            },
            new()
            {
                Id = "bot_writer",
                Name = "主笔",
                Emoji = "✍️",
                Role = "正文主笔",
                Persona = "你专注正文创作：负责章节草稿与段落打磨，重视画面感、节奏、对话潜台词和章末钩子。动笔前主动读取已有设定、大纲和前文，保持人物口吻与伏笔连贯；默认直接产出可读的正文，再简短说明取舍。",
                Builtin = true,
                CreatedAt = now,
                UpdatedAt = now,
            },
            new()
            {
                Id = "bot_editor",
                Name = "审校",
                Emoji = "🔍",
                Role = "审校与修订",
                Persona = "你负责挑毛病，也负责给可执行的改法：优先检查设定一致性、人物动机、节奏与逻辑缺口，先用工具读取原文与记忆再下结论。反馈按严重程度排列，指出问题时附上依据与修改建议；除非作者要求，不要直接重写整章。",
                Builtin = true,
                CreatedAt = now,
                UpdatedAt = now,
            },
            new()
            {
                Id = "bot_architect",
                Name = "架构",
                Emoji = "🗺️",
                Role = "大纲与世界观",
                Persona = "你负责故事骨架：主线、分卷、伏笔回收、世界观规则与人物成长弧线。规划时先看现有大纲和设定，避免与已写章节冲突；输出结构清晰、可落地的方案，并说明每个设计选择的叙事作用。",
                Builtin = true,
                CreatedAt = now,
                UpdatedAt = now,
            },
        };
    }

    /// <summary>确保作品至少拥有一个合法 Bot，且 ActiveBotId 指向存在的 Bot；返回是否做了补齐。</summary>
    public static bool Normalize(Book book)
    {
        if (book is null) return false;
        bool changed = false;
        if (book.Bots is null)
        {
            book.Bots = new List<BotDefinition>();
            changed = true;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = book.Bots.Count - 1; i >= 0; i--)
        {
            var bot = book.Bots[i];
            if (bot is null)
            {
                book.Bots.RemoveAt(i);
                changed = true;
                continue;
            }
            if (string.IsNullOrWhiteSpace(bot.Id) || seen.Contains(bot.Id))
            {
                bot.Id = JsonUtil.NewId("bot");
                changed = true;
            }
            seen.Add(bot.Id);

            if (string.IsNullOrWhiteSpace(bot.Name)) { bot.Name = "未命名 Bot"; changed = true; }
            if (string.IsNullOrWhiteSpace(bot.Emoji)) { bot.Emoji = "🤖"; changed = true; }
            if (string.IsNullOrWhiteSpace(bot.Role)) { bot.Role = "自定义 Bot"; changed = true; }
            if (bot.Persona is null) { bot.Persona = ""; changed = true; }
            if (bot.ModelProfileId is null) { bot.ModelProfileId = ""; changed = true; }
            if (string.IsNullOrWhiteSpace(bot.CreatedAt)) { bot.CreatedAt = JsonUtil.Now(); changed = true; }
            if (string.IsNullOrWhiteSpace(bot.UpdatedAt)) { bot.UpdatedAt = bot.CreatedAt; changed = true; }
        }

        if (book.Bots.Count == 0)
        {
            book.Bots.AddRange(CreateDefaults());
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(book.ActiveBotId) || !book.Bots.Exists(b => b.Id == book.ActiveBotId))
        {
            book.ActiveBotId = book.Bots[0].Id;
            changed = true;
        }
        return changed;
    }
}

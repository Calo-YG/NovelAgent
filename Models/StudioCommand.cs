using System;
using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>一条会话指令的定义（斜杠命令）。</summary>
public sealed class StudioCommand
{
    public string Name { get; init; } = "";
    public string Title { get; init; } = "";
    public string Short { get; init; } = "";
    public string Usage { get; init; } = "";
    public string Description { get; init; } = "";
    public bool TakesArgs { get; init; }
    public bool Chip { get; init; }
    public bool NeedsChapter { get; init; }
    public bool NeedsBook { get; init; } = true;
}

/// <summary>会话指令清单。</summary>
public static class StudioCommands
{
    public static readonly IReadOnlyList<StudioCommand> All = new List<StudioCommand>
    {
        new() { Name = "next", Title = "生成下一章", Short = "生成下一章", Usage = "/next [创作指令]", Description = "运行完整流水线：架构 → 写作 → 校验 → 审校 → 修订 → 记忆。", TakesArgs = true, Chip = true },
        new() { Name = "draft", Title = "仅写作", Short = "仅写作", Usage = "/draft [创作指令]", Description = "只调用写手生成草稿，不做审校与修订。", TakesArgs = true, Chip = true },
        new() { Name = "audit", Title = "审校当前章", Short = "审校", Usage = "/audit", Description = "对当前章节运行审校，输出得分与问题清单。", Chip = true, NeedsChapter = true },
        new() { Name = "revise", Title = "修订当前章", Short = "修订", Usage = "/revise [修订要求]", Description = "按审校意见做点修（spot-fix），不重写整章。", TakesArgs = true, Chip = true, NeedsChapter = true },
        new() { Name = "memory", Title = "抽取记忆", Short = "抽取记忆", Usage = "/memory", Description = "从当前章节抽取摘要、伏笔、支线与时间线。", Chip = true, NeedsChapter = true },
        new() { Name = "save", Title = "保存章节", Short = "保存", Usage = "/save", Description = "保存当前章节的标题与正文。", Chip = true, NeedsChapter = true },
        new() { Name = "approve", Title = "批准章节", Short = "批准", Usage = "/approve", Description = "保存并把当前章节标记为已批准。", Chip = true, NeedsChapter = true },
        new() { Name = "outline", Title = "生成大纲", Short = "大纲", Usage = "/outline [要求]", Description = "生成或重写本书大纲 outline.md。", TakesArgs = true, Chip = true },
        new() { Name = "characters", Title = "生成人物", Short = "人物", Usage = "/characters [要求]", Description = "生成人物设定 characters.md。", TakesArgs = true, Chip = true },
        new() { Name = "world", Title = "生成世界观", Short = "世界观", Usage = "/world [要求]", Description = "生成世界观设定 world_setting.md。", TakesArgs = true, Chip = true },
        new() { Name = "open", Title = "打开章节", Short = "打开章节", Usage = "/open <章号>", Description = "切换到指定章节并显示正文。", TakesArgs = true },
        new() { Name = "text", Title = "正文视图", Short = "正文视图", Usage = "/text", Description = "中间区域切换到章节正文。" },
        new() { Name = "lore", Title = "资料库视图", Short = "资料库视图", Usage = "/lore", Description = "中间区域切换到资料库。" },
        new() { Name = "help", Title = "指令帮助", Short = "帮助", Usage = "/help", Description = "列出全部会话指令及用法。", NeedsBook = false },
        new() { Name = "new", Title = "新建会话", Short = "新建会话", Usage = "/new", Description = "保存当前会话并开始一个新会话。", NeedsBook = false },
        new() { Name = "sessions", Title = "会话历史", Short = "会话历史", Usage = "/sessions", Description = "打开或关闭会话历史面板，可恢复、删除历史会话。", NeedsBook = false },
        new() { Name = "clear", Title = "清空会话", Short = "清空会话", Usage = "/clear", Description = "保存当前会话并开始一个新会话。", NeedsBook = false },
        new() { Name = "find", Title = "全书搜索", Short = "搜索", Usage = "/find <关键词>", Description = "在当前作品的章节、设定文档与长篇记忆中搜索关键词。", TakesArgs = true, Chip = true },
        new() { Name = "versions", Title = "章节历史版本", Short = "历史版本", Usage = "/versions", Description = "查看当前章节自动保存的历史版本（最新在前），可恢复到任意版本。", Chip = true, NeedsChapter = true },
        new() { Name = "restore", Title = "恢复历史版本", Short = "恢复版本", Usage = "/restore <序号>", Description = "把当前章节恢复到指定历史版本（1 为最近版本）。", TakesArgs = true, NeedsChapter = true },
        new() { Name = "export", Title = "导出作品", Short = "导出", Usage = "/export [md|txt]", Description = "把当前作品导出为 Markdown 或 TXT 文件，默认保存到「文档\\墨语导出」。", TakesArgs = true, Chip = true },
        new() { Name = "filter", Title = "章节筛选", Short = "筛选", Usage = "/filter [all|draft|revised|approved|short|long]", Description = "按状态或字数筛选章节侧栏：全部 / 草稿 / 已修订 / 已批准 / 偏短 / 偏长（按每章目标 ±15% 判断）。" },
        new() { Name = "check", Title = "一致性检查", Short = "一致性检查", Usage = "/check", Description = "检查长篇记忆与人物设定之间的一致性，列出可能的问题与建议。", Chip = true },
        new() { Name = "selfcheck", Title = "自检查", Short = "自检查", Usage = "/selfcheck", Description = "运行应用与当前作品自检查：模型配置、存储、技能、章节、设定、长篇记忆与一致性，并输出摘要。", NeedsBook = false },
        new() { Name = "goal", Title = "每日字数目标", Short = "字数目标", Usage = "/goal [字数]", Description = "设置每日写作字数目标；不带参数时显示今日进度。", TakesArgs = true, NeedsBook = false },
        new() { Name = "growth", Title = "人物成长", Short = "人物成长", Usage = "/growth [人物名]", Description = "查看人物的性格标签、说话方式、行为模式与自生长记录；带人物名只看该人物。", TakesArgs = true },
        new() { Name = "stats", Title = "写作统计", Short = "统计", Usage = "/stats", Description = "查看今日码字进度、连续码字天数、近 7 日趋势、累计码字与当前作品统计。", NeedsBook = false },
        new() { Name = "bot", Title = "Bot 管理", Short = "Bot", Usage = "/bot [名称或序号]", Description = "查看或切换本书的 Bot；不带参数时打开 Bot 管理面板，可按名称或序号切换当前对话的 Bot。", TakesArgs = true },
    };

    public static StudioCommand? Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        for (int i = 0; i < All.Count; i++)
            if (string.Equals(All[i].Name, name, StringComparison.OrdinalIgnoreCase)) return All[i];
        return null;
    }
}
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AwAUI.Icons.Lucide;
using AwAUI.Shadcn;
using AwAUI.Svg;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

public sealed partial class StudioState
{
    // ---- 当前作品 ----

    public Book? CurrentBook()
    {
        var id = SelectedBookId.Value;
        var list = Books.Value;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == id) return list[i];
        return null;
    }

    public string CurrentBookTitle()
    {
        var b = CurrentBook();
        return b is null ? "未选择作品" : b.Title;
    }

    public string TopbarSubtitle()
    {
        var b = CurrentBook();
        if (b is null) return "从左侧选择或新建一部作品";
        return string.IsNullOrWhiteSpace(b.Premise) ? "尚未填写简介" : b.Premise;
    }

    public string CurrentPremise() => CurrentBook()?.Premise ?? "";

    public string StatsLine()
    {
        var s = Stats.Value;
        if (s is null) return "暂无统计";
        return $"共 {s.ChapterCount} 章 · {s.TotalWords} 字 · 已批准 {s.ApprovedCount} · 平均审校 {s.AverageAuditScore} 分";
    }

    // ---- 导航 ----

    public string MenuClass(string tab) => ActiveTab.Value == tab ? "menu-item is-selected" : "menu-item";

    public string DashboardMenuClass() => MenuClass("dashboard");
    public string WorkspaceMenuClass() => MenuClass("workspace");
    public string SkillsMenuClass() => MenuClass("skills");
    public string SelfCheckMenuClass() => MenuClass("selfcheck");
    public string SettingsMenuClass() => MenuClass("settings");

    /// <summary>是否处于「当前作品」页面（创作台：写作、章节与资料库合并在同一页面）。</summary>
    public bool IsBookTab() => ActiveTab.Value == "workspace";

    public string ActivePageTitle() => ActiveTab.Value switch
    {
        "workspace" => "创作台",
        "style" => "文风训练",
        "deconstruct" => "拆书",
        "skills" => "技能",
        "selfcheck" => "自检查",
        "settings" => "设置",
        _ => "工作台",
    };

    public string ActivePageHint() => ActiveTab.Value switch
    {
        "workspace" => "左侧章节 · 中间正文与资料库 · 右侧会话指令",
        "style" => "独立文风训练：生成 style_guide.md，写作、修订与对话助手自动参考",
        "deconstruct" => "独立拆书：生成 deconstruction.md，写手与修订师写作时参考",
        "skills" => "写作技能与校验规则",
        "selfcheck" => "检查应用环境、模型配置、存储与当前作品数据健康度",
        "settings" => "管理多个模型 API 配置，随时切换当前使用的大模型",
        _ => "汇总全部作品：查看进度与统计，点击任意作品进入创作",
    };

    public string PageContextText()
    {
        if (ActiveTab.Value == "dashboard")
            return Overviews.Value.Count == 0 ? "还没有作品" : $"共 {Overviews.Value.Count} 部作品 · 总字数 {TotalWordsText()}";
        if ((IsBookTab() || IsStyleTab() || IsDeconstructTab()) && HasBook())
            return $"当前作品：《{CurrentBookTitle()}》";
        return $"共 {Overviews.Value.Count} 部作品";
    }

    public string ThemeToggleText() => Dark.Value ? "浅色模式" : "深色模式";

    public SvgDocument ThemeIcon() => Dark.Value ? LucideIcons.Sun : LucideIcons.Moon;

    // ---- 统计面板 ----

    public int StatChapters() => Stats.Value?.ChapterCount ?? 0;
    public int StatWords() => Stats.Value?.TotalWords ?? 0;
    public int StatApproved() => Stats.Value?.ApprovedCount ?? 0;
    public int StatDraft() => Stats.Value?.DraftCount ?? 0;
    public int StatCharacters() => Stats.Value?.CharacterCount ?? 0;
    public int StatMemories() => Stats.Value?.MemoryCount ?? 0;
    public int StatForeshadow() => Stats.Value?.OpenForeshadowingCount ?? 0;
    public int StatSubplots() => Stats.Value?.ActiveSubplotCount ?? 0;
    public int StatGrowth() => Stats.Value?.GrowthCount ?? 0;
    public string StatAvgScore() => Stats.Value is null ? "—" : Stats.Value.AverageAuditScore.ToString("0.#", CultureInfo.InvariantCulture);

    // ---- 流水线步骤指示器 ----

    static readonly PipelineStage[] _pipelineSteps =
    {
        PipelineStage.Architect, PipelineStage.Writer, PipelineStage.Validator,
        PipelineStage.Auditor, PipelineStage.Reviser, PipelineStage.Memory,
    };

    int StepIndexOf(PipelineStage s)
    {
        for (int i = 0; i < _pipelineSteps.Length; i++)
            if (_pipelineSteps[i] == s) return i;
        return -1;
    }

    public string StepClass(int i)
    {
        if (i < StepIndex.Value) return "step step-done";
        if (i == StepIndex.Value) return "step step-active";
        return "step";
    }

    static readonly string[] _pipelineStepNames = { "架构", "写作", "校验", "审校", "修订", "记忆" };

    public string StepLabel(int i) => i >= 0 && i < _pipelineStepNames.Length ? _pipelineStepNames[i] : "";

    public string StepConnectorClass(int i) => i < StepIndex.Value ? "step-connector step-connector-done" : "step-connector";

    // ---- 章节 ----

    public string ChapterDotClass(ChapterFileInfo c) => c.Status switch
    {
        Models.ChapterStatus.Approved => "chapter-dot dot-approved",
        Models.ChapterStatus.Published => "chapter-dot dot-published",
        Models.ChapterStatus.Revised => "chapter-dot dot-revised",
        _ => "chapter-dot dot-draft",
    };

    public string ChapterLabel(ChapterFileInfo c)
    {
        string t = (c.Title ?? "").Trim();
        if (t.Length == 0) return c.Number + ". 未命名章节";
        return t.StartsWith($"第{c.Number}章", StringComparison.Ordinal) ? t : c.Number + ". " + t;
    }

    public string BookButtonClass(Book b) => b.Id == SelectedBookId.Value ? "side-item is-selected" : "side-item";

    public string ChapterButtonClass(ChapterFileInfo c) => c.Number == SelectedChapterNumber.Value ? "side-item is-selected" : "side-item";

    public int CurrentWordCount() => Chapter.CountWords(ChapterContent.Value);

    public int CurrentCharCount() => string.IsNullOrEmpty(ChapterContent.Value) ? 0 : ChapterContent.Value.Length;

    public int CurrentParagraphCount()
    {
        var text = ChapterContent.Value;
        if (string.IsNullOrEmpty(text)) return 0;
        int n = 0;
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i == text.Length || text[i] == '\n')
            {
                if (i > start)
                {
                    bool hasContent = false;
                    for (int j = start; j < i; j++)
                    {
                        if (!char.IsWhiteSpace(text[j])) { hasContent = true; break; }
                    }
                    if (hasContent) n++;
                }
                start = i + 1;
            }
        }
        return n;
    }

    public string CurrentReadTime()
    {
        int words = CurrentWordCount();
        if (words == 0) return "0 分钟";
        int minutes = (int)Math.Ceiling(words / 300.0);
        return minutes + " 分钟";
    }

    // ---- 流式输出显示 ----

    public string StreamLabelText() => string.IsNullOrWhiteSpace(StreamLabel.Value) ? "等待输出" : StreamLabel.Value;

    public string StreamWordCountText() => Chapter.CountWords(StreamText.Value) + " 字";

    public bool HasStreamText() => StreamText.Value.Length > 0;

    public string StreamDisplayText()
    {
        var t = StreamText.Value;
        const int Max = 2400;
        if (t.Length > Max)
        {
            int cut = t.Length - Max;
            int nl = t.IndexOf('\n', cut);
            if (nl >= 0 && nl < t.Length - 1) cut = nl + 1;
            t = "…\n" + t.Substring(cut);
        }
        return Streaming.Value ? t + "▍" : t;
    }

    public string StreamDotClass() => Streaming.Value ? "status-dot dot-live" : "status-dot dot-muted";

    public string StatusDotClass() => Busy.Value ? "status-dot dot-live" : "status-dot dot-muted";

    // ---- 审校 ----

    public ChapterSummary? CurrentSummary()
    {
        if (SelectedChapterNumber.Value <= 0) return null;
        foreach (var s in Bundle.Value.Summaries)
            if (s.ChapterNumber == SelectedChapterNumber.Value) return s;
        return null;
    }

    public bool HasChapterSummary() => CurrentSummary() is not null;
    public string ChapterSummaryText() => CurrentSummary()?.Summary ?? "";
    public string ChapterEndingHook() => CurrentSummary()?.EndingHook ?? "";
    public List<string> ChapterKeyEvents() => CurrentSummary()?.KeyEvents ?? new List<string>();

    public string AuditScoreText() => "审校 " + (ChapterAudit.Value?.Score ?? 0) + " 分";

    public BadgeVariant AuditScoreBadge()
    {
        var s = ChapterAudit.Value?.Score ?? 0;
        if (s >= 80) return BadgeVariant.Outline;
        if (s >= 60) return BadgeVariant.Secondary;
        return BadgeVariant.Destructive;
    }

    public bool HasAudit() => ChapterAudit.Value is not null;

    public List<AuditIssue> AuditIssues() => ChapterAudit.Value?.Issues ?? new List<AuditIssue>();

    public string AuditHeadline()
    {
        var a = ChapterAudit.Value;
        return a is null ? "" : $"审校得分 {a.Score} · 致命 {a.CriticalCount} · 严重 {a.MajorCount} · 轻微 {a.MinorCount}";
    }

    public string AuditSummary() => ChapterAudit.Value?.Summary ?? "";

    public string SeverityText(AuditSeverity s) => s switch
    {
        AuditSeverity.Info => "信息",
        AuditSeverity.Minor => "轻微",
        AuditSeverity.Major => "严重",
        AuditSeverity.Critical => "致命",
        _ => s.ToString(),
    };

    public BadgeVariant SeverityBadge(AuditSeverity s) => s switch
    {
        AuditSeverity.Major or AuditSeverity.Critical => BadgeVariant.Destructive,
        AuditSeverity.Minor => BadgeVariant.Secondary,
        _ => BadgeVariant.Outline,
    };

    // ---- 资料（文档 + 长篇记忆） ----

    string DocText(string fileName)
    {
        var id = SelectedBookId.Value;
        if (string.IsNullOrWhiteSpace(id)) return "（请先选择作品）";
        var t = Store.ReadDoc(id, fileName).Trim();
        return t.Length == 0 ? "（暂无内容）" : t;
    }

    public string OutlineText() => DocText(BookWorkspaceStore.OutlineFile);
    public string WorldText() => DocText(BookWorkspaceStore.WorldSettingFile);
    public string CharactersDocText() => DocText(BookWorkspaceStore.CharactersFile);
    public string RulesText() => DocText(BookWorkspaceStore.BookRulesFile);
    public string StyleText() => DocText(BookWorkspaceStore.StyleGuideFile);
    public string DeconstructionText() => DocText(BookWorkspaceStore.DeconstructionFile);

    public List<CharacterProfile> LoreCharacters() => Bundle.Value.Characters;
    public List<Subplot> LoreSubplots() => Bundle.Value.Subplots;

    public List<Foreshadowing> LoreForeshadowing() => Bundle.Value.Foreshadowing
        .FindAll(f => f.Status != ForeshadowingStatus.Resolved && f.Status != ForeshadowingStatus.Abandoned);

    public List<MemoryEntry> LoreMemories() => Bundle.Value.Memories
        .FindAll(m => m.Importance >= MemoryImportance.High);

    public List<TimelineEvent> LoreTimeline()
    {
        var list = new List<TimelineEvent>(Bundle.Value.Timeline);
        list.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        if (list.Count > 20) list.RemoveRange(20, list.Count - 20);
        return list;
    }

    public List<ChapterSummary> LoreSummaries()
    {
        var list = new List<ChapterSummary>(Bundle.Value.Summaries);
        list.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        return list;
    }

    public string RoleText(CharacterRole r) => r switch
    {
        CharacterRole.Protagonist => "主角",
        CharacterRole.Antagonist => "反派",
        CharacterRole.Supporting => "配角",
        _ => "龙套",
    };

    // ---- 人物自生长 ----

    public List<CharacterGrowthRecord> LoreGrowth()
    {
        var list = new List<CharacterGrowthRecord>(Bundle.Value.CharacterGrowth);
        list.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        return list;
    }

    public List<CharacterGrowthRecord> LoreCharacterGrowth(string name)
    {
        var list = Bundle.Value.CharacterGrowth.FindAll(g => g.CharacterName == name);
        list.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        if (list.Count > 5) list.RemoveRange(5, list.Count - 5);
        return list;
    }

    public string GrowthTypeText(GrowthType t) => t switch
    {
        GrowthType.Speech => "说话方式",
        GrowthType.Behavior => "行为模式",
        GrowthType.Relationship => "人物关系",
        GrowthType.Worldview => "世界观认知",
        _ => "性格",
    };

    public string CharacterTraitsText(CharacterProfile p) =>
        p.Traits.Count > 0 ? string.Join(" · ", p.Traits) : p.Personality;

    public string CharacterVoiceText(CharacterProfile p)
    {
        if (!p.Voice.IsEmpty) return p.Voice.Summary();
        return p.SpeechStyle;
    }

    public string CharacterBehaviorText(CharacterProfile p) =>
        p.BehaviorPatterns.Count > 0 ? string.Join("；", p.BehaviorPatterns) : "";

    public string CharacterGrowthDirectionText(CharacterProfile p) => p.GrowthDirection ?? "";

    public string CharacterGrowthLine(CharacterGrowthRecord g)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("第 ").Append(g.ChapterNumber).Append(" 章 · ").Append(GrowthTypeText(g.Type)).Append("：");
        if (!string.IsNullOrWhiteSpace(g.Before)) sb.Append(g.Before).Append(" → ");
        sb.Append(g.After);
        if (!string.IsNullOrWhiteSpace(g.Trigger)) sb.Append("（触发：").Append(g.Trigger).Append("）");
        return sb.ToString();
    }

    public string ForeshadowingStatusText(ForeshadowingStatus s) => s switch
    {
        ForeshadowingStatus.Resolved => "已回收",
        ForeshadowingStatus.Abandoned => "已放弃",
        ForeshadowingStatus.Hinted => "已推进",
        ForeshadowingStatus.PartiallyResolved => "部分回收",
        _ => "未回收",
    };

    public string SubplotStatusText(SubplotStatus s) => s switch
    {
        SubplotStatus.Resolved => "已完结",
        SubplotStatus.Paused => "暂停",
        SubplotStatus.Abandoned => "已放弃",
        _ => "进行中",
    };

    public string MemoryTypeText(MemoryType t) => t switch
    {
        MemoryType.Plot => "情节",
        MemoryType.Character => "人物",
        MemoryType.World => "世界观",
        MemoryType.Relationship => "关系",
        MemoryType.Item => "道具",
        MemoryType.Secret => "秘密",
        _ => "其他",
    };

    // ---- 状态与徽标 ----

    public string StatusText(ChapterStatus s) => ChapterStatusText.Of(s);

    // ---- 会话显示 ----

    public MessageAlign ChatAlign(ChatLine m) => m.IsUser ? MessageAlign.End : MessageAlign.Start;

    public string ChatTimeClass(ChatLine m) => m.IsUser ? "chat-time is-end" : "chat-time";

    public string ChatDotClass(ChatLine m) => "chat-log-dot" + m.Kind switch
    {
        "error" => " is-error",
        "warn" => " is-warn",
        "success" => " is-success",
        "stage" => " is-stage",
        _ => "",
    };

    public string ChatLogClass(ChatLine m) => "chat-log-text" + m.Kind switch
    {
        "error" => " is-error",
        "warn" => " is-warn",
        "success" => " is-success",
        "stage" => " is-stage",
        _ => "",
    };

    public bool ShowStreamingBubble() => Streaming.Value || HasStreamText() || HasStreamThinking();

    public bool HasChat() => Chat.Value.Count > 0;

    // ---- 对话式 Agent 显示（思考 / 工具卡片 / 用量） ----

    public bool HasStreamThinking() => StreamThinking.Value.Length > 0;

    public bool IsThinkingOpen(ChatLine m) => ExpandedThinkingId.Value == m.Id;

    public void ToggleThinking(int id) => ExpandedThinkingId.Value = ExpandedThinkingId.Value == id ? -1 : id;

    public string ThinkingClass(ChatLine m) => "chat-thinking" + (IsThinkingOpen(m) ? " is-open" : "");

    public string ThinkingToggleText(ChatLine m) => IsThinkingOpen(m) ? "收起思考过程" : "查看思考过程";

    public static string ToolDisplayName(string name) => name switch
    {
        "write_chapter" => "写作草稿",
        "run_pipeline" => "生成下一章",
        "audit_chapter" => "审校章节",
        "revise_chapter" => "修订章节",
        "rewrite_chapter" => "重写章节",
        "delete_chapter" => "删除章节",
        "extract_memory" => "抽取记忆",
        "generate_doc" => "生成设定",
        "save_doc" => "保存设定",
        "read_doc" => "读取设定",
        "list_chapters" => "章节列表",
        "read_chapter" => "读取章节",
        "update_chapter" => "修改章节",
        "update_character" => "更新人物",
        "character_growth" => "人物成长",
        "search_book" => "全书搜索",
        "check_consistency" => "一致性检查",
        "export_book" => "导出作品",
        "get_stats" => "作品统计",
        "train_style" => "文风训练",
        "deconstruct_book" => "拆书",
        "run_self_check" => "自检查",
        "list_chapter_versions" => "章节版本",
        "restore_chapter_version" => "恢复版本",
        "update_foreshadowing" => "更新伏笔",
        "update_subplot" => "更新支线",
        "set_book_target" => "调整目标",
        "explore_web_books" => "探索书库",
        "generate_image" => "生成配图",
        _ => string.IsNullOrWhiteSpace(name) ? "工具调用" : name,
    };

    public string ToolLabel(ChatLine m) => ToolDisplayName(m.Tool?.Name ?? "");

    public string ToolStateText(ChatLine m)
    {
        var t = m.Tool;
        if (t is null) return "";
        if (t.IsRunning) return "执行中…";
        return t.IsError ? "失败" : "已完成";
    }

    public string ToolCardClass(ChatLine m)
    {
        var t = m.Tool;
        if (t is null) return "chat-tool-card";
        if (t.IsRunning) return "chat-tool-card is-running";
        return t.IsError ? "chat-tool-card is-error" : "chat-tool-card is-done";
    }

    public string ToolDotClass(ChatLine m)
    {
        var t = m.Tool;
        if (t is null) return "chat-tool-dot";
        if (t.IsRunning) return "chat-tool-dot is-running";
        return t.IsError ? "chat-tool-dot is-error" : "chat-tool-dot is-done";
    }

    public bool HasToolArgs(ChatLine m)
    {
        var args = m.Tool?.Arguments;
        return !string.IsNullOrWhiteSpace(args) && args != "{}" && args != "{}";
    }

    public string ToolArgsText(ChatLine m) => m.Tool?.Arguments ?? "";

    public bool HasToolResult(ChatLine m) => !string.IsNullOrWhiteSpace(m.Tool?.Result);

    public string ToolResultText(ChatLine m) => m.Tool?.Result ?? "";

    // ---- 会话历史 ----

    public List<ChatSessionRecord> SessionItems() => SessionList.Value;

    public bool HasSessions() => SessionList.Value.Count > 0;

    public bool HasNoSessions() => SessionList.Value.Count == 0;

    public string SessionCountText() => SessionList.Value.Count == 0 ? "暂无历史会话" : $"共 {SessionList.Value.Count} 个会话";

    public string SessionBadgeText()
    {
        int n = SessionList.Value.Count;
        return n > 0 ? n.ToString(CultureInfo.InvariantCulture) : "";
    }

    public string SessionToggleClass() => ShowSessions.Value ? "cmd-chip is-active" : "cmd-chip";

    public string SessionToggleText()
    {
        string badge = SessionBadgeText();
        return badge.Length == 0 ? "历史" : "历史 " + badge;
    }

    public string SessionItemClass(ChatSessionRecord s) => s.Id == CurrentSessionId.Value ? "session-item is-active" : "session-item";

    public string SessionTitle(ChatSessionRecord s) => string.IsNullOrWhiteSpace(s.Title) ? "新会话" : s.Title;

    public string SessionBookLabel(ChatSessionRecord s) => string.IsNullOrWhiteSpace(s.BookTitle) ? "未关联作品" : "《" + s.BookTitle + "》";

    public string SessionTimeText(ChatSessionRecord s) => FormatSessionTime(s.UpdatedAt);

    public string SessionPreview(ChatSessionRecord s)
    {
        var messages = s.Messages;
        if (messages is null || messages.Count == 0) return "（空会话）";
        for (int i = messages.Count - 1; i >= 0; i--)
        {
            var m = messages[i];
            if (m is null || string.IsNullOrWhiteSpace(m.Text)) continue;
            string t = m.Text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (t.Length > 44) t = t.Substring(0, 44) + "…";
            return (m.IsUser ? "我：" : m.IsAssistant ? (string.IsNullOrWhiteSpace(m.BotName) ? "墨语：" : m.BotName + "：") : "") + t;
        }
        return "（空会话）";
    }

    static string FormatSessionTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        if (DateTime.TryParseExact(raw, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            || DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
        {
            var span = DateTime.Now - t;
            if (span.TotalSeconds < 60 && span.TotalSeconds > -60) return "刚刚";
            if (span.TotalMinutes < 60 && span.TotalMinutes > 0) return $"{(int)span.TotalMinutes} 分钟前";
            if (t.Date == DateTime.Today) return t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (t.Year == DateTime.Now.Year) return t.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            return t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return raw;
    }

    public List<StudioCommand> ChipCommands()
    {
        var list = new List<StudioCommand>();
        bool hasChapter = HasChapterSelected();
        foreach (var c in StudioCommands.All)
        {
            if (!c.Chip) continue;
            if (c.NeedsChapter && !hasChapter) continue;
            list.Add(c);
        }
        return list;
    }

    public bool ShowCommandHints()
    {
        var v = CommandInput.Value;
        if (string.IsNullOrEmpty(v) || v[0] != '/') return false;
        if (v.IndexOf(' ') >= 0 || v.IndexOf('\n') >= 0) return false;
        return CommandHints().Count > 0;
    }

    public List<StudioCommand> CommandHints()
    {
        var v = CommandInput.Value.Trim();
        string prefix = v.Length > 0 && v[0] == '/' ? v.Substring(1).TrimStart() : "";
        var list = new List<StudioCommand>();
        bool hasChapter = HasChapterSelected();
        foreach (var c in StudioCommands.All)
        {
            if (c.NeedsChapter && !hasChapter) continue;
            if (prefix.Length == 0
                || c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || c.Title.Contains(prefix, StringComparison.Ordinal))
                list.Add(c);
        }
        return list;
    }

    public string CommandPlaceholder() => "输入指令或直接对话，例如：帮我写下一章，主角进入都城；/help 查看指令";

    public string CommandHintText() => "Enter 发送 · Shift+Enter 换行 · 输入 / 查看全部指令";

    // ---- 中间区域与资料库 ----

    public bool IsTextPane() => WorkspacePane.Value == "text";
    public bool IsLorePane() => WorkspacePane.Value == "lore";
    public string TextPaneClass() => IsTextPane() ? "tab-btn tab-btn-active" : "tab-btn";
    public string LorePaneClass() => IsLorePane() ? "tab-btn tab-btn-active" : "tab-btn";

    public bool IsLoreDocs() => LoreTab.Value != "memory";
    public bool IsLoreMemory() => LoreTab.Value == "memory";
    public string LoreDocsTabClass() => IsLoreDocs() ? "tab-btn tab-btn-active" : "tab-btn";
    public string LoreMemoryTabClass() => IsLoreMemory() ? "tab-btn tab-btn-active" : "tab-btn";

    public List<LoreDocTab> LoreDocTabs() => new List<LoreDocTab>
    {
        new(0, "大纲", "outline.md"),
        new(1, "世界观设定", "world_setting.md"),
        new(2, "人物设定", "characters.md"),
        new(3, "本书规则", "book_rules.md"),
        new(4, "文风指南", "style_guide.md"),
        new(5, "拆书报告", "deconstruction.md"),
    };

    public string LoreDocClass(int index) => index == LoreDocIndex.Value ? "tab-btn tab-btn-active" : "tab-btn";

    public string LoreDocTitle() => LoreDocTabs()[Math.Clamp(LoreDocIndex.Value, 0, 5)].Title;

    public string LoreDocFile() => LoreDocTabs()[Math.Clamp(LoreDocIndex.Value, 0, 5)].File;

    public string LoreDocContent() => Math.Clamp(LoreDocIndex.Value, 0, 5) switch
    {
        1 => WorldText(),
        2 => CharactersDocText(),
        3 => RulesText(),
        4 => StyleText(),
        5 => DeconstructionText(),
        _ => OutlineText(),
    };

    public string LoreSummaryLine()
    {
        return $"人物 {LoreCharacters().Count} · 成长 {Bundle.Value.CharacterGrowth.Count} · 未回收伏笔 {LoreForeshadowing().Count} · 支线 {LoreSubplots().Count} · 摘要 {Bundle.Value.Summaries.Count} · 记忆 {LoreMemories().Count}";
    }

    public string ChapterPaneHint()
    {
        if (!HasChapterSelected()) return "尚未选择章节";
        return $"第 {SelectedChapterNumber.Value} 章 · {StatusText(ChapterStatus.Value)} · {CurrentWordCount()} 字";
    }

    public string ChapterLengthStatusText()
    {
        int target = WordsPerChapterTarget();
        if (target <= 0) return "";
        int words = CurrentWordCount();
        if (words <= 0) return "未填写";
        if (words < target * ChapterFilterService.ShortRatio) return "偏短";
        if (words > target * ChapterFilterService.LongRatio) return "偏长";
        return "字数达标";
    }

    public BadgeVariant ChapterLengthStatusBadge() => ChapterLengthStatusText() switch
    {
        "字数达标" => BadgeVariant.Outline,
        _ => BadgeVariant.Secondary,
    };

    public string ChapterLengthHintText()
    {
        int target = WordsPerChapterTarget();
        int min = (int)Math.Round(target * ChapterFilterService.ShortRatio);
        int max = (int)Math.Round(target * ChapterFilterService.LongRatio);
        return $"每章目标约 {FormatNumber(target)} 字（建议 {FormatNumber(min)}–{FormatNumber(max)} 字）";
    }
    public string TargetProgressText()
    {
        var b = CurrentBook();
        int target = b?.EffectiveTargetChapterCount ?? Book.DefaultTargetChapterCount;
        return $"{StatChapters()} / {target} 章";
    }

    public int TargetChapterCount() => CurrentBook()?.EffectiveTargetChapterCount ?? Book.DefaultTargetChapterCount;

    public int WordsPerChapterTarget() => CurrentBook()?.EffectiveWordsPerChapter ?? Book.DefaultWordsPerChapter;

    public long TargetWordCount() => CurrentBook()?.TargetWordCount ?? (long)Book.DefaultTargetChapterCount * Book.DefaultWordsPerChapter;

    public string TargetChaptersText() => $"{TargetChapterCount()} 章";

    public string WordsPerChapterText() => $"{BookOverviewFactory.FormatNumber(WordsPerChapterTarget())} 字";

    public string TargetWordsText() => BookOverviewFactory.FormatWordCount(TargetWordCount());

    public string TargetWordSummaryText() =>
        $"每章约 {BookOverviewFactory.FormatNumber(WordsPerChapterTarget())} 字 · 全书预计 {TargetWordsText()}";

    public string TargetWordProgressText()
    {
        long target = TargetWordCount();
        int words = StatWords();
        int pct = target > 0 ? (int)Math.Round(Math.Min(1.0, words / (double)target) * 100) : 0;
        long remaining = Math.Max(0, target - words);
        return remaining <= 0
            ? $"{pct}% · 已达成目标"
            : $"{pct}% · 剩余 {BookOverviewFactory.FormatWordCount(remaining)}";
    }

    public string TargetForecastText()
    {
        long target = TargetWordCount();
        int words = StatWords();
        long remaining = Math.Max(0, target - words);
        if (remaining <= 0) return "全书目标已完成";
        int remainingChapters = Math.Max(0, TargetChapterCount() - StatChapters());
        string remainingText = remainingChapters > 0
            ? $"剩余 {remainingChapters} 章 / {BookOverviewFactory.FormatWordCount(remaining)}"
            : $"剩余 {BookOverviewFactory.FormatWordCount(remaining)}";
        string baseText = $"当前 {FormatNumber(words)} 字 · {remainingText}";
        int daily = DailyGoal.Value;
        if (daily <= 0) return baseText;
        int days = (int)Math.Ceiling(remaining / (double)daily);
        return $"{baseText} · 按每日 {FormatNumber(daily)} 字约需 {days} 天";
    }

    public string AverageChapterWordsText()
    {
        int chapters = StatChapters();
        return chapters > 0
            ? $"{BookOverviewFactory.FormatNumber(StatWords() / chapters)} 字"
            : "—";
    }

    public string TargetEditorToggleText() => ShowTargetEditor.Value ? "收起目标" : "调整目标";

    public string TargetEditorPreviewText()
    {
        if (!TryParsePositiveInt(EditTargetChapters.Value, out int chapters) ||
            !TryParsePositiveInt(EditTargetWordsPerChapter.Value, out int wordsPerChapter))
            return "填写章节数量与每章字数后自动估算全书字数";
        chapters = Math.Clamp(chapters, 1, 10000);
        wordsPerChapter = Math.Clamp(wordsPerChapter, 1, 100000);
        return $"{chapters} 章 × 每章约 {BookOverviewFactory.FormatNumber(wordsPerChapter)} 字 ≈ 全书 {BookOverviewFactory.FormatWordCount((long)chapters * wordsPerChapter)}";
    }

    public string NewBookTargetPreviewText()
    {
        if (!TryParsePositiveInt(NewBookTargetChapters.Value, out int chapters) ||
            !TryParsePositiveInt(NewBookWordsPerChapter.Value, out int wordsPerChapter))
            return "填写章节数量与每章字数后自动估算全书字数";
        chapters = Math.Clamp(chapters, 1, 10000);
        wordsPerChapter = Math.Clamp(wordsPerChapter, 1, 100000);
        return $"{chapters} 章 × 每章约 {BookOverviewFactory.FormatNumber(wordsPerChapter)} 字 ≈ 全书 {BookOverviewFactory.FormatWordCount((long)chapters * wordsPerChapter)}";
    }

    public string SkillMetaText(SkillDefinition s) =>
        "分类 " + s.Category + " · v" + s.Version + (s.Tags.Count > 0 ? " · 标签 " + string.Join("、", s.Tags) : "");

    public string DataDirText() => AppPaths.RootDir;

    // ---- 多模型 API 设置 ----

    public LlmConfig? ActiveProfile()
    {
        var id = ActiveProfileId.Value;
        var list = Profiles.Value;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == id) return list[i];
        return list.Count > 0 ? list[0] : null;
    }

    public string ActiveProfileName() => ActiveProfile()?.Name ?? "未配置";

    public string ProfileStatusText()
    {
        var p = ActiveProfile();
        if (p is null) return "未配置模型";
        if (p.IsMock) return "Mock 模式";
        return string.IsNullOrWhiteSpace(p.Model) ? p.Name + " · 未填写模型" : p.Name + " · " + p.Model;
    }

    public string ProfileDotClass()
    {
        var p = ActiveProfile();
        if (p is null || p.IsMock) return "status-dot dot-muted";
        return string.IsNullOrWhiteSpace(p.Model) ? "status-dot dot-warn" : "status-dot dot-ok";
    }

    public bool IsActiveProfile(string id) => id == ActiveProfileId.Value;

    public string ProfileCardClass(string id) => IsActiveProfile(id) ? "profile-card is-active" : "profile-card";

    public string ProfileProviderText(LlmConfig p) => LlmPresets.ProviderLabel(p.Provider);

    public string ProfileModelText(LlmConfig p) =>
        string.IsNullOrWhiteSpace(p.Model) ? "（未填写模型）" : p.Model;

    public string ProfileEndpointText(LlmConfig p)
    {
        if (p.Provider == LlmProvider.Mock) return "离线 Mock，无需网络";
        return string.IsNullOrWhiteSpace(p.BaseUrl) ? "（未填写 Base URL）" : p.BaseUrl;
    }

    public string ProfileKeyText(LlmConfig p)
    {
        if (p.Provider == LlmProvider.Mock) return "无需密钥";
        if (string.IsNullOrWhiteSpace(p.ApiKey))
            return LlmPresets.IsLocalEndpoint(p.BaseUrl) ? "本地接口，无需密钥" : "未填写密钥（将使用 Mock）";
        string key = p.ApiKey.Trim();
        if (key.Length <= 8) return "••••••••";
        return key.Substring(0, 4) + "••••" + key.Substring(key.Length - 4);
    }

    public string ProfileModeBadge(LlmConfig p) => p.IsMock ? "Mock" : "在线";

    public BadgeVariant ProfileModeVariant(LlmConfig p) => p.IsMock ? BadgeVariant.Secondary : BadgeVariant.Outline;

    public string ProfileDotClassFor(LlmConfig p) =>
        p.IsMock ? "status-dot dot-muted" : string.IsNullOrWhiteSpace(p.Model) ? "status-dot dot-warn" : "status-dot dot-ok";

    public string EditorTitle() => string.IsNullOrWhiteSpace(EditingProfileId.Value) ? "新建模型配置" : "编辑模型配置";

    public bool HasProfiles() => Profiles.Value.Count > 0;

    public string PresetLabel(string key) => LlmPresets.Find(key)?.Label ?? key;

    public static IReadOnlyList<LlmPreset> Presets() => LlmPresets.All;

    public string ProviderOptionLabel(string value)
    {
        if (Enum.TryParse<LlmProvider>(value, out var p))
            return LlmPresets.ProviderLabel(p);
        return value;
    }

    public List<string> ProviderOptions() => new List<string>
    {
        nameof(LlmProvider.OpenAiCompatible),
        nameof(LlmProvider.Anthropic),
        nameof(LlmProvider.Mock),
    };

    public bool HasTestResult() => TestResult.Value.Length > 0;

    public string TestResultClass()
    {
        var t = TestResult.Value;
        if (t.StartsWith("连接成功", StringComparison.Ordinal) || t.StartsWith("Mock", StringComparison.Ordinal))
            return "test-result is-ok";
        if (t.StartsWith("连接失败", StringComparison.Ordinal))
            return "test-result is-fail";
        return "test-result";
    }

    // ---- 工作台（全部作品） ----

    public static string FormatNumber(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public int OverviewCount() => Overviews.Value.Count;
    public int TotalChapters() => SumOverviews(o => o.Stats.ChapterCount);
    public int TotalWords() => SumOverviews(o => o.Stats.TotalWords);
    public int TotalApproved() => SumOverviews(o => o.Stats.ApprovedCount);
    public int TotalCharacters() => SumOverviews(o => o.Stats.CharacterCount);
    public int TotalMemories() => SumOverviews(o => o.Stats.MemoryCount);
    public int TotalForeshadow() => SumOverviews(o => o.Stats.OpenForeshadowingCount);
    public int TotalSubplots() => SumOverviews(o => o.Stats.ActiveSubplotCount);
    public string TotalWordsText() => FormatNumber(TotalWords());

    int SumOverviews(Func<BookOverview, int> selector)
    {
        int sum = 0;
        var list = Overviews.Value;
        for (int i = 0; i < list.Count; i++) sum += selector(list[i]);
        return sum;
    }

    public string OverviewAvgScore()
    {
        double sum = 0;
        int scored = 0;
        var list = Overviews.Value;
        for (int i = 0; i < list.Count; i++)
        {
            sum += list[i].AuditScoreSum;
            scored += list[i].ScoredChapters;
        }
        return scored == 0 ? "—" : (sum / scored).ToString("0.#", CultureInfo.InvariantCulture);
    }

    public string BookCardClass(BookOverview o) => o.IsSelected ? "book-card is-current" : "book-card";

    public string CurrentGenreLabel() => GenreLibrary.Get(CurrentBook()?.Genre).Name;

    public string CurrentBookMetaShort()
    {
        var b = CurrentBook();
        if (b is null) return "";
        var s = Stats.Value;
        int chapters = s?.ChapterCount ?? 0;
        int words = s?.TotalWords ?? 0;
        return $"{GenreLibrary.Get(b.Genre).Name} · {chapters} 章 · {FormatNumber(words)} 字";
    }

    public bool HasBook() => CurrentBook() is not null;
    public bool HasBooks() => Books.Value.Count > 0;
    public bool HasChapters() => ChaptersList.Value.Count > 0;
    public bool HasChapterSelected() => SelectedChapterNumber.Value > 0;
}

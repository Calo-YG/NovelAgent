using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;
using Pi.Agent;
using Pi.Agent.Types;
using Pi.Ai.Types;
using PiChatMessage = Pi.Ai.Types.ChatMessage;

namespace NovelAgent.Services;

/// <summary>对话式共创 Agent 的事件回调（可能在后台线程触发，调用方需自行切回 UI 线程）。</summary>
public sealed class ChatAgentCallbacks
{
    public Action<string>? OnText { get; set; }
    public Action<string>? OnThinking { get; set; }
    public Action<ToolCallInfo>? OnToolStart { get; set; }
    public Action<ToolCallInfo>? OnToolEnd { get; set; }
    public Action<LlmUsage>? OnUsage { get; set; }
}

/// <summary>一次对话式 Agent 执行的汇总结果。</summary>
public sealed class ChatAgentResult
{
    public string Text { get; set; } = "";
    public string Thinking { get; set; } = "";
    public string Error { get; set; } = "";
    public bool Canceled { get; set; }
    public List<ToolCallInfo> Tools { get; } = new();
    public LlmUsage Usage { get; } = new();
    public bool Ok => string.IsNullOrWhiteSpace(Error) && !Canceled;
}

/// <summary>
/// 对话式共创 Agent：基于 Pi.Agent 的工具循环，把自然语言创作要求转成对本书工作区的实际读写操作。
/// 支持流式文本、思考过程、工具调用卡片、用量统计与中止/取消。
/// </summary>
public sealed class ChatAgentService
{
    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly MemoryStore _memory;
    readonly LlmService _llm;
    readonly NovelPipeline _pipeline;
    readonly SkillRegistry _skills;
    readonly BookSearchService _search;
    readonly BookExportService _exporter;
    readonly McpToolService _mcp;
    readonly StyleTrainingService _styleTrainer;
    readonly BookDeconstructionService _deconstructor;
    readonly SelfCheckService _selfChecker;
    readonly WebBookExploreService _bookExplorer;

    public ChatAgentService(
        BookWorkspaceStore store,
        ChapterFileService chapters,
        MemoryStore memory,
        LlmService llm,
        NovelPipeline pipeline,
        SkillRegistry skills,
        BookSearchService search,
        BookExportService exporter,
        McpToolService mcp,
        StyleTrainingService styleTrainer,
        BookDeconstructionService deconstructor,
        SelfCheckService selfChecker,
        WebBookExploreService bookExplorer)
    {
        _store = store;
        _chapters = chapters;
        _memory = memory;
        _llm = llm;
        _pipeline = pipeline;
        _skills = skills;
        _search = search;
        _exporter = exporter;
        _mcp = mcp;
        _styleTrainer = styleTrainer;
        _deconstructor = deconstructor;
        _selfChecker = selfChecker;
        _bookExplorer = bookExplorer;
    }

    /// <summary>外部 MCP 工具服务（供设置页与退出清理使用）。</summary>
    public McpToolService Mcp => _mcp;

    public async Task<ChatAgentResult> SendAsync(
        string bookId,
        string userText,
        IReadOnlyList<ChatLine>? history,
        ChatAgentCallbacks? callbacks = null,
        CancellationToken ct = default,
        BotDefinition? bot = null)
    {
        var result = new ChatAgentResult();
        string text = (userText ?? "").Trim();
        if (string.IsNullOrWhiteSpace(bookId) || string.IsNullOrWhiteSpace(text))
        {
            result.Error = string.IsNullOrWhiteSpace(bookId) ? "请先选择或创建一部作品。" : "请输入创作要求。";
            return result;
        }
        var book = _store.LoadBook(bookId);
        if (book is null)
        {
            result.Error = "作品不存在。";
            return result;
        }

        var cfg = _llm.ResolveProfile(bot?.ModelProfileId);
        var spec = _llm.ResolveSpec(cfg);
        string effort = string.IsNullOrWhiteSpace(cfg.ReasoningEffort) ? "medium" : cfg.ReasoningEffort.Trim().ToLowerInvariant();
        if (effort is not ("low" or "medium" or "high")) effort = "medium";

        string systemPrompt = await BuildSystemPromptAsync(bookId, book, text, ct, bot).ConfigureAwait(false);
        var messages = BuildHistoryMessages(history, bot?.Id);
        var tools = await BuildToolsAsync(bookId, ct).ConfigureAwait(false);

        var model = new Pi.Ai.Types.Model(
            spec.Id,
            string.IsNullOrWhiteSpace(spec.Name) ? spec.Id : spec.Name,
            spec.Api,
            spec.Provider,
            cfg.EnableReasoning ? effort : null);

        var options = new AgentOptions
        {
            SystemPrompt = systemPrompt,
            Messages = messages,
            Model = model,
            ThinkingLevel = cfg.EnableReasoning ? (ThinkingLevelText.Parse(effort) ?? ThinkingLevel.Medium) : ThinkingLevel.Off,
            Tools = tools,
            StreamFn = _llm.CreateAgentStreamFn(cfg),
            TransformContext = (list, token) => Task.FromResult(CompressHistory(list, _llm.ContextWindowFor(cfg))),
            ToolExecution = ToolExecutionMode.Sequential,
        };

        var agent = new Agent(options);
        var textSb = new StringBuilder();
        var thinkSb = new StringBuilder();
        bool sawTextDelta = false;
        bool sawThinkingDelta = false;
        var gate = new object();

        using var subscription = agent.Subscribe((ev, token) =>
        {
            switch (ev)
            {
                case AgentEvent.MessageUpdate update:
                    if (update.AssistantMessageEvent is AssistantMessageEvent.TextDelta td && !string.IsNullOrEmpty(td.Delta))
                    {
                        lock (gate)
                        {
                            sawTextDelta = true;
                            textSb.Append(td.Delta);
                        }
                        Safe(() => callbacks?.OnText?.Invoke(td.Delta));
                    }
                    else if (update.AssistantMessageEvent is AssistantMessageEvent.ThinkingDelta th && !string.IsNullOrEmpty(th.Delta))
                    {
                        lock (gate)
                        {
                            sawThinkingDelta = true;
                            thinkSb.Append(th.Delta);
                        }
                        Safe(() => callbacks?.OnThinking?.Invoke(th.Delta));
                    }
                    break;

                case AgentEvent.MessageEnd end when end.Message is AssistantMessage am:
                    if (!sawTextDelta)
                    {
                        string full = MockAgentStream.ContentText(am.Content);
                        if (full.Length > 0)
                        {
                            lock (gate)
                            {
                                textSb.Append(full);
                                sawTextDelta = true;
                            }
                            Safe(() => callbacks?.OnText?.Invoke(full));
                        }
                    }
                    if (!sawThinkingDelta)
                    {
                        string fullThink = string.Concat(am.Content.OfType<ThinkingContent>().Select(t => t.Thinking));
                        if (fullThink.Length > 0)
                        {
                            lock (gate)
                            {
                                thinkSb.Append(fullThink);
                                sawThinkingDelta = true;
                            }
                            Safe(() => callbacks?.OnThinking?.Invoke(fullThink));
                        }
                    }
                    if (am.UsageStats is not null)
                    {
                        var usage = LlmService.BuildUsage(am.UsageStats, am.Model ?? spec.Id, "chat");
                        lock (gate)
                        {
                            result.Usage.Add(usage);
                        }
                        Safe(() => callbacks?.OnUsage?.Invoke(usage));
                    }
                    break;

                case AgentEvent.ToolExecutionStart start:
                    {
                        var info = new ToolCallInfo
                        {
                            Id = start.ToolCallId ?? "",
                            Name = start.ToolName ?? "",
                            Arguments = StructuredOutput.ToolArgumentsText(start.Args),
                            IsRunning = true,
                        };
                        lock (gate) result.Tools.Add(info);
                        Safe(() => callbacks?.OnToolStart?.Invoke(info));
                    }
                    break;

                case AgentEvent.ToolExecutionEnd endTool:
                    {
                        ToolCallInfo? info;
                        lock (gate)
                        {
                            info = result.Tools.LastOrDefault(t => t.Id == endTool.ToolCallId && t.Name == endTool.ToolName)
                                ?? result.Tools.LastOrDefault(t => t.Id == endTool.ToolCallId);
                            if (info is null)
                            {
                                info = new ToolCallInfo { Id = endTool.ToolCallId ?? "", Name = endTool.ToolName ?? "" };
                                result.Tools.Add(info);
                            }
                            info.IsRunning = false;
                            info.IsError = endTool.IsError;
                            info.Result = Shorten(ToolResultText(endTool.Result), 600);
                        }
                        Safe(() => callbacks?.OnToolEnd?.Invoke(info));
                    }
                    break;
            }
            return Task.CompletedTask;
        });

        using var registration = ct.Register(() =>
        {
            try { agent.Abort(); } catch { }
        });

        try
        {
            await agent.Prompt(Messages.UserText(text)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result.Canceled = true;
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) result.Canceled = true;
            else result.Error = ex.Message;
        }

        lock (gate)
        {
            result.Text = textSb.ToString().Trim();
            result.Thinking = thinkSb.ToString().Trim();
            if (ct.IsCancellationRequested) result.Canceled = true;
        }
        if (result.Canceled && result.Text.Length == 0) result.Text = "（已取消）";
        return result;
    }

    // ---------------- 系统提示词与历史 ----------------

    async Task<string> BuildSystemPromptAsync(string bookId, Book book, string userText, CancellationToken ct, BotDefinition? bot = null)
    {
        var genre = GenreLibrary.Get(book.Genre);
        var sb = new StringBuilder();
        var chapters = _chapters.ListChapters(bookId);
        sb.AppendLine($"已写章节：{chapters.Count} 章。");
        if (chapters.Count > 0)
        {
            sb.AppendLine("最近章节：");
            foreach (var c in chapters.Skip(Math.Max(0, chapters.Count - 8)))
                sb.AppendLine($"- 第 {c.Number} 章《{c.Title}》（{ChapterStatusText.Of(c.Status)}，{c.WordCount} 字）");
        }
        else
        {
            sb.AppendLine("尚未写任何章节。");
        }
        string outline = _store.ReadOutline(bookId);
        if (!string.IsNullOrWhiteSpace(outline))
            sb.AppendLine("\n## 大纲（节选）\n" + Shorten(outline.Trim(), 1800));
        string structured = BuildStructuredCharacterBlock(bookId);
        if (structured.Length > 0)
            sb.AppendLine("\n## 结构化人物（性格 / 说话方式 / 行为模式 / 成长轨迹）\n" + Shorten(structured, 1600));
        string characters = _store.ReadCharacters(bookId);
        if (!string.IsNullOrWhiteSpace(characters))
            sb.AppendLine("\n## 人物设定（节选）\n" + Shorten(characters.Trim(), 1000));
        string world = _store.ReadWorldSetting(bookId);
        if (!string.IsNullOrWhiteSpace(world))
            sb.AppendLine("\n## 世界观（节选）\n" + Shorten(world.Trim(), 800));
        string styleGuide = _store.ReadStyleGuide(bookId);
        if (!string.IsNullOrWhiteSpace(styleGuide) && styleGuide.Trim().Length > 10)
            sb.AppendLine("\n## 文风指南（节选）\n" + Shorten(styleGuide.Trim(), 1200));
        string deconstruction = _store.ReadDeconstruction(bookId);
        if (!string.IsNullOrWhiteSpace(deconstruction) && deconstruction.Trim().Length > 10)
            sb.AppendLine("\n## 拆书报告（节选，用于借鉴写法与结构）\n" + Shorten(deconstruction.Trim(), 1200));
        string memory = _memory.BuildContext(bookId);
        if (!string.IsNullOrWhiteSpace(memory))
            sb.AppendLine("\n## 长篇记忆\n" + Shorten(memory.Trim(), 3000));

        string skillPrompt = await BuildSkillPromptAsync(bookId, userText, ct).ConfigureAwait(false);
        return PromptTemplates.ChatSystemPrompt(book, genre, sb.ToString(), skillPrompt, bot);
    }

    string BuildStructuredCharacterBlock(string bookId)
    {
        var bundle = _memory.Load(bookId);
        var sb = new StringBuilder();
        foreach (var p in bundle.Characters)
        {
            var parts = new List<string>();
            if (p.Traits.Count > 0) parts.Add("性格标签=" + string.Join("/", p.Traits));
            if (!string.IsNullOrWhiteSpace(p.Personality)) parts.Add("性格=" + p.Personality);
            string voice = p.Voice.IsEmpty ? p.SpeechStyle : p.Voice.Summary();
            if (!string.IsNullOrWhiteSpace(voice)) parts.Add("说话方式=" + voice);
            if (p.BehaviorPatterns.Count > 0) parts.Add("行为模式=" + string.Join("；", p.BehaviorPatterns));
            if (!string.IsNullOrWhiteSpace(p.GrowthDirection)) parts.Add("成长方向=" + p.GrowthDirection);
            if (parts.Count == 0) continue;
            sb.AppendLine("- " + p.Name + "：" + string.Join("；", parts));
        }
        if (bundle.CharacterGrowth.Count > 0)
        {
            sb.AppendLine("最近成长：");
            foreach (var g in bundle.CharacterGrowth.OrderByDescending(g => g.ChapterNumber).Take(8))
                sb.AppendLine($"- 第 {g.ChapterNumber} 章 {g.CharacterName}（{GrowthTypeText(g.Type)}）：{(string.IsNullOrWhiteSpace(g.Before) ? "" : g.Before + " → ")}{g.After}{(string.IsNullOrWhiteSpace(g.Trigger) ? "" : "；触发：" + g.Trigger)}");
        }
        return sb.ToString().Trim();
    }

    static string GrowthTypeText(GrowthType type) => type switch
    {
        GrowthType.Speech => "说话方式",
        GrowthType.Behavior => "行为模式",
        GrowthType.Relationship => "人物关系",
        GrowthType.Worldview => "世界观认知",
        _ => "性格",
    };

    static string ParseGrowthTypeText(string? field) => (field ?? "").Trim().ToLowerInvariant() switch
    {
        "speech" or "说话方式" or "说话" => "speech",
        "behavior" or "行为模式" or "行为" => "behavior",
        "relationship" or "关系" or "人物关系" => "relationship",
        "worldview" or "growth_direction" or "世界观" or "成长方向" => "worldview",
        "trait" or "特质" or "性格标签" => "trait",
        _ => "personality",
    };

    static List<string> SplitTraits(string text)
    {
        var parts = (text ?? "").Split(new[] { '、', '，', ',', '；', ';', '/', '|', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>();
        foreach (string p in parts)
        {
            string t = p.Trim().TrimEnd('。', '！', '!');
            if (t.Length == 0 || t.Length > 16) continue;
            if (!list.Contains(t)) list.Add(t);
        }
        return list;
    }

    async Task<string> BuildSkillPromptAsync(string bookId, string userText, CancellationToken ct)
    {
        var all = _skills.List(bookId);
        if (all.Count == 0) return "";
        var chosen = new List<SkillDefinition>();
        foreach (var s in all)
        {
            if (SkillMatches(s, userText)) chosen.Add(s);
            if (chosen.Count >= 3) break;
        }
        if (chosen.Count == 0 && all.Count > 1 && !_llm.Config.IsMock)
            chosen = await ClassifySkillsAsync(all, userText, ct).ConfigureAwait(false);
        if (chosen.Count == 0)
        {
            var fallback = all.FirstOrDefault(s => string.Equals(s.Name, "novel-studio", StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(s => string.Equals(s.Name, "full-pipeline", StringComparison.OrdinalIgnoreCase));
            if (fallback is not null) chosen.Add(fallback);
        }
        var sb = new StringBuilder();
        foreach (var s in chosen)
        {
            string part = SkillRegistry.BuildSkillPrompt(s);
            if (sb.Length + part.Length > 4500) break;
            sb.AppendLine(part);
        }
        return sb.ToString().Trim();
    }

    async Task<List<SkillDefinition>> ClassifySkillsAsync(IReadOnlyList<SkillDefinition> all, string userText, CancellationToken ct)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var s in all)
                sb.AppendLine($"- {s.Name}（{s.Title}）：{Shorten((s.Description ?? "").Replace('\n', ' '), 120)}");
            string user = "可用技能：\n" + sb + "\n用户请求：" + userText;
            var pick = await _llm.CompleteJsonAsync<SkillPick>(
                "你是技能路由器。只输出 JSON：{\"skills\":[\"技能名\"]}，选择最相关的 1-2 个技能；都不相关时返回空数组。",
                user, 0.0, null, ct).ConfigureAwait(false);
            var picked = new List<SkillDefinition>();
            if (pick?.Skills is null) return picked;
            foreach (string name in pick.Skills)
            {
                var found = all.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (found is not null && !picked.Contains(found)) picked.Add(found);
                if (picked.Count >= 2) break;
            }
            return picked;
        }
        catch
        {
            return new List<SkillDefinition>();
        }
    }

    sealed class SkillPick
    {
        public List<string>? Skills { get; set; }
    }

    static bool SkillMatches(SkillDefinition s, string userText)
    {
        string text = userText ?? "";
        if (text.Length == 0) return false;
        if (!string.IsNullOrWhiteSpace(s.Name) && text.Contains(s.Name, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(s.Title) && text.Contains(s.Title, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var tag in s.Tags)
            if (!string.IsNullOrWhiteSpace(tag) && text.Contains(tag, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(s.Description))
        {
            foreach (var word in SplitKeywords(s.Description))
                if (word.Length >= 2 && text.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static IEnumerable<string> SplitKeywords(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text ?? "")
        {
            if (char.IsLetterOrDigit(c) || c >= 0x4e00)
            {
                sb.Append(c);
            }
            else
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
            }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    static IReadOnlyList<PiChatMessage> BuildHistoryMessages(IReadOnlyList<ChatLine>? history, string? botId = null)
    {
        var list = new List<PiChatMessage>();
        if (history is null) return list;
        foreach (var line in history)
        {
            if (line is null || string.IsNullOrWhiteSpace(line.Text)) continue;
            if (line.IsUser)
            {
                list.Add(Messages.UserText(line.Text.Trim()));
            }
            else if (line.IsAssistant && !line.Text.StartsWith("（已取消）", StringComparison.Ordinal))
            {
                string text = line.Text.Trim();
                // 多 Bot 协作时标出其他 Bot 的发言，避免当前 Bot 把他人的回复当成自己的。
                if (!string.IsNullOrWhiteSpace(botId)
                    && !string.IsNullOrWhiteSpace(line.BotId)
                    && !string.Equals(line.BotId, botId, StringComparison.Ordinal))
                    text = $"【{line.BotName ?? "其他 Bot"}】{text}";
                list.Add(Messages.AssistantText(text, StopReason.Stop));
            }
        }
        return list;
    }

    static IReadOnlyList<PiChatMessage> CompressHistory(IReadOnlyList<PiChatMessage> messages, long contextWindow)
    {
        if (messages is null || messages.Count <= 3) return messages ?? Array.Empty<PiChatMessage>();
        var all = messages.ToList();
        int firstNonSystem = all.FindIndex(m => m is not SystemMessage);
        if (firstNonSystem < 0) return all;

        long budget = Math.Max(2048, (long)(Math.Max(contextWindow, 8192) * 0.7));
        long used = 0;
        int start = all.Count;
        bool keptUser = false;
        for (int i = all.Count - 1; i >= firstNonSystem; i--)
        {
            var m = all[i];
            long cost = EstimateMessage(m);
            if (keptUser && used + cost > budget)
                break;
            used += cost;
            if (m is UserMessage) keptUser = true;
            start = i;
        }
        while (start < all.Count && all[start] is ToolResultMessage) start++;
        if (start < firstNonSystem) start = firstNonSystem;

        var result = new List<PiChatMessage>();
        foreach (var m in all)
            if (m is SystemMessage) result.Add(m);
        if (start > firstNonSystem)
            result.Add(Messages.UserText("（较早的对话历史已省略，以节省上下文。）"));
        for (int i = start; i < all.Count; i++)
            if (all[i] is not SystemMessage) result.Add(all[i]);
        return result;
    }

    static long EstimateMessage(PiChatMessage message)
    {
        switch (message)
        {
            case SystemMessage sys:
                return TokenEstimator.Estimate(MockAgentStream.ContentText(sys.Content));
            case UserMessage user:
                return TokenEstimator.Estimate(MockAgentStream.ContentText(user.Content));
            case ToolResultMessage tool:
                return TokenEstimator.Estimate(MockAgentStream.ContentText(tool.Content));
            case AssistantMessage assistant:
                {
                    long total = 0;
                    foreach (var block in assistant.Content)
                    {
                        if (block is TextContent tc) total += TokenEstimator.Estimate(tc.Text);
                        else if (block is ThinkingContent th) total += TokenEstimator.Estimate(th.Thinking);
                        else if (block is ToolCallContent call) total += TokenEstimator.Estimate(call.Name + " " + StructuredOutput.ArgumentsToJson(call.Arguments));
                    }
                    return total;
                }
            default:
                return 0;
        }
    }

    // ---------------- 工具集 ----------------

    async Task<List<AgentTool>> BuildToolsAsync(string bookId, CancellationToken ct)
    {
        var tools = new List<AgentTool>();

        void Add(string name, string description, string label, string schemaJson, Func<JsonObject, CancellationToken, Task<string>> run)
        {
            var obj = JsonNode.Parse(schemaJson) as JsonObject ?? new JsonObject();
            var tool = new AgentTool(
                name,
                description,
                new ToolSchema(StructuredOutput.ToSchemaDictionary(obj)),
                label,
                async (callId, args, ct, update) =>
                {
                    try
                    {
                        string text = await run(ToObject(args), ct).ConfigureAwait(false);
                        return new AgentToolResult(new ContentBlock[] { new TextContent(string.IsNullOrWhiteSpace(text) ? "（无返回内容）" : text) });
                    }
                    catch (OperationCanceledException)
                    {
                        return AgentToolResult.FromError("操作已取消。");
                    }
                    catch (Exception ex)
                    {
                        return AgentToolResult.FromError(ex.Message);
                    }
                });
            tools.Add(tool);
        }

        void AddSync(string name, string description, string label, string schemaJson, Func<JsonObject, CancellationToken, string> run)
            => Add(name, description, label, schemaJson, (a, c) => Task.FromResult(run(a, c)));

        Add("write_chapter", "只调用写手生成指定章节（或下一章）的草稿并保存，不做审校与记忆抽取。",
            "写作草稿", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"章节号；省略则写下一章"},
              "title":{"type":"string","description":"章节标题"},
              "instruction":{"type":"string","description":"作者对本章的具体创作要求"}}}
            """,
            async (args, ct) =>
            {
                int? chapter = Int(args, "chapter");
                string? title = NullIfEmpty(Str(args, "title"));
                string? instruction = NullIfEmpty(Str(args, "instruction"));
                var res = await _pipeline.WriteChapterAsync(bookId, chapter is > 0 ? chapter : null, title, instruction, ct: ct).ConfigureAwait(false);
                return $"已生成草稿：第 {res.ChapterNumber} 章《{res.Title}》，共 {Chapter.CountWords(res.Content)} 字。";
            });

        Add("run_pipeline", "运行完整章节流水线：架构 → 写作 → 校验 → 审校 → 修订 → 记忆抽取。",
            "生成下一章", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"章节号；省略则生成下一章"},
              "title":{"type":"string","description":"章节标题"},
              "instruction":{"type":"string","description":"作者对本章的具体创作要求"}}}
            """,
            async (args, ct) =>
            {
                int? chapter = Int(args, "chapter");
                string? title = NullIfEmpty(Str(args, "title"));
                string? instruction = NullIfEmpty(Str(args, "instruction"));
                var res = await _pipeline.RunChapterAsync(bookId, chapter is > 0 ? chapter : null, title, instruction, ct: ct).ConfigureAwait(false);
                var sb = new StringBuilder();
                sb.Append($"已完成第 {res.ChapterNumber} 章《{res.Title}》，共 {Chapter.CountWords(res.Content)} 字。");
                if (res.Audit is not null)
                    sb.Append($" 审校得分 {res.Audit.Score}（致命 {res.Audit.CriticalCount}，严重 {res.Audit.MajorCount}，轻微 {res.Audit.MinorCount}）。");
                if (res.Revision is not null)
                    sb.Append($" 修订：{res.Revision.Notes}。");
                if (!string.IsNullOrWhiteSpace(res.Error))
                    sb.Append(" 错误：" + res.Error);
                return sb.ToString();
            });

        Add("audit_chapter", "对指定章节（或最新章节）运行审校，返回得分与问题清单。",
            "审校章节", """
            {"type":"object","properties":{"chapter":{"type":"integer","description":"章节号；省略则审校最新章节"}}}
            """,
            async (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                var audit = await _pipeline.AuditChapterAsync(bookId, n, ct: ct).ConfigureAwait(false);
                var sb = new StringBuilder();
                sb.Append($"第 {n} 章审校得分 {audit.Score}。");
                if (!string.IsNullOrWhiteSpace(audit.Summary)) sb.Append(" 总评：" + audit.Summary);
                var top = audit.Issues.OrderByDescending(i => i.Severity).Take(6).ToList();
                if (top.Count > 0)
                {
                    sb.AppendLine();
                    foreach (var issue in top)
                        sb.AppendLine($"- [{issue.Severity}] {issue.Dimension}：{issue.Description}（建议：{issue.Suggestion}）");
                }
                return sb.ToString().Trim();
            });

        Add("revise_chapter", "按审校意见或作者要求修订指定章节（默认点修 spot-fix）。",
            "修订章节", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"章节号；省略则修订最新章节"},
              "instruction":{"type":"string","description":"作者补充的修订要求"},
              "mode":{"type":"string","enum":["spot-fix","polish","rewrite"],"description":"修订模式"}}}
            """,
            async (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                string modeText = Str(args, "mode").ToLowerInvariant();
                var mode = modeText switch
                {
                    "polish" => RevisionMode.Polish,
                    "rewrite" => RevisionMode.Rewrite,
                    _ => RevisionMode.SpotFix,
                };
                var rev = await _pipeline.ReviseChapterAsync(bookId, n, mode, NullIfEmpty(Str(args, "instruction")), ct: ct).ConfigureAwait(false);
                return $"第 {n} 章修订结果：{rev.Notes}（AI 痕迹 {rev.OriginalMarkers} → {rev.RevisedMarkers}）。";
            });

        Add("rewrite_chapter", "整章重写指定章节：按作者要求重新生成整章正文并覆盖当前内容；旧版本自动保留在历史版本中，旧审校与本章记忆会被清理。",
            "重写章节", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"要重写的章节号"},
              "title":{"type":"string","description":"新的章节标题；省略则保留原标题"},
              "instruction":{"type":"string","description":"作者对重写的要求：保留或改变哪些情节、节奏、视角等"}},
              "required":["chapter"]}
            """,
            async (args, ct) =>
            {
                int n = (int)(Int(args, "chapter") ?? 0);
                if (n <= 0) throw new InvalidOperationException("请提供要重写的有效章节号。");
                var res = await _pipeline.RewriteChapterAsync(bookId, n, NullIfEmpty(Str(args, "title")), NullIfEmpty(Str(args, "instruction")), ct: ct).ConfigureAwait(false);
                return $"已重写第 {res.ChapterNumber} 章《{res.Title}》，共 {Chapter.CountWords(res.Content)} 字；旧版本已保留在历史版本，旧审校与本章记忆已清理，请重新审校与抽取记忆。";
            });

        Add("extract_memory", "从指定章节（或最新章节）抽取摘要、人物状态、伏笔、支线与时间线。",
            "抽取记忆", """
            {"type":"object","properties":{"chapter":{"type":"integer","description":"章节号；省略则处理最新章节"}}}
            """,
            async (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                await _pipeline.ExtractMemoryAsync(bookId, n, ct: ct).ConfigureAwait(false);
                return $"已从第 {n} 章抽取并更新长篇记忆。";
            });

        Add("generate_doc", "调用架构师生成或重写设定文档（大纲 / 人物 / 世界观），并保存到工作区。",
            "生成设定", """
            {"type":"object","properties":{
              "doc":{"type":"string","enum":["outline","characters","world"],"description":"文档类型"},
              "instruction":{"type":"string","description":"作者要求"}},
              "required":["doc"]}
            """,
            async (args, ct) =>
            {
                string doc = Str(args, "doc").ToLowerInvariant();
                string? instruction = NullIfEmpty(Str(args, "instruction"));
                string text = doc switch
                {
                    "characters" => await _pipeline.GenerateCharactersAsync(bookId, instruction, ct).ConfigureAwait(false),
                    "world" => await _pipeline.GenerateWorldAsync(bookId, instruction, ct).ConfigureAwait(false),
                    _ => await _pipeline.GenerateOutlineAsync(bookId, instruction, ct).ConfigureAwait(false),
                };
                string label = doc switch { "characters" => "人物设定", "world" => "世界观设定", _ => "大纲" };
                return $"已生成并保存{label}（{text.Length} 字）。\n预览：{Shorten(text.Trim(), 400)}";
            });

        AddSync("save_doc", "用给定内容覆盖保存设定文档（outline / world / characters / character_arcs / rules / style / summaries）。",
            "保存设定", """
            {"type":"object","properties":{
              "doc":{"type":"string","enum":["outline","world","characters","character_arcs","rules","style","summaries"],"description":"文档类型"},
              "content":{"type":"string","description":"完整文档内容"}},
              "required":["doc","content"]}
            """,
            (args, ct) =>
            {
                string doc = Str(args, "doc").ToLowerInvariant();
                string content = Str(args, "content");
                if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException("content 不能为空。");
                string label = doc switch
                {
                    "world" => "世界观设定",
                    "characters" => "人物设定",
                    "character_arcs" => "人物弧线",
                    "rules" => "本书规则",
                    "style" => "文风指南",
                    "summaries" => "章节摘要",
                    _ => "大纲",
                };
                switch (doc)
                {
                    case "world": _store.SaveWorldSetting(bookId, content); break;
                    case "characters": _store.SaveCharacters(bookId, content); break;
                    case "character_arcs": _store.SaveCharacterArcs(bookId, content); break;
                    case "rules": _store.SaveBookRules(bookId, content); break;
                    case "style": _store.SaveStyleGuide(bookId, content); break;
                    case "summaries": _store.SaveChapterSummaries(bookId, content); break;
                    default: _store.SaveOutline(bookId, content); break;
                }
                return $"已保存{label}（{content.Length} 字）。";
            });

        AddSync("read_doc", "读取设定文档内容（outline / world / characters / character_arcs / rules / style / summaries）。",
            "读取设定", """
            {"type":"object","properties":{
              "doc":{"type":"string","enum":["outline","world","characters","character_arcs","rules","style","summaries"],"description":"文档类型"}},
              "required":["doc"]}
            """,
            (args, ct) =>
            {
                string doc = Str(args, "doc").ToLowerInvariant();
                string content = doc switch
                {
                    "world" => _store.ReadWorldSetting(bookId),
                    "characters" => _store.ReadCharacters(bookId),
                    "character_arcs" => _store.ReadCharacterArcs(bookId),
                    "rules" => _store.ReadBookRules(bookId),
                    "style" => _store.ReadStyleGuide(bookId),
                    "summaries" => _store.ReadChapterSummaries(bookId),
                    _ => _store.ReadOutline(bookId),
                };
                return string.IsNullOrWhiteSpace(content) ? "（该文档暂无内容）" : Shorten(content.Trim(), 8000);
            });

        AddSync("list_chapters", "列出本书全部章节（章号、标题、状态、字数）。",
            "章节列表", """{"type":"object","properties":{}}""",
            (args, ct) =>
            {
                var list = _chapters.ListChapters(bookId);
                if (list.Count == 0) return "本书还没有章节。";
                var sb = new StringBuilder();
                foreach (var c in list)
                    sb.AppendLine($"- 第 {c.Number} 章《{c.Title}》· {ChapterStatusText.Of(c.Status)} · {c.WordCount} 字" + (c.AuditScore.HasValue ? $" · 审校 {c.AuditScore}" : ""));
                return sb.ToString().Trim();
            });

        AddSync("read_chapter", "读取指定章节（或最新章节）的正文。",
            "读取章节", """
            {"type":"object","properties":{"chapter":{"type":"integer","description":"章节号；省略则读取最新章节"}}}
            """,
            (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                var chapter = _chapters.ReadChapter(bookId, n) ?? throw new InvalidOperationException($"第 {n} 章不存在。");
                return $"第 {n} 章《{chapter.Title}》\n{Shorten(chapter.Content, 12000)}";
            });

        AddSync("update_chapter", "直接修改章节的标题、正文或状态（draft / revised / approved / published）。",
            "修改章节", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"章节号"},
              "title":{"type":"string"},
              "content":{"type":"string"},
              "status":{"type":"string","enum":["draft","revised","approved","published"]}},
              "required":["chapter"]}
            """,
            (args, ct) =>
            {
                int n = (int)(Int(args, "chapter") ?? 0);
                if (n <= 0) throw new InvalidOperationException("请提供有效的章节号。");
                var chapter = _chapters.ReadChapter(bookId, n) ?? throw new InvalidOperationException($"第 {n} 章不存在。");
                string? title = NullIfEmpty(Str(args, "title"));
                string? content = NullIfEmpty(Str(args, "content"));
                string? status = NullIfEmpty(Str(args, "status"));
                if (title is not null) chapter.Title = title;
                if (content is not null) chapter.Content = content;
                if (status is not null)
                {
                    chapter.Status = status.ToLowerInvariant() switch
                    {
                        "revised" => ChapterStatus.Revised,
                        "approved" => ChapterStatus.Approved,
                        "published" => ChapterStatus.Published,
                        _ => ChapterStatus.Draft,
                    };
                }
                chapter.UpdatedAt = JsonUtil.Now();
                _chapters.SaveChapter(bookId, chapter);
                return $"第 {n} 章已更新：{ChapterStatusText.Of(chapter.Status)}，{chapter.WordCount} 字。";
            });

        AddSync("delete_chapter", "删除指定章节及其审校记录、历史版本与该章摘要/记忆/时间线/成长记录。不可恢复，删除前请确认章节号。",
            "删除章节", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"要删除的章节号"}},
              "required":["chapter"]}
            """,
            (args, ct) =>
            {
                int n = (int)(Int(args, "chapter") ?? 0);
                if (n <= 0) throw new InvalidOperationException("请提供要删除的有效章节号。");
                var chapter = _chapters.ReadChapter(bookId, n) ?? throw new InvalidOperationException($"第 {n} 章不存在。");
                string title = chapter.Title;
                int words = chapter.WordCount;
                if (!_chapters.DeleteChapter(bookId, n)) throw new InvalidOperationException($"第 {n} 章删除失败。");
                _memory.RemoveChapterData(bookId, n);
                return $"已删除第 {n} 章《{title}》（原 {words} 字），并清理其审校记录、历史版本与该章摘要/记忆/时间线/成长记录。";
            });

        AddSync("search_book", "在当前作品的章节、设定文档与长篇记忆中搜索关键词。",
            "全书搜索", """
            {"type":"object","properties":{
              "query":{"type":"string","description":"关键词"},
              "limit":{"type":"integer","description":"最多返回条数，默认 10"}},
              "required":["query"]}
            """,
            (args, ct) =>
            {
                string query = Str(args, "query").Trim();
                if (query.Length == 0) throw new InvalidOperationException("query 不能为空。");
                int limit = Int(args, "limit") is > 0 ? Math.Min(Int(args, "limit")!.Value, 40) : 10;
                var hits = _search.Search(bookId, query, limit);
                if (hits.Count == 0)
                {
                    foreach (var token in SplitKeywords(query).OrderByDescending(t => t.Length).Take(4))
                    {
                        hits = _search.Search(bookId, token, limit);
                        if (hits.Count > 0) break;
                    }
                }
                if (hits.Count == 0) return $"未找到与「{query}」相关的内容。";
                var sb = new StringBuilder();
                sb.AppendLine($"找到 {hits.Count} 条与「{query}」相关的结果：");
                foreach (var h in hits.Take(limit))
                    sb.AppendLine($"- [{h.KindLabel}] {h.Title}（{h.Location}）：{h.Snippet}");
                return sb.ToString().Trim();
            });

        AddSync("update_character", "更新人物设定中会自生长的部分：性格/性格标签/说话方式/行为模式/人物关系/成长方向，并记录一次带依据的成长变化。",
            "更新人物", """
            {"type":"object","properties":{
              "character":{"type":"string","description":"人物姓名（或别名）"},
              "field":{"type":"string","enum":["personality","trait","speech","behavior","relationship","growth_direction","worldview"],"description":"要更新的维度，默认 personality"},
              "content":{"type":"string","description":"更新后的内容（trait/behavior 可一次给多条，用、或；分隔）"},
              "reason":{"type":"string","description":"变化依据：触发事件或正文证据"},
              "chapter":{"type":"integer","description":"发生变化的章节号，可省略"}},
             "required":["character","field","content"]}
            """,
            (args, ct) =>
            {
                string name = Str(args, "character").Trim();
                string content = Str(args, "content").Trim();
                if (name.Length == 0) throw new InvalidOperationException("character 不能为空。");
                if (content.Length == 0) throw new InvalidOperationException("content 不能为空。");
                string field = ParseGrowthTypeText(Str(args, "field"));
                string reason = Str(args, "reason").Trim();
                int? chapterArg = Int(args, "chapter");
                var bundle = _memory.Load(bookId);
                var profile = bundle.Characters.Find(p => p.Name == name || p.Aliases.Contains(name));
                string now = JsonUtil.Now();
                if (profile is null)
                {
                    profile = new CharacterProfile
                    {
                        Id = JsonUtil.NewId("char"),
                        Name = name,
                        Role = CharacterRole.Supporting,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    bundle.Characters.Add(profile);
                }
                string before;
                GrowthType growthType;
                string after = content;
                switch (field)
                {
                    case "speech":
                        before = profile.SpeechStyle;
                        profile.SpeechStyle = content;
                        if (string.IsNullOrWhiteSpace(profile.Voice.Tone)) profile.Voice.Tone = content;
                        growthType = GrowthType.Speech;
                        break;
                    case "behavior":
                        before = profile.BehaviorPatterns.Count == 0 ? "" : string.Join("；", profile.BehaviorPatterns);
                        foreach (string item in content.Split(new[] { '；', ';', '、', '|' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string t = item.Trim();
                            if (t.Length == 0) continue;
                            if (!profile.BehaviorPatterns.Contains(t)) profile.BehaviorPatterns.Add(t);
                        }
                        if (profile.BehaviorPatterns.Count > 8) profile.BehaviorPatterns.RemoveRange(8, profile.BehaviorPatterns.Count - 8);
                        growthType = GrowthType.Behavior;
                        break;
                    case "relationship":
                        before = profile.Relationships;
                        profile.Relationships = content;
                        growthType = GrowthType.Relationship;
                        break;
                    case "worldview":
                        before = profile.GrowthDirection;
                        profile.GrowthDirection = content;
                        growthType = GrowthType.Worldview;
                        break;
                    case "trait":
                        before = profile.Traits.Count == 0 ? profile.Personality : string.Join("、", profile.Traits);
                        foreach (string t in SplitTraits(content))
                            if (!profile.Traits.Contains(t)) profile.Traits.Add(t);
                        if (profile.Traits.Count > 8) profile.Traits.RemoveRange(8, profile.Traits.Count - 8);
                        profile.Personality = string.Join("、", profile.Traits);
                        growthType = GrowthType.Personality;
                        break;
                    default:
                        before = profile.Personality;
                        profile.Personality = content;
                        foreach (string t in SplitTraits(content))
                            if (!profile.Traits.Contains(t)) profile.Traits.Add(t);
                        if (profile.Traits.Count > 8) profile.Traits.RemoveRange(8, profile.Traits.Count - 8);
                        growthType = GrowthType.Personality;
                        break;
                }
                profile.UpdatedAt = now;
                int chapter = chapterArg is > 0 ? chapterArg!.Value : bundle.Summaries.Count == 0 ? 0 : bundle.Summaries.Max(s => s.ChapterNumber);
                if (before != after || before.Length == 0)
                {
                    bundle.CharacterGrowth.Add(new CharacterGrowthRecord
                    {
                        Id = JsonUtil.NewId("gro"),
                        CharacterId = profile.Id,
                        CharacterName = profile.Name,
                        ChapterNumber = chapter,
                        Type = growthType,
                        Before = before,
                        After = after,
                        Evidence = reason,
                        Trigger = reason,
                        Importance = 3,
                        CreatedAt = now,
                    });
                }
                _memory.SaveCharacters(bookId, bundle.Characters);
                _memory.SaveGrowth(bookId, bundle.CharacterGrowth);
                return $"已更新人物「{profile.Name}」的{GrowthTypeText(growthType)}：{after}{(reason.Length > 0 ? $"（依据：{reason}）" : "")}";
            });

        AddSync("character_growth", "查看人物成长档案：性格标签、说话方式、行为模式与成长变化记录。省略 character 时概览全部人物。",
            "人物成长", """
            {"type":"object","properties":{
              "character":{"type":"string","description":"人物姓名；省略则概览全部人物"}}}
            """,
            (args, ct) =>
            {
                string name = Str(args, "character").Trim();
                var bundle = _memory.Load(bookId);
                var sb = new StringBuilder();
                if (name.Length > 0)
                {
                    var p = bundle.Characters.Find(x => x.Name == name || x.Aliases.Contains(name));
                    if (p is null && !bundle.CharacterGrowth.Exists(g => g.CharacterName == name))
                        return $"未找到人物「{name}」的成长档案。";
                    if (p is not null)
                    {
                        sb.AppendLine($"【{p.Name}】");
                        if (p.Traits.Count > 0) sb.AppendLine("- 性格标签：" + string.Join("、", p.Traits));
                        if (!string.IsNullOrWhiteSpace(p.Personality)) sb.AppendLine("- 性格：" + p.Personality);
                        string voice = p.Voice.IsEmpty ? p.SpeechStyle : p.Voice.Summary();
                        if (!string.IsNullOrWhiteSpace(voice)) sb.AppendLine("- 说话方式：" + voice);
                        if (p.BehaviorPatterns.Count > 0) sb.AppendLine("- 行为模式：" + string.Join("；", p.BehaviorPatterns));
                        if (!string.IsNullOrWhiteSpace(p.GrowthDirection)) sb.AppendLine("- 成长方向：" + p.GrowthDirection);
                    }
                    var records = bundle.CharacterGrowth.FindAll(g => g.CharacterName == name);
                    if (records.Count > 0)
                    {
                        sb.AppendLine("- 成长记录：");
                        foreach (var g in records.OrderBy(g => g.ChapterNumber))
                            sb.AppendLine($"  · 第 {g.ChapterNumber} 章（{GrowthTypeText(g.Type)}）：{(string.IsNullOrWhiteSpace(g.Before) ? "" : g.Before + " → ")}{g.After}{(string.IsNullOrWhiteSpace(g.Trigger) ? "" : "；触发：" + g.Trigger)}");
                    }
                    return sb.ToString().Trim();
                }
                if (bundle.Characters.Count == 0 && bundle.CharacterGrowth.Count == 0) return "尚未建立人物成长档案。";
                foreach (var p in bundle.Characters)
                {
                    var parts = new List<string>();
                    if (p.Traits.Count > 0) parts.Add("性格标签 " + string.Join("/", p.Traits));
                    string voice = p.Voice.IsEmpty ? p.SpeechStyle : p.Voice.Summary();
                    if (!string.IsNullOrWhiteSpace(voice)) parts.Add("说话方式 " + voice);
                    if (p.BehaviorPatterns.Count > 0) parts.Add("行为模式 " + string.Join("；", p.BehaviorPatterns));
                    int count = bundle.CharacterGrowth.FindAll(g => g.CharacterName == p.Name).Count;
                    sb.AppendLine($"- {p.Name}（成长 {count} 条）：{string.Join("；", parts)}");
                }
                foreach (var g in bundle.CharacterGrowth.OrderByDescending(g => g.ChapterNumber).Take(10))
                    sb.AppendLine($"- 第 {g.ChapterNumber} 章 {g.CharacterName}（{GrowthTypeText(g.Type)}）：{g.After}");
                return sb.ToString().Trim();
            });

        AddSync("check_consistency", "检查长篇记忆与人物设定之间的一致性，列出可能的问题与建议。",
            "一致性检查", """{"type":"object","properties":{}}""",
            (args, ct) =>
            {
                var issues = _memory.CheckConsistency(bookId);
                if (issues.Count == 0) return "未发现明显的一致性问题。";
                var sb = new StringBuilder();
                sb.AppendLine($"发现 {issues.Count} 条一致性问题：");
                foreach (var issue in issues.Take(12))
                    sb.AppendLine($"- [{issue.Severity}] {issue.Type}：{issue.Description}（建议：{issue.Suggestion}）");
                return sb.ToString().Trim();
            });

        AddSync("export_book", "把当前作品导出为 Markdown 或 TXT 文件。",
            "导出作品", """
            {"type":"object","properties":{"format":{"type":"string","enum":["md","txt"],"description":"导出格式，默认 md"}}}
            """,
            (args, ct) =>
            {
                string fmt = Str(args, "format").Trim().ToLowerInvariant();
                if (fmt is not ("md" or "markdown" or "txt" or "text")) fmt = "md";
                if (fmt is "markdown") fmt = "md";
                if (fmt is "text") fmt = "txt";
                var res = _exporter.Export(bookId, fmt);
                if (res is null) throw new InvalidOperationException("导出失败：作品不存在。");
                return $"已导出《{res.BookTitle}》为 {res.Format}：{res.FilePath}";
            });

        AddSync("get_stats", "查看当前作品统计：章节数、总字数、已批准章节、人物数、人物成长记录数、记忆数、未回收伏笔等。",
            "作品统计", """{"type":"object","properties":{}}""",
            (args, ct) =>
            {
                var s = _pipeline.GetStats(bookId);
                return $"章节 {s.ChapterCount}（已批准 {s.ApprovedCount}，草稿 {s.DraftCount}），总字数 {s.TotalWords}，人物 {s.CharacterCount}，人物成长 {s.GrowthCount} 条，记忆 {s.MemoryCount}，未回收伏笔 {s.OpenForeshadowingCount}，活跃支线 {s.ActiveSubplotCount}，平均审校 {s.AverageAuditScore:0.#} 分。";
            });

        Add("explore_web_books", "探索 Project Gutenberg 公开版权书库：按书名/作者/关键词搜索（留空返回下载榜热门），返回书名、作者与书籍编号，可把编号用于 train_style 或 deconstruct_book 的 web_book_id。",
            "探索书库", """
            {"type":"object","properties":{
              "query":{"type":"string","description":"书名/作者/关键词（支持中英文）；留空返回热门书籍"}}}
            """,
            async (args, ct) =>
            {
                var list = await _bookExplorer.SearchAsync(Str(args, "query"), 10, ct).ConfigureAwait(false);
                if (list.Count == 0) return "没有找到相关公开版权书籍，换个关键词试试。";
                var sb = new StringBuilder();
                sb.AppendLine($"找到 {list.Count} 本公开版权书籍（Project Gutenberg）：");
                foreach (var b in list)
                    sb.AppendLine($"- [{b.Id}] 《{b.Title}》 · {b.MetaText}");
                sb.Append("如需据此训练文风或拆书，请在 train_style / deconstruct_book 中传入对应 web_book_id。");
                return sb.ToString().Trim();
            });

        Add("train_style", "根据指定章节和/或参考文本（或网络书籍）训练文风指南，写入 style_guide.md；写手、修订师与对话助手会自动参考。",
            "文风训练", """
            {"type":"object","properties":{
              "chapters":{"type":"array","items":{"type":"integer"},"description":"取样章节号列表；省略则仅用参考文本"},
              "reference_text":{"type":"string","description":"参考文本片段（可选）"},
              "web_book_id":{"type":"string","description":"Project Gutenberg 书籍编号（可选），会自动抓取正文节选作为参考文本"},
              "directives":{"type":"string","description":"训练方向（可选），例如 更冷峻克制、短句为主"},
              "mode":{"type":"string","enum":["merge","fresh"],"description":"merge 融合现有指南（默认）；fresh 重新训练覆盖"}}}
            """,
            async (args, ct) =>
            {
                var chapterNumbers = IntList(args, "chapters");
                string reference = Str(args, "reference_text").Trim();
                string webId = Str(args, "web_book_id").Trim();
                if (webId.Length > 0)
                {
                    var excerpt = await _bookExplorer.FetchExcerptAsync(webId, 5000, ct).ConfigureAwait(false);
                    if (!excerpt.Success) throw new InvalidOperationException("获取网络书籍正文失败：" + excerpt.Error);
                    reference = string.IsNullOrWhiteSpace(reference) ? excerpt.Text : reference + "\n\n" + excerpt.Text;
                }
                string mode = Str(args, "mode").Trim().ToLowerInvariant();
                var res = await _styleTrainer.TrainAsync(bookId, new StyleTrainingRequest
                {
                    ChapterNumbers = chapterNumbers,
                    ReferenceText = reference,
                    Directives = Str(args, "directives").Trim(),
                    MergeExisting = mode != "fresh",
                }, ct: ct).ConfigureAwait(false);
                if (!res.Success) throw new InvalidOperationException(res.Error);
                string how = res.Summary?.Mode == "fresh" ? "重新训练" : "融合优化";
                return $"文风训练完成：{res.Summary?.Headline ?? "文风指南已更新"}（方式：{how}；章节样本 {res.SampleChars} 字 / 参考文本 {res.ReferenceChars} 字；指南 {res.Guide.Length} 字）。已写入 style_guide.md。";
            });

        Add("deconstruct_book", "拆解指定章节和/或参考文本（或网络书籍），生成《拆书报告》并写入 deconstruction.md；写手与修订师写作时会自动参考。",
            "拆书", """
            {"type":"object","properties":{
              "chapters":{"type":"array","items":{"type":"integer"},"description":"要拆解的章节号列表（可选）"},
              "reference_title":{"type":"string","description":"参考书名（可选）"},
              "reference_text":{"type":"string","description":"待拆解的参考文本（可选）"},
              "web_book_id":{"type":"string","description":"Project Gutenberg 书籍编号（可选），会自动抓取正文节选作为参考文本"},
              "focus":{"type":"string","description":"拆书重点（可选），例如 黄金三章 / 爽点节奏 / 悬疑伏笔"}}}
            """,
            async (args, ct) =>
            {
                var chapterNumbers = IntList(args, "chapters");
                string reference = Str(args, "reference_text").Trim();
                string title = Str(args, "reference_title").Trim();
                string webId = Str(args, "web_book_id").Trim();
                if (webId.Length > 0)
                {
                    var excerpt = await _bookExplorer.FetchExcerptAsync(webId, 10000, ct).ConfigureAwait(false);
                    if (!excerpt.Success) throw new InvalidOperationException("获取网络书籍正文失败：" + excerpt.Error);
                    reference = string.IsNullOrWhiteSpace(reference) ? excerpt.Text : reference + "\n\n" + excerpt.Text;
                    if (string.IsNullOrWhiteSpace(title))
                        title = string.IsNullOrWhiteSpace(excerpt.Author) ? excerpt.Title : $"{excerpt.Title} / {excerpt.Author}";
                }
                var res = await _deconstructor.DeconstructAsync(bookId, new DeconstructionRequest
                {
                    ChapterNumbers = chapterNumbers,
                    ReferenceTitle = title,
                    ReferenceText = reference,
                    Focus = Str(args, "focus").Trim(),
                }, ct: ct).ConfigureAwait(false);
                if (!res.Success) throw new InvalidOperationException(res.Error);
                return $"拆书完成：{res.Summary?.Headline ?? "拆书报告已生成"}（报告 {res.Report.Length} 字；章节样本 {res.SampleChars} 字 / 参考文本 {res.ReferenceChars} 字）。已写入 deconstruction.md。";
            });

        Add("run_self_check", "运行应用与当前作品自检查：模型配置、存储目录、技能、章节、设定、长篇记忆与一致性；可选检测模型连通性。",
            "自检查", """
            {"type":"object","properties":{
              "test_connectivity":{"type":"boolean","description":"是否额外检测模型连通性（会发起真实请求），默认 false"}}}
            """,
            async (args, ct) =>
            {
                var report = await _selfChecker.RunAsync(bookId, Bool(args, "test_connectivity"), ct).ConfigureAwait(false);
                return SelfCheckService.FormatChatReport(report);
            });

        AddSync("list_chapter_versions", "查看指定章节（或最新章节）的历史版本列表（最新在前）。",
            "章节版本", """
            {"type":"object","properties":{"chapter":{"type":"integer","description":"章节号；省略则查看最新章节"}}}
            """,
            (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                var list = _chapters.ListSnapshots(bookId, n);
                if (list.Count == 0) return $"第 {n} 章暂无历史版本。";
                var sb = new StringBuilder();
                sb.AppendLine($"第 {n} 章共有 {list.Count} 个历史版本（最新在前）：");
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    sb.AppendLine($"{i + 1}. {s.SavedAt} · 《{s.Title}》 · {s.WordCount} 字 · {s.FileName}" + (string.IsNullOrWhiteSpace(s.Preview) ? "" : $" · {Shorten(s.Preview, 60)}"));
                }
                return sb.ToString().Trim();
            });

        AddSync("restore_chapter_version", "把指定章节恢复到某个历史版本（version=1 为最近版本）；恢复前当前内容会自动保留为新的历史版本。",
            "恢复版本", """
            {"type":"object","properties":{
              "chapter":{"type":"integer","description":"章节号；省略则最新章节"},
              "version":{"type":"integer","description":"历史版本序号，1 为最近版本"},
              "file":{"type":"string","description":"或直接指定历史版本文件名（与 version 二选一）"}}}
            """,
            (args, ct) =>
            {
                int n = ResolveChapter(bookId, Int(args, "chapter"));
                var list = _chapters.ListSnapshots(bookId, n);
                if (list.Count == 0) throw new InvalidOperationException($"第 {n} 章暂无历史版本。");
                string? file = NullIfEmpty(Str(args, "file"));
                if (file is null)
                {
                    int v = (int)(Int(args, "version") ?? 0);
                    if (v <= 0 || v > list.Count) throw new InvalidOperationException($"历史版本序号无效：第 {n} 章可用版本 1-{list.Count}。");
                    file = list[v - 1].FileName;
                }
                if (!_chapters.RestoreSnapshot(bookId, n, file))
                    throw new InvalidOperationException($"恢复失败：未找到历史版本 {file}。");
                return $"已把第 {n} 章恢复到历史版本 {file}，恢复前的内容已保留为新的历史版本。";
            });

        AddSync("update_foreshadowing", "更新长篇记忆中的伏笔：标记状态（planted/hinted/partially_resolved/resolved/abandoned）、补充回收说明或备注。",
            "更新伏笔", """
            {"type":"object","properties":{
              "title":{"type":"string","description":"伏笔标题（可部分匹配唯一项）"},
              "status":{"type":"string","enum":["planted","hinted","partially_resolved","resolved","abandoned"],"description":"新状态（可选）"},
              "payoff":{"type":"string","description":"回收方式/说明（可选）"},
              "notes":{"type":"string","description":"备注（可选）"},
              "chapter":{"type":"integer","description":"发生回收/更新的章节号（可选）"}},
              "required":["title"]}
            """,
            (args, ct) =>
            {
                string title = Str(args, "title").Trim();
                if (title.Length == 0) throw new InvalidOperationException("title 不能为空。");
                var bundle = _memory.Load(bookId);
                var matches = bundle.Foreshadowing.Where(f => f.Title.Contains(title, StringComparison.OrdinalIgnoreCase) || f.Id == title).ToList();
                if (matches.Count == 0) throw new InvalidOperationException($"未找到标题包含「{title}」的伏笔。");
                if (matches.Count > 1)
                    throw new InvalidOperationException("匹配到多条伏笔，请提供更完整的标题：" + string.Join("；", matches.Take(6).Select(f => f.Title)));
                var f = matches[0];
                string statusText = Str(args, "status").Trim().ToLowerInvariant();
                if (statusText.Length > 0)
                {
                    f.Status = statusText switch
                    {
                        "planted" or "已埋设" => ForeshadowingStatus.Planted,
                        "hinted" or "暗示" => ForeshadowingStatus.Hinted,
                        "partially_resolved" or "部分回收" => ForeshadowingStatus.PartiallyResolved,
                        "resolved" or "已回收" or "回收" => ForeshadowingStatus.Resolved,
                        "abandoned" or "已放弃" or "放弃" => ForeshadowingStatus.Abandoned,
                        _ => throw new InvalidOperationException("status 无效，可用：planted / hinted / partially_resolved / resolved / abandoned。"),
                    };
                }
                string payoff = Str(args, "payoff").Trim();
                if (payoff.Length > 0) f.Payoff = payoff;
                string notes = Str(args, "notes").Trim();
                if (notes.Length > 0) f.Notes = notes;
                int? chapter = Int(args, "chapter");
                if (chapter is > 0 && (f.Status == ForeshadowingStatus.Resolved || f.Status == ForeshadowingStatus.PartiallyResolved))
                    f.ResolvedChapter = chapter;
                f.UpdatedAt = JsonUtil.Now();
                _memory.SaveForeshadowing(bookId, bundle.Foreshadowing);
                return $"已更新伏笔「{f.Title}」：状态={ForeshadowingStatusLabel(f.Status)}" + (f.ResolvedChapter is int rc ? $"，回收章节=第 {rc} 章" : "")
                    + (f.Payoff.Length > 0 ? $"，回收说明：{f.Payoff}" : "") + "。";
            });

        AddSync("update_subplot", "更新支线：状态（active/paused/resolved/abandoned）、进度说明、最新章节或结束章节。",
            "更新支线", """
            {"type":"object","properties":{
              "title":{"type":"string","description":"支线标题（可部分匹配唯一项）"},
              "status":{"type":"string","enum":["active","paused","resolved","abandoned"],"description":"新状态（可选）"},
              "progress":{"type":"string","description":"进度说明（可选）"},
              "chapter":{"type":"integer","description":"最新章节号（可选）"},
              "end_chapter":{"type":"integer","description":"结束章节号（可选）"}},
              "required":["title"]}
            """,
            (args, ct) =>
            {
                string title = Str(args, "title").Trim();
                if (title.Length == 0) throw new InvalidOperationException("title 不能为空。");
                var bundle = _memory.Load(bookId);
                var matches = bundle.Subplots.Where(sp => sp.Title.Contains(title, StringComparison.OrdinalIgnoreCase) || sp.Id == title).ToList();
                if (matches.Count == 0) throw new InvalidOperationException($"未找到标题包含「{title}」的支线。");
                if (matches.Count > 1)
                    throw new InvalidOperationException("匹配到多条支线，请提供更完整的标题：" + string.Join("；", matches.Take(6).Select(sp => sp.Title)));
                var sp = matches[0];
                string statusText = Str(args, "status").Trim().ToLowerInvariant();
                if (statusText.Length > 0)
                {
                    sp.Status = statusText switch
                    {
                        "active" or "进行中" => SubplotStatus.Active,
                        "paused" or "暂停" => SubplotStatus.Paused,
                        "resolved" or "已完结" or "完结" => SubplotStatus.Resolved,
                        "abandoned" or "已放弃" or "放弃" => SubplotStatus.Abandoned,
                        _ => throw new InvalidOperationException("status 无效，可用：active / paused / resolved / abandoned。"),
                    };
                }
                string progress = Str(args, "progress").Trim();
                if (progress.Length > 0) sp.Progress = progress;
                int? chapter = Int(args, "chapter");
                if (chapter is > 0) sp.LastTouchedChapter = chapter.Value;
                int? endChapter = Int(args, "end_chapter");
                if (endChapter is > 0) sp.EndChapter = endChapter;
                if (sp.Status == SubplotStatus.Resolved && sp.EndChapter is null && chapter is > 0) sp.EndChapter = chapter.Value;
                sp.UpdatedAt = JsonUtil.Now();
                _memory.SaveSubplots(bookId, bundle.Subplots);
                return $"已更新支线「{sp.Title}」：状态={SubplotStatusLabel(sp.Status)}" + (sp.Progress.Length > 0 ? $"，进度：{sp.Progress}" : "")
                    + (sp.EndChapter is int ec ? $"，结束章节=第 {ec} 章" : "") + "。";
            });

        AddSync("set_book_target", "调整作品信息与创作目标：书名、一句话简介、全书章节数量、每章大概字数。",
            "调整目标", """
            {"type":"object","properties":{
              "title":{"type":"string","description":"新书名（可选）"},
              "premise":{"type":"string","description":"新的一句话简介（可选）"},
              "target_chapters":{"type":"integer","description":"全书章节数量（可选）"},
              "words_per_chapter":{"type":"integer","description":"每章大概字数（可选）"}}}
            """,
            (args, ct) =>
            {
                var book = _store.LoadBook(bookId) ?? throw new InvalidOperationException("作品不存在。");
                var changes = new List<string>();
                string? newTitle = NullIfEmpty(Str(args, "title"));
                if (newTitle is not null) { book.Title = newTitle; changes.Add($"书名 → 《{newTitle}》"); }
                if (args.ContainsKey("premise"))
                {
                    string premise = Str(args, "premise").Trim();
                    book.Premise = premise;
                    changes.Add(premise.Length == 0 ? "简介 → 已清空" : $"简介 → {premise}");
                }
                int? targetChapters = Int(args, "target_chapters");
                if (targetChapters is > 0)
                {
                    book.TargetChapterCount = Math.Clamp(targetChapters.Value, 1, 5000);
                    changes.Add($"全书章节数量 → {book.TargetChapterCount}");
                }
                int? wordsPerChapter = Int(args, "words_per_chapter");
                if (wordsPerChapter is > 0)
                {
                    book.WordsPerChapter = Math.Clamp(wordsPerChapter.Value, 200, 20000);
                    changes.Add($"每章大概字数 → {book.WordsPerChapter}");
                }
                if (changes.Count == 0) return "未提供需要修改的字段（可传 title / premise / target_chapters / words_per_chapter）。";
                _store.SaveBook(book);
                return $"已更新作品信息：{string.Join("；", changes)}。当前目标：{book.EffectiveTargetChapterCount} 章 / 每章约 {book.EffectiveWordsPerChapter} 字（全书约 {book.TargetWordCount:N0} 字）。";
            });

        Add("generate_image", "根据文字描述生成配图（需要当前模型配置的提供方支持图片生成，例如 OpenRouter），保存到作品 assets 目录。", "生成配图", """
            {"type":"object","properties":{
              "prompt":{"type":"string","description":"配图描述"},
              "aspect_ratio":{"type":"string","description":"画面比例，例如 16:9、1:1、3:4"},
              "size":{"type":"string","description":"图片尺寸，例如 1024x1024"}},
             "required":["prompt"]}
            """,
            async (args, ct) =>
            {
                string prompt = Str(args, "prompt");
                if (prompt.Length == 0) throw new InvalidOperationException("请提供配图描述。");
                var res = await _llm.GenerateImageAsync(prompt, NullIfEmpty(Str(args, "aspect_ratio")), NullIfEmpty(Str(args, "size")), ct).ConfigureAwait(false);
                if (!res.Ok || string.IsNullOrEmpty(res.DataBase64))
                    throw new InvalidOperationException(res.Error ?? "图片生成失败。");
                string dir = Path.Combine(_store.GetBookDir(bookId), "assets");
                Directory.CreateDirectory(dir);
                string ext = res.MimeType switch
                {
                    "image/jpeg" => ".jpg",
                    "image/webp" => ".webp",
                    _ => ".png",
                };
                string path = Path.Combine(dir, "image-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ext);
                File.WriteAllBytes(path, Convert.FromBase64String(res.DataBase64));
                return $"已生成配图并保存到：{path}（{res.MimeType}）";
            });

        if (_mcp.HasEnabledServers)
        {
            try
            {
                var mcpTools = await _mcp.BuildAgentToolsAsync(ct).ConfigureAwait(false);
                tools.AddRange(mcpTools);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // MCP 服务不可用时不影响内置工具
            }
        }

        return tools;
    }

    int ResolveChapter(string bookId, int? requested)
    {
        if (requested is > 0) return requested.Value;
        var list = _chapters.ListChapters(bookId);
        if (list.Count == 0) throw new InvalidOperationException("本书还没有任何章节，请先写一章。");
        return list[^1].Number;
    }

    // ---------------- 辅助 ----------------

    static JsonObject ToObject(object? args)
    {
        switch (args)
        {
            case null:
                return new JsonObject();
            case JsonObject obj:
                return obj;
            case JsonNode node:
                return node as JsonObject ?? new JsonObject();
            case string s:
                return JsonNode.Parse(string.IsNullOrWhiteSpace(s) ? "{}" : s) as JsonObject ?? new JsonObject();
            case JsonElement el:
                if (el.ValueKind == JsonValueKind.Object)
                    return JsonNode.Parse(el.GetRawText()) as JsonObject ?? new JsonObject();
                if (el.ValueKind == JsonValueKind.String)
                    return JsonNode.Parse(string.IsNullOrWhiteSpace(el.GetString()) ? "{}" : el.GetString()!) as JsonObject ?? new JsonObject();
                return new JsonObject();
            default:
                try { return JsonNode.Parse(JsonSerializer.Serialize(args)) as JsonObject ?? new JsonObject(); }
                catch { return new JsonObject(); }
        }
    }

    static string Str(JsonObject args, string key)
    {
        if (!args.TryGetPropertyValue(key, out var node) || node is null) return "";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s ?? "";
            return v.ToString();
        }
        return node.ToJsonString();
    }

    static int? Int(JsonObject args, string key)
    {
        if (!args.TryGetPropertyValue(key, out var node) || node is null) return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return (int)l;
            if (v.TryGetValue<double>(out var d)) return (int)d;
            if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var parsed)) return parsed;
        }
        return null;
    }

    static List<int> IntList(JsonObject args, string key)
    {
        var list = new List<int>();
        if (!args.TryGetPropertyValue(key, out var node) || node is not JsonArray arr) return list;
        foreach (var item in arr)
        {
            if (item is not JsonValue v) continue;
            int parsed = 0;
            if (v.TryGetValue<int>(out int i)) parsed = i;
            else if (v.TryGetValue<long>(out long l)) parsed = (int)l;
            else if (v.TryGetValue<double>(out double d)) parsed = (int)d;
            else if (v.TryGetValue<string>(out var s) && int.TryParse(s, out int p)) parsed = p;
            if (parsed > 0 && !list.Contains(parsed)) list.Add(parsed);
        }
        return list;
    }

    static bool Bool(JsonObject args, string key)
    {
        if (!args.TryGetPropertyValue(key, out var node) || node is not JsonValue v) return false;
        if (v.TryGetValue<bool>(out bool b)) return b;
        if (v.TryGetValue<string>(out var s))
            return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1" || s == "yes";
        return false;
    }

    static string ForeshadowingStatusLabel(ForeshadowingStatus status) => status switch
    {
        ForeshadowingStatus.Planted => "已埋设",
        ForeshadowingStatus.Hinted => "已暗示",
        ForeshadowingStatus.PartiallyResolved => "部分回收",
        ForeshadowingStatus.Resolved => "已回收",
        _ => "已放弃",
    };

    static string SubplotStatusLabel(SubplotStatus status) => status switch
    {
        SubplotStatus.Active => "进行中",
        SubplotStatus.Paused => "暂停",
        SubplotStatus.Resolved => "已完结",
        _ => "已放弃",
    };

    static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static string Shorten(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Length <= max ? text : text.Substring(0, max) + "\n…（已截断）";
    }

    static string ToolResultText(object? result)
    {
        switch (result)
        {
            case null:
                return "";
            case AgentToolResult r:
                return MockAgentStream.ContentText(r.Content);
            case string s:
                return s;
            default:
                return result.ToString() ?? "";
        }
    }

    static void Safe(Action action)
    {
        try { action(); } catch { }
    }
}

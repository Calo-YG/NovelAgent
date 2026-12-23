using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Pi.Ai.Types;

namespace NovelAgent.Services;

/// <summary>
/// Mock 模式下的脚本化 Agent 流：根据最后一条用户消息决定是否调用工具，
/// 收到工具结果后输出总结文本，用于离线演示与自测工具循环。
/// </summary>
internal static class MockAgentStream
{
    public static IAssistantMessageEventStream Create(TranscriptContext context, SimpleStreamOptions? options, CancellationToken ct)
    {
        string systemText = "";
        string lastUser = "";
        string? lastToolResult = null;
        string lastToolName = "";
        bool lastToolError = false;
        int lastUserIndex = -1;

        for (int i = 0; i < context.Messages.Count; i++)
        {
            var msg = context.Messages[i];
            switch (msg)
            {
                case SystemMessage sys:
                    systemText = ContentText(sys.Content);
                    break;
                case UserMessage user:
                    lastUser = ContentText(user.Content);
                    lastUserIndex = i;
                    break;
                case ToolResultMessage tool when i > lastUserIndex:
                    lastToolResult = ContentText(tool.Content);
                    lastToolName = tool.ToolName;
                    lastToolError = tool.IsError;
                    break;
            }
        }

        bool reasoning = !string.IsNullOrEmpty(options?.Reasoning) && !string.Equals(options?.Reasoning, "off", StringComparison.OrdinalIgnoreCase);
        string thinking = reasoning ? BuildThinking(lastUser, lastToolResult) : "";
        int inputTokens = (int)TokenEstimator.Estimate(systemText + lastUser);
        string model = "mock";

        if (lastUserIndex >= 0 && lastToolResult is null)
        {
            var call = DecideTool(lastUser);
            if (call is not null)
            {
                string argsJson = call.Value.Args.ToJsonString();
                int outputTokens = (int)TokenEstimator.Estimate(argsJson + thinking);
                var usage = new Usage(inputTokens, outputTokens, 0, 0) { TotalTokens = inputTokens + outputTokens, Reasoning = TokenEstimator.Estimate(thinking) };
                var toolCall = new ToolCallContent("call_" + Guid.NewGuid().ToString("N").Substring(0, 10), call.Value.Name, call.Value.Args);
                return new ScriptedAssistantStream(BuildToolEvents(thinking, toolCall, argsJson, usage, model), ct);
            }
        }

        string reply;
        if (lastToolResult is not null)
        {
            string preview = lastToolResult.Trim();
            if (preview.Length > 400) preview = preview.Substring(0, 400) + "…";
            reply = lastToolError
                ? $"工具 {lastToolName} 执行失败：{preview}"
                : $"已完成（{lastToolName}）：{preview}";
        }
        else
        {
            reply = "好的，我已经理解了你的要求。你可以让我写下一章、审校已写章节、修订问题段落，或维护本书的大纲、人物与记忆。需要我先做什么？";
        }

        int outTokens = (int)TokenEstimator.Estimate(reply + thinking);
        var textUsage = new Usage(inputTokens, outTokens, 0, 0) { TotalTokens = inputTokens + outTokens, Reasoning = TokenEstimator.Estimate(thinking) };
        return new ScriptedAssistantStream(BuildTextEvents(thinking, reply, textUsage, model), ct);
    }

    static string BuildThinking(string userText, string? toolResult)
    {
        if (toolResult is not null)
            return "工具已经返回结果，整理要点并给出简洁的中文回复。";
        if (!string.IsNullOrWhiteSpace(userText))
            return $"理解作者意图：「{PromptTemplates.Truncate(userText.Trim(), 40)}」，判断是否需要调用工具处理本书工作区。";
        return "分析当前上下文。";
    }

    static (string Name, JsonObject Args)? DecideTool(string text)
    {
        string t = text ?? "";
        if (t.Contains("更新人物", StringComparison.Ordinal) || t.Contains("调整人物", StringComparison.Ordinal)
            || (t.Contains("人物", StringComparison.Ordinal) && (t.Contains("性格", StringComparison.Ordinal) || t.Contains("说话方式", StringComparison.Ordinal) || t.Contains("行为模式", StringComparison.Ordinal))))
            return DecideCharacterUpdate(t);
        if (t.Contains("成长记录", StringComparison.Ordinal) || t.Contains("成长轨迹", StringComparison.Ordinal)
            || t.Contains("人物成长", StringComparison.Ordinal) || t.Contains("自生长", StringComparison.Ordinal))
            return ("character_growth", new JsonObject { ["character"] = ExtractCharacterName(t) });
        if ((t.Contains("删除", StringComparison.Ordinal) || t.Contains("删掉", StringComparison.Ordinal))
            && (t.Contains("章", StringComparison.Ordinal) || t.Contains("第", StringComparison.Ordinal)))
            return ("delete_chapter", new JsonObject { ["chapter"] = ExtractChapterNumber(t) });
        if (t.Contains("重写", StringComparison.Ordinal) && !t.Contains("修订", StringComparison.Ordinal)
            && (t.Contains("章", StringComparison.Ordinal) || t.Contains("第", StringComparison.Ordinal)))
            return ("rewrite_chapter", new JsonObject { ["chapter"] = ExtractChapterNumber(t), ["instruction"] = t });
        if (t.Contains("自检查", StringComparison.Ordinal) || t.Contains("自检", StringComparison.Ordinal))
            return ("run_self_check", new JsonObject { ["test_connectivity"] = false });
        if ((t.Contains("恢复", StringComparison.Ordinal) || t.Contains("回滚", StringComparison.Ordinal))
            && (t.Contains("版本", StringComparison.Ordinal) || t.Contains("历史", StringComparison.Ordinal)))
            return ("restore_chapter_version", new JsonObject { ["chapter"] = ExtractChapterNumber(t), ["version"] = 1 });
        if (t.Contains("历史版本", StringComparison.Ordinal) || t.Contains("版本列表", StringComparison.Ordinal) || t.Contains("查看版本", StringComparison.Ordinal))
            return ("list_chapter_versions", new JsonObject { ["chapter"] = ExtractChapterNumber(t) });
        bool usesWebBook = t.Contains("网络书籍", StringComparison.Ordinal) || t.Contains("书库", StringComparison.Ordinal) || t.Contains("公开版权", StringComparison.Ordinal);
        if (t.Contains("拆书", StringComparison.Ordinal) || t.Contains("拆解", StringComparison.Ordinal))
        {
            var args = new JsonObject { ["chapters"] = usesWebBook ? new JsonArray() : ChapterArray(t), ["focus"] = t };
            if (usesWebBook)
            {
                string webId = ExtractFirstNumber(t);
                if (webId.Length > 0) args["web_book_id"] = webId;
            }
            return ("deconstruct_book", args);
        }
        if ((t.Contains("文风", StringComparison.Ordinal) || t.Contains("风格", StringComparison.Ordinal))
            && (t.Contains("训练", StringComparison.Ordinal) || t.Contains("学习", StringComparison.Ordinal)))
        {
            var args = new JsonObject { ["chapters"] = usesWebBook ? new JsonArray() : ChapterArray(t), ["directives"] = t, ["mode"] = "merge" };
            if (usesWebBook)
            {
                string webId = ExtractFirstNumber(t);
                if (webId.Length > 0) args["web_book_id"] = webId;
            }
            return ("train_style", args);
        }
        if (t.Contains("伏笔", StringComparison.Ordinal)
            && (t.Contains("回收", StringComparison.Ordinal) || t.Contains("标记", StringComparison.Ordinal)
                || t.Contains("放弃", StringComparison.Ordinal) || t.Contains("暗示", StringComparison.Ordinal) || t.Contains("更新", StringComparison.Ordinal)))
            return ("update_foreshadowing", new JsonObject
            {
                ["title"] = ExtractQuotedOrAfter(t, "伏笔"),
                ["status"] = ForeshadowingStatusFromText(t),
                ["payoff"] = t,
            });
        if (t.Contains("支线", StringComparison.Ordinal)
            && (t.Contains("推进", StringComparison.Ordinal) || t.Contains("暂停", StringComparison.Ordinal)
                || t.Contains("完结", StringComparison.Ordinal) || t.Contains("放弃", StringComparison.Ordinal)
                || t.Contains("结束", StringComparison.Ordinal) || t.Contains("标记", StringComparison.Ordinal) || t.Contains("更新", StringComparison.Ordinal)))
            return ("update_subplot", new JsonObject
            {
                ["title"] = ExtractQuotedOrAfter(t, "支线"),
                ["status"] = SubplotStatusFromText(t),
                ["progress"] = t,
            });
        if ((t.Contains("目标", StringComparison.Ordinal) && (t.Contains("调整", StringComparison.Ordinal) || t.Contains("修改", StringComparison.Ordinal) || t.Contains("设置", StringComparison.Ordinal) || t.Contains("改", StringComparison.Ordinal)))
            || t.Contains("每章字数", StringComparison.Ordinal) || t.Contains("目标章节", StringComparison.Ordinal))
            return ("set_book_target", new JsonObject
            {
                ["target_chapters"] = NumberBefore(t, "章"),
                ["words_per_chapter"] = NumberBefore(t, "字"),
            });
        if (t.Contains("探索", StringComparison.Ordinal) && (t.Contains("书库", StringComparison.Ordinal) || t.Contains("网络书籍", StringComparison.Ordinal) || t.Contains("公开版权", StringComparison.Ordinal)))
            return ("explore_web_books", new JsonObject { ["query"] = ExtractExploreQuery(t) });
        if (t.Contains("一致性", StringComparison.Ordinal) || t.Contains("设定冲突", StringComparison.Ordinal) || t.Contains("检查设定", StringComparison.Ordinal))
            return ("check_consistency", new JsonObject());
        if (t.Contains("搜索", StringComparison.Ordinal) || t.Contains("查找", StringComparison.Ordinal) || t.Contains("找一下", StringComparison.Ordinal))
            return ("search_book", new JsonObject { ["query"] = t });
        if (t.Contains("审校", StringComparison.Ordinal))
            return ("audit_chapter", new JsonObject { ["chapter"] = ExtractNumber(t) });
        if (t.Contains("大纲", StringComparison.Ordinal))
            return ("generate_doc", new JsonObject { ["doc"] = "outline", ["instruction"] = t });
        if (t.Contains("人物", StringComparison.Ordinal))
            return ("generate_doc", new JsonObject { ["doc"] = "characters", ["instruction"] = t });
        if (t.Contains("世界观", StringComparison.Ordinal))
            return ("generate_doc", new JsonObject { ["doc"] = "world", ["instruction"] = t });
        if (t.Contains("配图", StringComparison.Ordinal) || t.Contains("插图", StringComparison.Ordinal) || t.Contains("画一张", StringComparison.Ordinal))
            return ("generate_image", new JsonObject { ["prompt"] = t });
        if (t.Contains("草稿", StringComparison.Ordinal))
            return ("write_chapter", new JsonObject { ["instruction"] = t });
        if (t.Contains("下一章", StringComparison.Ordinal) || t.Contains("写一章", StringComparison.Ordinal)
            || t.Contains("继续写", StringComparison.Ordinal) || t.Contains("继续", StringComparison.Ordinal)
            || t.Contains("生成", StringComparison.Ordinal) || t.Contains("推进", StringComparison.Ordinal)
            || t.Contains("写作", StringComparison.Ordinal))
            return ("run_pipeline", new JsonObject { ["instruction"] = t });
        if (t.Contains("导出", StringComparison.Ordinal))
            return ("export_book", new JsonObject { ["format"] = "markdown" });
        if (t.Contains("统计", StringComparison.Ordinal))
            return ("get_stats", new JsonObject());
        return null;
    }

    static (string Name, JsonObject Args) DecideCharacterUpdate(string text)
    {
        var tokens = text.Split(new[] { ' ', '　', ':', '：', '，', ',', '。' }, StringSplitOptions.RemoveEmptyEntries);
        string name = "";
        string field = "personality";
        var contentParts = new List<string>();
        bool fieldSeen = false;
        foreach (string tok in tokens)
        {
            if (name.Length == 0)
            {
                if (tok.Contains("更新人物", StringComparison.Ordinal) || tok.Contains("调整人物", StringComparison.Ordinal))
                {
                    string rest = tok.Replace("更新人物", "").Replace("调整人物", "").Trim();
                    if (rest.Length > 0) name = rest;
                    continue;
                }
                if (tok.Contains("人物", StringComparison.Ordinal)) continue;
                name = tok;
                continue;
            }
            if (!fieldSeen && (tok.Contains("性格", StringComparison.Ordinal) || tok.Contains("说话", StringComparison.Ordinal)
                || tok.Contains("行为", StringComparison.Ordinal) || tok.Contains("关系", StringComparison.Ordinal)
                || tok.Contains("世界观", StringComparison.Ordinal) || tok.Contains("特质", StringComparison.Ordinal)
                || tok.Contains("成长", StringComparison.Ordinal)))
            {
                field = tok.Contains("说话", StringComparison.Ordinal) ? "speech"
                    : tok.Contains("行为", StringComparison.Ordinal) ? "behavior"
                    : tok.Contains("关系", StringComparison.Ordinal) ? "relationship"
                    : tok.Contains("世界观", StringComparison.Ordinal) ? "worldview"
                    : tok.Contains("成长", StringComparison.Ordinal) ? "growth_direction"
                    : tok.Contains("特质", StringComparison.Ordinal) ? "trait"
                    : "personality";
                fieldSeen = true;
                continue;
            }
            contentParts.Add(tok);
        }
        string content = contentParts.Count > 0 ? string.Join(" ", contentParts) : text;
        if (name.Length == 0) name = "林砚";
        var args = new JsonObject
        {
            ["character"] = name,
            ["field"] = field,
            ["content"] = content,
            ["reason"] = text,
        };
        return ("update_character", args);
    }

    static string ExtractCharacterName(string text)
    {
        foreach (string name in new[] { "林砚", "张三", "李四", "苏青", "顾寒" })
            if (text.Contains(name, StringComparison.Ordinal)) return name;
        return "";
    }

    static int ExtractNumber(string text)
    {
        int n = 0;
        foreach (char c in text)
        {
            if (c >= '0' && c <= '9') { n = n * 10 + (c - '0'); }
            else if (n > 0) break;
        }
        return n;
    }

    static JsonArray ChapterArray(string text)
    {
        int n = ExtractChapterNumber(text);
        if (n <= 0) return new JsonArray();
        return JsonNode.Parse("[" + n + "]") as JsonArray ?? new JsonArray();
    }

    static string ForeshadowingStatusFromText(string text)
    {
        if (text.Contains("部分", StringComparison.Ordinal)) return "partially_resolved";
        if (text.Contains("放弃", StringComparison.Ordinal)) return "abandoned";
        if (text.Contains("暗示", StringComparison.Ordinal)) return "hinted";
        if (text.Contains("回收", StringComparison.Ordinal)) return "resolved";
        return "";
    }

    static string SubplotStatusFromText(string text)
    {
        if (text.Contains("暂停", StringComparison.Ordinal)) return "paused";
        if (text.Contains("放弃", StringComparison.Ordinal)) return "abandoned";
        if (text.Contains("完结", StringComparison.Ordinal) || text.Contains("结束", StringComparison.Ordinal)) return "resolved";
        if (text.Contains("推进", StringComparison.Ordinal) || text.Contains("进行", StringComparison.Ordinal)) return "active";
        return "";
    }

    static string ExtractExploreQuery(string text)
    {
        foreach (var pair in new[] { ('「', '」'), ('『', '』'), ('“', '”'), ('【', '】'), ('《', '》') })
        {
            int start = text.IndexOf(pair.Item1);
            if (start < 0) continue;
            int end = text.IndexOf(pair.Item2, start + 1);
            if (end > start + 1) return text.Substring(start + 1, end - start - 1).Trim();
        }
        int k = text.IndexOf("探索", StringComparison.Ordinal);
        string tail = k >= 0 ? text.Substring(k + "探索".Length).Trim() : text.Trim();
        foreach (string lead in new[] { "网络书籍", "公开版权书库", "公开版权", "项目古腾堡", "书库" })
        {
            if (tail.StartsWith(lead, StringComparison.Ordinal))
            {
                tail = tail.Substring(lead.Length).Trim().TrimStart('的', '：', ':', '，', ',', ' ');
                break;
            }
        }
        return tail;
    }

    static string ExtractFirstNumber(string text)
    {
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] >= '0' && text[i] <= '9')
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                return text.Substring(start, i - start);
            }
        }
        return start >= 0 ? text.Substring(start) : "";
    }

    static string ExtractQuotedOrAfter(string text, string keyword)
    {
        if (string.IsNullOrEmpty(text)) return "";
        int k = text.IndexOf(keyword, StringComparison.Ordinal);
        string tail = k >= 0 ? text.Substring(k + keyword.Length) : text;
        foreach (var pair in new[] { ('「', '」'), ('『', '』'), ('“', '”'), ('"', '"'), ('【', '】'), ('《', '》') })
        {
            int start = tail.IndexOf(pair.Item1);
            if (start < 0) continue;
            int end = tail.IndexOf(pair.Item2, start + 1);
            if (end > start + 1) return tail.Substring(start + 1, end - start - 1).Trim();
        }
        string s = tail.Trim().TrimStart('的', '：', ':', ' ');
        foreach (string sep in new[] { "标记", "设为", "改为", "更新", "回收", "放弃", "暗示", "暂停", "完结", "结束", "推进", "。", "，", ",", ";", "；", " " })
        {
            int idx = s.IndexOf(sep, StringComparison.Ordinal);
            if (idx > 0) s = s.Substring(0, idx);
        }
        return s.Trim();
    }

    static int NumberBefore(string text, string suffix)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int best = 0;
        int idx = text.IndexOf(suffix, StringComparison.Ordinal);
        while (idx > 0)
        {
            int end = idx - 1;
            while (end >= 0 && (text[end] == ' ' || text[end] == '\t')) end--;
            int start = end;
            while (start >= 0 && text[start] >= '0' && text[start] <= '9') start--;
            if (end > start)
            {
                string digits = text.Substring(start + 1, end - start);
                if (int.TryParse(digits, out int n) && n > 0) { best = n; break; }
            }
            idx = text.IndexOf(suffix, idx + 1, StringComparison.Ordinal);
        }
        return best;
    }

    static int ExtractChapterNumber(string? text)
    {
        string t = text ?? "";
        int n = ExtractNumber(t);
        if (n > 0) return n;
        int idx = t.IndexOf('第');
        if (idx < 0) return 0;
        int value = 0;
        bool any = false;
        for (int i = idx + 1; i < t.Length; i++)
        {
            char c = t[i];
            if (c == '十') { value = (value == 0 ? 1 : value) * 10; any = true; }
            else if (c is >= '一' and <= '九') { value += c - '一' + 1; any = true; }
            else if (c is '零' or '〇') { any = true; }
            else if (any) break;
            else break;
        }
        return any ? value : 0;
    }

    static List<AssistantMessageEvent> BuildToolEvents(string thinking, ToolCallContent toolCall, string argsJson, Usage usage, string model)
    {
        var events = new List<AssistantMessageEvent>();
        var partialContent = new List<ContentBlock>();
        if (thinking.Length > 0) partialContent.Add(new ThinkingContent(""));
        partialContent.Add(new TextContent(""));
        var partial = new AssistantMessage(partialContent, StopReason.Pending, null, usage, model, "mock", "mock");
        events.Add(new AssistantMessageEvent.Start(partial));

        int index = 0;
        if (thinking.Length > 0)
        {
            events.Add(new AssistantMessageEvent.ThinkingStart(index, partial));
            long seq = 0;
            foreach (string chunk in Chunks(thinking, 20))
                events.Add(new AssistantMessageEvent.ThinkingDelta(index, chunk, seq++, null, partial));
            events.Add(new AssistantMessageEvent.ThinkingEnd(index, thinking, partial));
            index++;
        }

        events.Add(new AssistantMessageEvent.ToolCallStart(index, partial));
        events.Add(new AssistantMessageEvent.ToolCallDelta(index, 0, argsJson, partial));
        events.Add(new AssistantMessageEvent.ToolCallEnd(index, toolCall, partial));

        var content = new List<ContentBlock>();
        if (thinking.Length > 0) content.Add(new ThinkingContent(thinking));
        content.Add(toolCall);
        var final = new AssistantMessage(content, StopReason.ToolUse, null, usage, model, "mock", "mock");
        events.Add(new AssistantMessageEvent.Done(StopReason.ToolUse, final));
        return events;
    }

    static List<AssistantMessageEvent> BuildTextEvents(string thinking, string text, Usage usage, string model)
    {
        var events = new List<AssistantMessageEvent>();
        var partialContent = new List<ContentBlock>();
        if (thinking.Length > 0) partialContent.Add(new ThinkingContent(""));
        partialContent.Add(new TextContent(""));
        var partial = new AssistantMessage(partialContent, StopReason.Pending, null, usage, model, "mock", "mock");
        events.Add(new AssistantMessageEvent.Start(partial));

        int index = 0;
        if (thinking.Length > 0)
        {
            events.Add(new AssistantMessageEvent.ThinkingStart(index, partial));
            long seq = 0;
            foreach (string chunk in Chunks(thinking, 20))
                events.Add(new AssistantMessageEvent.ThinkingDelta(index, chunk, seq++, null, partial));
            events.Add(new AssistantMessageEvent.ThinkingEnd(index, thinking, partial));
            index++;
        }

        events.Add(new AssistantMessageEvent.TextStart(index, partial));
        long textSeq = 0;
        foreach (string chunk in Chunks(text, 18))
            events.Add(new AssistantMessageEvent.TextDelta(index, chunk, textSeq++, partial));
        events.Add(new AssistantMessageEvent.TextEnd(index, text, partial));

        var content = new List<ContentBlock>();
        if (thinking.Length > 0) content.Add(new ThinkingContent(thinking));
        content.Add(new TextContent(text));
        var final = new AssistantMessage(content, StopReason.Stop, null, usage, model, "mock", "mock");
        events.Add(new AssistantMessageEvent.Done(StopReason.Stop, final));
        return events;
    }

    static IEnumerable<string> Chunks(string text, int size)
    {
        for (int i = 0; i < text.Length; i += size)
        {
            int len = Math.Min(size, text.Length - i);
            if (i + len < text.Length && char.IsHighSurrogate(text[i + len - 1])) len--;
            yield return text.Substring(i, len);
        }
    }

    public static string ContentText(MessageContent? content)
    {
        if (content is null) return "";
        if (content is MessageContent.Text t) return t.Value;
        if (content is MessageContent.Blocks blocks)
            return ContentText(blocks.Value);
        return "";
    }

    public static string ContentText(IReadOnlyList<ContentBlock>? blocks)
    {
        if (blocks is null) return "";
        var sb = new StringBuilder();
        foreach (var b in blocks)
            if (b is TextContent tc) sb.Append(tc.Text);
        return sb.ToString();
    }

    sealed class ScriptedAssistantStream : IAssistantMessageEventStream
    {
        readonly IReadOnlyList<AssistantMessageEvent> _events;
        readonly CancellationToken _ct;

        public ScriptedAssistantStream(IReadOnlyList<AssistantMessageEvent> events, CancellationToken ct)
        {
            _events = events;
            _ct = ct;
            Partial = events.OfType<AssistantMessageEvent.Start>().FirstOrDefault()?.Partial;
        }

        public AssistantMessage? Partial { get; private set; }

        public async IAsyncEnumerator<AssistantMessageEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_ct, cancellationToken);
            foreach (var evt in _events)
            {
                linked.Token.ThrowIfCancellationRequested();
                Partial = evt switch
                {
                    AssistantMessageEvent.Start s => s.Partial,
                    AssistantMessageEvent.TextDelta td => td.Partial,
                    AssistantMessageEvent.ToolCallEnd te => te.Partial,
                    AssistantMessageEvent.Done d => d.Message,
                    AssistantMessageEvent.Error e => e.Message,
                    _ => Partial,
                };
                yield return evt;
                if (evt is AssistantMessageEvent.Start or AssistantMessageEvent.TextStart or AssistantMessageEvent.ThinkingStart
                    or AssistantMessageEvent.ToolCallStart or AssistantMessageEvent.ToolCallEnd or AssistantMessageEvent.TextEnd
                    or AssistantMessageEvent.ThinkingEnd)
                    continue;
                try { await Task.Delay(8, linked.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
            }
        }

        public async Task<AssistantMessage> WaitForDoneAsync(CancellationToken cancellationToken = default)
        {
            AssistantMessage? result = null;
            await foreach (var evt in this.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (evt is AssistantMessageEvent.Done done) result = done.Message;
                else if (evt is AssistantMessageEvent.Error err) result = err.Message;
            }
            return result ?? new AssistantMessage(Array.Empty<ContentBlock>(), StopReason.Error, "Mock 流意外结束。");
        }
    }
}

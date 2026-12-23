using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// 小说生产流水线：Architect → Writer → Validator → Auditor → Reviser → 人工审阅 → Memory。
/// 对应内置技能 full-pipeline / novel-studio 所描述的完整流程。
/// </summary>
public sealed class NovelPipeline
{
    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly MemoryStore _memory;
    readonly LlmService _llm;

    public NovelPipeline(BookWorkspaceStore store, ChapterFileService chapters, MemoryStore memory, LlmService llm)
    {
        _store = store;
        _chapters = chapters;
        _memory = memory;
        _llm = llm;
    }

    // ---------------- 上下文 ----------------

    sealed class Ctx
    {
        public Book Book = null!;
        public GenreConfig Genre = null!;
        public string Outline = "";
        public string MemoryContext = "";
        public string StyleGuide = "";
        public string Deconstruction = "";
        public string BookRules = "";
    }

    Ctx LoadCtx(string bookId)
    {
        var book = _store.LoadBook(bookId) ?? throw new InvalidOperationException("作品不存在。");
        string styleFile = _store.ReadStyleGuide(bookId);
        return new Ctx
        {
            Book = book,
            Genre = GenreLibrary.Get(book.Genre),
            Outline = _store.ReadOutline(bookId),
            MemoryContext = _memory.BuildContext(bookId),
            StyleGuide = string.IsNullOrWhiteSpace(styleFile) ? book.StyleGuide : styleFile,
            Deconstruction = _store.ReadDeconstruction(bookId),
            BookRules = _store.ReadBookRules(bookId),
        };
    }

    static void Report(IProgress<PipelineProgress>? progress, PipelineStage stage, string message, int chapter, int percent, string? detail = null)
    {
        progress?.Report(new PipelineProgress { Stage = stage, Message = message, ChapterNumber = chapter, Percent = percent, Detail = detail });
    }

    // ---------------- 流式输出 ----------------

    static void StreamBegin(Action<StreamEvent>? stream, string label)
        => stream?.Invoke(new StreamEvent { Kind = StreamEventKind.Begin, Label = label });

    static void StreamEnd(Action<StreamEvent>? stream)
        => stream?.Invoke(new StreamEvent { Kind = StreamEventKind.End });

    static Action<string>? StreamDelta(Action<StreamEvent>? stream, string label)
        => stream is null
            ? null
            : delta => stream(new StreamEvent { Kind = StreamEventKind.Delta, Label = label, Text = delta });

    async Task<string> CompleteStreamedAsync(
        string label, Action<StreamEvent>? stream,
        string systemPrompt, string userPrompt,
        double? temperature = null, string? mockHint = null, CancellationToken ct = default, string? role = null)
    {
        StreamBegin(stream, label);
        try
        {
            var result = await _llm.CompleteDetailedAsync(systemPrompt, userPrompt, new LlmRequestOptions
            {
                Temperature = temperature,
                MockHint = mockHint,
                Role = role,
                OnDelta = StreamDelta(stream, label),
                OnThinking = stream is null
                    ? null
                    : delta => stream(new StreamEvent { Kind = StreamEventKind.Thinking, Label = label, Text = delta }),
            }, ct).ConfigureAwait(false);
            return result.Text;
        }
        finally
        {
            StreamEnd(stream);
        }
    }

    async Task<T?> CompleteJsonStreamedAsync<T>(
        string label, Action<StreamEvent>? stream,
        string systemPrompt, string userPrompt,
        double? temperature = null, string? mockHint = null, CancellationToken ct = default,
        string? role = null, System.Text.Json.Nodes.JsonObject? schema = null, string? toolName = null, string? toolDescription = null)
    {
        StreamBegin(stream, label);
        try
        {
            return await _llm.CompleteJsonAsync<T>(
                systemPrompt, userPrompt, temperature, mockHint, ct, StreamDelta(stream, label),
                schema, toolName, toolDescription, role).ConfigureAwait(false);
        }
        finally
        {
            StreamEnd(stream);
        }
    }

    // ---------------- 设定生成 ----------------

    public async Task<string> GenerateOutlineAsync(string bookId, string? request = null, CancellationToken ct = default, Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        string text = await CompleteStreamedAsync(
            "架构师 · 大纲", stream,
            PromptTemplates.ArchitectPrompt(ctx.Book, ctx.Genre, ctx.Outline, request ?? "", _llm.ContextWindow),
            "请输出大纲。", null, "outline", ct, "architect").ConfigureAwait(false);
        _store.SaveOutline(bookId, text);
        return text;
    }

    public async Task<string> GenerateCharactersAsync(string bookId, string? request = null, CancellationToken ct = default, Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        string text = await CompleteStreamedAsync(
            "架构师 · 人物", stream,
            PromptTemplates.CharactersPrompt(ctx.Book, ctx.Genre, ctx.Outline, request ?? "", _llm.ContextWindow),
            "请输出人物设定。", null, "characters", ct, "architect").ConfigureAwait(false);
        _store.SaveCharacters(bookId, text);
        SaveStructuredCharacters(bookId, text);
        return text;
    }

    /// <summary>把人物设定 Markdown 结构化写入 memory/characters.json，保留既有 Id 与已积累的成长画像。</summary>
    void SaveStructuredCharacters(string bookId, string markdown)
    {
        var parsed = CharacterMarkdownParser.Parse(markdown);
        if (parsed.Count == 0) return;
        var bundle = _memory.Load(bookId);
        string now = JsonUtil.Now();
        var merged = new List<CharacterProfile>();
        foreach (var p in parsed)
        {
            var old = bundle.Characters.Find(x => x.Name == p.Name);
            if (old is not null)
            {
                p.Id = old.Id;
                p.CreatedAt = string.IsNullOrWhiteSpace(old.CreatedAt) ? now : old.CreatedAt;
                if (p.Personality.Length == 0) p.Personality = old.Personality;
                if (p.Traits.Count == 0) p.Traits.AddRange(old.Traits);
                if (p.SpeechStyle.Length == 0) p.SpeechStyle = old.SpeechStyle;
                if (p.Voice.IsEmpty) p.Voice = old.Voice;
                if (p.BehaviorPatterns.Count == 0) p.BehaviorPatterns.AddRange(old.BehaviorPatterns);
                if (p.GrowthDirection.Length == 0) p.GrowthDirection = old.GrowthDirection;
                if (p.Relationships.Length == 0) p.Relationships = old.Relationships;
                if (p.Motivation.Length == 0) p.Motivation = old.Motivation;
                if (p.Background.Length == 0) p.Background = old.Background;
            }
            p.UpdatedAt = now;
            merged.Add(p);
        }
        _memory.SaveCharacters(bookId, merged);
    }

    public async Task<string> GenerateWorldAsync(string bookId, string? request = null, CancellationToken ct = default, Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        string text = await CompleteStreamedAsync(
            "架构师 · 世界观", stream,
            PromptTemplates.WorldPrompt(ctx.Book, ctx.Genre, ctx.Outline, request ?? "", _llm.ContextWindow),
            "请输出世界观设定。", null, "world", ct, "architect").ConfigureAwait(false);
        _store.SaveWorldSetting(bookId, text);
        return text;
    }

    // ---------------- 全流程 ----------------

    public async Task<PipelineResult> RunChapterAsync(
        string bookId,
        int? chapterNumber = null,
        string? chapterTitle = null,
        string? userInstruction = null,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken ct = default,
        Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        var result = new PipelineResult { ChapterNumber = chapterNumber ?? _chapters.GetNextChapterNumber(bookId) };

        // 1. Architect：大纲缺失则生成
        if (string.IsNullOrWhiteSpace(ctx.Outline))
        {
            Report(progress, PipelineStage.Architect, "大纲缺失，自动生成大纲", result.ChapterNumber, 5);
            result.Log.Add("Architect: 大纲缺失，自动生成");
            ctx.Outline = await GenerateOutlineAsync(bookId, null, ct, stream).ConfigureAwait(false);
        }

        int n = result.ChapterNumber;
        string title = string.IsNullOrWhiteSpace(chapterTitle) ? $"第{n}章" : chapterTitle.Trim();
        var previous = _chapters.ReadChapter(bookId, n - 1);

        // 2. Writer
        Report(progress, PipelineStage.Writer, $"正在撰写第 {n} 章", n, 15);
        string content = await CompleteStreamedAsync(
            $"写手 · 第 {n} 章", stream,
            PromptTemplates.WriterPrompt(ctx.Book, ctx.Genre, ctx.Outline, ctx.MemoryContext, ctx.StyleGuide, ctx.BookRules, n, title, previous?.Content ?? null, userInstruction, _llm.ContextWindow, ctx.Deconstruction),
            "请开始写作。", null, "writer", ct, "writer").ConfigureAwait(false);
        result.Log.Add($"Writer: 产出 {Chapter.CountWords(content)} 字");
        Report(progress, PipelineStage.Writer, $"已产出 {Chapter.CountWords(content)} 字", n, 30);

        // 3. Validator
        Report(progress, PipelineStage.Validator, "确定性规则校验", n, 40);
        var validation = DeterministicValidator.Validate(content, ctx.Book, ctx.Genre, ctx.BookRules);
        result.Validation = validation;
        result.Log.Add($"Validator: {validation.Issues.Count} 条问题（错误 {validation.ErrorCount}）");
        Report(progress, PipelineStage.Validator, $"校验完成：{validation.Issues.Count} 条问题", n, 50);

        // 4. Auditor
        Report(progress, PipelineStage.Auditor, "多维审校中", n, 60);
        var audit = await CompleteJsonStreamedAsync<AuditResult>(
            $"审校官 · 第 {n} 章", stream,
            PromptTemplates.AuditorPrompt(ctx.Book, ctx.Genre, n, content, ctx.MemoryContext, ctx.BookRules, _llm.ContextWindow),
            "请审校本章。", 0.0, "auditor", ct, "auditor", StructuredOutput.AuditSchema, "submit_audit", "提交本章审校结果（得分、问题清单与总评）").ConfigureAwait(false) ?? new AuditResult();
        audit.ChapterNumber = n;
        audit.AuditedAt = JsonUtil.Now();
        foreach (var issue in audit.Issues)
        {
            if (string.IsNullOrWhiteSpace(issue.Id)) issue.Id = JsonUtil.NewId("iss");
            issue.Source = "auditor";
        }
        _store.SaveAudit(bookId, audit);
        result.Audit = audit;
        result.Log.Add($"Auditor: 得分 {audit.Score}，critical {audit.CriticalCount}，major {audit.MajorCount}，minor {audit.MinorCount}");
        Report(progress, PipelineStage.Auditor, $"审校完成：{audit.Score} 分", n, 70);

        // 5. Reviser：有严重问题时修订
        bool needsRevision = validation.HasErrors || audit.CriticalCount > 0 || audit.MajorCount > 0;
        if (needsRevision)
        {
            Report(progress, PipelineStage.Reviser, "存在问题，正在修订", n, 80);
            string issuesText = FormatIssues(audit, validation);
            string revised = await CompleteStreamedAsync(
                $"修订师 · 第 {n} 章", stream,
                PromptTemplates.ReviserPrompt(ctx.Book, ctx.Genre, n, content, issuesText, RevisionMode.SpotFix, ctx.BookRules, _llm.ContextWindow, ctx.StyleGuide, ctx.Deconstruction),
                "请修订本章。", null, "reviser", ct, "reviser").ConfigureAwait(false);
            int originalMarkers = DeterministicValidator.CountAiMarkers(content);
            int revisedMarkers = DeterministicValidator.CountAiMarkers(revised);
            bool accepted = !string.IsNullOrWhiteSpace(revised) && revisedMarkers <= originalMarkers;
            result.Revision = new RevisionResult
            {
                Mode = RevisionMode.SpotFix,
                OriginalContent = content,
                RevisedContent = revised,
                OriginalMarkers = originalMarkers,
                RevisedMarkers = revisedMarkers,
                Accepted = accepted,
                Notes = accepted ? "修订已采纳" : "修订后 AI 痕迹增加，已弃用并保留原文",
            };
            if (accepted) content = revised;
            result.Log.Add($"Reviser: {(accepted ? "采纳修订" : "弃用修订")}（痕迹 {originalMarkers} → {revisedMarkers}）");
            Report(progress, PipelineStage.Reviser, result.Revision.Notes, n, 88);
        }

        // 6. 保存章节（草稿态，等待人工审阅）
        var chapter = new Chapter
        {
            Number = n,
            Title = title,
            Content = content,
            Status = ChapterStatus.Draft,
            AuditScore = audit.Score,
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        _chapters.SaveChapter(bookId, chapter);
        result.Content = content;
        result.Title = title;

        // 7. Memory
        Report(progress, PipelineStage.Memory, "抽取长篇记忆", n, 92);
        await ExtractMemoryCoreAsync(bookId, n, title, content, ct, stream).ConfigureAwait(false);
        result.Log.Add("Memory: 记忆已更新");
        Report(progress, PipelineStage.Memory, "记忆更新完成", n, 96);

        result.Success = true;
        result.AwaitingReview = true;
        Report(progress, PipelineStage.Done, "章节已生成，等待审阅", n, 100);
        return result;
    }

    public async Task<PipelineResult> WriteChapterAsync(
        string bookId,
        int? chapterNumber = null,
        string? chapterTitle = null,
        string? userInstruction = null,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken ct = default,
        Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        int n = chapterNumber ?? _chapters.GetNextChapterNumber(bookId);
        string title = string.IsNullOrWhiteSpace(chapterTitle) ? $"第{n}章" : chapterTitle.Trim();
        var previous = _chapters.ReadChapter(bookId, n - 1);

        Report(progress, PipelineStage.Writer, $"正在撰写第 {n} 章", n, 20);
        string content = await CompleteStreamedAsync(
            $"写手 · 第 {n} 章", stream,
            PromptTemplates.WriterPrompt(ctx.Book, ctx.Genre, ctx.Outline, ctx.MemoryContext, ctx.StyleGuide, ctx.BookRules, n, title, previous?.Content ?? null, userInstruction, _llm.ContextWindow, ctx.Deconstruction),
            "请开始写作。", null, "writer", ct, "writer").ConfigureAwait(false);

        Report(progress, PipelineStage.Validator, "确定性规则校验", n, 70);
        var validation = DeterministicValidator.Validate(content, ctx.Book, ctx.Genre, ctx.BookRules);

        var chapter = new Chapter
        {
            Number = n,
            Title = title,
            Content = content,
            Status = ChapterStatus.Draft,
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        _chapters.SaveChapter(bookId, chapter);

        Report(progress, PipelineStage.Done, "章节已保存（未审校）", n, 100);
        return new PipelineResult
        {
            Success = true,
            ChapterNumber = n,
            Title = title,
            Content = content,
            Validation = validation,
            Log = { $"Writer: 产出 {Chapter.CountWords(content)} 字" },
        };
    }

    /// <summary>整章重写：以原稿为参考、按作者要求重新生成，旧版本保留在历史版本中，并清理该章旧审校与记忆。</summary>
    public async Task<PipelineResult> RewriteChapterAsync(
        string bookId,
        int chapterNumber,
        string? chapterTitle = null,
        string? userInstruction = null,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken ct = default,
        Action<StreamEvent>? stream = null)
    {
        if (chapterNumber <= 0) throw new InvalidOperationException("请提供有效的章节号。");
        var ctx = LoadCtx(bookId);
        var existing = _chapters.ReadChapter(bookId, chapterNumber)
            ?? throw new InvalidOperationException($"第 {chapterNumber} 章不存在，无法重写；如需新写章节请使用 write_chapter 或 run_pipeline。");
        string title = string.IsNullOrWhiteSpace(chapterTitle) ? existing.Title : chapterTitle.Trim();
        var previous = _chapters.ReadChapter(bookId, chapterNumber - 1);
        string instruction = string.IsNullOrWhiteSpace(userInstruction)
            ? "请重写本章，保持与前文衔接并保留章节目标。"
            : userInstruction.Trim();

        Report(progress, PipelineStage.Writer, $"正在重写第 {chapterNumber} 章", chapterNumber, 20);
        string content = await CompleteStreamedAsync(
            $"写手 · 重写第 {chapterNumber} 章", stream,
            PromptTemplates.WriterPrompt(ctx.Book, ctx.Genre, ctx.Outline, ctx.MemoryContext, ctx.StyleGuide, ctx.BookRules, chapterNumber, title, previous?.Content ?? null, instruction, _llm.ContextWindow, ctx.Deconstruction, existing.Content),
            "请开始重写。", null, "writer", ct, "writer").ConfigureAwait(false);

        Report(progress, PipelineStage.Validator, "确定性规则校验", chapterNumber, 70);
        var validation = DeterministicValidator.Validate(content, ctx.Book, ctx.Genre, ctx.BookRules);

        var chapter = new Chapter
        {
            Number = chapterNumber,
            Title = title,
            Content = content,
            Status = ChapterStatus.Draft,
            CreatedAt = string.IsNullOrWhiteSpace(existing.CreatedAt) ? JsonUtil.Now() : existing.CreatedAt,
            UpdatedAt = JsonUtil.Now(),
        };
        _chapters.SaveChapter(bookId, chapter);
        _store.DeleteAudit(bookId, chapterNumber);
        _memory.RemoveChapterData(bookId, chapterNumber);

        Report(progress, PipelineStage.Done, "章节已重写（旧版本保留在历史版本，未审校）", chapterNumber, 100);
        return new PipelineResult
        {
            Success = true,
            ChapterNumber = chapterNumber,
            Title = title,
            Content = content,
            Validation = validation,
            Log = { $"Writer: 重写产出 {Chapter.CountWords(content)} 字" },
        };
    }

    public async Task<AuditResult> AuditChapterAsync(string bookId, int chapterNumber, IProgress<PipelineProgress>? progress = null, CancellationToken ct = default, Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        var chapter = _chapters.ReadChapter(bookId, chapterNumber) ?? throw new InvalidOperationException($"第 {chapterNumber} 章不存在。");

        Report(progress, PipelineStage.Auditor, "多维审校中", chapterNumber, 30);
        var audit = await CompleteJsonStreamedAsync<AuditResult>(
            $"审校官 · 第 {chapterNumber} 章", stream,
            PromptTemplates.AuditorPrompt(ctx.Book, ctx.Genre, chapterNumber, chapter.Content, ctx.MemoryContext, ctx.BookRules, _llm.ContextWindow),
            "请审校本章。", 0.0, "auditor", ct, "auditor", StructuredOutput.AuditSchema, "submit_audit", "提交本章审校结果（得分、问题清单与总评）").ConfigureAwait(false) ?? new AuditResult();
        audit.ChapterNumber = chapterNumber;
        audit.AuditedAt = JsonUtil.Now();
        foreach (var issue in audit.Issues)
        {
            if (string.IsNullOrWhiteSpace(issue.Id)) issue.Id = JsonUtil.NewId("iss");
            issue.Source = "auditor";
        }
        _store.SaveAudit(bookId, audit);

        chapter.AuditScore = audit.Score;
        _chapters.SaveChapter(bookId, chapter);

        Report(progress, PipelineStage.Done, $"审校完成：{audit.Score} 分", chapterNumber, 100);
        return audit;
    }

    public async Task<RevisionResult> ReviseChapterAsync(
        string bookId,
        int chapterNumber,
        RevisionMode mode = RevisionMode.SpotFix,
        string? instruction = null,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken ct = default,
        Action<StreamEvent>? stream = null)
    {
        var ctx = LoadCtx(bookId);
        var chapter = _chapters.ReadChapter(bookId, chapterNumber) ?? throw new InvalidOperationException($"第 {chapterNumber} 章不存在。");
        var audit = _store.ReadAudit(bookId, chapterNumber);
        var validation = DeterministicValidator.Validate(chapter.Content, ctx.Book, ctx.Genre, ctx.BookRules);

        Report(progress, PipelineStage.Reviser, "正在修订", chapterNumber, 30);
        string issuesText = FormatIssues(audit, validation);
        if (!string.IsNullOrWhiteSpace(instruction)) issuesText = "## 作者补充要求\n" + instruction + "\n\n" + issuesText;

        string revised = await CompleteStreamedAsync(
            $"修订师 · 第 {chapterNumber} 章", stream,
            PromptTemplates.ReviserPrompt(ctx.Book, ctx.Genre, chapterNumber, chapter.Content, issuesText, mode, ctx.BookRules, _llm.ContextWindow, ctx.StyleGuide, ctx.Deconstruction),
            "请修订本章。", null, "reviser", ct, "reviser").ConfigureAwait(false);

        int originalMarkers = DeterministicValidator.CountAiMarkers(chapter.Content);
        int revisedMarkers = DeterministicValidator.CountAiMarkers(revised);
        bool accepted = !string.IsNullOrWhiteSpace(revised) && revisedMarkers <= originalMarkers;

        var result = new RevisionResult
        {
            Mode = mode,
            OriginalContent = chapter.Content,
            RevisedContent = revised,
            OriginalMarkers = originalMarkers,
            RevisedMarkers = revisedMarkers,
            Accepted = accepted,
            Notes = accepted ? "修订已采纳" : "修订后 AI 痕迹增加，已弃用并保留原文",
        };

        if (accepted)
        {
            chapter.Content = revised;
            chapter.Status = ChapterStatus.Revised;
            _chapters.SaveChapter(bookId, chapter);
        }

        Report(progress, PipelineStage.Done, result.Notes, chapterNumber, 100);
        return result;
    }

    public async Task ExtractMemoryAsync(string bookId, int chapterNumber, IProgress<PipelineProgress>? progress = null, CancellationToken ct = default, Action<StreamEvent>? stream = null)
    {
        var chapter = _chapters.ReadChapter(bookId, chapterNumber) ?? throw new InvalidOperationException($"第 {chapterNumber} 章不存在。");
        Report(progress, PipelineStage.Memory, "抽取长篇记忆", chapterNumber, 30);
        await ExtractMemoryCoreAsync(bookId, chapterNumber, chapter.Title, chapter.Content, ct, stream).ConfigureAwait(false);
        Report(progress, PipelineStage.Done, "记忆更新完成", chapterNumber, 100);
    }

    async Task ExtractMemoryCoreAsync(string bookId, int chapterNumber, string chapterTitle, string content, CancellationToken ct, Action<StreamEvent>? stream = null)
    {
        var existing = JsonUtil.SerializeCompact(_memory.Load(bookId));
        var extracted = await CompleteJsonStreamedAsync<MemoryExtractionResult>(
            $"记忆管理员 · 第 {chapterNumber} 章", stream,
            PromptTemplates.MemoryExtractionPrompt(_store.LoadBook(bookId)!, chapterNumber, chapterTitle, content, existing, _llm.ContextWindow),
            "请抽取本章记忆。", null, "memory", ct, "memory", StructuredOutput.MemorySchema, "submit_memory", "提交本章记忆抽取结果（摘要、人物状态、人物自生长变化、伏笔、支线、时间线等）").ConfigureAwait(false);
        if (extracted is not null) _memory.ApplyExtraction(bookId, chapterNumber, chapterTitle, extracted);
    }

    public BookStats GetStats(string bookId) => GetStats(bookId, _chapters.ListChapters(bookId));

    public BookStats GetStats(string bookId, List<ChapterFileInfo> chapters)
    {
        var bundle = _memory.Load(bookId);
        var stats = new BookStats
        {
            ChapterCount = chapters.Count,
            CharacterCount = bundle.Characters.Count,
            MemoryCount = bundle.Memories.Count,
            GrowthCount = bundle.CharacterGrowth.Count,
        };
        double scoreSum = 0;
        int scored = 0;
        foreach (var c in chapters)
        {
            stats.TotalWords += c.WordCount;
            switch (c.Status)
            {
                case ChapterStatus.Approved: stats.ApprovedCount++; break;
                case ChapterStatus.Draft: stats.DraftCount++; break;
            }
            if (c.AuditScore is int s) { scoreSum += s; scored++; }
        }
        stats.AverageAuditScore = scored == 0 ? 0 : Math.Round(scoreSum / scored, 1);
        stats.OpenForeshadowingCount = bundle.Foreshadowing.FindAll(f => f.Status != ForeshadowingStatus.Resolved && f.Status != ForeshadowingStatus.Abandoned).Count;
        stats.ActiveSubplotCount = bundle.Subplots.FindAll(sp => sp.Status == SubplotStatus.Active).Count;
        return stats;
    }

    static string FormatIssues(AuditResult? audit, ValidationResult validation)
    {
        var lines = new List<string>();
        if (audit is not null && audit.Issues.Count > 0)
        {
            foreach (var issue in audit.Issues)
                lines.Add($"- [{issue.Severity}] {issue.Dimension}：{issue.Description} 建议：{issue.Suggestion}");
        }
        foreach (var issue in validation.Issues)
            lines.Add($"- [规则/{issue.Severity}] {issue.Rule}：{issue.Message}");
        if (lines.Count == 0) lines.Add("- 无明确问题，请做整体润色。");
        return string.Join("\n", lines);
    }
}

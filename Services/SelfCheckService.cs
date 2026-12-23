using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// 应用与作品自检查：只读检查模型配置、存储目录、技能、MCP、章节数据、设定文档、长篇记忆与一致性，
/// 可选发送一次最小请求检测模型连通性。自检不会修改作品内容。
/// </summary>
public sealed class SelfCheckService
{
    const string CatBook = "作品与章节";
    const string CatLore = "设定与记忆";
    const string CatEnv = "应用环境";

    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly MemoryStore _memory;
    readonly SkillRegistry _skills;
    readonly LlmService _llm;
    readonly AppConfigStore _config;
    readonly StudioOptions _options;
    readonly McpToolService _mcp;
    readonly ChapterFilterService _filters;

    public SelfCheckService(
        BookWorkspaceStore store,
        ChapterFileService chapters,
        MemoryStore memory,
        SkillRegistry skills,
        LlmService llm,
        AppConfigStore config,
        StudioOptions options,
        McpToolService mcp,
        ChapterFilterService filters)
    {
        _store = store;
        _chapters = chapters;
        _memory = memory;
        _skills = skills;
        _llm = llm;
        _config = config;
        _options = options;
        _mcp = mcp;
        _filters = filters;
    }

    public async Task<SelfCheckReport> RunAsync(string? bookId, bool testConnectivity = false, CancellationToken ct = default)
    {
        var report = await Task.Run(() => BuildLocalReport(bookId, testConnectivity), ct).ConfigureAwait(false);
        if (testConnectivity)
        {
            var item = await CheckConnectivityAsync(ct).ConfigureAwait(false);
            int idx = report.Items.FindIndex(i => i.Id == "env-model");
            if (idx >= 0) report.Items.Insert(idx + 1, item);
            else report.Items.Add(item);
            report.ConnectivityTested = true;
        }
        return report;
    }

    SelfCheckReport BuildLocalReport(string? bookId, bool testConnectivity)
    {
        var book = ResolveBook(bookId);
        var config = _config.Config;
        var active = config.ActiveLlm;
        string modelName = active is null ? "" : DisplayName(active);
        if (active is not null && active.Provider == LlmProvider.Mock && modelName.Length > 0 && !modelName.Contains("Mock", StringComparison.OrdinalIgnoreCase))
            modelName += "（Mock 离线模式）";
        var report = new SelfCheckReport
        {
            GeneratedAt = JsonUtil.Now(),
            BookId = book?.Id ?? "",
            BookTitle = book?.Title ?? "",
            ModelName = modelName,
            ConnectivityTested = testConnectivity,
        };

        if (book is not null) AddBookChecks(report.Items, book);
        AddEnvironmentChecks(report.Items);
        return report;
    }

    Book? ResolveBook(string? bookId)
    {
        if (!string.IsNullOrWhiteSpace(bookId) && _store.BookExists(bookId))
            return _store.LoadBook(bookId);
        string last = _config.Config.LastBookId;
        if (!string.IsNullOrWhiteSpace(last) && _store.BookExists(last))
            return _store.LoadBook(last);
        var first = _store.ListBooks().FirstOrDefault();
        return first is null ? null : _store.LoadBook(first.Id);
    }

    // ---- 作品与章节 ----

    void AddBookChecks(List<SelfCheckItem> items, Book book)
    {
        var genre = GenreLibrary.Get(book.Genre);
        if (string.IsNullOrWhiteSpace(book.Title))
            items.Add(Error("book-title", CatBook, "作品信息", "书名未填写。", "在作品信息中填写书名后再继续创作。"));
        else
            items.Add(Pass("book-title", CatBook, "作品信息",
                $"《{book.Title.Trim()}》 · {genre.Name} · 目标 {book.EffectiveTargetChapterCount} 章 / 每章约 {book.EffectiveWordsPerChapter} 字。"));

        if (string.IsNullOrWhiteSpace(book.Premise))
            items.Add(Warning("book-premise", CatBook, "作品简介", "没有填写一句话简介（核心设定或冲突）。",
                "补充一句话简介后，大纲、写作与审校提示词会更准确。"));
        else
            items.Add(Pass("book-premise", CatBook, "作品简介已填写", "写作时会作为核心设定提供给模型。"));

        var chapters = _chapters.ListChapters(book.Id).OrderBy(c => c.Number).ToList();
        if (chapters.Count == 0)
        {
            items.Add(Warning("book-progress", CatBook, "尚无章节正文", "当前作品还没有任何章节。",
                "在创作台生成第一章，或通过流水线开始写作。"));
            AddLoreChecks(items, book, _memory.Load(book.Id));
            return;
        }

        long totalWords = 0;
        foreach (var c in chapters) totalWords += c.WordCount;
        long targetWords = book.TargetWordCount;
        int wordPercent = targetWords > 0 ? (int)Math.Round(Math.Min(1.0, totalWords / (double)targetWords) * 100) : 0;
        items.Add(Pass("book-progress", CatBook, "作品进度",
            $"已写 {chapters.Count} 章 · {totalWords:N0} 字 / 目标 {targetWords:N0} 字（{wordPercent}%）；章节 {chapters.Count}/{book.EffectiveTargetChapterCount}。"));

        var empty = chapters.Where(c => c.WordCount == 0).ToList();
        if (empty.Count > 0)
            items.Add(Warning("chapter-empty", CatBook, $"有 {empty.Count} 章正文为空",
                "空正文章节：" + ChapterList(empty.Select(c => c.Number)) + "。",
                "补写正文，或删除不需要的空章节。"));
        else
            items.Add(Pass("chapter-empty", CatBook, "所有章节都有正文", $"共 {chapters.Count} 章。"));

        var numbers = chapters.Select(c => c.Number).ToHashSet();
        int max = chapters.Max(c => c.Number);
        var missing = new List<int>();
        for (int n = 1; n <= max; n++)
            if (!numbers.Contains(n)) missing.Add(n);
        if (missing.Count > 0)
            items.Add(Warning("chapter-numbers", CatBook, "章节编号不连续",
                "缺少第 " + ChapterList(missing) + " 章（当前最大编号 " + max + "）。",
                "检查章节文件命名，或补齐缺失章节后重新编号。"));
        else
            items.Add(Pass("chapter-numbers", CatBook, "章节编号连续", $"第 1-{max} 章，共 {chapters.Count} 章。"));

        var unaudited = chapters.Where(c => c.AuditScore is null).ToList();
        if (unaudited.Count > 0)
            items.Add(Info("chapter-audit", CatBook, $"有 {unaudited.Count} 章尚未审校",
                "未审校章节：" + ChapterList(unaudited.Select(c => c.Number)) + "。",
                "在创作台打开章节点击「审校」，或运行流水线自动审校。"));
        else
            items.Add(Pass("chapter-audit", CatBook, "所有章节均已审校", $"共审校 {chapters.Count} 章。"));

        var low = chapters.Where(c => c.AuditScore is int score && score < 60).ToList();
        if (low.Count > 0)
            items.Add(Warning("chapter-score", CatBook, $"有 {low.Count} 章审校得分偏低",
                "低于 60 分的章节：" + string.Join("、", low.Take(12).Select(c => $"第 {c.Number} 章（{c.AuditScore} 分）")) + (low.Count > 12 ? " 等" : "") + "。",
                "根据审校意见修订后再批准或发布。"));
        else if (chapters.Any(c => c.AuditScore is not null))
            items.Add(Pass("chapter-score", CatBook, "已审校章节没有低分章", "审校得分均不低于 60 分。"));

        int target = book.EffectiveWordsPerChapter;
        var shortList = _filters.Apply(chapters.Where(c => c.WordCount > 0).ToList(), "short", target);
        var longList = _filters.Apply(chapters.Where(c => c.WordCount > 0).ToList(), "long", target);
        if (target > 0 && (shortList.Count > 0 || longList.Count > 0))
        {
            var parts = new List<string>();
            if (shortList.Count > 0) parts.Add($"偏短 {shortList.Count} 章（{ChapterList(shortList.Select(c => c.Number))}）");
            if (longList.Count > 0) parts.Add($"偏长 {longList.Count} 章（{ChapterList(longList.Select(c => c.Number))}）");
            items.Add(Info("chapter-length", CatBook, "章节字数分布提示",
                string.Join("；", parts) + $"；每章目标约 {target} 字（±15% 为正常范围）。",
                "可用 /filter short 或 /filter long 筛选后调整。"));
        }
        else if (chapters.Any(c => c.WordCount > 0))
            items.Add(Pass("chapter-length", CatBook, "章节字数在目标范围内", $"每章目标约 {target} 字。"));

        var bundle = _memory.Load(book.Id);
        var summaryNumbers = bundle.Summaries.Select(s => s.ChapterNumber).ToHashSet();
        var missingSummary = chapters.Where(c => !summaryNumbers.Contains(c.Number)).ToList();
        if (bundle.Summaries.Count == 0)
            items.Add(Info("chapter-memory", CatBook, "尚未抽取章节摘要与长篇记忆",
                $"当前 {chapters.Count} 章尚无章节摘要记录。",
                "在会话中执行 /memory，或运行流水线自动抽取摘要、伏笔、支线与时间线。"));
        else if (missingSummary.Count > 0)
            items.Add(Info("chapter-memory", CatBook, $"有 {missingSummary.Count} 章尚无摘要记录",
                $"共 {chapters.Count} 章，已记录 {bundle.Summaries.Count} 章摘要；未记录：" + ChapterList(missingSummary.Select(c => c.Number)) + "。",
                "对缺少摘要的章节执行 /memory 抽取记忆。"));
        else
            items.Add(Pass("chapter-memory", CatBook, "章节摘要覆盖完整", $"共 {bundle.Summaries.Count} 章摘要。"));

        AddLoreChecks(items, book, bundle);
    }

    // ---- 设定与记忆 ----

    void AddLoreChecks(List<SelfCheckItem> items, Book book, MemoryBundle bundle)
    {
        AddDocCheck(items, "doc-outline", "大纲", book.Id, BookWorkspaceStore.OutlineFile, 20, SelfCheckSeverity.Warning,
            "在资料库编辑大纲，或在会话执行 /outline 生成大纲。", "大纲已填写");
        AddDocCheck(items, "doc-world", "世界观设定", book.Id, BookWorkspaceStore.WorldSettingFile, 10, SelfCheckSeverity.Warning,
            "在资料库编辑世界观设定，或在会话执行 /world 生成。", "世界观设定已填写");
        AddDocCheck(items, "doc-characters", "人物设定", book.Id, BookWorkspaceStore.CharactersFile, 10, SelfCheckSeverity.Warning,
            "在资料库编辑人物设定，或在会话执行 /characters 生成。", "人物设定已填写");
        AddDocCheck(items, "doc-rules", "本书规则", book.Id, BookWorkspaceStore.BookRulesFile, 10, SelfCheckSeverity.Warning,
            "在资料库编辑本书规则，补充禁忌、高疲劳词与审校维度。", "本书规则已填写");
        AddDocCheck(items, "doc-style", "文风指南", book.Id, BookWorkspaceStore.StyleGuideFile, 10, SelfCheckSeverity.Info,
            "在创作台「文风训练」生成文风指南，写手、修订师与对话助手会自动采用。", "文风指南已配置");

        string deconstruction = DocBody(_store.ReadDeconstruction(book.Id));
        if (deconstruction.Length >= 10)
            items.Add(Pass("doc-deconstruction", CatLore, "拆书报告已生成", $"约 {deconstruction.Length:N0} 字。"));

        if (bundle.Characters.Count == 0 && bundle.Memories.Count == 0 && bundle.Foreshadowing.Count == 0
            && bundle.Subplots.Count == 0 && bundle.Timeline.Count == 0 && bundle.Summaries.Count == 0)
            items.Add(Info("memory-status", CatLore, "尚未建立长篇记忆",
                "还没有人物、摘要、伏笔、支线或时间线记录。",
                "写作并抽取记忆后会自动建立长篇记忆，用于上下文与一致性检查。"));
        else
            items.Add(Pass("memory-status", CatLore, "长篇记忆已建立",
                $"人物 {bundle.Characters.Count} · 状态 {bundle.CharacterStates.Count} · 摘要 {bundle.Summaries.Count} · 记忆 {bundle.Memories.Count} · 伏笔 {bundle.Foreshadowing.Count} · 支线 {bundle.Subplots.Count} · 时间线 {bundle.Timeline.Count}。"));

        var issues = _memory.CheckConsistency(book.Id);
        if (issues.Count == 0)
        {
            items.Add(Pass("consistency", CatLore, "人物与记忆一致性检查通过", "未发现设定与长篇记忆之间的冲突。"));
        }
        else
        {
            for (int i = 0; i < issues.Count; i++)
            {
                var issue = issues[i];
                var severity = issue.Severity switch
                {
                    AuditSeverity.Critical => SelfCheckSeverity.Error,
                    AuditSeverity.Major => SelfCheckSeverity.Warning,
                    _ => SelfCheckSeverity.Info,
                };
                items.Add(new SelfCheckItem
                {
                    Id = $"consistency-{i}",
                    Category = CatLore,
                    Title = "一致性：" + issue.Type,
                    Severity = severity,
                    Detail = issue.Description,
                    Suggestion = issue.Suggestion,
                    ChapterNumber = issue.ChapterNumber,
                });
            }
        }
    }

    void AddDocCheck(List<SelfCheckItem> items, string id, string name, string bookId, string fileName, int minChars,
        SelfCheckSeverity missingSeverity, string suggestion, string passTitle)
    {
        int length = DocBody(_store.ReadDoc(bookId, fileName)).Length;
        if (length < minChars)
        {
            bool optional = missingSeverity == SelfCheckSeverity.Info;
            string title = optional ? $"尚未配置{name}（可选）" : $"{name}内容不足";
            string detail = length == 0 ? $"《{fileName}》只有标题或为空。" : $"《{fileName}》有效内容只有 {length} 字。";
            items.Add(new SelfCheckItem
            {
                Id = id,
                Category = CatLore,
                Title = title,
                Severity = missingSeverity,
                Detail = detail,
                Suggestion = suggestion,
            });
        }
        else
        {
            items.Add(new SelfCheckItem
            {
                Id = id,
                Category = CatLore,
                Title = passTitle,
                Severity = SelfCheckSeverity.Pass,
                Detail = $"约 {length:N0} 字。",
            });
        }
    }

    static string DocBody(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder();
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            sb.Append(line);
        }
        return sb.ToString();
    }

    // ---- 应用环境 ----

    void AddEnvironmentChecks(List<SelfCheckItem> items)
    {
        var config = _config.Config;
        var active = config.ActiveLlm;
        if (active is null || config.Profiles.Count == 0)
        {
            items.Add(Error("env-model", CatEnv, "尚未配置模型",
                "没有可用的模型配置档案。", "前往「设置」添加模型配置，或选择 Mock 离线模式。"));
        }
        else if (active.Provider == LlmProvider.Mock)
        {
            items.Add(Pass("env-model", CatEnv, "模型配置可用（Mock 离线模式）",
                $"当前生效配置：{DisplayName(active)} · Mock 模式不会请求真实模型，适合流程测试。"));
        }
        else if (string.IsNullOrWhiteSpace(active.BaseUrl) || string.IsNullOrWhiteSpace(active.Model))
        {
            items.Add(Error("env-model", CatEnv, "模型配置不完整",
                $"当前生效配置「{DisplayName(active)}」缺少 Base URL 或模型名称。",
                "前往「设置」补全地址与模型名称，然后点击「测试连接」。"));
        }
        else if (string.IsNullOrWhiteSpace(active.ApiKey) && !IsLocalEndpoint(active.BaseUrl))
        {
            items.Add(Warning("env-model", CatEnv, "未填写 API 密钥",
                $"当前生效配置「{DisplayName(active)}」使用远程地址 {active.BaseUrl}，但没有填写密钥。",
                "前往「设置」填写 API 密钥；若为无需密钥的本地模型可忽略。"));
        }
        else
        {
            items.Add(Pass("env-model", CatEnv, "模型配置可用",
                $"当前生效配置：{DisplayName(active)} · {active.Provider}/{active.Model}。"));
        }

        var booksRoot = ProbeWritable(_store.BooksRoot, true);
        if (booksRoot.ok)
            items.Add(Pass("env-books-root", CatEnv, "作品根目录可读写", _store.BooksRoot));
        else
            items.Add(Error("env-books-root", CatEnv, "作品根目录不可写",
                $"{_store.BooksRoot}：{booksRoot.error}",
                "前往「设置 → 作品存储」选择有写入权限的目录，或检查磁盘空间与权限。"));

        var exportDir = ProbeWritable(_options.ExportDir, true);
        if (exportDir.ok)
            items.Add(Pass("env-export-dir", CatEnv, "导出目录可读写", _options.ExportDir));
        else
            items.Add(Warning("env-export-dir", CatEnv, "导出目录不可写",
                $"{_options.ExportDir}：{exportDir.error}",
                "导出功能可能失败，请检查目录权限或磁盘空间。"));

        var allSkills = _skills.Skills;
        int builtIn = allSkills.Count(s => s.Source == SkillSource.BuiltIn);
        int user = allSkills.Count(s => s.Source == SkillSource.User);
        if (allSkills.Count == 0)
        {
            items.Add(Error("env-skills", CatEnv, "未加载任何技能", "内置与自定义技能均为空。",
                "检查技能目录是否存在，或在「技能」页面重新载入技能库。"));
        }
        else if (builtIn == 0)
        {
            items.Add(Warning("env-skills", CatEnv, "未加载内置技能",
                $"当前仅加载 {user} 个自定义技能。",
                "检查应用安装目录下的 Skills 文件夹是否完整。"));
        }
        else
        {
            var userDir = ProbeWritable(_skills.UserSkillsDir, true);
            string suffix = userDir.ok ? "；自定义技能目录可读写" : $"；自定义技能目录不可写：{userDir.error}";
            items.Add(new SelfCheckItem
            {
                Id = "env-skills",
                Category = CatEnv,
                Title = "技能库已加载",
                Severity = userDir.ok ? SelfCheckSeverity.Pass : SelfCheckSeverity.Warning,
                Detail = $"共 {allSkills.Count} 个技能（内置 {builtIn} · 自定义 {user}）{suffix}。",
                Suggestion = userDir.ok ? "" : "检查自定义技能目录权限，否则新建或编辑自定义技能可能失败。",
            });
        }

        var enabledMcp = (config.McpServers ?? new List<McpServerConfig>()).Where(s => s.Enabled).ToList();
        if (enabledMcp.Count == 0)
        {
            items.Add(Info("env-mcp", CatEnv, "未启用 MCP 外部工具（可选）",
                "未启用任何 MCP 服务，不影响内置写作工具。"));
        }
        else
        {
            var failures = _mcp.Diagnostics.Where(d => d.Contains("失败", StringComparison.Ordinal)).ToList();
            if (failures.Count > 0)
                items.Add(Warning("env-mcp", CatEnv, "MCP 服务连接存在失败",
                    $"{failures[^1]}（已启用 {enabledMcp.Count} 个服务）。",
                    "前往「设置 → MCP 外部工具」检查命令、地址与凭证后刷新连接状态。"));
            else
                items.Add(Pass("env-mcp", CatEnv, "MCP 服务已启用",
                    $"已启用 {enabledMcp.Count} 个服务；连接状态可在设置中刷新查看。"));
        }
    }

    async Task<SelfCheckItem> CheckConnectivityAsync(CancellationToken ct)
    {
        var active = _config.Config.ActiveLlm;
        if (active is null)
            return Error("env-llm-connect", CatEnv, "模型连通性未检测", "没有可用的模型配置。", "先在设置中配置模型。");
        if (active.Provider == LlmProvider.Mock)
            return Pass("env-llm-connect", CatEnv, "模型连通性（Mock 模式）", "Mock 离线模式，无需网络连接。");
        if (string.IsNullOrWhiteSpace(active.BaseUrl) || string.IsNullOrWhiteSpace(active.Model))
            return Warning("env-llm-connect", CatEnv, "模型连通性未检测", "模型配置不完整，无法发送检测请求。", "先补全 Base URL 与模型名称。");
        try
        {
            string reply = await _llm.TestProfileAsync(active, ct).ConfigureAwait(false);
            string snippet = reply.Length > 60 ? reply.Substring(0, 60) + "…" : reply;
            return Pass("env-llm-connect", CatEnv, "模型连通性正常",
                $"已连接 {DisplayName(active)}：{(string.IsNullOrWhiteSpace(snippet) ? "OK" : snippet)}");
        }
        catch (OperationCanceledException)
        {
            return Warning("env-llm-connect", CatEnv, "模型连通性检测已取消", "检测请求被取消或超时。", "检查网络后重试，或在设置中测试连接。");
        }
        catch (Exception ex)
        {
            return Error("env-llm-connect", CatEnv, "模型连接失败", ex.Message,
                "检查 Base URL、API Key、模型名称与网络连接，或切换到 Mock 模式。");
        }
    }

    static (bool ok, string error) ProbeWritable(string? dir, bool createIfMissing)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir)) return (false, "路径为空");
            if (!Directory.Exists(dir))
            {
                if (!createIfMissing) return (false, "目录不存在");
                Directory.CreateDirectory(dir);
            }
            string probe = Path.Combine(dir, ".novelagent-selfcheck-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    static bool IsLocalEndpoint(string baseUrl)
    {
        string u = (baseUrl ?? "").Trim().ToLowerInvariant();
        return u.Contains("localhost") || u.Contains("127.0.0.1") || u.Contains("0.0.0.0") || u.Contains("://[::1]");
    }

    static string DisplayName(LlmConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.Name)) return cfg.Name;
        if (!string.IsNullOrWhiteSpace(cfg.Model)) return cfg.Model;
        return cfg.Id;
    }

    static string ChapterList(IEnumerable<int> numbers)
    {
        var list = numbers.Distinct().OrderBy(n => n).ToList();
        if (list.Count <= 12) return string.Join("、", list);
        return string.Join("、", list.Take(12)) + $" 等 {list.Count} 章";
    }

    static SelfCheckItem Pass(string id, string category, string title, string detail = "") =>
        new() { Id = id, Category = category, Title = title, Severity = SelfCheckSeverity.Pass, Detail = detail };
    static SelfCheckItem Info(string id, string category, string title, string detail = "", string suggestion = "") =>
        new() { Id = id, Category = category, Title = title, Severity = SelfCheckSeverity.Info, Detail = detail, Suggestion = suggestion };
    static SelfCheckItem Warning(string id, string category, string title, string detail = "", string suggestion = "") =>
        new() { Id = id, Category = category, Title = title, Severity = SelfCheckSeverity.Warning, Detail = detail, Suggestion = suggestion };
    static SelfCheckItem Error(string id, string category, string title, string detail = "", string suggestion = "") =>
        new() { Id = id, Category = category, Title = title, Severity = SelfCheckSeverity.Error, Detail = detail, Suggestion = suggestion };

    public static string FormatChatReport(SelfCheckReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"自检查完成：{report.SummaryText}");
        string target = string.IsNullOrWhiteSpace(report.BookTitle) ? "未选择作品（仅检查应用环境）" : $"《{report.BookTitle}》";
        sb.AppendLine($"检查对象：{target} · 模型：{(string.IsNullOrWhiteSpace(report.ModelName) ? "未配置" : report.ModelName)} · {report.GeneratedAt}");
        var issues = report.Items.Where(i => i.Severity != SelfCheckSeverity.Pass).ToList();
        if (issues.Count == 0)
        {
            sb.Append("全部检查项通过，没有发现需要处理的问题。");
            return sb.ToString();
        }
        const int maxLines = 20;
        for (int i = 0; i < issues.Count && i < maxLines; i++)
        {
            var item = issues[i];
            string where = item.ChapterNumber is int n ? $"（第 {n} 章）" : "";
            sb.AppendLine($"· [{item.SeverityText}] {item.Title}{where}：{item.Detail}");
            if (!string.IsNullOrWhiteSpace(item.Suggestion)) sb.AppendLine($"  建议：{item.Suggestion}");
        }
        if (issues.Count > maxLines)
            sb.AppendLine($"……另有 {issues.Count - maxLines} 项，请在左侧「自检查」页面查看完整清单。");
        return sb.ToString().TrimEnd();
    }
}

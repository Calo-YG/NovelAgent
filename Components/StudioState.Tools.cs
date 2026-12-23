using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text;
using AwAUI.Shadcn;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>创作工具：全书搜索、章节历史版本、导出、章节筛选、每日字数目标与一致性检查。</summary>
public sealed partial class StudioState
{
    public BookSearchService BookSearch { get; }
    public WritingStatsStore WritingStats { get; }

    public State<string> SearchQuery { get; private set; } = null!;
    public State<List<SearchHit>> SearchResults { get; private set; } = null!;
    public State<bool> ShowSearch { get; private set; } = null!;
    public State<List<ChapterSnapshot>> Snapshots { get; private set; } = null!;
    public State<bool> ShowHistory { get; private set; } = null!;
    public State<string> ChapterFilter { get; private set; } = null!;
    public State<string> GoalInput { get; private set; } = null!;
    public State<int> WordsToday { get; private set; } = null!;
    public State<int> DailyGoal { get; private set; } = null!;
    public State<int> StreakDays { get; private set; } = null!;
    public State<int> LongestStreakDays { get; private set; } = null!;
    public State<List<DailyWords>> WeekTrend { get; private set; } = null!;
    public State<List<McpServerConfig>> McpServers { get; private set; } = null!;
    public State<string> McpName { get; private set; } = null!;
    public State<string> McpTransport { get; private set; } = null!;
    public State<string> McpCommand { get; private set; } = null!;
    public State<string> McpArgs { get; private set; } = null!;
    public State<string> McpUrl { get; private set; } = null!;
    public State<string> McpStatus { get; private set; } = null!;

    void InitToolStates()
    {
        SearchQuery = new State<string>("");
        SearchResults = new State<List<SearchHit>>(new List<SearchHit>());
        ShowSearch = new State<bool>(false);
        Snapshots = new State<List<ChapterSnapshot>>(new List<ChapterSnapshot>());
        ShowHistory = new State<bool>(false);
        ChapterFilter = new State<string>("all");
        GoalInput = new State<string>(WritingStats.Stats.DailyGoal.ToString(CultureInfo.InvariantCulture));
        WordsToday = new State<int>(WritingStats.Stats.WordsToday);
        DailyGoal = new State<int>(WritingStats.Stats.DailyGoal);
        StreakDays = new State<int>(WritingStats.CurrentStreak());
        LongestStreakDays = new State<int>(WritingStats.LongestStreak());
        WeekTrend = new State<List<DailyWords>>(WritingStats.LastDays(7));
        McpServers = new State<List<McpServerConfig>>(ConfigStore.Config.McpServers.ToList());
        McpName = new State<string>("");
        McpTransport = new State<string>("stdio");
        McpCommand = new State<string>("");
        McpArgs = new State<string>("");
        McpUrl = new State<string>("");
        McpStatus = new State<string>(ConfigStore.Config.McpServers.Any(s => s.Enabled) ? "尚未连接。" : "未启用任何 MCP 服务。");
    }

    // ---- 全书搜索 ----

    public void ToggleSearch()
    {
        if (ShowSearch.Value)
        {
            ShowSearch.Value = false;
            return;
        }
        if (!RequireBook()) return;
        ShowHistory.Value = false;
        ShowSearch.Value = true;
        RefreshSearch();
    }

    public void CloseSearch() => ShowSearch.Value = false;

    public void SetSearchQuery(string? value)
    {
        SearchQuery.Value = value ?? string.Empty;
        RefreshSearch();
    }

    public void RefreshSearch()
    {
        SearchResults.Value = BookSearch.Search(SelectedBookId.Value, SearchQuery.Value);
    }

    public void RunFindCommand(string arg)
    {
        if (!RequireBook()) return;
        string q = (arg ?? "").Trim();
        if (q.Length == 0)
        {
            ToggleSearch();
            return;
        }
        SearchQuery.Value = q;
        ShowHistory.Value = false;
        ShowSearch.Value = true;
        RefreshSearch();
        int count = SearchResults.Value.Count;
        if (count > 0) AddLog("info", $"搜索「{q}」：共 {count} 条结果。");
        else AddLog("warn", $"搜索「{q}」：没有找到匹配内容。");
    }

    public bool HasSearchResults() => SearchResults.Value.Count > 0;

    public bool HasSearchQuery() => SearchQuery.Value.Trim().Length > 0;

    public string SearchCountText()
    {
        if (!HasSearchQuery()) return "输入关键词搜索章节、设定文档与长篇记忆";
        int count = SearchResults.Value.Count;
        return count > 0 ? $"找到 {count} 条结果" : "没有找到匹配内容";
    }

    public string SearchToggleClass() => ShowSearch.Value ? "tool-btn tool-btn-active" : "tool-btn";

    public void OpenSearchHit(SearchHit hit)
    {
        if (hit is null) return;
        switch (hit.Kind)
        {
            case SearchHitKind.Chapter:
                if (hit.ChapterNumber > 0) SelectChapter(hit.ChapterNumber);
                break;
            case SearchHitKind.Doc:
                GoWorkspace();
                WorkspacePane.Value = "lore";
                LoreTab.Value = "docs";
                SelectLoreDoc(hit.DocIndex);
                break;
            case SearchHitKind.Memory:
                GoWorkspace();
                WorkspacePane.Value = "lore";
                LoreTab.Value = "memory";
                break;
        }
        ShowSearch.Value = false;
        AddLog("info", $"已打开搜索结果：{hit.Location} · {hit.Title}");
    }

    // ---- 章节历史版本 ----

    public void ToggleHistory()
    {
        if (ShowHistory.Value)
        {
            ShowHistory.Value = false;
            return;
        }
        if (!EnsureChapter()) return;
        ShowSearch.Value = false;
        RefreshSnapshots();
        ShowHistory.Value = true;
    }

    public void CloseHistory() => ShowHistory.Value = false;

    public void RefreshSnapshots()
    {
        string id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        Snapshots.Value = string.IsNullOrWhiteSpace(id) || number <= 0
            ? new List<ChapterSnapshot>()
            : Chapters.ListSnapshots(id, number);
    }

    public void RunHistoryCommand(string arg)
    {
        if (!EnsureChapter()) return;
        ShowSearch.Value = false;
        RefreshSnapshots();
        ShowHistory.Value = true;
        AddLog("info", $"第 {SelectedChapterNumber.Value} 章共有 {Snapshots.Value.Count} 个历史版本，可在面板中恢复。");
    }

    public void RestoreSnapshot(string fileName)
    {
        string id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        if (string.IsNullOrWhiteSpace(id) || number <= 0 || string.IsNullOrWhiteSpace(fileName)) return;
        int before = CurrentWordCount();
        if (!Chapters.RestoreSnapshot(id, number, fileName))
        {
            AddLog("warn", "历史版本不存在或已损坏。");
            return;
        }
        LoadChapterIntoEditor(number);
        ReloadChapters();
        RefreshSnapshots();
        int after = CurrentWordCount();
        TrackWords(after - before);
        AddLog("success", $"第 {number} 章已恢复到所选历史版本（{after} 字）。");
        try { Toasts.Success("已恢复历史版本", $"第 {number} 章已回滚到所选版本。"); } catch { }
    }

    public void RunRestoreCommand(string arg)
    {
        if (!EnsureChapter()) return;
        if (!int.TryParse((arg ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index <= 0)
        {
            AddLog("warn", "用法：/restore <序号>，序号从 1 开始（1 为最近版本）。可先用 /versions 查看版本列表。");
            return;
        }
        var list = Chapters.ListSnapshots(SelectedBookId.Value, SelectedChapterNumber.Value);
        if (index > list.Count)
        {
            AddLog("warn", $"第 {SelectedChapterNumber.Value} 章只有 {list.Count} 个历史版本。");
            return;
        }
        RestoreSnapshot(list[index - 1].FileName);
    }

    public bool HasSnapshots() => Snapshots.Value.Count > 0;

    public bool HasNoSnapshots() => Snapshots.Value.Count == 0;

    public string SnapshotCountText() => Snapshots.Value.Count == 0
        ? "暂无历史版本"
        : $"共 {Snapshots.Value.Count} 个历史版本";

    public string SnapshotTitle(ChapterSnapshot s) => $"第 {s.ChapterNumber} 章 · {s.Title}";

    public string SnapshotMetaText(ChapterSnapshot s) => $"{s.WordCount} 字 · {FormatSessionTime(s.SavedAt)}";

    public string SnapshotPreview(ChapterSnapshot s) => s.Preview;

    public string HistoryToggleClass() => ShowHistory.Value ? "tool-btn tool-btn-active" : "tool-btn";

    // ---- 导出 ----

    public void ExportCurrentBook() => ExportBookById(SelectedBookId.Value, "md");

    public void ExportBookFromCard(string id) => ExportBookById(id, "md");

    public void RunExportCommand(string arg)
    {
        if (!EnsureBook()) return;
        string a = (arg ?? "").Trim().ToLowerInvariant();
        if (a == "open" || a == "folder")
        {
            OpenExportFolder();
            return;
        }
        ExportBookById(SelectedBookId.Value, a == "txt" ? "txt" : "md");
    }

    void ExportBookById(string bookId, string format)
    {
        if (string.IsNullOrWhiteSpace(bookId))
        {
            AddLog("warn", "请先选择或新建作品。");
            return;
        }
        try
        {
            var result = Exporter.Export(bookId, format);
            if (result is null)
            {
                AddLog("warn", "作品不存在，无法导出。");
                return;
            }
            string label = result.Format.ToUpperInvariant();
            AddLog("success", $"已导出《{result.BookTitle}》（{label}）：{result.FilePath}");
            try { Toasts.Success("导出完成", $"《{result.BookTitle}》已导出为 {label}：{result.FilePath}"); } catch { }
        }
        catch (Exception ex)
        {
            AddLog("error", "导出失败：" + ex.Message);
            try { Toasts.Error("导出失败", ex.Message); } catch { }
        }
    }

    public void OpenExportFolder()
    {
        try
        {
            string dir = Exporter.ExportDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog("warn", "无法打开导出文件夹：" + ex.Message);
        }
    }

    // ---- 章节筛选 ----

    public void SetChapterFilter(string? value) => ChapterFilter.Value = Filters.Normalize(value);

    public List<ChapterFileInfo> FilteredChapters() => Filters.Apply(ChaptersList.Value, ChapterFilter.Value, WordsPerChapterTarget());

    public bool HasFilteredChapters() => FilteredChapters().Count > 0;

    public int ChapterFilterCount(string filter) => Filters.Count(ChaptersList.Value, filter, WordsPerChapterTarget());

    public string ChapterFilterLabel(string filter) => Filters.Label(filter);

    public void RunFilterCommand(string arg)
    {
        if (!EnsureBook()) return;
        string filter = Filters.ParseCommandArg(arg);
        if (filter.Length == 0)
        {
            AddLog("warn", "用法：/filter [all|draft|revised|approved|short|long]。");
            return;
        }
        ChapterFilter.Value = filter;
        AddLog("info", $"章节筛选已切换为「{ChapterFilterLabel(filter)}」，共 {FilteredChapters().Count} 章。");
    }

    // ---- 一致性检查 ----

    public void RunCheckCommand()
    {
        if (!EnsureBook()) return;
        var issues = Memory.CheckConsistency(SelectedBookId.Value);
        if (issues.Count == 0)
        {
            AddLog("success", "一致性检查通过：未发现人物设定与长篇记忆之间的冲突。");
            return;
        }
        var sb = new StringBuilder();
        sb.Append($"一致性检查发现 {issues.Count} 条提示：\n");
        foreach (var issue in issues)
        {
            string where = issue.ChapterNumber.HasValue ? $"（第 {issue.ChapterNumber.Value} 章）" : "";
            sb.Append($"· [{SeverityText(issue.Severity)}] {issue.Type}{where}：{issue.Description}\n");
            if (!string.IsNullOrWhiteSpace(issue.Suggestion)) sb.Append($"  建议：{issue.Suggestion}\n");
        }
        AddAssistant(sb.ToString().TrimEnd());
        AddLog(issues.Exists(i => i.Severity == AuditSeverity.Critical || i.Severity == AuditSeverity.Major) ? "warn" : "info",
            $"一致性检查完成：{issues.Count} 条提示。");
    }

    // ---- 每日字数目标与写作统计 ----

    void RefreshWritingStats()
    {
        WritingStats.RollDate();
        WordsToday.Value = WritingStats.Stats.WordsToday;
        DailyGoal.Value = WritingStats.Stats.DailyGoal;
        StreakDays.Value = WritingStats.CurrentStreak();
        LongestStreakDays.Value = WritingStats.LongestStreak();
        WeekTrend.Value = WritingStats.LastDays(7);
    }

    int WordsOfChapter(string bookId, int number) =>
        number <= 0 || string.IsNullOrWhiteSpace(bookId) ? 0 : (Chapters.ReadChapter(bookId, number)?.WordCount ?? 0);

    void TrackWords(int delta)
    {
        if (delta > 0) WritingStats.AddWords(delta);
        RefreshWritingStats();
    }

    public string StreakText() => $"{StreakDays.Value} 天";

    public string LongestStreakText() => $"{LongestStreakDays.Value} 天";

    public int WeekTotalWords()
    {
        int total = 0;
        var list = WeekTrend.Value;
        for (int i = 0; i < list.Count; i++) total += list[i].Words;
        return total;
    }

    public string WeekTotalText() => $"{FormatNumber(WeekTotalWords())} 字";

    public string WeekTrendSummaryText() =>
        $"连续 {StreakDays.Value} 天 · 最长 {LongestStreakDays.Value} 天 · 近 7 日 {WeekTotalText()}";

    public string WeekDayLabel(DailyWords d)
    {
        if (!DateTime.TryParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return d.Date;
        if (date.Date == DateTime.Today) return "今天";
        return date.DayOfWeek switch
        {
            DayOfWeek.Monday => "周一",
            DayOfWeek.Tuesday => "周二",
            DayOfWeek.Wednesday => "周三",
            DayOfWeek.Thursday => "周四",
            DayOfWeek.Friday => "周五",
            DayOfWeek.Saturday => "周六",
            _ => "周日",
        };
    }

    public int WeekBarPercent(DailyWords d)
    {
        int max = DailyGoal.Value;
        var list = WeekTrend.Value;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Words > max) max = list[i].Words;
        if (max <= 0 || d.Words <= 0) return 0;
        int pct = (int)Math.Round(Math.Min(1.0, d.Words / (double)max) * 100);
        return Math.Max(4, pct);
    }

    public string WeekRowClass(DailyWords d)
    {
        string cls = "week-row";
        if (DateTime.TryParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date.Date == DateTime.Today) cls += " is-today";
        if (DailyGoal.Value > 0 && d.Words >= DailyGoal.Value) cls += " is-goal";
        return cls;
    }

    public string WeekWordsText(DailyWords d) => d.Words > 0 ? $"{FormatNumber(d.Words)} 字" : "—";

    public string WeekBarTitle(DailyWords d) => $"{d.Date} · {WeekWordsText(d)}";

    public int TodayGoalPercent()
    {
        int goal = DailyGoal.Value;
        if (goal <= 0) return 0;
        return (int)Math.Round(Math.Min(1.0, WordsToday.Value / (double)goal) * 100);
    }

    public string TodayGoalText() => $"{WordsToday.Value} / {DailyGoal.Value} 字";

    public string TodayGoalHint() => WordsToday.Value >= DailyGoal.Value
        ? "今日目标已达成"
        : $"还差 {DailyGoal.Value - WordsToday.Value} 字";

    public void SaveGoal()
    {
        if (!int.TryParse(GoalInput.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int goal) || goal <= 0)
        {
            AddLog("warn", "请输入有效的每日字数目标（正整数，例如 2000）。");
            return;
        }
        WritingStats.SetGoal(goal);
        RefreshWritingStats();
        GoalInput.Value = DailyGoal.Value.ToString(CultureInfo.InvariantCulture);
        AddLog("success", $"每日写作目标已设置为 {DailyGoal.Value} 字。");
        try { Toasts.Success("已保存写作目标", $"每日目标 {DailyGoal.Value} 字。"); } catch { }
    }

    public void RunGoalCommand(string arg)
    {
        string a = (arg ?? "").Trim();
        if (a.Length == 0)
        {
            AddLog("info", $"每日写作目标：{DailyGoal.Value} 字；今日已写 {WordsToday.Value} 字（{TodayGoalPercent()}%）。用法：/goal <字数>");
            return;
        }
        GoalInput.Value = a;
        SaveGoal();
    }

    public void RunStatsCommand()
    {
        RefreshWritingStats();
        var sb = new StringBuilder();
        sb.Append($"今日码字：{WordsToday.Value} / {DailyGoal.Value} 字（{TodayGoalPercent()}%，{TodayGoalHint()}）\n");
        sb.Append($"连续码字：{StreakDays.Value} 天（最长 {LongestStreakDays.Value} 天）\n");
        sb.Append($"近 7 日：{string.Join("、", WeekTrend.Value.Select(d => $"{WeekDayLabel(d)} {d.Words} 字"))}，合计 {WeekTotalText()}\n");
        sb.Append($"累计码字：{WritingStats.Stats.TotalWords} 字\n");
        var book = CurrentBook();
        var stats = Stats.Value;
        if (book is not null && stats is not null)
        {
            sb.Append($"《{book.Title}》：{stats.ChapterCount} 章 · {stats.TotalWords} 字 · 已批准 {stats.ApprovedCount} 章 · 平均审校 {stats.AverageAuditScore:0.#} 分\n");
            sb.Append($"人物 {stats.CharacterCount} · 人物成长 {stats.GrowthCount} 条 · 记忆 {stats.MemoryCount} · 未回收伏笔 {stats.OpenForeshadowingCount} · 进行中支线 {stats.ActiveSubplotCount}");
        }
        AddAssistant(sb.ToString().TrimEnd());
    }
    public void RunGrowthCommand(string arg)
    {
        RefreshBundle();
        var bundle = Bundle.Value;
        string name = (arg ?? "").Trim();
        var sb = new StringBuilder();
        if (name.Length > 0)
        {
            var p = bundle.Characters.Find(x => x.Name == name || x.Aliases.Contains(name));
            var records = bundle.CharacterGrowth.FindAll(g => g.CharacterName == name);
            if (p is null && records.Count == 0)
            {
                AddLog("warn", $"未找到人物「{name}」的成长档案。用法：/growth [人物名]");
                return;
            }
            if (p is not null)
            {
                sb.AppendLine($"【{p.Name}】{RoleText(p.Role)}");
                string traits = CharacterTraitsText(p);
                if (traits.Length > 0) sb.AppendLine("性格：" + traits);
                string voice = CharacterVoiceText(p);
                if (voice.Length > 0) sb.AppendLine("说话方式：" + voice);
                string behavior = CharacterBehaviorText(p);
                if (behavior.Length > 0) sb.AppendLine("行为模式：" + behavior);
                if (!string.IsNullOrWhiteSpace(p.GrowthDirection)) sb.AppendLine("成长方向：" + p.GrowthDirection);
            }
            if (records.Count > 0)
            {
                sb.AppendLine($"成长记录（{records.Count} 条）：");
                foreach (var g in records.OrderBy(g => g.ChapterNumber))
                    sb.AppendLine("· " + CharacterGrowthLine(g));
            }
            AddAssistant(sb.ToString().TrimEnd());
            return;
        }
        if (bundle.Characters.Count == 0 && bundle.CharacterGrowth.Count == 0)
        {
            AddLog("info", "暂无人物成长档案。先输入 /characters 生成人物，或运行全流程抽取记忆。");
            return;
        }
        sb.AppendLine($"人物成长档案：{bundle.Characters.Count} 位人物 · {bundle.CharacterGrowth.Count} 条成长记录");
        foreach (var p in bundle.Characters)
        {
            var parts = new List<string>();
            string traits = CharacterTraitsText(p);
            if (traits.Length > 0) parts.Add("性格 " + traits);
            string voice = CharacterVoiceText(p);
            if (voice.Length > 0) parts.Add("说话 " + voice);
            string behavior = CharacterBehaviorText(p);
            if (behavior.Length > 0) parts.Add("行为 " + behavior);
            int count = bundle.CharacterGrowth.FindAll(g => g.CharacterName == p.Name).Count;
            sb.AppendLine($"- {p.Name}（成长 {count} 条）：{string.Join("；", parts)}");
        }
        var recent = LoreGrowth();
        if (recent.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("最近成长：");
            foreach (var g in recent.Take(8))
                sb.AppendLine("· " + CharacterGrowthLine(g));
        }
        sb.AppendLine();
        sb.AppendLine("用法：/growth 查看全部，/growth 人物名 查看单人档案。");
        AddAssistant(sb.ToString().TrimEnd());
    }

    // ---- 外部 MCP 工具 ----

    public void AddMcpServer()
    {
        string name = McpName.Value.Trim();
        if (name.Length == 0) { AddLog("warn", "请输入 MCP 服务名称。"); return; }
        string transport = string.IsNullOrWhiteSpace(McpTransport.Value) ? "stdio" : McpTransport.Value.Trim().ToLowerInvariant();
        var cfg = new McpServerConfig { Name = name, Transport = transport, Enabled = true };
        if (transport is "http" or "streamable-http" or "streamable_http" or "sse")
        {
            string url = McpUrl.Value.Trim();
            if (url.Length == 0) { AddLog("warn", "HTTP 传输需要填写服务地址 Url。"); return; }
            cfg.Url = url;
        }
        else
        {
            string cmd = McpCommand.Value.Trim();
            if (cmd.Length == 0) { AddLog("warn", "stdio 传输需要填写启动命令。"); return; }
            cfg.Command = cmd;
            cfg.Args = SplitMcpArgs(McpArgs.Value);
        }
        ConfigStore.Update(c =>
        {
            c.McpServers.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            c.McpServers.Add(cfg);
        });
        McpName.Value = "";
        McpCommand.Value = "";
        McpArgs.Value = "";
        McpUrl.Value = "";
        RefreshMcpServers();
        AddLog("success", $"已保存 MCP 服务「{name}」。");
        _ = RefreshMcpStatusAsync();
    }

    public void RemoveMcpServer(string name)
    {
        ConfigStore.Update(c => c.McpServers.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)));
        RefreshMcpServers();
        AddLog("info", $"已移除 MCP 服务「{name}」。");
        _ = RefreshMcpStatusAsync();
    }

    public void ToggleMcpServer(string name, bool enabled)
    {
        ConfigStore.Update(c =>
        {
            foreach (var s in c.McpServers)
                if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) s.Enabled = enabled;
        });
        RefreshMcpServers();
        _ = RefreshMcpStatusAsync();
    }

    public void RefreshMcpServers()
    {
        McpServers.Value = ConfigStore.Config.McpServers.ToList();
    }

    public void RefreshMcpStatus() => _ = RefreshMcpStatusAsync();

    public async Task RefreshMcpStatusAsync()
    {
        if (!Agent.Mcp.HasEnabledServers)
        {
            PostToUi(() => McpStatus.Value = "未启用任何 MCP 服务。");
            return;
        }
        PostToUi(() => McpStatus.Value = "正在连接 MCP 服务…");
        try
        {
            var tools = await Agent.Mcp.ListToolsAsync().ConfigureAwait(false);
            string names = string.Join("、", tools.Select(t => t.Name).Distinct().Take(8));
            string msg = tools.Count == 0
                ? "已连接，但服务未提供工具。"
                : $"已连接，共 {tools.Count} 个工具：{names}" + (tools.Count > 8 ? " 等" : "");
            PostToUi(() => McpStatus.Value = msg);
            AddLog("info", "MCP：" + msg);
        }
        catch (Exception ex)
        {
            string err = ex.Message;
            PostToUi(() => McpStatus.Value = "连接失败：" + err);
        }
    }

    public string McpServerSummary(McpServerConfig s) => s.Transport is "http" or "streamable-http" or "streamable_http" or "sse" ? $"{s.Transport} · {s.Url}" : $"{s.Transport} · {s.Command} {string.Join(" ", s.Args)}".TrimEnd();

    static List<string> SplitMcpArgs(string raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char ch in raw)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (!quoted && char.IsWhiteSpace(ch))
            {
                if (current.Length > 0) { list.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(ch);
        }
        if (current.Length > 0) list.Add(current.ToString());
        return list;
    }
}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>自检查：应用环境与当前作品数据的只读健康检查。</summary>
public sealed partial class StudioState
{
    public State<SelfCheckReport?> SelfCheckReport { get; private set; } = null!;
    public State<bool> SelfCheckRunning { get; private set; } = null!;
    public State<bool> SelfCheckDeepCheck { get; private set; } = null!;
    public State<bool> SelfCheckHidePass { get; private set; } = null!;
    public State<string> SelfCheckError { get; private set; } = null!;

    void InitSelfCheckStates()
    {
        SelfCheckReport = new State<SelfCheckReport?>((SelfCheckReport?)null);
        SelfCheckRunning = new State<bool>(false);
        SelfCheckDeepCheck = new State<bool>(false);
        SelfCheckHidePass = new State<bool>(false);
        SelfCheckError = new State<string>("");
    }

    public bool IsSelfCheckTab() => ActiveTab.Value == "selfcheck";

    public void GoSelfCheck()
    {
        if (!CommitLoreEditIfDirty()) return;
        ActiveTab.Value = "selfcheck";
        RunSelfCheck();
    }

    public void SetSelfCheckDeepCheck(bool value)
    {
        SelfCheckDeepCheck.Value = value;
    }

    public void ToggleSelfCheckHidePass()
    {
        SelfCheckHidePass.Value = !SelfCheckHidePass.Value;
    }

    public void RunSelfCheck() => _ = RunSelfCheckAsync();

    public void RunSelfCheckCommand() => _ = RunSelfCheckCommandAsync();

    async Task<SelfCheckReport?> ExecuteSelfCheckAsync()
    {
        if (SelfCheckRunning.Value) return null;
        SelfCheckRunning.Value = true;
        SelfCheckError.Value = "";
        try
        {
            string bookId = SelectedBookId.Value;
            var report = await SelfChecker.RunAsync(string.IsNullOrWhiteSpace(bookId) ? null : bookId, SelfCheckDeepCheck.Value);
            SelfCheckReport.Value = report;
            string kind = report.ErrorCount > 0 || report.WarningCount > 0 ? "warn" : report.InfoCount > 0 ? "info" : "success";
            AddLog(kind, $"自检查完成：{report.SummaryText}。");
            return report;
        }
        catch (Exception ex)
        {
            SelfCheckError.Value = ex.Message;
            AddLog("error", "自检查失败：" + ex.Message);
            return null;
        }
        finally
        {
            SelfCheckRunning.Value = false;
        }
    }

    async Task RunSelfCheckAsync()
    {
        var report = await ExecuteSelfCheckAsync();
        if (report is null) return;
        try
        {
            if (report.ErrorCount > 0) Toasts.Error("自检查发现问题", report.SummaryText);
            else if (report.WarningCount > 0) Toasts.Warning("自检查完成", report.SummaryText);
            else Toasts.Success("自检查完成", report.SummaryText);
        }
        catch { }
    }

    async Task RunSelfCheckCommandAsync()
    {
        var report = await ExecuteSelfCheckAsync();
        if (report is not null) AddAssistant(SelfCheckService.FormatChatReport(report));
    }

    public void OpenSelfCheckItem(SelfCheckItem item)
    {
        if (item.ChapterNumber is not int n || n <= 0) return;
        if (!HasBook())
        {
            AddLog("warn", "请先打开包含该章节的作品。");
            return;
        }
        if (LoadChapterIntoEditor(n))
        {
            ActiveTab.Value = "workspace";
            WorkspacePane.Value = "text";
        }
        else
        {
            AddLog("warn", $"第 {n} 章不存在。");
        }
    }

    // ---- 自检查视图显示 ----

    public bool HasSelfCheckReport() => SelfCheckReport.Value is not null;

    public string SelfCheckButtonText() => SelfCheckRunning.Value ? "自检中…" : HasSelfCheckReport() ? "重新自检" : "开始自检";

    public string SelfCheckStatusText()
    {
        if (SelfCheckRunning.Value) return "自检中…";
        var report = SelfCheckReport.Value;
        if (report is null) return SelfCheckError.Value.Length > 0 ? "自检失败" : "未检查";
        if (report.ErrorCount > 0) return $"发现 {report.ErrorCount} 个错误";
        if (report.WarningCount > 0) return $"发现 {report.WarningCount} 个警告";
        if (report.InfoCount > 0) return $"有 {report.InfoCount} 项提示";
        return "全部通过";
    }

    public string SelfCheckStatusClass()
    {
        if (SelfCheckRunning.Value) return "sc-status is-info";
        var report = SelfCheckReport.Value;
        if (report is null) return SelfCheckError.Value.Length > 0 ? "sc-status is-error" : "sc-status is-idle";
        if (report.ErrorCount > 0) return "sc-status is-error";
        if (report.WarningCount > 0) return "sc-status is-warn";
        if (report.InfoCount > 0) return "sc-status is-info";
        return "sc-status is-pass";
    }

    public int SelfCheckPassCount() => SelfCheckReport.Value?.PassCount ?? 0;
    public int SelfCheckInfoCount() => SelfCheckReport.Value?.InfoCount ?? 0;
    public int SelfCheckWarningCount() => SelfCheckReport.Value?.WarningCount ?? 0;
    public int SelfCheckErrorCount() => SelfCheckReport.Value?.ErrorCount ?? 0;

    public string SelfCheckTimeText() => SelfCheckReport.Value?.GeneratedAt ?? "";

    public string SelfCheckContextText()
    {
        var report = SelfCheckReport.Value;
        if (report is null)
            return SelfCheckError.Value.Length > 0 ? "自检失败：" + SelfCheckError.Value : "尚未运行自检查。点击「开始自检」检查应用环境与当前作品。";
        string target = string.IsNullOrWhiteSpace(report.BookTitle) ? "未选择作品（仅检查应用环境）" : $"《{report.BookTitle}》";
        string model = string.IsNullOrWhiteSpace(report.ModelName) ? "未配置" : report.ModelName;
        string deep = report.ConnectivityTested ? " · 已检测模型连通性" : " · 未检测模型连通性";
        return $"检查对象：{target} · 模型：{model}{deep} · {report.GeneratedAt}";
    }

    public string SelfCheckErrorText() => SelfCheckError.Value ?? "";

    public string SelfCheckHidePassText() => SelfCheckHidePass.Value ? "显示全部" : "隐藏通过项";

    public List<string> SelfCheckCategories()
    {
        var report = SelfCheckReport.Value;
        if (report is null) return new List<string>();
        var present = report.Items
            .Where(i => !SelfCheckHidePass.Value || i.Severity != SelfCheckSeverity.Pass)
            .Select(i => i.Category)
            .Distinct()
            .ToList();
        var ordered = new List<string>();
        foreach (string preferred in new[] { "作品与章节", "设定与记忆", "应用环境" })
            if (present.Contains(preferred)) ordered.Add(preferred);
        foreach (string category in present)
            if (!ordered.Contains(category)) ordered.Add(category);
        return ordered;
    }

    public List<SelfCheckItem> SelfCheckItems(string category)
    {
        var report = SelfCheckReport.Value;
        if (report is null) return new List<SelfCheckItem>();
        return report.Items.Where(i => i.Category == category
            && (!SelfCheckHidePass.Value || i.Severity != SelfCheckSeverity.Pass)).ToList();
    }

    public int SelfCheckCategoryTotal(string category) => SelfCheckReport.Value?.Items.Count(i => i.Category == category) ?? 0;

    public bool SelfCheckHasVisibleItems(string category) => SelfCheckItems(category).Count > 0;

    public int SelfCheckVisibleCount() => SelfCheckReport.Value?.Items.Count(i => !SelfCheckHidePass.Value || i.Severity != SelfCheckSeverity.Pass) ?? 0;

    public bool SelfCheckAllPassHidden()
    {
        var report = SelfCheckReport.Value;
        return report is not null && SelfCheckHidePass.Value && report.Items.All(i => i.Severity == SelfCheckSeverity.Pass);
    }

    public string SelfCheckItemClass(SelfCheckItem item) => "sc-item is-" + SeveritySuffix(item.Severity);

    public string SelfCheckSeverityClass(SelfCheckItem item) => "sc-pill is-" + SeveritySuffix(item.Severity);

    public string SelfCheckItemMeta(SelfCheckItem item) => item.ChapterNumber is int n && n > 0 ? $"第 {n} 章" : "";

    public bool CanOpenSelfCheckItem(SelfCheckItem item) => item.ChapterNumber is int n && n > 0 && HasBook();

    static string SeveritySuffix(SelfCheckSeverity severity) => severity switch
    {
        SelfCheckSeverity.Pass => "pass",
        SelfCheckSeverity.Info => "info",
        SelfCheckSeverity.Warning => "warn",
        _ => "error",
    };
}

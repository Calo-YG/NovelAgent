using System.Collections.Generic;
using System.Linq;

namespace NovelAgent.Models;

public enum SelfCheckSeverity
{
    Pass,
    Info,
    Warning,
    Error,
}

/// <summary>自检查中的单条结果。</summary>
public sealed class SelfCheckItem
{
    public string Id { get; set; } = "";
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public SelfCheckSeverity Severity { get; set; } = SelfCheckSeverity.Pass;
    public string Detail { get; set; } = "";
    public string Suggestion { get; set; } = "";
    public int? ChapterNumber { get; set; }

    public string SeverityText => Severity switch
    {
        SelfCheckSeverity.Pass => "通过",
        SelfCheckSeverity.Info => "提示",
        SelfCheckSeverity.Warning => "警告",
        _ => "错误",
    };
}

/// <summary>一次自检查的完整报告（只读诊断，不修改作品内容）。</summary>
public sealed class SelfCheckReport
{
    public string GeneratedAt { get; set; } = "";
    public string BookId { get; set; } = "";
    public string BookTitle { get; set; } = "";
    public string ModelName { get; set; } = "";
    public bool ConnectivityTested { get; set; }
    public List<SelfCheckItem> Items { get; set; } = new();

    public int PassCount => Items.Count(i => i.Severity == SelfCheckSeverity.Pass);
    public int InfoCount => Items.Count(i => i.Severity == SelfCheckSeverity.Info);
    public int WarningCount => Items.Count(i => i.Severity == SelfCheckSeverity.Warning);
    public int ErrorCount => Items.Count(i => i.Severity == SelfCheckSeverity.Error);
    public int ProblemCount => WarningCount + ErrorCount;
    public int NonPassCount => InfoCount + WarningCount + ErrorCount;

    public string SummaryText => ErrorCount > 0
        ? $"发现 {ErrorCount} 个错误、{WarningCount} 个警告、{InfoCount} 项提示"
        : WarningCount > 0
            ? $"发现 {WarningCount} 个警告、{InfoCount} 项提示"
            : InfoCount > 0
                ? $"有 {InfoCount} 项提示"
                : "全部通过";
}

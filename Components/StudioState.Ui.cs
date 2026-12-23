using System;
using AwAUI.UI;

namespace NovelAgent.Components;

/// <summary>创作台阅读体验与界面收纳：正文阅读预览、摘要/审校折叠、统计详情折叠。</summary>
public sealed partial class StudioState
{
    public State<bool> ChapterPreview { get; private set; } = null!;
    public State<bool> ShowChapterSummary { get; private set; } = null!;
    public State<bool> ShowChapterAudit { get; private set; } = null!;
    public State<bool> ShowAllMetrics { get; private set; } = null!;

    void InitUiStates()
    {
        ChapterPreview = new State<bool>(true);
        ShowChapterSummary = new State<bool>(false);
        ShowChapterAudit = new State<bool>(false);
        ShowAllMetrics = new State<bool>(false);
    }

    // ---- 正文阅读 / 编辑切换 ----

    public bool IsChapterPreview() => ChapterPreview.Value;

    public bool IsChapterEditing() => !ChapterPreview.Value;

    public void SetChapterPreview(bool preview) => ChapterPreview.Value = preview;

    public string PreviewTabClass() => ChapterPreview.Value ? "tab-btn tab-btn-active" : "tab-btn";

    public string EditTabClass() => ChapterPreview.Value ? "tab-btn" : "tab-btn tab-btn-active";

    // ---- 摘要 / 审校折叠 ----

    public void ToggleChapterSummary() => ShowChapterSummary.Value = !ShowChapterSummary.Value;

    public void ToggleChapterAudit() => ShowChapterAudit.Value = !ShowChapterAudit.Value;

    public bool ShowSummaryPanel() => ShowChapterSummary.Value && HasChapterSummary();

    public bool ShowAuditPanel() => ShowChapterAudit.Value && HasAudit();

    public string SummaryToggleClass() => ShowChapterSummary.Value ? "cmd-chip is-active" : "cmd-chip";

    public string AuditToggleClass() => ShowChapterAudit.Value ? "cmd-chip is-active" : "cmd-chip";

    public string SummaryToggleText()
    {
        int count = ChapterKeyEvents().Count;
        return count > 0 ? $"摘要 · {count} 个关键事件" : "摘要";
    }

    public string AuditToggleText() => AuditScoreText();

    // ---- 统计详情折叠 ----

    public void ToggleMetrics() => ShowAllMetrics.Value = !ShowAllMetrics.Value;

    public string MetricsToggleText() => ShowAllMetrics.Value ? "收起统计" : "更多统计";

    public bool ShowStatusPill() => Busy.Value || Streaming.Value;
}

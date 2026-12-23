using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Shadcn;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>拆书：分析当前章节或参考文本的章节功能、结构、人物、伏笔与节奏，生成拆书报告。</summary>
public sealed partial class StudioState
{
    public State<string> DeconstructChaptersInput { get; private set; } = null!;
    public State<string> DeconstructReferenceTitleInput { get; private set; } = null!;
    public State<string> DeconstructReferenceTextInput { get; private set; } = null!;
    public State<string> DeconstructFocusInput { get; private set; } = null!;
    public State<string> DeconstructionReportText { get; private set; } = null!;
    public State<DeconstructionSummary?> DeconstructionSummary { get; private set; } = null!;
    public State<bool> DeconstructionActive { get; private set; } = null!;
    public State<string> DeconstructionStatus { get; private set; } = null!;

    void InitDeconstructionStates()
    {
        DeconstructChaptersInput = new State<string>("");
        DeconstructReferenceTitleInput = new State<string>("");
        DeconstructReferenceTextInput = new State<string>("");
        DeconstructFocusInput = new State<string>("");
        DeconstructionReportText = new State<string>("");
        DeconstructionSummary = new State<DeconstructionSummary?>((DeconstructionSummary?)null);
        DeconstructionActive = new State<bool>(false);
        DeconstructionStatus = new State<string>("");
    }

    public void RefreshDeconstructionState(bool resetInputs = false)
    {
        string id = SelectedBookId.Value;
        string report = string.IsNullOrWhiteSpace(id) ? "" : Store.ReadDeconstruction(id).Trim();
        DeconstructionReportText.Value = report;
        DeconstructionSummary.Value = string.IsNullOrWhiteSpace(id) ? null : Store.ReadDeconstructionSummary(id);
        if (resetInputs)
        {
            DeconstructReferenceTitleInput.Value = "";
            DeconstructReferenceTextInput.Value = "";
            DeconstructFocusInput.Value = "";
            DeconstructChaptersInput.Value = DefaultDeconstructChaptersText();
            DeconstructionStatus.Value = "";
        }
    }

    public bool IsDeconstructTab() => ActiveTab.Value == "deconstruct";

    public string DeconstructMenuClass() => MenuClass("deconstruct");

    public void GoDeconstruction()
    {
        if (!CommitLoreEditIfDirty()) return;
        if (!RequireBook()) return;
        RefreshDeconstructionState();
        ActiveTab.Value = "deconstruct";
    }

    public string DeconstructPaneHint()
    {
        if (!HasBook()) return "尚未选择作品";
        if (DeconstructionActive.Value) return "拆书中…";
        if (!HasDeconstructionReport()) return "尚未生成拆书报告";
        return $"拆书报告 {DeconstructionReportText.Value.Length:N0} 字";
    }

    public bool HasDeconstructionReport() => !string.IsNullOrWhiteSpace(DeconstructionReportText.Value);

    public string DeconstructionReportDisplayText() => HasDeconstructionReport()
        ? DeconstructionReportText.Value
        : "尚无拆书报告。\n\n选择要拆解的章节，或粘贴参考小说文本并填写拆书重点，点击「开始拆书」生成报告；报告会保存为 deconstruction.md，写手与修订师写作时会自动参考，也可在资料库中查看和编辑。";

    public string DeconstructionBadgeText() => DeconstructionActive.Value ? "拆书中…" : DeconstructionSummary.Value is null ? "未拆书" : "已拆书";

    public BadgeVariant DeconstructionBadge()
    {
        if (DeconstructionActive.Value) return BadgeVariant.Secondary;
        return DeconstructionSummary.Value is null ? BadgeVariant.Outline : BadgeVariant.Secondary;
    }

    public string DeconstructButtonText() => DeconstructionActive.Value ? "拆书中…" : DeconstructionSummary.Value is null ? "开始拆书" : "重新拆书";

    public bool HasDeconstructionSummary() => DeconstructionSummary.Value is not null;

    public string DeconstructionHeadlineText() => DeconstructionSummary.Value?.Headline ?? "";

    public string DeconstructionSummaryLine1()
    {
        var s = DeconstructionSummary.Value;
        if (s is null) return "";
        string reference = string.IsNullOrWhiteSpace(s.ReferenceTitle) ? "未填写参考书名" : $"《{s.ReferenceTitle}》";
        return $"时间：{s.DeconstructedAt} · 参考：{reference} · 模型：{s.Model}";
    }

    public string DeconstructionSummaryLine2()
    {
        var s = DeconstructionSummary.Value;
        if (s is null) return "";
        string chapters = s.SourceChapters is { Count: > 0 }
            ? "拆解章节 " + string.Join("、", s.SourceChapters)
            : "未使用本书章节";
        string focus = string.IsNullOrWhiteSpace(s.Focus) ? "" : $" · 重点：{s.Focus}";
        return $"{chapters} · 章节样本 {s.SampleChars:N0} 字 · 参考文本 {s.ReferenceChars:N0} 字{focus}";
    }

    public string DeconstructionStatusText() => DeconstructionStatus.Value ?? "";

    public string DeconstructSampleHintText()
    {
        int count = ChaptersList.Value.Count;
        if (count == 0) return "当前作品还没有章节，可粘贴参考文本进行拆书。";
        var recent = RecentDeconstructChapterNumbers(3);
        string recentText = recent.Count > 0 ? string.Join("、", recent) : "";
        return $"共 {count} 章；支持 1-3 或 1,3,5 写法，清空则不使用本书章节，默认填入最近 3 章（{recentText}）。";
    }

    string DefaultDeconstructChaptersText() => string.Join(", ", RecentDeconstructChapterNumbers(3));

    List<int> RecentDeconstructChapterNumbers(int max)
    {
        var numbers = ChaptersList.Value.Select(c => c.Number).Distinct().OrderBy(n => n).ToList();
        if (numbers.Count == 0 && !string.IsNullOrWhiteSpace(SelectedBookId.Value))
            numbers = Chapters.ListChapters(SelectedBookId.Value).Select(c => c.Number).Distinct().OrderBy(n => n).ToList();
        if (numbers.Count > max) numbers = numbers.Skip(numbers.Count - max).ToList();
        return numbers;
    }

    public void FillRecentDeconstructChapters()
    {
        if (!EnsureBook()) return;
        var recent = RecentDeconstructChapterNumbers(3);
        if (recent.Count == 0)
        {
            AddLog("warn", "当前作品还没有章节可拆解，请先写作章节或粘贴参考文本。");
            return;
        }
        DeconstructChaptersInput.Value = string.Join(", ", recent);
    }

    static List<int>? ParseDeconstructChapters(string? raw)
    {
        string text = (raw ?? "").Trim();
        var list = new List<int>();
        if (text.Length == 0) return list;
        foreach (string part in text.Split(new[] { ',', '，', '、', ' ', ';', '；', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string token = part.Trim();
            if (token.Contains('-') || token.Contains('~') || token.Contains('–'))
            {
                string normalized = token.Replace('~', '-').Replace('–', '-');
                var pieces = normalized.Split('-', StringSplitOptions.RemoveEmptyEntries);
                if (pieces.Length != 2
                    || !int.TryParse(pieces[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int start)
                    || !int.TryParse(pieces[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int end)
                    || start <= 0 || end <= 0 || start > end || end - start > 200)
                    return null;
                for (int n = start; n <= end; n++)
                    if (!list.Contains(n)) list.Add(n);
            }
            else
            {
                if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n <= 0) return null;
                if (!list.Contains(n)) list.Add(n);
            }
        }
        return list;
    }

    public void StartDeconstruction() => _ = RunDeconstructionAsync();

    async Task RunDeconstructionAsync()
    {
        if (DeconstructionActive.Value)
        {
            AddLog("warn", "拆书任务正在进行中，请稍候。");
            return;
        }
        if (!EnsureBook()) return;
        string bookId = SelectedBookId.Value;
        var numbers = ParseDeconstructChapters(DeconstructChaptersInput.Value);
        if (numbers is null)
        {
            AddLog("warn", "拆解章节格式不正确，请填写如 1,2,3 或 1-3。");
            return;
        }
        string reference = (DeconstructReferenceTextInput.Value ?? "").Trim();
        if (numbers.Count == 0 && reference.Length < 120)
        {
            AddLog("warn", "还没有可拆解的内容：请先写至少一章正文或填写章节号，或粘贴 120 字以上的参考文本。");
            return;
        }
        if (!TryBegin()) return;

        _agentCts?.Dispose();
        _agentCts = new CancellationTokenSource();
        var cts = _agentCts;
        var token = cts.Token;
        DeconstructionActive.Value = true;
        DeconstructionStatus.Value = "正在拆解章节结构与写作技法…";
        RunStatus.Value = "拆书进行中…";
        bool ok = false;
        bool canceled = false;
        string detail = "";
        try
        {
            OnStreamEvent(new StreamEvent { Kind = StreamEventKind.Begin, Label = "拆书师" });
            var result = await Deconstructor.DeconstructAsync(bookId, new DeconstructionRequest
            {
                ChapterNumbers = numbers,
                ReferenceTitle = (DeconstructReferenceTitleInput.Value ?? "").Trim(),
                ReferenceText = reference,
                Focus = (DeconstructFocusInput.Value ?? "").Trim(),
            }, delta => OnStreamEvent(new StreamEvent { Kind = StreamEventKind.Delta, Label = "拆书师", Text = delta }), token);

            if (result.Success)
            {
                ok = true;
                detail = result.Summary?.Headline ?? "拆书报告已生成";
                if (SelectedBookId.Value == bookId)
                {
                    DeconstructionReportText.Value = result.Report;
                    DeconstructionSummary.Value = result.Summary;
                }
                DeconstructionStatus.Value = $"拆书完成：{detail}";
                AddLog("success", $"拆书完成：{detail}（样本 {result.SampleChars + result.ReferenceChars:N0} 字，报告 {result.Report.Length:N0} 字）。");
                try { Toasts.Success("拆书完成", "拆书报告已保存为 deconstruction.md，可在拆书面板、资料库与搜索中查看。"); } catch { }
            }
            else if (result.Canceled)
            {
                canceled = true;
                detail = "已取消";
                DeconstructionStatus.Value = "已取消本次拆书。";
                AddLog("warn", "已取消拆书。");
            }
            else
            {
                detail = result.Error;
                DeconstructionStatus.Value = "拆书失败：" + result.Error;
                AddLog("error", "拆书失败：" + result.Error);
                try { Toasts.Error("拆书失败", result.Error); } catch { }
            }
        }
        catch (OperationCanceledException)
        {
            canceled = true;
            detail = "已取消";
            DeconstructionStatus.Value = "已取消本次拆书。";
            AddLog("warn", "已取消拆书。");
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            DeconstructionStatus.Value = "拆书失败：" + ex.Message;
            AddLog("error", "拆书失败：" + ex.Message);
            try { Toasts.Error("拆书失败", ex.Message); } catch { }
        }
        finally
        {
            OnStreamEvent(new StreamEvent { Kind = StreamEventKind.End, Label = "拆书师" });
            if (ReferenceEquals(_agentCts, cts))
            {
                _agentCts = null;
                cts.Dispose();
            }
            DeconstructionActive.Value = false;
            EndTask();
            NotifyTaskDone(ok || canceled, "拆书", detail, bookId);
        }
    }
}

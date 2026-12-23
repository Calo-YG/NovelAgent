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

/// <summary>文风训练：取样章节 / 参考文本 → 训练可执行文风指南，并直接作用于写作、修订与对话助手。</summary>
public sealed partial class StudioState
{
    public State<string> StyleSampleChaptersInput { get; private set; } = null!;
    public State<string> StyleReferenceTextInput { get; private set; } = null!;
    public State<string> StyleDirectivesInput { get; private set; } = null!;
    public State<string> StyleTrainMode { get; private set; } = null!;
    public State<string> StyleGuideText { get; private set; } = null!;
    public State<StyleTrainingSummary?> StyleTraining { get; private set; } = null!;
    public State<bool> StyleTrainingActive { get; private set; } = null!;
    public State<string> StyleTrainingStatus { get; private set; } = null!;

    void InitStyleStates()
    {
        StyleSampleChaptersInput = new State<string>("");
        StyleReferenceTextInput = new State<string>("");
        StyleDirectivesInput = new State<string>("");
        StyleTrainMode = new State<string>("merge");
        StyleGuideText = new State<string>("");
        StyleTraining = new State<StyleTrainingSummary?>((StyleTrainingSummary?)null);
        StyleTrainingActive = new State<bool>(false);
        StyleTrainingStatus = new State<string>("");
    }

    public void RefreshStyleState(bool resetInputs = false)
    {
        string id = SelectedBookId.Value;
        string guide = string.IsNullOrWhiteSpace(id) ? "" : Store.ReadStyleGuide(id).Trim();
        StyleGuideText.Value = guide;
        StyleTraining.Value = string.IsNullOrWhiteSpace(id) ? null : Store.ReadStyleTraining(id);
        if (resetInputs)
        {
            StyleReferenceTextInput.Value = "";
            StyleDirectivesInput.Value = "";
            StyleTrainMode.Value = "merge";
            StyleSampleChaptersInput.Value = DefaultStyleSampleChaptersText();
            StyleTrainingStatus.Value = "";
        }
    }

    public bool IsStyleTab() => ActiveTab.Value == "style";

    public string StyleMenuClass() => MenuClass("style");

    public void GoStyleTraining()
    {
        if (!CommitLoreEditIfDirty()) return;
        if (!RequireBook()) return;
        RefreshStyleState();
        ActiveTab.Value = "style";
    }

    public string StylePaneHint()
    {
        if (!HasBook()) return "尚未选择作品";
        if (StyleTrainingActive.Value) return "文风训练中…";
        if (!HasStyleGuide()) return "尚未训练文风";
        var summary = StyleTraining.Value;
        return summary is null
            ? $"文风指南 {StyleGuideText.Value.Length:N0} 字"
            : $"文风指南 {StyleGuideText.Value.Length:N0} 字 · 已训练";
    }

    public string StyleButtonText() => StyleTrainingActive.Value ? "训练中…" : StyleTraining.Value is null ? "开始训练" : "继续训练";

    public bool HasStyleGuide() => !string.IsNullOrWhiteSpace(StyleGuideText.Value);

    public string StyleGuideDisplayText() => HasStyleGuide()
        ? StyleGuideText.Value
        : "尚无文风指南。\n\n选择样本章节或粘贴参考文本后点击「开始训练」，系统会提炼叙述视角、句式节奏、用词修辞、对白与氛围等可执行规则，保存为 style_guide.md，写手、修订师与对话助手会自动采用。";

    public string StyleTrainingBadgeText() => StyleTrainingActive.Value ? "训练中…" : StyleTraining.Value is null ? "未训练" : "已训练";

    public BadgeVariant StyleTrainingBadge()
    {
        if (StyleTrainingActive.Value) return BadgeVariant.Secondary;
        return StyleTraining.Value is null ? BadgeVariant.Outline : BadgeVariant.Secondary;
    }

    public bool HasStyleTrainingSummary() => StyleTraining.Value is not null;

    public string StyleTrainingHeadlineText() => StyleTraining.Value?.Headline ?? "";

    public string StyleTrainingSummaryLine1()
    {
        var s = StyleTraining.Value;
        if (s is null) return "";
        string mode = s.Mode == "fresh" ? "重新训练" : "融合优化";
        return $"时间：{s.TrainedAt} · 方式：{mode} · 模型：{s.Model}";
    }

    public string StyleTrainingSummaryLine2()
    {
        var s = StyleTraining.Value;
        if (s is null) return "";
        string chapters = s.SampleChapters is { Count: > 0 }
            ? "取样章节 " + string.Join("、", s.SampleChapters)
            : "未使用章节样本";
        return $"{chapters} · 章节样本 {s.SampleChars:N0} 字 · 参考文本 {s.ReferenceChars:N0} 字";
    }

    public string StyleTrainingStatusText() => StyleTrainingStatus.Value ?? "";

    public string StyleSampleHintText()
    {
        int count = ChaptersList.Value.Count;
        if (count == 0) return "当前作品还没有章节，可粘贴参考文本进行训练。";
        var recent = RecentStyleChapterNumbers(3);
        string recentText = recent.Count > 0 ? string.Join("、", recent) : "";
        return $"共 {count} 章可取样；清空则不使用本书章节，默认填入最近 3 章（{recentText}）。";
    }

    string DefaultStyleSampleChaptersText() => string.Join(", ", RecentStyleChapterNumbers(3));

    List<int> RecentStyleChapterNumbers(int max)
    {
        var numbers = ChaptersList.Value.Select(c => c.Number).Distinct().OrderBy(n => n).ToList();
        if (numbers.Count == 0 && !string.IsNullOrWhiteSpace(SelectedBookId.Value))
            numbers = Chapters.ListChapters(SelectedBookId.Value).Select(c => c.Number).Distinct().OrderBy(n => n).ToList();
        if (numbers.Count > max) numbers = numbers.Skip(numbers.Count - max).ToList();
        return numbers;
    }

    public void FillRecentStyleChapters()
    {
        if (!EnsureBook()) return;
        var recent = RecentStyleChapterNumbers(3);
        if (recent.Count == 0)
        {
            AddLog("warn", "当前作品还没有章节可取样，请先写作章节或粘贴参考文本。");
            return;
        }
        StyleSampleChaptersInput.Value = string.Join(", ", recent);
    }

    public void SetStyleTrainMode(string? value) => StyleTrainMode.Value = value == "fresh" ? "fresh" : "merge";

    static List<int>? ParseStyleChapterNumbers(string? raw)
    {
        string text = (raw ?? "").Trim();
        var list = new List<int>();
        if (text.Length == 0) return list;
        foreach (string part in text.Split(new[] { ',', '，', '、', ' ', ';', '；', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n <= 0) return null;
            if (!list.Contains(n)) list.Add(n);
        }
        return list;
    }

    public void StartStyleTraining() => _ = RunStyleTrainingAsync();

    async Task RunStyleTrainingAsync()
    {
        if (StyleTrainingActive.Value)
        {
            AddLog("warn", "文风训练正在进行中，请稍候。");
            return;
        }
        if (!EnsureBook()) return;
        string bookId = SelectedBookId.Value;
        var numbers = ParseStyleChapterNumbers(StyleSampleChaptersInput.Value);
        if (numbers is null)
        {
            AddLog("warn", "取样章节格式不正确，请填写逗号分隔的章节号，例如 1,2,3。");
            return;
        }
        string reference = (StyleReferenceTextInput.Value ?? "").Trim();
        if (numbers.Count == 0 && reference.Length < 80)
        {
            AddLog("warn", "还没有可用的训练样本：请先写至少一章正文或填写章节号，或粘贴 80 字以上的参考文本。");
            return;
        }
        bool merge = StyleTrainMode.Value != "fresh";
        if (!TryBegin()) return;

        _agentCts?.Dispose();
        _agentCts = new CancellationTokenSource();
        var cts = _agentCts;
        var token = cts.Token;
        StyleTrainingActive.Value = true;
        StyleTrainingStatus.Value = "正在分析训练样本并生成文风指南…";
        RunStatus.Value = "文风训练中…";
        bool ok = false;
        bool canceled = false;
        string detail = "";
        try
        {
            OnStreamEvent(new StreamEvent { Kind = StreamEventKind.Begin, Label = "文风训练师" });
            var result = await StyleTrainer.TrainAsync(bookId, new StyleTrainingRequest
            {
                ChapterNumbers = numbers,
                ReferenceText = reference,
                Directives = (StyleDirectivesInput.Value ?? "").Trim(),
                MergeExisting = merge,
            }, delta => OnStreamEvent(new StreamEvent { Kind = StreamEventKind.Delta, Label = "文风训练师", Text = delta }), token);

            if (result.Success)
            {
                ok = true;
                detail = result.Summary?.Headline ?? "文风指南已更新";
                if (SelectedBookId.Value == bookId)
                {
                    StyleGuideText.Value = result.Guide;
                    StyleTraining.Value = result.Summary;
                    RefreshOverviews();
                }
                StyleTrainingStatus.Value = $"训练完成：{detail}";
                AddLog("success", $"文风训练完成：{detail}（样本 {result.SampleChars + result.ReferenceChars:N0} 字，指南 {result.Guide.Length:N0} 字）。");
                try { Toasts.Success("文风训练完成", "新的文风指南已生效，写作、修订与对话助手会自动使用。"); } catch { }
            }
            else if (result.Canceled)
            {
                canceled = true;
                detail = "已取消";
                StyleTrainingStatus.Value = "已取消本次文风训练。";
                AddLog("warn", "已取消文风训练。");
            }
            else
            {
                detail = result.Error;
                StyleTrainingStatus.Value = "训练失败：" + result.Error;
                AddLog("error", "文风训练失败：" + result.Error);
                try { Toasts.Error("文风训练失败", result.Error); } catch { }
            }
        }
        catch (OperationCanceledException)
        {
            canceled = true;
            detail = "已取消";
            StyleTrainingStatus.Value = "已取消本次文风训练。";
            AddLog("warn", "已取消文风训练。");
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            StyleTrainingStatus.Value = "训练失败：" + ex.Message;
            AddLog("error", "文风训练失败：" + ex.Message);
            try { Toasts.Error("文风训练失败", ex.Message); } catch { }
        }
        finally
        {
            OnStreamEvent(new StreamEvent { Kind = StreamEventKind.End, Label = "文风训练师" });
            if (ReferenceEquals(_agentCts, cts))
            {
                _agentCts = null;
                cts.Dispose();
            }
            StyleTrainingActive.Value = false;
            EndTask();
            NotifyTaskDone(ok || canceled, "文风训练", detail, bookId);
        }
    }
}
